using System;
using System.Collections.Generic;
using System.Linq;
using Charon.Features.Gear;
using Charon.Features.GrandCompany;
using Charon.Features.Retainers;

namespace Charon.Tests.Features.Retainers;

public sealed class GearShoppingTests
{
    // 100 Gathering to be sent; Perception 50 / 100 for the second and third haul.
    private static readonly GearGoal Miner = new(true, 100, 0, [50, 100], 3, "hunt");
    private static readonly GearGoal Fighter = new(false, 0, 90, [100, 110], 3, "hunt");

    private static RetainerPiece Worn(GearSlot slot, int gathering, int perception, int ilvl = 1) =>
        new(1, "worn", false, slot, ilvl, gathering, perception);

    private static GearListing Item(uint id, GearSlot slot, int gathering = 0, int perception = 0, int ilvl = 100, int hqBonus = 0,
        bool market = true, bool craft = false, long vendor = 0, bool unique = false, int equip = 1) =>
        new(id, $"item {id}", slot, ilvl, equip, 1, false, unique, gathering, perception, gathering + hqBonus, perception + hqBonus,
            hqBonus > 0, market, craft, vendor);

    private static MarketQuote Nq(params long[] asks) => new(asks, []);

    private static List<ShoppingTier> Plan(GearGoal goal, IReadOnlyList<RetainerPiece> worn, IReadOnlyList<GearListing> offers,
        Dictionary<uint, MarketQuote> prices, params RetainerPiece[] held) =>
        GearShopping.Plan(worn, held, offers, prices, goal);

    [Fact]
    public void EachHaulGetsItsCheapestSet_NotTheBestGear()
    {
        var tiers = Plan(Miner, [Worn(GearSlot.Head, 100, 0)],
            [Item(10, GearSlot.Body, perception: 50), Item(11, GearSlot.Body, perception: 100), Item(12, GearSlot.Body, perception: 300)],
            new() { [10] = Nq(500), [11] = Nq(2_000), [12] = Nq(90_000) });

        Assert.Equal([1, 2], tiers.Select(t => t.Tier));
        Assert.Equal([500L, 2_000L], tiers.Select(t => t.Cost));
        Assert.Equal(11u, Assert.Single(tiers[1].Rows).Piece.ItemId);
    }

    [Fact]
    public void AGatePassedByOnePointCounts_AndOneShortDoesNot()
    {
        // Bucketing must never let "one short" stand in for "there".
        var goal = new GearGoal(true, 2119, 0, [2247], 2, "hunt");
        var tiers = Plan(goal, [], [Item(10, GearSlot.Body, 2118, 2247), Item(11, GearSlot.Body, 2119, 2246), Item(12, GearSlot.Body, 2119, 2247)],
            new() { [10] = Nq(1), [11] = Nq(2), [12] = Nq(3) });

        Assert.Equal([11u, 12u], tiers.Select(t => t.Rows[0].Piece.ItemId));
    }

    [Fact]
    public void GearThePlayerHolds_IsUsedBeforeAnythingIsBought()
    {
        var mine = new RetainerPiece(5, "mine", false, GearSlot.Body, 100, 0, 100, Container: 0);
        var tier = Plan(Miner, [Worn(GearSlot.Head, 100, 0)], [Item(10, GearSlot.Body, perception: 100)], new() { [10] = Nq(1) }, mine)[^1];

        var row = Assert.Single(tier.Rows);
        Assert.Equal((GearSource.Held, 0L), (row.Source, tier.Cost));
    }

    [Fact]
    public void ASecondRing_CostsTheSecondListing_AndAUniqueOneIsNeverPaired()
    {
        var worn = new[] { Worn(GearSlot.Head, 100, 0) };
        var prices = new Dictionary<uint, MarketQuote> { [10] = Nq(100, 700) };

        var pair = Plan(Miner, worn, [Item(10, GearSlot.RingRight, perception: 50)], prices)[^1];
        Assert.Equal((2, 800L), (pair.Tier, pair.Cost));
        Assert.Equal([GearSlot.RingRight, GearSlot.RingLeft], pair.Rows.Select(r => r.Slot).OrderBy(s => s));

        Assert.Equal(1, Plan(Miner, worn, [Item(10, GearSlot.RingRight, perception: 50, unique: true)], prices)[^1].Tier);
    }

    [Fact]
    public void AnEmptySlotStaysEmpty_WhenFillingItChangesNothing()
    {
        var tier = Plan(Miner, [Worn(GearSlot.Head, 100, 0)], [Item(10, GearSlot.Body, perception: 100), Item(11, GearSlot.Feet, perception: 1)],
            new() { [10] = Nq(500), [11] = Nq(5) })[^1];

        Assert.Equal(10u, Assert.Single(tier.Rows).Piece.ItemId);
    }

