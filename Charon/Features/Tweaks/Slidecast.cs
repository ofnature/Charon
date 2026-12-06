using System;
using System.Collections.Generic;

namespace Charon.Features.Tweaks;

/// <summary>
/// The slidecast marker on the game's cast bar: a cast is safe to move out of once the server has it,
/// which is about half a second before the bar fills, so the marker sits at that point and turns green
/// once it has been passed. The idea is XASlave's "Better cast bar" (AGPL: behaviour only).
/// </summary>
public static class Slidecast
{
    public const int DefaultMs = 500;
    public const int MinMs = 100;
    public const int MaxMs = 1500;

    /// <summary>Where the marker sits along the bar (0-1), or null for a cast too short to have one.</summary>
    public static float? MarkerFraction(float totalSeconds, int windowMs)
    {
        var total = totalSeconds * 1000f;
        if (total <= windowMs || total <= 0)
            return null;
        return 1f - (windowMs / total);
    }

    public static bool PastMarker(float currentSeconds, float totalSeconds, int windowMs) =>
        (totalSeconds - currentSeconds) * 1000f <= windowMs;
}

/// <summary>
/// Finds which node of the game's cast bar window is the FILL, by watching it grow with the cast:
/// the window's node ids are not documented, and a guessed id would put the marker on the wrong part.
/// A node qualifies when, between two looks in one cast, its width grew by at least 4 px while the cast
/// moved on by at least 15%, and both widths fit one full width to within 6 px. The frame and the icon
/// never change size, so they can never qualify.
/// </summary>
public sealed class CastFillFinder
{
    private const float MinProgress = 0.15f;
    private const float MinGrowth = 4f;
    private const float Tolerance = 6f;

    private readonly Dictionary<int, (float Fraction, float Width)> _first = new();

    public int? Index { get; private set; }
    public float FullWidth { get; private set; }

    /// <summary>Forget the fill (the window changed shape): the next cast finds it again.</summary>
    public void Reset()
    {
        _first.Clear();
        Index = null;
        FullWidth = 0;
    }

    /// <summary>Call when a new cast starts: looks from different casts are never compared.</summary>
    public void NewCast() => _first.Clear();

    public void Observe(int index, float fraction, float width)
    {
        if (Index != null || fraction <= 0 || width < 0)
            return;
        if (!_first.TryGetValue(index, out var first))
        {
            _first[index] = (fraction, width);
            return;
        }

        if (fraction - first.Fraction < MinProgress || width - first.Width < MinGrowth)
            return;

        var full = width / fraction;
        if (Math.Abs(first.Width - (first.Fraction * full)) > Tolerance)
            return;

        Index = index;
        FullWidth = full;
    }
}
