using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class LogQuietTests
{
    private const int Debug = 1, Information = 2, Warning = 3, Error = 4;

    [Fact]
    public void AChosenPlugin_IsRaised() =>
        Assert.Equal(LogQuietAction.Apply, LogQuiet.Decide(true, null, Debug, Warning));

    [Fact]
    public void AlreadyQuietEnough_IsLeftAlone() =>
        Assert.Equal(LogQuietAction.None, LogQuiet.Decide(true, null, Error, Warning));

    [Fact]
    public void Unticking_PutsItBack() =>
        Assert.Equal(LogQuietAction.Restore, LogQuiet.Decide(false, new LogQuietRecord(Debug, Warning), Warning, Warning));

    [Fact]
    public void ALevelSomebodyElseChanged_IsTheirs()
    {
        Assert.Equal(LogQuietAction.Contested, LogQuiet.Decide(true, new LogQuietRecord(Debug, Warning), Information, Warning));
        Assert.Equal(LogQuietAction.None, LogQuiet.Decide(true, new LogQuietRecord(Debug, Warning, Lost: true), Information, Warning));
        Assert.Equal(LogQuietAction.Forget, LogQuiet.Decide(false, new LogQuietRecord(Debug, Warning, Lost: true), Information, Warning));
    }

    [Fact]
    public void ANewKeepLevel_IsApplied_OrRestoresWhenNoLongerNeeded()
    {
        Assert.Equal(LogQuietAction.Apply, LogQuiet.Decide(true, new LogQuietRecord(Debug, Warning), Warning, Error));
        Assert.Equal(LogQuietAction.Restore, LogQuiet.Decide(true, new LogQuietRecord(Information, Warning), Warning, Information));
    }

    [Fact]
    public void AnUnknownKeepLevel_FallsBackToWarnings()
    {
        Assert.Equal(LogQuiet.DefaultKeep, LogQuiet.Clamp(5));
        Assert.Equal(LogQuiet.Nothing, LogQuiet.Clamp(6));
    }
}
