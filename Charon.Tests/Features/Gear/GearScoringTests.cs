using Charon.Features.Gear;

namespace Charon.Tests.Features.Gear;

public sealed class GearScoringTests
{
    private static readonly JobProfile Crafter = new(JobFamily.Crafter, 0, 0);
    private static readonly JobProfile Gatherer = new(JobFamily.Gatherer, 0, 0);
    private static readonly JobProfile Paladin = new(JobFamily.Combat, GearScoring.Strength, GearScoring.RoleTank);

    private static Dictionary<uint, int> Stats(params (uint Param, int Value)[] stats) =>
        stats.ToDictionary(s => s.Param, s => s.Value);

    [Fact]
    public void JobCategories_MapToTheirFamilies()
    {
        // ClassJobCategory read with Lumina: CRP-CUL are 33, MIN/BTN/FSH 32.
        Assert.Equal(JobFamily.Crafter, GearScoring.FamilyOf(33));
        Assert.Equal(JobFamily.Gatherer, GearScoring.FamilyOf(32));
        Assert.Equal(JobFamily.Combat, GearScoring.FamilyOf(30));
    }

    [Fact]
    public void Crafters_ValueCpMostPerPoint_ThenCraftsmanship_ThenControl()
    {
        var cp = GearScoring.Weight(GearScoring.CraftingPoints, Crafter);
        var craftsmanship = GearScoring.Weight(GearScoring.Craftsmanship, Crafter);
        var control = GearScoring.Weight(GearScoring.Control, Crafter);

        Assert.True(cp > craftsmanship && craftsmanship > control && control > 0);
    }

    [Fact]
    public void Gatherers_ValueGatheringAndGp_AbovePerception()
    {
        Assert.True(GearScoring.Weight(GearScoring.Gathering, Gatherer) > GearScoring.Weight(GearScoring.Perception, Gatherer));
        Assert.True(GearScoring.Weight(GearScoring.GatheringPoints, Gatherer) > GearScoring.Weight(GearScoring.Perception, Gatherer));
    }

    [Fact]
    public void EachFamily_IgnoresTheOtherFamiliesStats()
    {
        Assert.Equal(0, GearScoring.Weight(GearScoring.Gathering, Crafter));
        Assert.Equal(0, GearScoring.Weight(GearScoring.CriticalHit, Crafter));
        Assert.Equal(0, GearScoring.Weight(GearScoring.CraftingPoints, Gatherer));
        Assert.Equal(0, GearScoring.Weight(GearScoring.CraftingPoints, Paladin));
    }

    [Fact]
    public void CombatWeights_AreUnchanged()
    {
        Assert.Equal(10, GearScoring.Weight(GearScoring.Strength, Paladin));
        Assert.Equal(0, GearScoring.Weight(GearScoring.Dexterity, Paladin));
        Assert.Equal(3, GearScoring.Weight(GearScoring.Tenacity, Paladin));
        Assert.Equal(0, GearScoring.Weight(GearScoring.Piety, Paladin));
        Assert.Equal(1, GearScoring.Weight(GearScoring.SkillSpeed, Paladin));
    }

    [Fact]
    public void Score_IsTheWeightedSum()
    {
        var score = GearScoring.Score(Stats((GearScoring.Craftsmanship, 100), (GearScoring.CraftingPoints, 10)), Crafter);
        Assert.Equal(100 * 5 + 10 * 15, score);
    }

    [Fact]
    public void CombatGear_NeverFitsACrafter_AndGathererGearNeverFitsEither()
    {
        Assert.False(GearScoring.StatsFit([GearScoring.Strength, GearScoring.CriticalHit], JobFamily.Crafter));
        Assert.False(GearScoring.StatsFit([GearScoring.Gathering, GearScoring.Perception], JobFamily.Crafter));
        Assert.False(GearScoring.StatsFit([GearScoring.Craftsmanship, GearScoring.CraftingPoints], JobFamily.Gatherer));
        Assert.False(GearScoring.StatsFit([GearScoring.GatheringPoints], JobFamily.Combat));
    }

    [Fact]
    public void OwnFamilyGear_Fits_AndAStatlessPieceCanStillFillASlot()
    {
        Assert.True(GearScoring.StatsFit([GearScoring.Craftsmanship, GearScoring.Control], JobFamily.Crafter));
        Assert.True(GearScoring.StatsFit([GearScoring.Gathering, GearScoring.GatheringPoints], JobFamily.Gatherer));
        Assert.True(GearScoring.StatsFit([], JobFamily.Crafter));
        Assert.True(GearScoring.StatsFit([GearScoring.Strength, GearScoring.Vitality], JobFamily.Combat));
    }

    [Fact]
    public void Cap_RoundsHalfUp_AndMatchesThePublishedCrafterSet()
    {
        // ItemLevel 750 CP allowance 400, earring share 250 per mille = 100 (the 7.51 set melds to it).
        Assert.Equal(100, StatCap.Cap(400, 250));
        // Ring share 130: 52 exactly.
        Assert.Equal(52, StatCap.Cap(400, 130));
        // 5685 Gathering x 10 per mille = 56.85 -> 57 (truncating gave 56).
        Assert.Equal(57, StatCap.Cap(5685, 10));
        Assert.Equal(0, StatCap.Cap(0, 250));
    }

    [Fact]
    public void Total_AddsHqAndMelds_AndHoldsToTheCap()
    {
        Assert.Equal(85, StatCap.Total(75, 10, hq: true, [], cap: 100));
        Assert.Equal(100, StatCap.Total(75, 10, hq: true, [11, 11], cap: 100));
        Assert.Equal(97, StatCap.Total(75, 10, hq: false, [11, 11], cap: 0));
    }
}
