using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class GameLockTests
{
    private const string Full = @"\BaseNamedObjects\6AA83AB5-BAC4-4a36-9F66-A309770760CB_ffxiv_game";

    [Theory]
    [InlineData("00")]
    [InlineData("01")]
    [InlineData("12")] // the game writes the number as two digits
    public void TheNumberedLocksAreRecognised(string number)
    {
        Assert.True(GameLock.IsNumbered(Full + number));
        Assert.Equal("game" + number, GameLock.ShortName(Full + number));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("01")]
    [InlineData(Full)]
    [InlineData(Full + "0")]
    [InlineData(Full + "001")]
    [InlineData(Full + "01x")]
    [InlineData(Full + "_common")] // shared by every client, and not part of the limit
    [InlineData(@"\BaseNamedObjects\somebody_elses_ffxiv_game00")]
    [InlineData(@"\Sessions\1\BaseNamedObjects\CharonClient-0123456789ABCDEF-12301")]
    public void NothingElseIs(string? name) => Assert.False(GameLock.IsNumbered(name));
}
