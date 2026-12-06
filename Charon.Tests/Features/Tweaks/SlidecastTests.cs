using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class SlidecastTests
{
    [Fact]
    public void AStandardCast_PutsTheMarkerAHalfSecondFromTheEnd() =>
        Assert.Equal(0.8f, Slidecast.MarkerFraction(2.5f, 500)!.Value, 3);

    [Fact]
    public void ACastShorterThanTheWindow_HasNoMarker() => Assert.Null(Slidecast.MarkerFraction(0.4f, 500));

    [Fact]
    public void PastTheMarker_OnlyInTheLastHalfSecond()
    {
        Assert.False(Slidecast.PastMarker(1.9f, 2.5f, 500));
        Assert.True(Slidecast.PastMarker(2.0f, 2.5f, 500));
    }

    [Fact]
    public void TheFill_IsFoundByGrowingWithTheCast()
    {
        var finder = new CastFillFinder();
        finder.NewCast();
        finder.Observe(3, 0.2f, 200); // the frame: never changes
        finder.Observe(5, 0.2f, 32); // the fill: 160 px full
        finder.Observe(3, 0.6f, 200);
        finder.Observe(5, 0.6f, 96);
        Assert.Equal(5, finder.Index);
        Assert.Equal(160f, finder.FullWidth, 1);
    }

    [Fact]
    public void ANodeThatGrowsOutOfStepWithTheCast_IsNotTheFill()
    {
        var finder = new CastFillFinder();
        finder.NewCast();
        finder.Observe(7, 0.2f, 100);
        finder.Observe(7, 0.6f, 110); // grew, but not in proportion
        Assert.Null(finder.Index);
    }

    [Fact]
    public void LooksFromDifferentCasts_AreNeverCompared()
    {
        var finder = new CastFillFinder();
        finder.NewCast();
        finder.Observe(5, 0.2f, 32);
        finder.NewCast();
        finder.Observe(5, 0.6f, 200); // a new cast's first look, not a second look at the old one
        Assert.Null(finder.Index);
    }
}