    [Fact]
    public void NobodySelling_StillListsItWhenItCanBeCrafted_AndLeavesItOutOfTheCost()
    {
        var worn = new[] { Worn(GearSlot.Head, 100, 0) };
        var tier = Plan(Miner, worn, [Item(10, GearSlot.Body, perception: 100, craft: true)], new())[^1];

        Assert.Equal((0L, 1), (tier.Cost, tier.Unpriced));
        Assert.Equal([(10u, 1)], GearShopping.Crafts(tier));
        Assert.Empty(Plan(Miner, worn, [Item(10, GearSlot.Body, perception: 100)], new()));
    }

    [Theory]
    [InlineData(6_000, GearSource.Vendor, 5_000)]
    [InlineData(4_000, GearSource.Market, 4_000)]
    public void TheCheaperOfNpcAndMarket_IsTheOneListed(long ask, GearSource source, long price)
    {
        var row = Assert.Single(Plan(Miner, [Worn(GearSlot.Head, 100, 0)], [Item(10, GearSlot.Body, perception: 100, vendor: 5_000)],
            new() { [10] = Nq(ask) })[^1].Rows);

        Assert.Equal((source, (long?)price), (row.Source, row.Price));
    }

    [Fact]
    public void ACombatRetainerIsPricedOnAverageItemLevel()
    {
        GearSlot[] slots =
        [
            GearSlot.MainHand, GearSlot.OffHand, GearSlot.Head, GearSlot.Body, GearSlot.Hands, GearSlot.Legs, GearSlot.Feet,
            GearSlot.Ears, GearSlot.Neck, GearSlot.Wrists, GearSlot.RingRight, GearSlot.RingLeft,
        ];
        var worn = slots.Select(s => Worn(s, 0, 0, ilvl: 99)).ToArray();
        var tiers = Plan(Fighter, worn, [Item(10, GearSlot.Body, ilvl: 111), Item(11, GearSlot.Head, ilvl: 111)], new() { [10] = Nq(900), [11] = Nq(400) });

        var tier = Assert.Single(tiers); // 99 → 100 needs twelve more levels in one slot; 110 is out of reach
        Assert.Equal((100, 400L), (tier.After.ItemLevel, tier.Cost));
    }

    [Fact]
    public void TheTopIsReached_NothingToGet() =>
        Assert.Empty(Plan(Miner, [Worn(GearSlot.Head, 100, 100)], [Item(10, GearSlot.Body, perception: 500)], new() { [10] = Nq(1) }));

    [Fact]
    public void TheShortlistForACombatRetainer_StaysAroundTheTopGate()
    {
        var offers = Enumerable.Range(1, 200).Select(i => Item((uint)i, GearSlot.Body, ilvl: i)).ToList();
        var levels = GearShopping.Shortlist(offers, _ => true, 100, Fighter).Select(g => g.ItemLevel).ToList();

        Assert.Equal(GearShopping.PerSlot, levels.Count);
        Assert.Equal((98, 121), (levels.Min(), levels.Max()));
    }

    [Fact]
    public void PlutusReply_KeepsNobodySellingApartFromNotRead()
    {
        var prices = PlutusPrices.Parse("""{"ok":true,"status":"OK · 1 items","world":"Maduin","items":{"5057":{"nq":[200,199],"hq":[]}}}""");

        Assert.True(prices.Ok);
        Assert.Equal([199L, 200L], prices.Quotes[5057].Nq);
        Assert.Empty(prices.Quotes[5057].Hq);
        Assert.False(prices.Quotes.ContainsKey(1));
        Assert.False(PlutusPrices.Parse("nonsense").Ok);
        Assert.False(PlutusPrices.Parse("{}").Ok);
    }

    [Fact]
    public void TheCraftRequest_IsHephaestussWireFormat() =>
        Assert.Equal("""{"keepOrder":true,"items":[{"itemId":10,"quantity":2}]}""", CraftHandoff.Request([(10, 2)]));

    [Fact]
    public void RememberedGear_SurvivesDalamudsConfigFormat()
    {
        var saved = new RetainerGearSnapshot { ItemLevel = 5, Worn = [new WornGear { ItemId = 7, Hq = true, Slot = GearSlot.RingLeft, Perception = 9 }] };
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<RetainerGearSnapshot>(Newtonsoft.Json.JsonConvert.SerializeObject(saved))!;

        Assert.Equal((7u, true, GearSlot.RingLeft, 9), (back.Worn![0].ItemId, back.Worn[0].Hq, back.Worn[0].Slot, back.Worn[0].Perception));
        Assert.Null(Newtonsoft.Json.JsonConvert.DeserializeObject<RetainerGearSnapshot>("""{"ItemLevel":5}""")!.Worn);
    }
}
