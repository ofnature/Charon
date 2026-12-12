using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Charon.Features.AutoLogin;

/// <summary>
/// One relaunch: who to log back in, which try this is, and when the launcher is started. It is
/// written to disk because the client that asks for it is gone by the time it happens.
/// </summary>
/// <param name="Source">Who wrote it: empty for Charon's own helper, "Styx" for the companion app.</param>
public sealed record RelaunchTicket(ulong ContentId, string Name, int Attempt, DateTime DueUtc, string Source = "")
{
    public string ToJson() => JsonSerializer.Serialize(this);

    /// <summary>Null for anything that is not a usable ticket.</summary>
    public static RelaunchTicket? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            var ticket = JsonSerializer.Deserialize<RelaunchTicket>(json);
            return ticket is { ContentId: not 0, Attempt: > 0 } ? ticket with { Name = ticket.Name ?? string.Empty, Source = ticket.Source ?? string.Empty } : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Starting the client again after error 5006. Only a fresh client gets past that error, but it can
/// also be the lobby itself that is down (2026-11-29: four clients got it within 64 ms), and every
/// relaunch is a real account login — so each try waits longer than the last, the clients are spread
/// out, and after the last try the client stays closed.
/// </summary>
public static class RelaunchPolicy
{
    private static readonly int[] DelayMinutes = { 1, 3, 5, 10, 15 };

    public static int MaxAttempts => DelayMinutes.Length;

    /// <summary>Added at random to each wait, so clients that failed together do not log in together.</summary>
    public static readonly TimeSpan MaxSpread = TimeSpan.FromSeconds(45);

    /// <summary>How long after the launcher was started a client still counts as the relaunched one.
    /// Past this (a patch, a launcher error somebody clicked away later) it is left at the title.</summary>
    public static readonly TimeSpan ResumeWindow = TimeSpan.FromMinutes(15);

    /// <summary>The wait before try number <paramref name="attempt"/> (from 1); null when there are no more tries.</summary>
    /// <param name="spread">0 to 1: how much of <see cref="MaxSpread"/> to add.</param>
    public static TimeSpan? Delay(int attempt, double spread) =>
        attempt < 1 || attempt > MaxAttempts
            ? null
            : TimeSpan.FromMinutes(DelayMinutes[attempt - 1]) + MaxSpread * Math.Clamp(spread, 0, 1);

    /// <summary>Which try comes next. The count belongs to one character's run of failures.</summary>
    public static int NextAttempt(RelaunchTicket? last, ulong contentId) =>
        last != null && last.ContentId == contentId ? last.Attempt + 1 : 1;

    public static bool CanResume(RelaunchTicket ticket, DateTime nowUtc) =>
        nowUtc >= ticket.DueUtc && nowUtc - ticket.DueUtc <= ResumeWindow;

    /// <summary>
    /// How close to this client's error 5006 a maintenance error (1015) on ANOTHER client of the same
    /// PC must be to count as the same event. Seen 2026-12-07 22:02: maintenance disconnected all four
    /// clients; three got 1015 and Korha got 5006 0.3s BEFORE them, so the relaunch started the
    /// launcher in the middle of maintenance. The lobby gives either answer during maintenance.
    /// </summary>
    public static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(60);

    /// <summary>What a client writes to the PC-wide marker when the game tells it all Worlds are under maintenance.</summary>
    public static string MaintenanceMark(DateTime seenUtc) => seenUtc.Ticks.ToString(CultureInfo.InvariantCulture);

    /// <summary>The time in the marker; null for a missing or unreadable one.</summary>
    public static DateTime? ReadMaintenanceMark(string? text) =>
        long.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
        && ticks > 0 && ticks <= DateTime.MaxValue.Ticks
            ? new DateTime(ticks, DateTimeKind.Utc)
            : null;

    /// <summary>Whether a client on this PC was told "maintenance" from <see cref="SameMoment"/> before
    /// the error onwards - then the 5006 was maintenance too, and starting the client again cannot help.</summary>
    public static bool MaintenanceAround(DateTime? seenUtc, DateTime errorUtc) =>
        seenUtc is { } seen && seen >= errorUtc - SameMoment;

