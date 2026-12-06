using System;
using Charon.Features.Tweaks;
using Charon.Ipc;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class AutoBusyTests
{
    private static readonly DateTime T0 = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Enabled_SetsBusy_AndOwnsItOnceTheGameShowsIt()
    {
        var s = new AutoBusyState(false);
        Assert.Equal(BusyCommand.On, s.Tick(true, false, T0));
        Assert.Equal(BusyCommand.None, s.Tick(true, false, T0.AddSeconds(1))); // waiting for the game
        Assert.Equal(BusyCommand.None, s.Tick(true, true, T0.AddSeconds(2)));
        Assert.True(s.AppliedByUs);
    }

    [Fact]
    public void BusyThePlayerSet_IsLeftAlone_EvenForAFleetRelease()
    {
        var s = new AutoBusyState(false);
        s.Release(T0);
        Assert.Equal(BusyCommand.None, s.Tick(true, true, T0.AddSeconds(1)));
        Assert.False(s.AppliedByUs);
        Assert.Equal(BusyCommand.None, s.Tick(false, true, T0.AddSeconds(2))); // switching off never takes it off
    }

    [Fact]
    public void ARelease_LiftsCharonsBusy_ThenPutsItBack()
    {
        var s = new AutoBusyState(true);
        s.Release(T0);
        Assert.Equal(BusyCommand.Off, s.Tick(true, true, T0.AddSeconds(1)));
        Assert.Equal(BusyCommand.None, s.Tick(true, false, T0.AddSeconds(2)));
        Assert.Equal(BusyCommand.None, s.Tick(true, false, T0.AddSeconds(60)));
        Assert.Equal(BusyCommand.On, s.Tick(true, false, T0 + AutoBusyState.ReleaseFor + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void BusyTurnedOffOutsideCharon_IsNotFoughtOver()
    {
        var s = new AutoBusyState(true);
        Assert.Equal(BusyCommand.None, s.Tick(true, false, T0));
        Assert.False(s.AppliedByUs);
        Assert.Equal(BusyCommand.None, s.Tick(true, false, T0.AddMinutes(5)));
        Assert.Equal(BusyCommand.On, s.Tick(true, false, T0 + AutoBusyState.PauseAfterOutsideChange + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void SwitchingOff_TakesOffOnlyCharonsBusy()
    {
        var s = new AutoBusyState(true);
        Assert.Equal(BusyCommand.Off, s.Tick(false, true, T0));
        Assert.Equal(BusyCommand.None, s.Tick(false, false, T0.AddSeconds(1)));
        Assert.False(s.AppliedByUs);
    }

    [Fact]
    public void ACommandTheGameIgnores_IsRetried_ThenGivenUp()
    {
        var s = new AutoBusyState(false);
        var t = T0;
        for (var i = 0; i < AutoBusyState.MaxFailures; i++)
        {
            Assert.Equal(BusyCommand.On, s.Tick(true, false, t));
            t += AutoBusyState.ConfirmWithin + TimeSpan.FromSeconds(1);
            Assert.Equal(BusyCommand.None, s.Tick(true, false, t)); // not confirmed
            t += AutoBusyState.RetryAfter;
        }

        Assert.True(s.GaveUp);
        Assert.Equal(BusyCommand.None, s.Tick(true, false, t.AddMinutes(30)));
    }

    [Fact]
    public void AReleaseExtends_NeverShortens()
    {
        var s = new AutoBusyState(true);
        s.Release(T0.AddSeconds(60));
        s.Release(T0);
        Assert.Equal(T0.AddSeconds(60) + AutoBusyState.ReleaseFor, s.ReleaseUntilUtc);
    }

    [Fact]
    public void RefusalMessages_AreTheVerifiedRows()
    {
        Assert.True(BusyMessages.IsTheyAreBusy(48));   // trade request
        Assert.True(BusyMessages.IsTheyAreBusy(334));  // party invite
        Assert.False(BusyMessages.IsTheyAreBusy(49));  // tells stay blocked
        Assert.True(BusyMessages.IsWeAreBusy(4621));
    }

    [Fact]
    public void TheFleetBoard_ForgetsQuietToons()
    {
        var board = new BusyFleetBoard();
        board.Heard("Saar Ishere", T0);
        Assert.True(board.IsBusy("saar ishere", T0.AddSeconds(30)));
        Assert.False(board.IsBusy("Saar Ishere", T0 + BusyFleetBoard.Expiry));
        Assert.Empty(board.Names(T0 + BusyFleetBoard.Expiry));
    }

    [Fact]
    public void TheRelayCodec_RoundTrips_AndRejectsJunk()
    {
        var message = BusyRelay.Parse(BusyRelay.Serialize(BusyRelay.ActRelease, "Korha Ishere"));
        Assert.Equal(BusyRelay.ActRelease, message!.Act);
        Assert.Equal("Korha Ishere", message.Name);
        Assert.Null(BusyRelay.Parse("""{"act":"dance","name":"x"}"""));
        Assert.Null(BusyRelay.Parse("""{"act":"busy","name":""}"""));
        Assert.Null(BusyRelay.Parse("not json"));
    }
}
