using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Charon.Features.AutoLogin;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>
/// Starts this client again after it has closed: leaves a ticket in the config directory and starts
/// a small helper that outlives the game (<see cref="RelaunchPolicy.HelperScript"/>), which starts
/// XIVLauncher with this client's own folder. The launcher does the login with its saved password
/// ("Log in automatically" must be on there); Charon never reads the launcher's account data.
/// </summary>
public sealed class ClientRelauncher : IDisposable
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(10);

    private readonly IPluginLog _log;
    private readonly string _roaming;
    private readonly string _pendingPath;
    private readonly string _startedPath;
    private readonly string _presencePrefix;
    private readonly Mutex _presence;

    private DateTime _nextCheckUtc;
    private bool _folderShared;

    public ClientRelauncher(string configDirectory, IPluginLog log)
    {
        _log = log;
        _pendingPath = Path.Combine(configDirectory, "relaunch-pending.json");
        _startedPath = Path.Combine(configDirectory, "relaunch-started.json");

        // <launcher folder>\pluginConfigs\Charon
        _roaming = Path.GetDirectoryName(Path.GetDirectoryName(configDirectory.TrimEnd('\\', '/'))) ?? string.Empty;

        // Every client holds a named object made of its launcher folder and process id, so another
        // client of the SAME folder can be recognised. Windows drops it when the process ends.
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_roaming.ToUpperInvariant())))[..16];
        _presencePrefix = $@"Local\CharonClient-{hash}-";
        _presence = new Mutex(false, _presencePrefix + Environment.ProcessId);
    }

    /// <summary>Why a relaunch would not work right now; empty when it would.</summary>
    public string Problem { get; private set; } = "not checked yet";

    public void Dispose() => _presence.Dispose();

    public void Update(DateTime nowUtc)
    {
        if (nowUtc < _nextCheckUtc)
            return;
        _nextCheckUtc = nowUtc + CheckEvery;
        Check();
    }

    /// <summary>
    /// At load: the relaunch this client came from, or null. A ticket still waiting means somebody
    /// started the client first, so it is deleted, and the helper then has nothing to start.
    /// </summary>
    public RelaunchTicket? TakeStarted(DateTime nowUtc)
    {
        if (File.Exists(_pendingPath))
        {
            Delete(_pendingPath);
            Delete(_startedPath); // the try before it can still be recent enough to count
            _log.Info("Relaunch: the client was started before the relaunch was due; the relaunch is cancelled");
            return null;
        }

        var ticket = RelaunchTicket.FromJson(ReadFile(_startedPath));
        if (ticket != null && RelaunchPolicy.CanResume(ticket, nowUtc))
            return ticket;

        Delete(_startedPath);
        return null;
    }

    /// <summary>
    /// The PC-wide marker of the last "all Worlds are under maintenance" answer. It is outside every
    /// launcher folder on purpose: the clients on a PC each run from their own folder, and the one that
    /// got 5006 has to see what the OTHERS were told.
    /// </summary>
    public static string MaintenancePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Charon", "lobby-maintenance.txt");

    /// <summary>Records that the game told this client all Worlds are under maintenance. Called from the
    /// lobby error hook, before the game closes.</summary>
    public void NoteMaintenance(DateTime seenUtc)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(MaintenancePath)!);
            File.WriteAllText(MaintenancePath, RelaunchPolicy.MaintenanceMark(seenUtc));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "Relaunch: could not record the maintenance error for the other clients");
        }
    }

    /// <summary>When a client on this PC was last told all Worlds are under maintenance; null if never.</summary>
    public static DateTime? MaintenanceSeenUtc() => RelaunchPolicy.ReadMaintenanceMark(ReadFile(MaintenancePath));

    /// <summary>The run of failures is over (logged in, or a person took over): the next one starts from try 1.</summary>
    public void Clear() => Delete(_startedPath);

    /// <summary>Leaves the ticket and starts the helper. Called from the lobby error hook: the game
    /// closes milliseconds after it returns, so this must be finished by then.</summary>
    public bool Start(RelaunchTicket ticket, DateTime errorUtc)
    {
        try
        {
            Check();
            if (Problem.Length > 0 || LauncherPath() is not { } launcher)
            {
                _log.Warning($"Relaunch: not starting the client again — {Problem}");
                return false;
            }

            var temp = _pendingPath + ".tmp";
            File.WriteAllText(temp, ticket.ToJson());
            File.Move(temp, _pendingPath, overwrite: true);

            var argument = RelaunchPolicy.RoamingArgument(_roaming, DefaultRoaming);
            using var helper = Process.Start(RelaunchPolicy.HelperStart(
                RelaunchPolicy.HelperScript(Environment.ProcessId, ticket, _pendingPath, _startedPath, launcher, argument,
                    MaintenancePath, errorUtc)));
            if (helper == null)
                throw new InvalidOperationException("the helper process did not start");

            _log.Info($"Relaunch: try {ticket.Attempt} of {RelaunchPolicy.MaxAttempts}, the launcher starts at "
                      + $"{ticket.DueUtc.ToLocalTime():HH:mm:ss} (helper process {helper.Id})");
            return true;
        }
        catch (Exception ex)
        {
            Delete(_pendingPath);
            _log.Warning(ex, "Relaunch: the helper could not be started");
            return false;
        }
    }

    private void Check()
    {
        // Remembered for the session: clients that fail together are gone within milliseconds of
        // each other, so the moment of the failure is too late to look.
        _folderShared |= AnotherClientOfThisFolder();

        if (LauncherPath() == null)
            Problem = "XIVLauncher.exe was not found in its usual place";
        else if (_folderShared)
            Problem = "another client has run from this launcher folder this session, so the launcher could log the wrong account in";
        else
            Problem = RelaunchPolicy.LauncherLogsIn(ReadFile(Path.Combine(_roaming, "launcherConfigV3.json"))) switch
            {
                true => string.Empty,
                false => "turn on 'Log in automatically' in this client's XIVLauncher",
                null => "this client's XIVLauncher settings could not be read",
            };
    }

    private static string DefaultRoaming =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncher");

    private static string? LauncherPath()
    {
        var install = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XIVLauncher");
        foreach (var path in new[] { Path.Combine(install, "current", "XIVLauncher.exe"), Path.Combine(install, "XIVLauncher.exe") })
        {
            if (File.Exists(path))
                return path;
        }

        return null;
    }

    private bool AnotherClientOfThisFolder()
    {
        var found = false;
        foreach (var process in Process.GetProcessesByName("ffxiv_dx11"))
        {
            using (process)
            {
                if (process.Id == Environment.ProcessId)
                    continue;

                try
                {
                    if (!Mutex.TryOpenExisting(_presencePrefix + process.Id, out var other))
                        continue;
                    other.Dispose();
                }
                catch (UnauthorizedAccessException)
                {
                    // It is there, and belongs to a client running as administrator.
                }

                found = true;
            }
        }

        return found;
    }

    private static string? ReadFile(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, $"Relaunch: could not delete {Path.GetFileName(path)}");
        }
    }
}
