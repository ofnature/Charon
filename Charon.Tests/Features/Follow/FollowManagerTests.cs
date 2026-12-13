using System.Numerics;
using Charon.Features.Follow;

namespace Charon.Tests.Features.Follow;

public sealed class FollowManagerTests
{
    // Leash defaults to 0 here (below FollowDistance = disabled), so the existing cases exercise
    // plain tight-follow semantics; the leash tests pass it explicitly.
    private static FollowConfig Config(float distance = 2.5f, bool stopInBoss = true, float combatLeash = 0f) =>
        new(distance, stopInBoss, combatLeash);

    private static readonly Vector3 Origin = Vector3.Zero;
    private static Vector3 Far => new(20f, 0f, 0f);   // well beyond distance + deadband
    private static Vector3 Near => new(1f, 0f, 0f);   // within distance

    private static FollowManager Following(FollowConfig? cfg = null, string leader = "Leader")
    {
        var m = new FollowManager(cfg ?? Config());
        m.StartFollowing(leader);
        return m;
    }

    [Fact]
    public void NotFollowing_IsIdle()
    {
        var m = new FollowManager(Config());
        var d = m.Evaluate(Far, Origin, inCombat: false, hasActiveModule: false, localBusy: false);
        Assert.Equal(FollowAction.Idle, d.Action);
        Assert.False(m.Following);
    }

    [Fact]
    public void FarFromLeader_Moves_ToLeader()
    {
        var m = Following();
        var d = m.Evaluate(Far, Origin, false, false, false);
        Assert.Equal(FollowAction.Move, d.Action);
        Assert.Equal(Far, d.Target);
    }

    [Fact]
    public void WithinDistance_Holds()
    {
        var m = Following();
        var d = m.Evaluate(Near, Origin, false, false, false);
        Assert.Equal(FollowAction.Hold, d.Action);
    }

    [Fact]
    public void HoldAndMove_ReadDifferently_SoAStalledFollowerIsVisible()
    {
        // Both used to print "following X (12.3y)". A follower that had decided to MOVE but was
        // not actually moving then looked identical to one correctly standing still, which is the
        // only question worth asking when it stops keeping up.
        var m = Following();
        var holding = m.Evaluate(Near, Origin, false, false, false);
        var moving = m.Evaluate(Far, Origin, false, false, false);

        Assert.Equal(FollowAction.Hold, holding.Action);
        Assert.Equal(FollowAction.Move, moving.Action);
        Assert.NotEqual(holding.Status, moving.Status);
        Assert.Contains("moving", moving.Status);
    }

    [Fact]
    public void Deadband_PreventsTwitch_JustPastDistance()
    {
        var m = Following(Config(distance: 2.5f));
        // 3.5y away: past FollowDistance (2.5) but within the 1.5 deadband → still Hold.
        var d = m.Evaluate(new Vector3(3.5f, 0f, 0f), Origin, false, false, false);
        Assert.Equal(FollowAction.Hold, d.Action);
    }

    // --- The boss-fight gate: BOTH in-combat AND module (per user) ---

    [Fact]
    public void BossFight_BothTrue_Holds()
    {
        var m = Following();
        var d = m.Evaluate(Far, Origin, inCombat: true, hasActiveModule: true, localBusy: false);
        Assert.Equal(FollowAction.Hold, d.Action);
        Assert.Contains("boss fight", d.Status);
    }

    [Fact]
    public void CombatWithoutModule_KeepsFollowing()
    {
        var m = Following();
        var d = m.Evaluate(Far, Origin, inCombat: true, hasActiveModule: false, localBusy: false);
        Assert.Equal(FollowAction.Move, d.Action); // trash pull — keep following
    }

    [Fact]
    public void ModuleWithoutCombat_KeepsFollowing()
    {
        var m = Following();
        var d = m.Evaluate(Far, Origin, inCombat: false, hasActiveModule: true, localBusy: false);
        Assert.Equal(FollowAction.Move, d.Action); // pre-pull in the arena — keep following
    }

    [Fact]
    public void BossFightGate_ClearsWhenCombatEnds_ResumesMove()
    {
        var m = Following();
        Assert.Equal(FollowAction.Hold, m.Evaluate(Far, Origin, true, true, false).Action);
        // Boss dies → combat drops (module may still be briefly loaded) → resume, no reissue.
        Assert.Equal(FollowAction.Move, m.Evaluate(Far, Origin, false, true, false).Action);
    }

