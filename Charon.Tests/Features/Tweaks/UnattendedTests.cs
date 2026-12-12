using System;
using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class UnattendedTests
{
    private static readonly DateTime T0 = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TheNotice_IsOnlyClosedWhenAskedFor()
    {
        Assert.DoesNotContain(HelpPopups.Notice, HelpPopups.ToClose(false));
        Assert.Contains(HelpPopups.Notice, HelpPopups.ToClose(true));
        Assert.Contains("PlayGuide", HelpPopups.ToClose(false));
        Assert.Contains("AchievementInfo", HelpPopups.ToClose(false)); // achievements approaching completion
    }

    [Fact]
    public void TheEscMenu_ClosesOnlyAfterItsLimit()
    {
        Assert.False(EscMenu.ShouldClose(T0, T0.AddSeconds(59), 60));
        Assert.True(EscMenu.ShouldClose(T0, T0.AddSeconds(60), 60));
        Assert.False(EscMenu.ShouldClose(null, T0.AddHours(1), 60));
    }

    [Fact]
    public void ANonsenseLimit_IsClampedUp() => Assert.False(EscMenu.ShouldClose(T0, T0.AddSeconds(2), 0));

    // The pieces of Addon row 102686, as its macros split it.
    private static readonly string[] TicketPrompt = ["Use ", " to teleport free of charge? (Total: ", ")"];

    [Fact]
    public void TheTicketPrompt_IsRecognised() =>
        Assert.True(PromptTemplate.Matches(TicketPrompt, "Use Aetheryte Ticket to teleport free of charge? (Total: 12)"));

    [Fact]
    public void AnotherYesNo_IsNot()
    {
        Assert.False(PromptTemplate.Matches(TicketPrompt, "Teleport to Limsa Lominsa for 289 gil?"));
        Assert.False(PromptTemplate.Matches(TicketPrompt, "Use Potion?"));
    }

    [Fact]
    public void ARowWithoutText_MatchesNothing() => Assert.False(PromptTemplate.Matches([" ", ""], "anything"));

    [Fact]
    public void ARefusalRightAfterARequest_IsRetried() =>
        Assert.Equal(TeleportLockAction.Retry,
            TeleportLock.Decide(T0, T0.AddSeconds(1), 0, busy: false, flagSet: false, offerShown: false));

    [Fact]
    public void AStuckRequestFlag_IsClearedFirst() =>
        Assert.Equal(TeleportLockAction.ClearAndRetry,
            TeleportLock.Decide(T0, T0.AddSeconds(1), 0, busy: false, flagSet: true, offerShown: false));

    [Fact]
    public void AnOfferOnScreen_KeepsItsFlag() =>
        Assert.Equal(TeleportLockAction.Retry,
            TeleportLock.Decide(T0, T0.AddSeconds(1), 0, busy: false, flagSet: true, offerShown: true));

    [Fact]
    public void ATeleportReallyUnderWay_IsLeftAlone() =>
        Assert.Equal(TeleportLockAction.None,
            TeleportLock.Decide(T0, T0.AddSeconds(1), 0, busy: true, flagSet: true, offerShown: false));

    [Fact]
    public void ARefusalWithNoRecentRequest_IsNotOurs()
    {
        Assert.Equal(TeleportLockAction.None, TeleportLock.Decide(null, T0, 0, false, false, false));
        Assert.Equal(TeleportLockAction.None, TeleportLock.Decide(T0, T0.AddSeconds(10), 0, false, false, false));
    }

    [Fact]
    public void RetriesStop() =>
        Assert.Equal(TeleportLockAction.GiveUp,
            TeleportLock.Decide(T0, T0.AddSeconds(1), TeleportLock.MaxAttempts, false, false, false));
}
