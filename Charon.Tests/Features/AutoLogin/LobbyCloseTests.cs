using Charon.Features.AutoLogin;
using Xunit;

namespace Charon.Tests.Features.AutoLogin;

public class LobbyCloseTests
{
    [Fact]
    public void TheLobbyConnectionError_ClosesTheClient_AndMayRelaunchIt()
    {
        var close = LobbyClose.For(13001);
        Assert.Equal(5006u, close?.ShownAs);
        Assert.True(close?.Relaunch);
    }

    [Fact]
    public void Maintenance_ClosesTheClient_AndNeverRelaunchesIt()
    {
        var close = LobbyClose.For(13200);
        Assert.Equal(1015u, close?.ShownAs);
        Assert.False(close?.Relaunch);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(13002u)] // heavy traffic
    [InlineData(13100u)] // the session expired: the run stops, with the reason on the login window
    [InlineData(13201u)] // world data could not be obtained
    [InlineData(13206u)] // the login queue
    [InlineData(16000u)] // the ordinary disconnect
    [InlineData(5006u)] // the number on the box is not the code
    [InlineData(1015u)]
    public void AnythingElse_IsNotClosed(uint code) => Assert.Null(LobbyClose.For(code));

    /// <summary>Only the low 16 bits are the code, as everywhere else the hook reads it.</summary>
    [Fact]
    public void TheHighBitsAreIgnored() => Assert.Equal(1015u, LobbyClose.For(0x0001_0000u | 13200u)?.ShownAs);
}