    [Fact]
    public void BossFightGate_Disabled_FollowsThroughEverything()
    {
        var m = Following(Config(stopInBoss: false));
        var d = m.Evaluate(Far, Origin, inCombat: true, hasActiveModule: true, localBusy: false);
        Assert.Equal(FollowAction.Move, d.Action);
    }

    // --- Other gates ---

    [Fact]
    public void LeaderNotResolvable_Holds_WithWaitingStatus()
    {
        var m = Following(leader: "Styx");
        var d = m.Evaluate(leaderPos: null, Origin, false, false, false);
        Assert.Equal(FollowAction.Hold, d.Action);
        Assert.Contains("not in zone", d.Status);
    }

    [Fact]
    public void LocalBusy_Holds()
    {
        var m = Following();
        var d = m.Evaluate(Far, Origin, false, false, localBusy: true);
        Assert.Equal(FollowAction.Hold, d.Action);
    }

    // --- Portal / unreachable-leader handling ---

    [Fact]
    public void UnreachableLeader_Holds_InsteadOfPathingAtAWall()
    {
        var m = Following(leader: "Styx");
        var d = m.Evaluate(Far, Origin, false, false, false, leaderReachable: false);
        Assert.Equal(FollowAction.Hold, d.Action);
        Assert.Contains("unreachable", d.Status);
    }

    [Fact]
    public void LeaderBecomesReachableAgain_ResumesMove()
    {
        var m = Following();
        Assert.Equal(FollowAction.Hold, m.Evaluate(Far, Origin, false, false, false, leaderReachable: false).Action);
        // Came back through the portal (or we teleported to them) — resume, no reissue.
        Assert.Equal(FollowAction.Move, m.Evaluate(Far, Origin, false, false, false, leaderReachable: true).Action);
    }

    [Fact]
    public void NoteLeaderPosition_DetectsTeleportJump()
    {
        var m = Following();
        Assert.False(m.NoteLeaderPosition(Origin, Origin));                       // first sighting
        Assert.False(m.NoteLeaderPosition(new Vector3(5f, 0f, 0f), Origin));      // walked
        Assert.True(m.NoteLeaderPosition(new Vector3(500f, 0f, 0f), Origin));     // portal
    }

    [Fact]
    public void AfterACamp_TheLeaderFarAway_IsAFirstSighting_NotAPortal()
    {
        // The leader set the camp beside us, then walked off to pull while follow was paused.
        var m = Following();
        Assert.False(m.NoteLeaderPosition(Origin, Origin));
        m.ForgetLeaderPosition();

        Assert.False(m.NoteLeaderPosition(new Vector3(80f, 0f, 0f), Origin));
        Assert.Null(m.PortalHint);
        Assert.True(m.Following);
    }

    [Fact]
    public void AfterACamp_TheLeaderOutOfSight_IsNotAVanish()
    {
        var m = Following();
        Assert.False(m.NoteLeaderPosition(Origin, Origin));
        m.ForgetLeaderPosition();

        Assert.False(m.NoteLeaderPosition(null, Origin));
        Assert.Null(m.PortalHint);
    }

    // --- Vanishing: a rift across the zone leaves NO jump to measure ---

    [Fact]
    public void LeaderVanishingFromRightBesideUs_IsATransition()
    {
        // A Spatial Rift moves the leader clean out of the object table, so there is no second
        // position to compare. Standing next to us one tick and not existing the next is not
        // something walking can do. This used to be ignored, which stranded the follower.
        var m = Following();
        m.NoteLeaderPosition(new Vector3(3f, 0f, 0f), Origin);

        Assert.True(m.NoteLeaderPosition(null, Origin));
        Assert.Equal(new Vector3(3f, 0f, 0f), m.PortalHint);
    }

    [Fact]
    public void LeaderVanishingFarAway_IsJustRenderRange()
    {
        // They were already leaving. Clicking whatever object happens to be out there would be a
        // guess, and guessing at interactables is exactly what the hint exists to avoid.
        var m = Following();
        m.NoteLeaderPosition(new Vector3(200f, 0f, 0f), Origin);

        Assert.False(m.NoteLeaderPosition(null, Origin));
        Assert.Null(m.PortalHint);
    }

