using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Charon.Features.Styx;

/// <summary>
/// The files Charon shares with Styx, the companion app that watches the clients from outside the
/// game and starts them again. They sit in one folder per PC, outside every launcher folder, because
/// the clients each run from their own launcher folder and Styx has to see all of them.
///
/// The SAME shapes are in Styx (its Contract folder). Change them together, and only by adding:
/// either side may be the older one.
/// </summary>
public static class StyxFiles
{
    public static string Root =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Styx");

    /// <summary>One file per game process: no two clients ever append to the same file.</summary>
    public static string EventsDirectory => Path.Combine(Root, "events");

    /// <summary>Written by Charon: which character runs from which folder.</summary>
    public static string CharactersPath => Path.Combine(Root, "characters.json");

    /// <summary>Written by Styx and by Charon's own page: what to do for each character.</summary>
    public static string SettingsPath => Path.Combine(Root, "settings.json");

    /// <summary>Held by Styx while it runs. Charon's own relaunch steps aside while it exists.</summary>
    public const string RunningMutex = @"Local\Styx.Running";

    /// <summary>A relaunch ticket written by Styx says so; Charon then logs the character in whatever
    /// its own auto-login switches say, since the player set this up in Styx for this character.</summary>
    public const string TicketSource = "Styx";

    public static string EventFileName(int pid, DateTime processStartUtc) =>
        $"{pid}-{processStartUtc.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}.jsonl";
}

