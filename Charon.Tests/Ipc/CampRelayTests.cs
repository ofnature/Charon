using Charon.Ipc;

namespace Charon.Tests.Ipc;

public sealed class CampRelayTests
{
    [Fact]
    public void SetFrame_RoundTrips()
    {
        var m = CampRelay.Parse(CampRelay.Set("Driver", 42, 763, 1f, 2f, 3f, 3f, 8f, ["Saar", "Rosa"]));

        Assert.NotNull(m);
        Assert.Equal(CampRelay.ActSet, m!.Act);
        Assert.Equal("Driver", m.From);
        Assert.Equal(42, m.Id);
        Assert.Equal(763u, m.Territory);
        Assert.Equal(3f, m.Z);
        Assert.Equal(8f, m.Leash);
        Assert.Equal(["Saar", "Rosa"], m.Members);
    }

    [Fact]
    public void StateFrame_NeedsTheDriverItIsAbout()
    {
        Assert.NotNull(CampRelay.Parse(CampRelay.State("Saar", "Driver", "holding", 4.2f)));
        Assert.Null(CampRelay.Parse(CampRelay.State("Saar", string.Empty, "holding", 4.2f)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"act\":\"set\"}")]
    [InlineData("{\"act\":\"dance\",\"from\":\"A\"}")]
    public void BadFrames_AreNull(string? json) => Assert.Null(CampRelay.Parse(json));

    [Fact]
    public void StateFrame_CarriesTheCampersDebugLine_AndAnOldFrameWithoutOneStillReads()
    {
        Assert.Equal("holding · no Minerva", CampRelay.Parse(CampRelay.State("Saar", "Driver", "holding", 1f, "holding · no Minerva"))!.Detail);
        var old = CampRelay.Parse("{\"act\":\"state\",\"from\":\"Saar\",\"driver\":\"Driver\",\"mode\":\"holding\"}");
        Assert.Equal(string.Empty, old!.Detail);
    }

    [Fact]
    public void BreakFrame_RoundTrips()
    {
        var m = CampRelay.Parse(CampRelay.Break("Driver", 7));
        Assert.Equal(CampRelay.ActBreak, m!.Act);
        Assert.Equal(7, m.Id);
    }
}