    [Fact]
    public void LeaderVanishing_FiresOnce_NotEveryTick()
    {
        // The hint must survive, but the transition must not re-trigger while they stay gone —
        // otherwise the attempt counter would be meaningless.
        var m = Following();
        m.NoteLeaderPosition(new Vector3(2f, 0f, 0f), Origin);
        Assert.True(m.NoteLeaderPosition(null, Origin));

        Assert.False(m.NoteLeaderPosition(null, Origin));
        Assert.False(m.NoteLeaderPosition(null, Origin));
        Assert.NotNull(m.PortalHint);
    }

    [Fact]
    public void LeaderNotInZone_StillHolds_WhileThePortalIsHandledByTheCaller()
    {
        // Evaluate itself is unchanged: no position means Hold. Taking the rift is the caller's
        // job, driven off PortalHint — the pure layer never touches game objects.
        var m = Following();
        var d = m.Evaluate(null, Origin, inCombat: false, hasActiveModule: false, localBusy: false);

        Assert.Equal(FollowAction.Hold, d.Action);
        Assert.Contains("not in zone", d.Status);
    }

    [Fact]
    public void PortalHint_RecordsWhereLeaderStoodBeforeJumping()
    {
        var m = Following();
        m.NoteLeaderPosition(Origin, Origin);
        var atPortal = new Vector3(10f, 0f, 0f);
        m.NoteLeaderPosition(atPortal, Origin);  // walked to the portal
        Assert.Null(m.PortalHint);

        m.NoteLeaderPosition(new Vector3(800f, 0f, 0f), Origin); // used it
        Assert.Equal(atPortal, m.PortalHint);    // hint = the spot they clicked from
    }

    [Fact]
    public void PortalHint_ClearedExplicitlyAndOnSessionChange()
    {
        var m = Following();
        m.NoteLeaderPosition(Origin, Origin);
        m.NoteLeaderPosition(new Vector3(800f, 0f, 0f), Origin);
        Assert.NotNull(m.PortalHint);

        m.ClearPortalHint();
        Assert.Null(m.PortalHint);

        m.NoteLeaderPosition(Origin, Origin);
        m.NoteLeaderPosition(new Vector3(800f, 0f, 0f), Origin);
        m.Stop();
        Assert.Null(m.PortalHint);
    }

    [Fact]
    public void NoteLeaderPosition_ResetsOnStartAndStop()
    {
        var m = Following();
        m.NoteLeaderPosition(Origin, Origin);
        m.Stop();
        m.StartFollowing("Someone Else");
        // First sighting after a fresh session must not read as a jump.
        Assert.False(m.NoteLeaderPosition(new Vector3(900f, 0f, 0f), Origin));
    }

    [Fact]
    public void Stop_ClearsSession()
    {
        var m = Following();
        m.Stop();
        Assert.False(m.Following);
        Assert.Equal(FollowAction.Idle, m.Evaluate(Far, Origin, false, false, false).Action);
    }

    [Fact]
    public void StartFollowing_TrimsAndStores()
    {
        var m = new FollowManager(Config());
        m.StartFollowing("  Korha Ishere  ");
        Assert.True(m.Following);
        Assert.Equal("Korha Ishere", m.LeaderName);
    }

    // --- Flex leash: ordinary (non-boss) combat ---

    private const float Leash = 15f;

    private static Vector3 At(float x) => new(x, 0f, 0f);

    [Fact]
    public void InCombat_WithinLeash_HoldsPosition_SoMeleeCanKeepAttacking()
    {
        // 10y out would normally be a Move — the whole point is to stop heeling the toon.
        var m = Following(Config(combatLeash: Leash));

        var d = m.Evaluate(At(10f), Origin, inCombat: true, hasActiveModule: false, localBusy: false);

        Assert.Equal(FollowAction.Hold, d.Action);
    }

    [Fact]
    public void InCombat_BeyondLeash_Closes()
    {
        var m = Following(Config(combatLeash: Leash));

        var d = m.Evaluate(At(18f), Origin, inCombat: true, hasActiveModule: false, localBusy: false);

        Assert.Equal(FollowAction.Move, d.Action);
    }

