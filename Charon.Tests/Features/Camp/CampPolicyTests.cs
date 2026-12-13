using System;
using System.Numerics;
using Charon.Features.Camp;

namespace Charon.Tests.Features.Camp;

public sealed class CampPolicyTests
{
    private static readonly Vector3 Anchor = new(100f, 0f, 100f);
    private static readonly Vector3 Spot = new(102f, 0f, 100f);

    private static CampInputs Input(Vector3 position, bool inCombat = false, CampRole role = CampRole.Ranged,
        Vector3? target = null, bool busy = false, bool mustNotMove = false, bool casting = false, float leash = 8f) =>
        new(Anchor, Spot, position, leash, inCombat, role, target, busy, mustNotMove, casting);

    private static Vector3 At(float dx, float dz) => new(Anchor.X + dx, 0f, Anchor.Z + dz);

    [Fact]
    public void OnItsSpot_StaysPut_AndParksMinervaThere()
    {
        var d = new CampPolicy().Decide(Input(Spot));

        Assert.Equal(CampMode.AtSpot, d.Mode);
        Assert.Null(d.WalkTo);
        Assert.Equal(Spot, d.StandNear!.Value.Point);
    }

    [Fact]
    public void AfterAFight_WalksBackToItsSpot_NotToWhereItEndedUp()
    {
        // The creep this exists to stop: the return is measured from the camp, so nothing accumulates.
        var policy = new CampPolicy();
        var d = policy.Decide(Input(At(7f, 0f)));

        Assert.Equal(CampMode.Returning, d.Mode);
        Assert.Equal(Spot, d.WalkTo);
    }

    [Fact]
    public void ASmallNudge_DoesNotSetItWalking_ButOnceWalkingItFinishesTheWalk()
    {
        var policy = new CampPolicy();
        Assert.Equal(CampMode.AtSpot, policy.Decide(Input(Spot + new Vector3(1.5f, 0f, 0f))).Mode);

        Assert.Equal(CampMode.Returning, policy.Decide(Input(Spot + new Vector3(3f, 0f, 0f))).Mode);
        Assert.Equal(CampMode.Returning, policy.Decide(Input(Spot + new Vector3(1.5f, 0f, 0f))).Mode);
        Assert.Equal(CampMode.AtSpot, policy.Decide(Input(Spot + new Vector3(0.5f, 0f, 0f))).Mode);
    }

    [Fact]
    public void Height_IsIgnored()
    {
        var d = new CampPolicy().Decide(Input(Spot + new Vector3(0f, 6f, 0f)));
        Assert.Equal(CampMode.AtSpot, d.Mode);
    }

    [Fact]
    public void ARangedToon_HoldsInsideTheCircle_InCombat_AndIsNotWalkedToTheMob()
    {
        var d = new CampPolicy().Decide(Input(At(3f, 0f), inCombat: true, target: At(20f, 0f)));

        Assert.Equal(CampMode.Holding, d.Mode);
        Assert.Equal((Anchor, 8f), d.StandNear);
        Assert.Null(d.WalkTo);
    }

    [Fact]
    public void AMeleeToon_IsLetOffTheLead_WhileItsMobIsInsideTheCircle()
    {
        var d = new CampPolicy().Decide(Input(At(3f, 0f), inCombat: true, role: CampRole.Melee, target: At(5f, 0f)));

        Assert.Equal(CampMode.Free, d.Mode);
        Assert.Null(d.StandNear); // Minerva's own walk to the mob applies
    }

    [Fact]
    public void AMeleeToon_IsHeld_WhileTheMobIsStillOutside()
    {
        var d = new CampPolicy().Decide(Input(At(3f, 0f), inCombat: true, role: CampRole.Melee, target: At(15f, 0f)));
        Assert.Equal(CampMode.Holding, d.Mode);
    }

    [Fact]
    public void AMobOnTheEdge_DoesNotFlipAMeleeToonEveryTick()
    {
        var policy = new CampPolicy();
        Assert.Equal(CampMode.Free, policy.Decide(Input(At(3f, 0f), true, CampRole.Melee, At(7.9f, 0f))).Mode);
        Assert.Equal(CampMode.Free, policy.Decide(Input(At(3f, 0f), true, CampRole.Melee, At(9.5f, 0f))).Mode);
        Assert.Equal(CampMode.Holding, policy.Decide(Input(At(3f, 0f), true, CampRole.Melee, At(10.5f, 0f))).Mode);
        Assert.Equal(CampMode.Holding, policy.Decide(Input(At(3f, 0f), true, CampRole.Melee, At(9f, 0f))).Mode);
    }

