using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Tweaks;

/// <summary>What to do with one plugin's log level this pass.</summary>
public enum LogQuietAction
{
    /// <summary>Leave it as it is.</summary>
    None,

    /// <summary>Set it to the level kept (remembering what it was, if not remembered already).</summary>
    Apply,

    /// <summary>Put back the level it had before Charon changed it, and forget it.</summary>
    Restore,

    /// <summary>Forget it without touching it: it is no longer Charon's to change.</summary>
    Forget,

    /// <summary>Something else changed the level Charon set: leave it alone from now on, and say so.</summary>
    Contested,
}

/// <summary>Charon's change to one plugin's log level: what it was, what Charon set, and whether that was lost.</summary>
public sealed record LogQuietRecord(int Original, int Applied, bool Lost = false);

/// <summary>
/// Quieting chosen plugins in the Dalamud log, the way XASlave's Dalamud Log Disabler does (AGPL: behaviour
/// only): Dalamud gives each plugin a log level (<c>IPluginLog.MinimumLogLevel</c>, a Serilog
/// <c>LogEventLevel</c>: Verbose 0, Debug 1, Information 2, Warning 3, Error 4, Fatal 5) below which that
/// plugin's lines are dropped before they reach /xllog or dalamud.log. Charon raises it for the plugins
/// chosen; 6 lets nothing through. The plugins themselves run exactly as before.
///
/// Charon only ever puts back a level it set itself and that still reads what it set; a level somebody else
/// changed afterwards is theirs (<see cref="LogQuietAction.Contested"/>), and is not fought over.
/// </summary>
public static class LogQuiet
{
    public const int Nothing = 6;
    public const int DefaultKeep = 3;

    public static readonly IReadOnlyList<(int Level, string Label)> Choices =
    [
        (2, "Information and above (drops Debug)"),
        (3, "Warnings and above"),
        (4, "Errors and above"),
        (Nothing, "Nothing"),
    ];

    public static int Clamp(int keep) => Choices.Any(c => c.Level == keep) ? keep : DefaultKeep;

    public static string Label(int keep) => Choices.First(c => c.Level == Clamp(keep)).Label;

    /// <param name="wanted">The plugin is chosen and quieting is on.</param>
    /// <param name="record">Charon's change to THIS instance of the plugin's log, or null.</param>
    /// <param name="current">The level it has now.</param>
    /// <param name="keep">The level to keep (<see cref="Clamp"/>ed).</param>
    public static LogQuietAction Decide(bool wanted, LogQuietRecord? record, int current, int keep)
    {
        if (record == null)
            return wanted && current < keep ? LogQuietAction.Apply : LogQuietAction.None;

        if (record.Lost)
            return wanted ? LogQuietAction.None : LogQuietAction.Forget;

        if (current != record.Applied)
            return LogQuietAction.Contested;

        if (!wanted || keep <= record.Original)
            return LogQuietAction.Restore;

        return keep == record.Applied ? LogQuietAction.None : LogQuietAction.Apply;
    }
}