    [Fact]
    public void InCombat_OnceLeashBreaks_ClosesAllTheWay_NotJustBackInsideTheLeash()
    {
        // Hysteresis: stopping at the leash boundary would restart next tick and judder.
        var m = Following(Config(combatLeash: Leash));

        m.Evaluate(At(18f), Origin, true, false, false);                 // breaks the leash
        var still = m.Evaluate(At(12f), Origin, true, false, false);     // back inside the leash

        Assert.Equal(FollowAction.Move, still.Action);
    }

    [Fact]
    public void InCombat_ClosingStops_AtNormalFollowDistance()
    {
        var m = Following(Config(combatLeash: Leash));

        m.Evaluate(At(18f), Origin, true, false, false);
        var arrived = m.Evaluate(At(3f), Origin, true, false, false);

        Assert.Equal(FollowAction.Hold, arrived.Action);
    }

    [Fact]
    public void AfterClosing_GoesSlackAgain()
    {
        var m = Following(Config(combatLeash: Leash));

        m.Evaluate(At(18f), Origin, true, false, false); // break
        m.Evaluate(At(3f), Origin, true, false, false);  // arrive, slack restored
        var slack = m.Evaluate(At(10f), Origin, true, false, false);

        Assert.Equal(FollowAction.Hold, slack.Action);
    }

    [Fact]
    public void LeavingCombat_ResumesTightFollow_Immediately()
    {
        var m = Following(Config(combatLeash: Leash));

        m.Evaluate(At(10f), Origin, true, false, false); // slack, holding
        var d = m.Evaluate(At(10f), Origin, false, false, false);

        Assert.Equal(FollowAction.Move, d.Action);
    }

    [Fact]
    public void OutOfCombat_LeashIsIgnored()
    {
        var m = Following(Config(combatLeash: Leash));

        var d = m.Evaluate(At(6f), Origin, inCombat: false, hasActiveModule: false, localBusy: false);

        Assert.Equal(FollowAction.Move, d.Action);
    }

    [Fact]
    public void LeashTighterThanFollowDistance_IsIgnored_NoDeadZone()
    {
        // A 1y leash must not mean "hold at 1y" — it can never be tighter than the follow distance.
        var m = Following(Config(distance: 2.5f, combatLeash: 1f));

        var d = m.Evaluate(At(10f), Origin, true, false, false);

        Assert.Equal(FollowAction.Move, d.Action);
    }

    [Fact]
    public void BossFightGate_StillWins_OverTheLeash()
    {
        var m = Following(Config(combatLeash: Leash));

        var d = m.Evaluate(At(18f), Origin, inCombat: true, hasActiveModule: true, localBusy: false);

        Assert.Equal(FollowAction.Hold, d.Action);
        Assert.Contains("boss", d.Status, StringComparison.OrdinalIgnoreCase);
    }

    // A step cancels a cast (2026-11-23: a follower's Big Burst cancelled by the follow fourteen times in seventeen).
    [Fact]
    public void Casting_HoldsInsteadOfWalking()
    {
        var m = Following();
        var d = m.Evaluate(Far, Origin, false, false, false, casting: true);
        Assert.Equal(FollowAction.Hold, d.Action);
        Assert.Contains("casting", d.Status);
    }

    [Fact]
    public void Casting_HoldsEvenWhenTheLeaderLeftTheCombatLeash()
    {
        var m = Following(Config(combatLeash: Leash));
        var d = m.Evaluate(Far, Origin, inCombat: true, hasActiveModule: false, localBusy: false, casting: true);
        Assert.Equal(FollowAction.Hold, d.Action);
    }

    [Fact]
    public void CastOver_TheFollowMovesAgain()
    {
        var m = Following();
        Assert.Equal(FollowAction.Hold, m.Evaluate(Far, Origin, false, false, false, casting: true).Action);
        Assert.Equal(FollowAction.Move, m.Evaluate(Far, Origin, false, false, false, casting: false).Action);
    }

    [Fact]
    public void Casting_NotFollowing_IsStillIdle()
    {
        var m = new FollowManager(Config());
        Assert.Equal(FollowAction.Idle, m.Evaluate(Far, Origin, false, false, false, casting: true).Action);
    }
}
