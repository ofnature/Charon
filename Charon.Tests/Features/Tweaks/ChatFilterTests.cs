using System.Collections.Generic;
using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class ChatFilterTests
{
    private static readonly HashSet<string> Worlds = ["Maduin", "Balmung", "Gilgamesh"];

    [Theory]
    [InlineData("Welcome to FINAL FANTASY XIV!")]
    [InlineData("Welcome to Maduin!")]
    [InlineData("** Be Wary of Phishing Attempts via Tell **")]
    [InlineData("If you receive a Tell containing a URL to a website from a random player, please check the contents carefully since there is a high possibility that it is a phishing site. Details: https://sqex.to/AbC12")]
    [InlineData("* The Starlight Celebration seasonal event is underway until Tuesday, January 6 at 7:59 a.m. (PST). Details: https://sqex.to/xYz9.")]
    [InlineData("* The Moogle Treasure Trove - The Hunt for Mythology event is now underway! (Through Monday, March 2 at 7:59 a.m. (PST)) For more details, visit https://sqex.to/Q1w2E3")]
    public void TheLoginAnnouncements_AreRecognised(string line) =>
        Assert.True(LoginNotices.AllRecognised(line, Worlds));

    [Theory]
    [InlineData("Welcome to the Gold Saucer!")] // not a world
    [InlineData("You have entered a sanctuary.")]
    [InlineData("* The Starlight Celebration seasonal event is underway. Details: https://example.com/x")] // not the game's link
    [InlineData("* The Starlight Celebration seasonal event is underway. Details: https://sqex.to/")] // no code
    [InlineData("")]
    public void OtherSystemLines_AreNot(string line) =>
        Assert.False(LoginNotices.AllRecognised(line, Worlds));

    [Fact]
    public void AMessageWithAnythingElseInIt_IsShown()
    {
        Assert.True(LoginNotices.AllRecognised("Welcome to FINAL FANTASY XIV!\nWelcome to Maduin!\n", Worlds));
        Assert.False(LoginNotices.AllRecognised("Welcome to Maduin!\nThe server will restart in 10 minutes.", Worlds));
    }

    [Theory]
    [InlineData("--OKAYG0LD.C0M-- 10% OFF, 7*24 online, fast delivery")]
    [InlineData("ｃｈｅａｐｇｉｌ ｃｏｍ best price")]
    [InlineData("Buy FFXIV gil 5$ = 10m, safe and fast! wvvw.someshop,com")]
    [InlineData("cheap 100m gil only 12 usd at giltrader . com")]
    [InlineData("500kgil for 2€ visit our website")]
    public void GoldSellerAdverts_AreRecognised(string text) =>
        Assert.True(GoldSellerAds.Looks(text));

    [Theory]
    [InlineData("https://ffxiv-eureka.com/t6jrgV")] // Eureka tracker, seen in the user's log
    [InlineData("anyone around for a rez? Eureka Pagos ( 24.8  , 28.3 )")]
    [InlineData("WTS cheap glamour! 500k gil each, PST")]
    [InlineData("Crafting orders open! cheap prices, pay in gil, DM me on discord")]
    [InlineData("Selling a house on Maduin for 40m gil, see the partyfinder")]
    [InlineData("Visit our FC website for the event schedule")]
    [InlineData("")]
    public void OrdinaryChat_IsNot(string text) =>
        Assert.False(GoldSellerAds.Looks(text));
}
