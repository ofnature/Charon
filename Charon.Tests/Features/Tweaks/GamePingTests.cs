using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class GamePingTests
{
    /// <summary>The connections Korha's client had open on 2026-12-05.</summary>
    [Fact]
    public void TheWorldServer_IsChosenOverTheLobbyAndTheWeb() =>
        Assert.Equal("204.2.29.112", GamePing.Choose(new[]
        {
            ("204.2.29.9", 54994), ("204.2.29.112", 55022), ("204.2.29.112", 55022), ("172.67.201.248", 443),
        }));

    [Fact]
    public void OnlyTheLobby_IsStillSomethingToPing() =>
        Assert.Equal("204.2.29.9", GamePing.Choose(new[] { ("204.2.29.9", 54994), ("1.2.3.4", 443) }));

    [Fact]
    public void NoGameConnection_IsNothingToPing() =>
        Assert.Null(GamePing.Choose(new[] { ("172.67.201.248", 443) }));

    [Fact]
    public void TheAverage_IsOfTheLastFewAnswers()
    {
        var average = new PingAverage();
        foreach (var ms in new[] { 500, 80, 82, 84 })
            average.Add(ms);
        Assert.Equal(82, average.Value);
    }

    [Fact]
    public void AMissedPing_DoesNotHideTheFigure()
    {
        var average = new PingAverage();
        average.Add(80);
        average.Add(null);
        Assert.Equal(80, average.Value);
    }

    [Fact]
    public void SeveralMissedInARow_ShowNoFigure()
    {
        var average = new PingAverage();
        average.Add(80);
        for (var i = 0; i < GamePing.Window; i++)
            average.Add(null);
        Assert.Null(average.Value);
        Assert.Equal("Ping: -", GamePing.Format(average.Value));
        average.Add(90);
        Assert.Equal("Ping: 85 ms", GamePing.Format(average.Value));
    }
}
