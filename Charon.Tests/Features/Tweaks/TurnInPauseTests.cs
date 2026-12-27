using System;
using Charon.Features.Tweaks;

namespace Charon.Tests.Features.Tweaks;

public sealed class TurnInPauseTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 22, 40, 0, DateTimeKind.Utc);
    private readonly TurnInPause _pause = new();

    [Fact]
    public void NothingAsked_NotPaused() => Assert.False(_pause.Active(Now));

    [Fact]
    public void APause_RunsOutByItself_UnlessRefreshed()
    {
        _pause.Set(60, Now);
        Assert.True(_pause.Active(Now.AddSeconds(59)));
        Assert.False(_pause.Active(Now.AddSeconds(60)));

        _pause.Set(60, Now.AddSeconds(30));
        Assert.True(_pause.Active(Now.AddSeconds(80)));
    }

    [Fact]
    public void Zero_EndsItAtOnce()
    {
        _pause.Set(60, Now);
        _pause.Set(0, Now.AddSeconds(5));
        Assert.False(_pause.Active(Now.AddSeconds(5)));
    }

    [Fact]
    public void NobodyCanPauseItForLong()
    {
        _pause.Set(int.MaxValue, Now);
        Assert.False(_pause.Active(Now.AddSeconds(TurnInPause.MaxSeconds)));
    }
}
