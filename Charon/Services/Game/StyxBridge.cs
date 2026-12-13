using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Charon.Features.Styx;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>
/// Charon's half of Styx: tells it what happens to this client (one event file per game process),
/// which character runs from which folder, and reads and writes the per-character relaunch settings
/// for Charon's own page. Every write is best effort and never throws: Styx is optional, and the
/// game must never be held up because a file in another program's folder was busy.
/// </summary>
public sealed class StyxBridge
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan KeepEvents = TimeSpan.FromDays(7);

    private readonly IPluginLog _log;
    private readonly string _configDir;
    private readonly string _roamingDir;
    private readonly string _eventPath;
    private readonly int _pid;
    private readonly DateTime _processStartUtc;
    private readonly object _writeLock = new();

    private DateTime _nextRunningCheckUtc;
    private bool _running;
    private DateTime _nextSettingsReadUtc;
    private IReadOnlyList<StyxSettings> _settings = Array.Empty<StyxSettings>();
    private StyxCharacter? _registered;
    private string _lastProblem = string.Empty;

    public StyxBridge(string configDirectory, IPluginLog log)
    {
        _log = log;
        _configDir = configDirectory.TrimEnd('\\', '/');
        // <launcher folder>\pluginConfigs\Charon
        _roamingDir = Path.GetDirectoryName(Path.GetDirectoryName(_configDir)) ?? string.Empty;

        using var self = Process.GetCurrentProcess();
        _pid = self.Id;
        _processStartUtc = self.StartTime.ToUniversalTime();
        _eventPath = Path.Combine(StyxFiles.EventsDirectory, StyxFiles.EventFileName(_pid, _processStartUtc));

        RemoveOldEventFiles();
    }

    /// <summary>Whether Styx is running on this PC (checked every few seconds).</summary>
    public bool StyxRunning
    {
        get
        {
            var now = DateTime.UtcNow;
            if (now >= _nextRunningCheckUtc)
            {
                _nextRunningCheckUtc = now + CheckEvery;
                _running = MutexExists(StyxFiles.RunningMutex);
            }

            return _running;
        }
    }

    public string LastEvent { get; private set; } = "none yet";

    /// <summary>What went wrong last with the shared files; empty when nothing did.</summary>
    public string Problem => _lastProblem;

    /// <summary>Appends one event. Safe to call from the lobby error hook: one short synchronous append,
    /// finished before the game can close.</summary>
    public bool Event(string kind, ulong contentId, string name, int code = 0, string detail = "", string source = "")
    {
        var e = new StyxEvent(DateTime.UtcNow, _pid, _processStartUtc, _configDir, contentId, name ?? string.Empty, kind, code, detail, source);
        try
        {
            lock (_writeLock)
            {
                Directory.CreateDirectory(StyxFiles.EventsDirectory);
                File.AppendAllText(_eventPath, e.ToJsonLine() + "\n");
            }

            LastEvent = code != 0 ? $"{kind} {code} at {e.Utc.ToLocalTime():HH:mm:ss}" : $"{kind} at {e.Utc.ToLocalTime():HH:mm:ss}";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Note($"could not write an event: {ex.Message}");
            return false;
        }
    }

    private readonly StyxReportGate _reports = new();

    /// <summary>For the Debug line: the last report a plugin handed over, and what became of it.</summary>
    public string LastReport { get; private set; } = "none yet";

    /// <summary>A plugin's report for Styx to pass on (to Discord, if Styx is set up for it). False when
    /// it was empty, a repeat, over the limit, or could not be written. Written whether or not Styx is
    /// running: Styx reads only what is new when it starts, so nothing old is ever sent late.</summary>
    public bool Report(ulong contentId, string name, string? source, string? text)
    {
        var at = DateTime.Now.ToString("HH:mm:ss");
        if (_reports.Admit(DateTime.UtcNow, source, text) is not { } report)
        {
            LastReport = $"{at} refused from {StyxReportGate.Clean(source, StyxReportGate.MaxSourceLength)} (empty, repeated, or over {StyxReportGate.MaxPerWindow} in 10 min)";
            return false;
        }

        var written = Event(StyxEventKind.Report, contentId, name, 0, report.Text, report.Source);
        LastReport = written ? $"{at} {report.Source}: {report.Text}" : $"{at} {report.Source}: could not be written";
        return written;
    }

    /// <summary>Records which character runs from this folder. Written when it first logs in this
    /// session, or when its name or world changes.</summary>
    public void Register(ulong contentId, string name, string world, DateTime nowUtc)
    {
        if (contentId == 0 || name.Length == 0)
            return;
        if (_registered is { } r && r.ContentId == contentId && r.Name == name && r.World == world)
            return;

        var character = new StyxCharacter(contentId, name, world, _configDir, _roamingDir, nowUtc);
        var onDisk = ReadCharacters();
        if (onDisk == null)
            return; // busy this instant; the next login (or name change) tries again
        if (Write(StyxFiles.CharactersPath, StyxJson.ToJson(StyxJson.MergeCharacters(onDisk, new[] { character }))))
            _registered = character;
    }

    /// <summary>This character's Styx settings, re-read from disk every few seconds.</summary>
    public StyxSettings SettingsFor(ulong contentId)
    {
        var now = DateTime.UtcNow;
        if (now >= _nextSettingsReadUtc)
        {
            _nextSettingsReadUtc = now + CheckEvery;
            _settings = ReadSettings() ?? _settings;
        }

        return StyxJson.For(_settings, contentId);
    }

    /// <summary>Saves one character's settings, merged into what is on disk now.</summary>
    public bool Save(StyxSettings settings)
    {
        var onDisk = ReadSettings();
        if (onDisk == null)
            return false;
        var merged = StyxJson.MergeSettings(onDisk, new[] { settings with { ChangedUtc = DateTime.UtcNow } });
        if (!Write(StyxFiles.SettingsPath, StyxJson.ToJson(merged)))
            return false;
        _settings = merged;
        return true;
    }

    private IReadOnlyList<StyxCharacter>? ReadCharacters() =>
        ReadFile(StyxFiles.CharactersPath) is { } text ? StyxJson.CharactersFromJson(text) : null;

    private IReadOnlyList<StyxSettings>? ReadSettings() =>
        ReadFile(StyxFiles.SettingsPath) is { } text ? StyxJson.SettingsFromJson(text) : null;

    /// <summary>"" for a missing file, null for one that is there but unreadable this instant: a merge
    /// must never start from a guess, or it writes the other characters away.</summary>
    private string? ReadFile(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool Write(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = $"{path}.{_pid}.tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
            _lastProblem = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Note($"could not save {Path.GetFileName(path)}: {ex.Message}");
            return false;
        }
    }

    private void RemoveOldEventFiles()
    {
        try
        {
            if (!Directory.Exists(StyxFiles.EventsDirectory))
                return;
            var cutoff = DateTime.UtcNow - KeepEvents;
            foreach (var file in Directory.EnumerateFiles(StyxFiles.EventsDirectory, "*.jsonl"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another client or Styx is tidying the same folder; nothing is lost by leaving it.
        }
    }

    private void Note(string problem)
    {
        if (problem == _lastProblem)
            return;
        _lastProblem = problem;
        _log.Warning($"Styx: {problem}");
    }

    private static bool MutexExists(string name)
    {
        try
        {
            if (!Mutex.TryOpenExisting(name, out var mutex))
                return false;
            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true; // it is there, and belongs to a Styx running as administrator
        }
    }
}
