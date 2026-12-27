using System;

namespace Charon.Features.Tweaks;

/// <summary>
/// Another plugin fills the hand-over windows itself for now, so the turn-in filler stands back (user,
/// 2026-12-26: Odysseus and Charon both filled one, and the game kept the rest of the items locked until a
/// relog). A time limit, not a switch: a caller that dies stops refreshing and the filler works again.
/// </summary>
public sealed class TurnInPause
{
    public const int MaxSeconds = 300;

    private DateTime _untilUtc = DateTime.MinValue;

    /// <summary>Pause for this long from now (capped; callers refresh). 0 or less ends it.</summary>
    public void Set(int seconds, DateTime nowUtc)
        => _untilUtc = seconds <= 0 ? DateTime.MinValue : nowUtc.AddSeconds(Math.Min(seconds, MaxSeconds));

    public bool Active(DateTime nowUtc) => nowUtc < _untilUtc;
}