    /// <summary>Whether XIVLauncher's "Log in automatically" is on. It saves the value as text
    /// ("true"); a plain true is read too. Null when the file cannot be understood.</summary>
    public static bool? LauncherLogsIn(string? launcherConfigJson)
    {
        if (string.IsNullOrWhiteSpace(launcherConfigJson))
            return null;
        try
        {
            using var json = JsonDocument.Parse(launcherConfigJson);
            if (json.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            if (!json.RootElement.TryGetProperty("AutologinEnabled", out var value))
                return false;
            return value.ValueKind == JsonValueKind.True
                   || (value.ValueKind == JsonValueKind.String
                       && string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The argument that makes the launcher use this client's own folder; empty for the default one.</summary>
    public static string RoamingArgument(string roaming, string defaultRoaming)
    {
        // A trailing backslash would escape the closing quote.
        var folder = roaming.TrimEnd('\\', '/');
        return string.Equals(folder, defaultRoaming.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : $"--roamingPath=\"{folder}\"";
    }

    /// <summary>
    /// What the helper runs (Windows PowerShell): wait for the game to be gone, wait for the time,
    /// give up if another client on this PC has been told "maintenance" since just before the error
    /// (the marker at <paramref name="maintenancePath"/>, <see cref="MaintenanceAround"/>), claim the
    /// ticket by renaming it, start the launcher. The rename is both the claim and the
    /// check — a client started by hand meanwhile has deleted the ticket, so there is nothing to
    /// rename and nothing is started.
    ///
    /// The variables removed are the ones XIVLauncher adds for the GAME (its 7.0.20 source), which
    /// the helper inherits: DOTNET_ROOT points at Dalamud's own runtime and is not the launcher's.
    /// </summary>
    public static string HelperScript(int gameProcessId, RelaunchTicket ticket, string pendingPath, string startedPath,
        string launcherPath, string roamingArgument, string maintenancePath, DateTime errorUtc)
    {
        var cutoff = (errorUtc - SameMoment).Ticks.ToString(CultureInfo.InvariantCulture);
        var start = $"Start-Process -FilePath {Quote(launcherPath)} -WorkingDirectory {Quote(Path.GetDirectoryName(launcherPath) ?? string.Empty)}";
        if (roamingArgument.Length > 0)
            start += $" -ArgumentList {Quote(roamingArgument)}";

        var script = new StringBuilder();
        void Line(string text) => script.Append(text).Append('\n');

        Line("$ErrorActionPreference = 'Stop'");
        Line("$host.UI.RawUI.WindowTitle = 'Charon relaunch'");
        Line($"Write-Host {Quote($"Error 5006 closed the client. Charon starts it again for {ticket.Name} (try {ticket.Attempt} of {MaxAttempts}) at:")}");
        Line($"$due = New-Object DateTime({ticket.DueUtc.Ticks}L, [DateTimeKind]::Utc)");
        Line("Write-Host $due.ToLocalTime().ToLongTimeString()");
        Line("Write-Host 'Close this window to cancel. Starting the client yourself cancels it too.'");
        Line($"$game = Get-Process -Id {gameProcessId} -ErrorAction SilentlyContinue");
        Line("if ($game -and -not $game.WaitForExit(120000)) {");
        Line($"  Remove-Item -LiteralPath {Quote(pendingPath)} -ErrorAction SilentlyContinue");
        Line("  exit 1");
        Line("}");
        Line("while ([DateTime]::UtcNow -lt $due) { Start-Sleep -Seconds 1 }");
        Line($"$mark = Get-Content -LiteralPath {Quote(maintenancePath)} -Raw -ErrorAction SilentlyContinue");
        Line($"if ($mark -and $mark.Trim() -match '^[0-9]{{1,18}}$' -and [long]$mark.Trim() -ge {cutoff}L) {{");
        Line("  Write-Host 'Another client on this PC was told the Worlds are under maintenance; not starting the client.'");
        Line($"  Remove-Item -LiteralPath {Quote(pendingPath)} -ErrorAction SilentlyContinue");
        Line("  exit 3");
        Line("}");
        Line($"try {{ Move-Item -LiteralPath {Quote(pendingPath)} -Destination {Quote(startedPath)} -Force }} catch {{ exit 2 }}");
        Line("Remove-Item Env:DOTNET_ROOT, Env:DALAMUD_*, Env:__COMPAT_LAYER, Env:IS_FFXIV_LAUNCH_FROM_STEAM -ErrorAction SilentlyContinue");
        Line(start);
        return script.ToString();
    }

    /// <summary>
    /// A minimised window, so the wait can be seen and cancelled. Started through the shell because
    /// a directly created process inherits the game's open handles and would hold them after it closed.
    /// </summary>
    public static ProcessStartInfo HelperStart(string script)
    {
        var start = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Minimized,
            WorkingDirectory = Environment.SystemDirectory,
        };
        start.ArgumentList.Add("-NoProfile");
        start.ArgumentList.Add("-Command");
        start.ArgumentList.Add(script);
        return start;
    }

    /// <summary>A PowerShell single-quoted string. PowerShell also ends one at a curly single quote.</summary>
    private static string Quote(string text) =>
        "'" + string.Concat(text.Select(c => c is '\'' or '‘' or '’' or '‚' or '‛' ? new string(c, 2) : c.ToString())) + "'";
}