    [Fact]
    public void AMeleeToonBehindAMobOnTheEdge_IsNotPulledBack()
    {
        // Off the lead it stands past the leash by its reach; the mob bounds it, not the leash.
        var d = new CampPolicy().Decide(Input(At(11f, 0f), true, CampRole.Melee, At(8f, 0f)));
        Assert.Equal(CampMode.Free, d.Mode);
    }

    [Fact]
    public void OutsideTheLeash_InCombat_ComesBackIn()
    {
        var policy = new CampPolicy();
        var d = policy.Decide(Input(At(12f, 0f), inCombat: true));

        Assert.Equal(CampMode.PullingBack, d.Mode);
        Assert.Equal(Spot, d.WalkTo);
        Assert.Equal(CampMode.PullingBack, policy.Decide(Input(At(8.5f, 0f), inCombat: true)).Mode);
        Assert.Equal(CampMode.Holding, policy.Decide(Input(At(7f, 0f), inCombat: true)).Mode);
    }

    [Fact]
    public void JustPastTheLeash_IsNotYetPulledBack()
    {
        Assert.Equal(CampMode.Holding, new CampPolicy().Decide(Input(At(8.5f, 0f), inCombat: true)).Mode);
    }

    [Fact]
    public void Casting_OrAMechanicThatForbidsMovement_StopsCharonsWalk_ButNotTheMinervaRequest()
    {
        var casting = new CampPolicy().Decide(Input(At(12f, 0f), inCombat: true, casting: true));
        Assert.Null(casting.WalkTo);
        Assert.NotNull(casting.StandNear);

        var frozen = new CampPolicy().Decide(Input(At(7f, 0f), mustNotMove: true));
        Assert.Equal(CampMode.Returning, frozen.Mode);
        Assert.Null(frozen.WalkTo);
    }

    [Fact]
    public void Busy_AsksNothingOfAnybody()
    {
        var d = new CampPolicy().Decide(Input(At(30f, 0f), busy: true));

        Assert.Equal(CampMode.Waiting, d.Mode);
        Assert.Null(d.StandNear);
        Assert.Null(d.WalkTo);
    }

    [Fact]
    public void Minerva_GetsTheFirstChance_ToWalkAToon()
    {
        Assert.True(CampPolicy.CharonWalks(false, false, TimeSpan.Zero));
        Assert.False(CampPolicy.CharonWalks(true, false, TimeSpan.FromSeconds(1)));
        Assert.False(CampPolicy.CharonWalks(true, true, TimeSpan.FromSeconds(10)));
        Assert.True(CampPolicy.CharonWalks(true, false, TimeSpan.FromSeconds(3)));
    }

    [Fact]
    public void TheLeash_IsNeverTighterThanTheSpread()
    {
        Assert.Equal(7f, CampPolicy.ClampLeash(2f, 5f));
        Assert.Equal(8f, CampPolicy.ClampLeash(8f, 3f));
        Assert.Equal(CampPolicy.MaxLeash, CampPolicy.ClampLeash(99f, 3f));
        Assert.Equal(3f, CampPolicy.ClampSpread(float.NaN));
    }
}

public sealed class CampSpotsTests
{
    [Fact]
    public void EverySpot_IsWithinTheSpread_AndOffTheVeryCentre()
    {
        var anchor = new Vector3(10f, 5f, -20f);
        var random = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            var spot = CampSpots.Pick(anchor, 3f, i % 6, 6, random.NextDouble(), random.NextDouble());
            var d = CampPolicy.Flat(spot, anchor);
            Assert.InRange(d, 1.19f, 3.01f);
            Assert.Equal(anchor.Y, spot.Y);
        }
    }

    [Fact]
    public void EachMember_GetsItsOwnSideOfTheCamp()
    {
        var anchor = Vector3.Zero;
        var a = CampSpots.Pick(anchor, 3f, 0, 2, 0.5, 1.0);
        var b = CampSpots.Pick(anchor, 3f, 1, 2, 0.5, 1.0);
        Assert.True(Vector3.Distance(a, b) > 4f); // opposite halves of the circle
    }

    [Fact]
    public void NoSpread_IsTheAnchor() =>
        Assert.Equal(new Vector3(1f, 2f, 3f), CampSpots.Pick(new Vector3(1f, 2f, 3f), 0f, 0, 3, 0.3, 0.3));

    [Fact]
    public void MemberLookup_IgnoresCase()
    {
        Assert.Equal(1, CampSpots.IndexOf(["Korha Ishere", "Saar Ishere"], "saar ishere"));
        Assert.Equal(-1, CampSpots.IndexOf(["Korha Ishere"], "Nobody"));
    }
}
