using System;
using System.Diagnostics;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>
/// Lets more than two clients run on this PC: once per load (and when the setting is switched on),
/// this client gives up its own game lock, which frees a place for the next client to start. The
/// game only looks at the locks while it starts, so nothing in this client changes. A released lock
/// cannot be taken back; switching the setting off counts from the next start.
/// </summary>
public sealed class MoreClients
{
    private readonly Func<bool> _enabled;
    private readonly IPluginLog _log;

    private bool _tried;
    private string _result = string.Empty;

    public MoreClients(Func<bool> enabled, IPluginLog log)
    {
        _enabled = enabled;
        _log = log;
    }

    public string Status => (_enabled(), _result.Length > 0) switch
    {
        (true, true) => _result,
        (true, false) => "waiting for the next frame",
        (false, true) => $"off from the next start · {_result}",
        (false, false) => "off",
    };

    /// <summary>Call once per frame. It must stay on the game's main thread: no other plugin that does
    /// this there can then close the lock between it being recognised and being closed.</summary>
    public void Update()
    {
        if (!_enabled())
        {
            _tried = false;
            return;
        }

        if (_tried)
            return;
        _tried = true;

        try
        {
            var watch = Stopwatch.StartNew();
            var closed = GameLockReleaser.Release();
            var took = watch.ElapsedMilliseconds;
            if (closed == null)
            {
                _result = "Windows would not list this client's handles, so its lock could not be released";
                _log.Warning($"More clients: {_result}");
            }
            else if (closed.Count > 0)
            {
                _result = $"released {string.Join(", ", closed)} at {DateTime.Now:HH:mm:ss} — another client can start";
                _log.Info($"More clients: {_result} ({took} ms)");
            }
            else if (_result.Length == 0) // switched off and on again: keep what happened the first time
            {
                _result = "nothing to release — this client's lock was already released (another plugin, or before Charon reloaded)";
                _log.Info($"More clients: {_result} ({took} ms)");
            }
        }
        catch (Exception ex)
        {
            _result = $"could not release the lock ({ex.Message})";
            _log.Warning(ex, "More clients: could not release the lock");
        }
    }
}
