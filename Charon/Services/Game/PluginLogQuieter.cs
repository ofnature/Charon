using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Charon.Features.Tweaks;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Serilog.Events;

namespace Charon.Services.Game;

/// <summary>
/// Keeps chosen plugins' lower log levels out of /xllog and dalamud.log (<see cref="LogQuiet"/>), by raising
/// each one's Dalamud per-plugin level - <c>IPluginLog.MinimumLogLevel</c>, a public setter Dalamud gives every
/// plugin for its own log. Reaching ANOTHER plugin's log takes reflection into Dalamud's internals, read from
/// its own code (decompiled 2026-12-05): the exposed plugin wraps a <c>LocalPlugin</c>, whose
/// <c>ServiceScope</c> (a <c>ServiceScopeImpl</c>) keeps the services it created in the private dictionary
/// <c>scopeCreatedObjects</c> (Type to Task&lt;object&gt;); the one that is an <see cref="IPluginLog"/> is that
/// plugin's. A plugin that never asked for an IPluginLog, or a Dalamud whose internals moved, is reported
/// and left alone. Dalamud does not save these levels, so a reloaded plugin starts at its default again and
/// is quieted again on the next pass. Charon's own log is never offered: its lines are how its features are
/// diagnosed. Stands down (putting its own changes back first) while XASlave's Log Disabler is on.
/// </summary>
public sealed class PluginLogQuieter : IDisposable
{
    public const string OwnName = "Charon";
    private static readonly TimeSpan PassEvery = TimeSpan.FromSeconds(5);

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly CharonConfig _config;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IPluginLog _log;
    private readonly Dictionary<string, (WeakReference<IPluginLog> Log, LogQuietRecord Record)> _records =
        new(StringComparer.OrdinalIgnoreCase);

    private DateTime _nextPassUtc;
    private bool _reflectionWarned;

    public PluginLogQuieter(IDalamudPluginInterface pluginInterface, CharonConfig config, XaSlaveSettings xaSlave,
        IPluginLog log)
    {
        _pluginInterface = pluginInterface;
        _config = config;
        _xaSlave = xaSlave;
        _log = log;
    }

    public string Status { get; private set; } = "off";

    /// <summary>The loaded plugins that can be chosen (not Charon), by display name, with whether their log was found.</summary>
    public IReadOnlyList<(string InternalName, string Name, bool Reachable)> Plugins { get; private set; } = [];

    /// <summary>Run a pass on the next update (the choice changed).</summary>
    public void Nudge() => _nextPassUtc = DateTime.MinValue;

    public void Update(DateTime nowUtc)
    {
        if (nowUtc < _nextPassUtc)
            return;
        _nextPassUtc = nowUtc + PassEvery;

        try
        {
            Pass();
        }
        catch (Exception ex)
        {
            Status = $"failed ({ex.Message})";
        }
    }

    public void Dispose()
    {
        try
        {
            RestoreAll();
        }
        catch
        {
            // best effort on the way out
        }
    }

