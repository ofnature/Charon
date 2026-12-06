using System;

namespace Charon.Features.Tweaks;

/// <summary>
/// The rules for clearing this client's <c>dalamud.log</c> while the game runs. Dalamud writes it through
/// a Serilog file sink with a 100 MiB limit and no rollover (read from Dalamud's EntryPoint): once the file
/// reaches 100 MiB, Serilog stops writing and nothing more is logged until the client restarts. So the log
/// is cleared at 90 MiB, and what is cleared is archived the way Dalamud itself does at startup
/// (<c>ReleaseRetentionBehaviour</c>): <c>dalamud.old.log</c> keeps the most recent 10 MiB. The idea is
/// XASlave's Dalamud Log Cleaner (AGPL: behaviour only).
/// </summary>
public static class LogCleanup
{
    public const long MiB = 1024 * 1024;

    /// <summary>Clear at this size: under Serilog's 100 MiB stop, with room for a busy minute.</summary>
    public const long Threshold = 90 * MiB;

    /// <summary>How much the old log keeps (Dalamud's own figure for its startup rollover).</summary>
    public const int Keep = 10 * 1024 * 1024;

    /// <summary>Serilog's limit as Dalamud configures it.</summary>
    public const long SerilogLimit = 100 * MiB;

    public static bool ShouldClean(long size) => size >= Threshold;

    /// <summary>
    /// The new old log: the last <paramref name="keep"/> bytes of the old log followed by the active one.
    /// When that cuts into the middle of a line, the partial line is dropped, so the file starts on a whole
    /// entry. Only the start can be cut: the active log's tail is always kept whole.
    /// </summary>
    public static byte[] Archive(ReadOnlySpan<byte> oldTail, ReadOnlySpan<byte> current, int keep)
    {
        var total = oldTail.Length + current.Length;
        var skip = Math.Max(0, total - keep);
        var result = new byte[total - skip];
        if (skip < oldTail.Length)
        {
            oldTail[skip..].CopyTo(result);
            current.CopyTo(result.AsSpan(oldTail.Length - skip));
        }
        else
        {
            current[(skip - oldTail.Length)..].CopyTo(result);
        }

        if (skip == 0)
            return result;

        // Cut mid-file: start after the first line break, unless the cut already fell on one.
        var cutOnBoundary = skip <= oldTail.Length
            ? skip == 0 || oldTail[skip - 1] == (byte)'\n'
            : current[skip - oldTail.Length - 1] == (byte)'\n';
        if (cutOnBoundary)
            return result;
        var newline = Array.IndexOf(result, (byte)'\n');
        return newline < 0 ? result : result[(newline + 1)..];
    }

    public static string Size(long bytes) => $"{bytes / (double)MiB:0.00} MiB";
}
