using System;
using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Styx;

/// <summary>
/// What a plugin may hand Styx as a report, and how often. Styx passes reports on to Discord, so a
/// plugin stuck in a loop must not be able to flood a channel: the same sentence from the same source
/// is dropped for a minute, and no more than <see cref="MaxPerWindow"/> get through in ten minutes.
/// </summary>
public sealed class StyxReportGate
{
    public const int MaxSourceLength = 40;
    public const int MaxTextLength = 300;
    public const int MaxPerWindow = 10;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan RepeatWindow = TimeSpan.FromMinutes(1);

    private readonly List<(DateTime Utc, string Source, string Text)> _sent = new();

    /// <summary>One line, trimmed, cut to length. Empty when nothing usable is left.</summary>
    public static string Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;
        var flat = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= max ? flat : flat[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>Null when the report may not go (empty, repeated, or over the limit); else the cleaned
    /// source and text, and the report is counted.</summary>
    public (string Source, string Text)? Admit(DateTime nowUtc, string? source, string? text)
    {
        var s = Clean(source, MaxSourceLength);
        var t = Clean(text, MaxTextLength);
        if (s.Length == 0 || t.Length == 0)
            return null;

        _sent.RemoveAll(x => nowUtc - x.Utc >= Window);
        if (_sent.Count >= MaxPerWindow)
            return null;
        if (_sent.Any(x => nowUtc - x.Utc < RepeatWindow
                           && string.Equals(x.Source, s, StringComparison.OrdinalIgnoreCase)
                           && string.Equals(x.Text, t, StringComparison.Ordinal)))
            return null;

        _sent.Add((nowUtc, s, t));
        return (s, t);
    }
}
