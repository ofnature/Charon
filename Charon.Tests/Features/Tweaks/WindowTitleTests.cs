using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class WindowTitleTests
{
    [Fact]
    public void Both_MatchesTheShapeThePlayerIsUsedTo() =>
        Assert.Equal("25508 - FINAL FANTASY XIV - Korha Ishere", WindowTitle.Compose(25508, "Korha Ishere", true, true));

    [Fact]
    public void OnTheTitleScreen_ThereIsNoCharacterToShow() =>
        Assert.Equal("25508 - FINAL FANTASY XIV", WindowTitle.Compose(25508, null, true, true));

    [Fact]
    public void ABlankName_IsTreatedAsNoCharacter() =>
        Assert.Equal("25508 - FINAL FANTASY XIV", WindowTitle.Compose(25508, "  ", true, true));

    [Fact]
    public void CharacterOnly() =>
        Assert.Equal("FINAL FANTASY XIV - Korha Ishere", WindowTitle.Compose(25508, "Korha Ishere", false, true));

    [Fact]
    public void ProcessIdOnly() =>
        Assert.Equal("25508 - FINAL FANTASY XIV", WindowTitle.Compose(25508, "Korha Ishere", true, false));

    [Fact]
    public void Neither_IsTheGamesOwnTitle() =>
        Assert.Equal(WindowTitle.Game, WindowTitle.Compose(25508, "Korha Ishere", false, false));
}