    private void Pass()
    {
        var loaded = _pluginInterface.InstalledPlugins
            .Where(p => p.IsLoaded && !p.InternalName.Equals(OwnName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var logs = new Dictionary<string, IPluginLog>(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string, string, bool)>();
        foreach (var plugin in loaded)
        {
            var log = FindLog(plugin);
            if (log != null)
                logs[plugin.InternalName] = log;
            list.Add((plugin.InternalName, plugin.Name, log != null));
        }

        Plugins = list.OrderBy(p => p.Item2, StringComparer.OrdinalIgnoreCase).ToList();

        // A record for a plugin that unloaded, or reloaded (a new log), belongs to nothing any more.
        foreach (var name in _records.Keys.ToList())
        {
            if (!logs.TryGetValue(name, out var now) || !_records[name].Log.TryGetTarget(out var then) || !ReferenceEquals(now, then))
                _records.Remove(name);
        }

        if (!_config.LogQuietEnabled)
        {
            RestoreAll();
            Status = "off";
            return;
        }

        if (_xaSlave.IsOn("DalamudLogDisablerEnabled"))
        {
            RestoreAll();
            Status = "standing down — XASlave's Dalamud Log Disabler is on in this client";
            return;
        }

        var keep = LogQuiet.Clamp(_config.LogQuietKeepLevel);
        var chosen = new HashSet<string>(_config.LogQuietPlugins, StringComparer.OrdinalIgnoreCase);
        foreach (var (name, log) in logs)
        {
            _records.TryGetValue(name, out var held);
            var current = (int)log.MinimumLogLevel;
            switch (LogQuiet.Decide(chosen.Contains(name), held.Record, current, keep))
            {
                case LogQuietAction.Apply:
                    log.MinimumLogLevel = (LogEventLevel)keep;
                    _records[name] = (new WeakReference<IPluginLog>(log), new LogQuietRecord(held.Record?.Original ?? current, keep));
                    _log.Info($"Log quiet: {name} now keeps {LogQuiet.Label(keep)} (was level {held.Record?.Original ?? current})");
                    break;
                case LogQuietAction.Restore:
                    log.MinimumLogLevel = (LogEventLevel)held.Record!.Original;
                    _records.Remove(name);
                    _log.Info($"Log quiet: {name} put back to level {held.Record.Original}");
                    break;
                case LogQuietAction.Forget:
                    _records.Remove(name);
                    break;
                case LogQuietAction.Contested:
                    _records[name] = (held.Log, held.Record! with { Lost = true });
                    _log.Info($"Log quiet: {name}'s level was changed to {current} by something else — left alone");
                    break;
            }
        }

        var quieted = _records.Where(r => !r.Value.Record.Lost).Select(r => r.Key).OrderBy(n => n).ToList();
        var lost = _records.Where(r => r.Value.Record.Lost).Select(r => r.Key).OrderBy(n => n).ToList();
        var missing = chosen.Where(n => !logs.ContainsKey(n)).OrderBy(n => n).ToList();
        var parts = new List<string>
        {
            quieted.Count == 0
                ? $"nothing quieted (keeping {LogQuiet.Label(keep)})"
                : $"{quieted.Count} quieted to {LogQuiet.Label(keep)}: {string.Join(", ", quieted)}",
        };
        if (lost.Count > 0)
            parts.Add($"changed by something else, left alone: {string.Join(", ", lost)}");
        if (missing.Count > 0)
            parts.Add($"not loaded or no log found: {string.Join(", ", missing)}");
        Status = string.Join(" · ", parts);
    }

    private void RestoreAll()
    {
        foreach (var (name, held) in _records.ToList())
        {
            if (!held.Record.Lost && held.Log.TryGetTarget(out var log) && (int)log.MinimumLogLevel == held.Record.Applied)
            {
                log.MinimumLogLevel = (LogEventLevel)held.Record.Original;
                _log.Info($"Log quiet: {name} put back to level {held.Record.Original}");
            }

            _records.Remove(name);
        }
    }

    /// <summary>The plugin's own IPluginLog, or null (it never asked for one, or Dalamud's internals moved).</summary>
    private IPluginLog? FindLog(IExposedPlugin plugin)
    {
        try
        {
            var local = plugin.GetType()
                .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(f => f.FieldType.Name == "LocalPlugin")?.GetValue(plugin);
            var scope = local?.GetType()
                .GetProperty("ServiceScope", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                ?.GetValue(local);
            var created = scope?.GetType()
                .GetField("scopeCreatedObjects", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.GetValue(scope) as IDictionary;
            if (created == null)
            {
                WarnOnce($"the path to {plugin.InternalName}'s log was not found (local plugin {local != null}, scope {scope != null})");
                return null;
            }

            foreach (DictionaryEntry entry in created)
            {
                if (entry.Value is Task<object> { IsCompletedSuccessfully: true } task && task.Result is IPluginLog log)
                    return log;
            }

            return null;
        }
        catch (Exception ex)
        {
            WarnOnce($"reading {plugin.InternalName}'s log failed ({ex.Message})");
            return null;
        }
    }

    private void WarnOnce(string what)
    {
        if (_reflectionWarned)
            return;
        _reflectionWarned = true;
        _log.Warning($"Log quiet: {what} — Dalamud's internals may have changed");
    }
}
