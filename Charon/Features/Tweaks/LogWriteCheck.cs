using System;
using System.Text;

namespace Charon.Features.Tweaks;

public enum LogWriteStep
{
    /// <summary>Nothing to do this tick.</summary>
    Wait,

    /// <summary>Write the marker line at <see cref="LogWriteCheck.Level"/>.</summary>
    Write,

    /// <summary>Look for the marker in the file, then call <see cref="LogWriteCheck.Answer"/>.</summary>
    Look,
}

public enum LogWriteVerdict
{
    Unknown,
    Writing,
    NotWriting,
}

/// <summary>
/// Is this client still writing its <c>dalamud.log</c>? A second client started from the same launcher folder
/// cannot open the file while the first holds it, and then logs to /xllog only, with nothing saying so (seen
/// 2026-12-23: a client had written nothing for two days). The check writes a line of its own and looks for it
/// in the file: a growing file proves nothing, because the other client sharing it makes it grow.
/// A line that is missing is written again one level higher, since the player can set Dalamud's log level above
/// Information; only a missing ERROR line is a verdict.
/// </summary>
public sealed class LogWriteCheck
{
    /// <summary>Information, Warning, Error.</summary>
    public const int Levels = 3;

    public static readonly TimeSpan FirstAfter = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(30);

    /// <summary>Dalamud flushes the file once a second.</summary>
    public static readonly TimeSpan LookAfter = TimeSpan.FromSeconds(5);

    private DateTime? _dueUtc;
    private bool _written;

    public LogWriteVerdict Verdict { get; private set; }

    /// <summary>0 = Information, 1 = Warning, 2 = Error.</summary>
    public int Level { get; private set; }

    public LogWriteStep Next(DateTime nowUtc)
    {
        _dueUtc ??= nowUtc + FirstAfter;
        if (nowUtc < _dueUtc)
            return LogWriteStep.Wait;

        if (_written)
            return LogWriteStep.Look;

        _written = true;
        _dueUtc = nowUtc + LookAfter;
        return LogWriteStep.Write;
    }

    /// <summary>Was the line there? Null when the file could not be read, which is no answer either way.</summary>
    public void Answer(bool? found, DateTime nowUtc)
    {
        _written = false;

        if (found == false && Level < Levels - 1)
        {
            Level++;
            _dueUtc = nowUtc;
            return;
        }

        Verdict = found switch
        {
            true => LogWriteVerdict.Writing,
            false => LogWriteVerdict.NotWriting,
            null => LogWriteVerdict.Unknown,
        };

        // A level that got through is the one to use next time. A client that is not writing keeps Error, so
        // each later check is one line in /xllog rather than three.
        _dueUtc = nowUtc + Every;
    }

    /// <summary>Check again now, e.g. after a full log was cleared.</summary>
    public void Restart(DateTime nowUtc)
    {
        _written = false;
        _dueUtc = nowUtc;
    }

    public static bool Contains(ReadOnlySpan<byte> tail, string marker) =>
        tail.IndexOf(Encoding.UTF8.GetBytes(marker)) >= 0;

    public static string Describe(LogWriteVerdict verdict, long size) => verdict switch
    {
        LogWriteVerdict.Writing => "this client is writing to its log file",
        LogWriteVerdict.NotWriting when size >= LogCleanup.SerilogLimit =>
            "THE LOG FILE IS FULL: nothing more is written to it. Press Clear now, or restart this client",
        LogWriteVerdict.NotWriting =>
            "THIS CLIENT IS NOT WRITING TO ITS LOG FILE: only /xllog has its lines. Restart this client to fix it",
        _ => "log file not checked yet",
    };
}