/// <summary>What a client tells Styx. Kinds are <see cref="StyxEventKind"/>.</summary>
public sealed record StyxEvent(
    DateTime Utc,
    int Pid,
    DateTime ProcessStartUtc,
    string ConfigDir,
    ulong ContentId,
    string Name,
    string Kind,
    int Code = 0,
    string Detail = "",
    string Source = "")
{
    public string ToJsonLine() => JsonSerializer.Serialize(this, StyxJson.Options);

    /// <summary>Null for a line that is not an event (a half-written last line, for one).</summary>
    public static StyxEvent? FromJsonLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;
        try
        {
            var e = JsonSerializer.Deserialize<StyxEvent>(line, StyxJson.Options);
            return e is { Pid: > 0 } && !string.IsNullOrEmpty(e.Kind)
                ? e with
                {
                    ConfigDir = e.ConfigDir ?? string.Empty,
                    Name = e.Name ?? string.Empty,
                    Detail = e.Detail ?? string.Empty,
                    Source = e.Source ?? string.Empty,
                }
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public static class StyxEventKind
{
    /// <summary>Charon loaded in this process (also after every plugin reload).</summary>
    public const string Loaded = "loaded";

    /// <summary>A character is in the world.</summary>
    public const string LoggedIn = "loggedIn";

    /// <summary>The game logged the character out with a disconnect code (Code).</summary>
    public const string Disconnected = "disconnected";

    /// <summary>The lobby raised an error (Code = the game's Error sheet row; 13001 is the box that reads
    /// 5006, 13200 maintenance, 13100 an expired session). Detail is what happened to it:
    /// <see cref="LobbyClosing"/>, <see cref="LobbyKeptOpen"/> or <see cref="LobbyLeftToGame"/>.</summary>
    public const string LobbyError = "lobbyError";

    /// <summary>Charon is closing the client itself (the game did not close after an error that should close it).</summary>
    public const string Killing = "killing";

    /// <summary>Charon's own login run gave up; the client is still open, at the title.</summary>
    public const string GaveUp = "gaveUp";

    /// <summary>Charon is being unloaded: a plugin reload, or the game closing normally.</summary>
    public const string Unloading = "unloading";

    /// <summary>A plugin of the suite reports something worth passing on (a farm finished, say): Detail
    /// is the sentence, Source the plugin that said it, Name the character it is about.</summary>
    public const string Report = "report";

    public const string LobbyClosing = "closing";
    public const string LobbyKeptOpen = "keptOpen";
    public const string LobbyLeftToGame = "leftToGame";
}

/// <summary>A character as Charon last saw it, and where its client runs from.</summary>
/// <param name="ConfigDir">This client's Charon config folder: where Styx leaves the relaunch ticket.</param>
/// <param name="RoamingDir">The XIVLauncher folder above it (for starting the client through XIVLauncher).</param>
public sealed record StyxCharacter(ulong ContentId, string Name, string World, string ConfigDir, string RoamingDir, DateTime SeenUtc);

/// <summary>What to do for one character. A character with no entry gets <see cref="Defaults"/>:
/// nothing is relaunched until somebody turns it on.</summary>
/// <param name="LaunchMode"><see cref="StyxLaunchMode"/>: through XIVLauncher, or a script/program of the player's.</param>
public sealed record StyxSettings(
    ulong ContentId,
    bool On5006 = false,
    bool OnMaintenance = false,
    bool OnCrash = false,
    bool OnDisconnect = false,
    bool OnSessionExpired = false,
    string LaunchMode = StyxLaunchMode.XivLauncher,
    string Command = "",
    string Arguments = "",
    DateTime ChangedUtc = default)
{
    public static StyxSettings Defaults(ulong contentId) => new(contentId);
}

public static class StyxLaunchMode
{
    public const string XivLauncher = "xivlauncher";
    public const string Command = "command";
}

/// <summary>Reading and combining the shared files. Every writer starts from the file on disk and
/// merges per content id, newest wins, so two clients writing at once lose nothing but a tie.</summary>
public static class StyxJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
    };

    private static readonly JsonSerializerOptions Indented = new(Options) { WriteIndented = true };

    private sealed record CharacterFile(List<StyxCharacter>? Characters);
    private sealed record SettingsFile(List<StyxSettings>? Characters);

    public static IReadOnlyList<StyxCharacter> MergeCharacters(IEnumerable<StyxCharacter> first, IEnumerable<StyxCharacter> second) =>
        first.Concat(second)
            .Where(c => c.ContentId != 0)
            .Select(c => c with
            {
                Name = c.Name ?? string.Empty,
                World = c.World ?? string.Empty,
                ConfigDir = c.ConfigDir ?? string.Empty,
                RoamingDir = c.RoamingDir ?? string.Empty,
            })
            .GroupBy(c => c.ContentId)
            .Select(g => g.OrderByDescending(c => c.SeenUtc).First())
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.ContentId)
            .ToList();

    public static IReadOnlyList<StyxSettings> MergeSettings(IEnumerable<StyxSettings> first, IEnumerable<StyxSettings> second) =>
        first.Concat(second)
            .Where(s => s.ContentId != 0)
            .Select(s => s with
            {
                LaunchMode = string.IsNullOrEmpty(s.LaunchMode) ? StyxLaunchMode.XivLauncher : s.LaunchMode,
                Command = s.Command ?? string.Empty,
                Arguments = s.Arguments ?? string.Empty,
            })
            .GroupBy(s => s.ContentId)
            .Select(g => g.OrderByDescending(s => s.ChangedUtc).First())
            .OrderBy(s => s.ContentId)
            .ToList();

    /// <summary>An empty or unreadable text is an empty list here; the CALLER decides whether an
    /// unreadable file may be written over (it may not).</summary>
    public static IReadOnlyList<StyxCharacter> CharactersFromJson(string? json) =>
        Parse<CharacterFile>(json)?.Characters is { } list ? MergeCharacters(list, Array.Empty<StyxCharacter>()) : Array.Empty<StyxCharacter>();

    public static IReadOnlyList<StyxSettings> SettingsFromJson(string? json) =>
        Parse<SettingsFile>(json)?.Characters is { } list ? MergeSettings(list, Array.Empty<StyxSettings>()) : Array.Empty<StyxSettings>();

    public static string ToJson(IReadOnlyList<StyxCharacter> list) =>
        JsonSerializer.Serialize(new CharacterFile(list.ToList()), Indented);

    public static string ToJson(IReadOnlyList<StyxSettings> list) =>
        JsonSerializer.Serialize(new SettingsFile(list.ToList()), Indented);

    /// <summary>The settings for one character, or the defaults.</summary>
    public static StyxSettings For(IEnumerable<StyxSettings> list, ulong contentId) =>
        list.FirstOrDefault(s => s.ContentId == contentId) ?? StyxSettings.Defaults(contentId);

    private static T? Parse<T>(string? json) where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize<T>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
