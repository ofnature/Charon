using System;
using System.Collections.Generic;
using System.Linq;
using Charon.Features.Gear;

namespace Charon.Features.Retainers;

/// <summary>
/// One piece of gear that can be GOT: on the market board, from an NPC for gil, or by crafting it.
/// Sheet facts only — no price, no owner. The HQ figures are base + HQ bonus, unmelded.
/// </summary>
public sealed record GearListing(
    uint ItemId,
    string Name,
    GearSlot Slot,
    int ItemLevel,
    int EquipLevel,
    uint JobCategory,
    bool TwoHanded,
    bool Unique,
    int Gathering,
    int Perception,
    int GatheringHq,
    int PerceptionHq,
    bool CanBeHq,
    bool Marketable,
    bool Craftable,
    long VendorPrice);

/// <summary>What the market board asks for one item, cheapest first, per quality. Empty = nobody is selling.</summary>
public sealed record MarketQuote(IReadOnlyList<long> Nq, IReadOnlyList<long> Hq)
{
    public static readonly MarketQuote None = new([], []);
}

/// <summary>Where a piece on the shopping list comes from.</summary>
public enum GearSource
{
    Held,
    Market,
    Vendor,
    CraftOnly,
}

/// <summary>One row of the list. <paramref name="Price"/> is null when nobody is selling it (then it can only be crafted).</summary>
public sealed record ShoppingRow(GearSlot Slot, RetainerPiece Piece, GearSource Source, long? Price, bool Craftable, bool Marketable);

/// <summary>The cheapest set that reaches one quantity tier.</summary>
public sealed record ShoppingTier(int Tier, IReadOnlyList<ShoppingRow> Rows, RetainerGearStats After)
{
    /// <summary>Gil for the rows that have a price.</summary>
    public long Cost => Rows.Sum(r => r.Price ?? 0);

    /// <summary>Rows nobody is selling: they have to be crafted, so the cost above leaves them out.</summary>
    public int Unpriced => Rows.Count(r => r.Price == null);
}

/// <summary>
/// Chooses gear to buy or craft for a retainer. Pure.
///
/// A venture pays by TIER, so the question is never "what is the best gear at her level" but "what is the
/// cheapest set that clears each gate" — a point past a gate is gil spent on nothing. Every tier above the
/// one she is on gets its own answer, so the player can see what the next step costs against the last.
///
/// The search is whole sets, as in <see cref="RetainerGearOptimizer"/> (whose slot groups it uses): pieces
/// she wears and pieces the player holds cost nothing, everything else costs its price.
/// </summary>
public static class GearShopping
{
    /// <summary>Marks a piece that is not in the player's possession (a real container id is far below this).</summary>
    public const int NotHeld = 1_000_000;

    /// <summary>
    /// What a craft-only piece counts for in the search, since nobody is selling one to price it by. High
    /// enough that a piece somebody sells is preferred at any ordinary price.
    /// </summary>
    public const long UnpricedCost = 1_000_000;

    /// <summary>How many pieces per slot are priced and searched.</summary>
    public const int PerSlot = 24;

    private const int Buckets = 250;

    /// <summary>
    /// The pieces worth pricing: wearable at her level, a few per slot. For a gatherer the strongest ones;
    /// for a combat retainer the ones around the item level the top gate asks for, since anything far above
    /// it only costs more.
    /// </summary>
    public static List<GearListing> Shortlist(
        IEnumerable<GearListing> catalogue, Func<uint, bool> jobFits, int level, GearGoal goal)
    {
        var usable = catalogue.Where(g => g.EquipLevel <= level
                                          && (!goal.Gatherer || g.GatheringHq + g.PerceptionHq > 0)
                                          && jobFits(g.JobCategory));
        var top = Math.Max(goal.RequiredItemLevel, goal.Thresholds.DefaultIfEmpty(0).Max());

        return usable
            .GroupBy(g => g.Slot)
            .SelectMany(slot => goal.Gatherer
                ? slot.OrderByDescending(g => g.GatheringHq + g.PerceptionHq).ThenBy(g => g.ItemId).Take(PerSlot)
                : slot.Where(g => g.ItemLevel >= top).OrderBy(g => g.ItemLevel).ThenBy(g => g.ItemId).Take(PerSlot / 2)
                    .Concat(slot.Where(g => g.ItemLevel < top).OrderByDescending(g => g.ItemLevel).ThenBy(g => g.ItemId).Take(PerSlot / 2)))
            .ToList();
    }

    /// <summary>
    /// The cheapest set for every tier above the one she reaches today, lowest first. Empty when she is
    /// already at the top, or when nothing on offer gets her further.
    /// </summary>
    public static List<ShoppingTier> Plan(
        IReadOnlyList<RetainerPiece> worn,
        IReadOnlyList<RetainerPiece> held,
        IReadOnlyList<GearListing> shortlist,
        IReadOnlyDictionary<uint, MarketQuote> prices,
        GearGoal goal)
    {
        var rows = new Dictionary<RetainerPiece, ShoppingRow>(ReferenceEqualityComparer.Instance);
        foreach (var piece in held)
            rows[piece] = new ShoppingRow(piece.Slot, piece, GearSource.Held, 0, false, false);
        foreach (var listing in shortlist)
            AddOffers(listing, prices.GetValueOrDefault(listing.ItemId) ?? MarketQuote.None, rows);

        var groups = RetainerGearOptimizer.Groups(worn, rows.Keys.ToList());
        var before = RetainerGearMath.Stats(worn);
        var tiers = new List<ShoppingTier>();

        // Tier 0 is "she can be sent at all"; tier n needs the n-th gate as well.
        var gates = goal.Thresholds.Where(g => g > 0).OrderBy(g => g).Take(Math.Max(0, goal.QuantitySteps - 1)).Prepend(0).ToList();
        for (var tier = 0; tier < gates.Count; tier++)
        {
            if (goal.Meets(before) && goal.Tier(before) >= tier)
                continue;

            var needA = goal.Gatherer ? goal.RequiredGathering : 0;
            var needB = goal.Gatherer ? gates[tier] : Math.Max(goal.RequiredItemLevel, gates[tier]) * RetainerGearMath.SlotsCounted;
            if (Cheapest(groups, needA, needB, goal.Gatherer, Cost) is not { } chosen)
                break; // a higher gate cannot be reached either

            var fill = chosen.SelectMany(o => o.Fill).ToList();
            var list = fill
                .Where(f => rows.ContainsKey(f.Piece))
                .Select(f => rows[f.Piece] with { Slot = f.Slot })
                .OrderBy(r => r.Slot)
                .ToList();
            tiers.Add(new ShoppingTier(tier, list, RetainerGearMath.Stats(fill.Select(f => f.Piece with { Slot = f.Slot }))));
        }

        // Two gates met by one and the same set: only the higher one is worth showing.
        return tiers.Where((t, i) => i == tiers.Count - 1 || !SameRows(t, tiers[i + 1])).ToList();

        long Cost(RetainerPiece piece) => rows.TryGetValue(piece, out var row) ? row.Price ?? UnpricedCost : 0;
    }

    /// <summary>The craftable rows as item → how many, for the hand-off to the crafter.</summary>
    public static List<(uint ItemId, int Quantity)> Crafts(ShoppingTier tier) =>
        tier.Rows.Where(r => r.Craftable && r.Source != GearSource.Held)
            .GroupBy(r => r.Piece.ItemId)
            .Select(g => (g.Key, g.Count()))
            .ToList();

    private static bool SameRows(ShoppingTier a, ShoppingTier b) =>
        a.Rows.Count == b.Rows.Count && a.Rows.Zip(b.Rows).All(p => ReferenceEquals(p.First.Piece, p.Second.Piece));

    /// <summary>One entry per way to get the piece: NQ and HQ, each at its cheapest source. A pair of rings is two entries.</summary>
    private static void AddOffers(GearListing g, MarketQuote quote, Dictionary<RetainerPiece, ShoppingRow> rows)
    {
        var copies = g.Slot is GearSlot.RingRight or GearSlot.RingLeft && !g.Unique ? 2 : 1;
        for (var copy = 0; copy < copies; copy++)
        {
            Add(false, quote.Nq, g.VendorPrice);
            if (g.CanBeHq)
                Add(true, quote.Hq, 0);

            void Add(bool hq, IReadOnlyList<long> asks, long vendor)
            {
                long? market = asks.Count > copy ? asks[copy] : null;
                var (source, price) = vendor > 0 && (market == null || vendor <= market)
                    ? (GearSource.Vendor, (long?)vendor)
                    : (market == null ? GearSource.CraftOnly : GearSource.Market, market);
                if (price == null && !g.Craftable)
                    return;

                var piece = new RetainerPiece(g.ItemId, g.Name, hq, g.Slot, g.ItemLevel,
                    hq ? g.GatheringHq : g.Gathering, hq ? g.PerceptionHq : g.Perception,
                    g.TwoHanded, g.Unique, NotHeld);
                rows[piece] = new ShoppingRow(g.Slot, piece, source, price, g.Craftable, g.Marketable);
            }
        }
    }

    // --- The search ---

    private sealed record Node(Node? Parent, RetainerGearOptimizer.Option? Pick, int A, int B, long Cost, int Changes);

    /// <summary>
    /// The cheapest pick per group whose totals reach both needs, or null when none can. States are kept in
    /// buckets (cheapest per bucket) so the table stays small; the totals carried are exact, so whatever
    /// comes back really does reach the gates.
    /// </summary>
    private static List<RetainerGearOptimizer.Option>? Cheapest(
        List<List<RetainerGearOptimizer.Option>> groups, int needA, int needB, bool gatherer, Func<RetainerPiece, long> cost)
    {
        int stepA = Math.Max(1, needA / Buckets), stepB = Math.Max(1, needB / Buckets);
        var states = new Dictionary<(int, int), Node> { [(0, 0)] = new(null, null, 0, 0, 0, 0) };

        foreach (var group in groups)
        {
            // A slot may stay as it is, even empty: nothing is bought just to fill it.
            var options = Frontier(group.Append(RetainerGearOptimizer.Empty)
                .Select(o => (Option: o,
                    A: gatherer ? Math.Min(o.Gathering, needA) : 0,
                    B: Math.Min(gatherer ? o.Perception : o.Levels, needB),
                    Cost: o.Fill.Sum(f => cost(f.Piece)))));

            var next = new Dictionary<(int, int), Node>();
            foreach (var state in states.Values)
            {
                foreach (var (option, a, b, price) in options)
                {
                    var node = new Node(state, option, Math.Min(state.A + a, needA), Math.Min(state.B + b, needB),
                        state.Cost + price, state.Changes + option.Changes);
                    var key = (Key(node.A, needA, stepA), Key(node.B, needB, stepB));
                    if (!next.TryGetValue(key, out var kept) || Better(node, kept))
                        next[key] = node;
                }
            }

            states = next;
        }

        if (!states.TryGetValue((int.MaxValue, int.MaxValue), out var best))
            return null;

        var picks = new List<RetainerGearOptimizer.Option>();
        for (var node = best; node.Pick != null; node = node.Parent!)
            picks.Add(node.Pick);
        return picks;

        // A need that is met is its own bucket: "just short" must never share one with "there".
        static int Key(int value, int need, int step) => value >= need ? int.MaxValue : value / step;

        static bool Better(Node a, Node b) =>
            a.Cost != b.Cost ? a.Cost < b.Cost
            : a.Changes != b.Changes ? a.Changes < b.Changes
            : a.A + a.B > b.A + b.B;
    }

    /// <summary>Drops every option another one beats on both stats for no more gil.</summary>
    private static List<(RetainerGearOptimizer.Option Option, int A, int B, long Cost)> Frontier(
        IEnumerable<(RetainerGearOptimizer.Option Option, int A, int B, long Cost)> options)
    {
        var kept = new List<(RetainerGearOptimizer.Option Option, int A, int B, long Cost)>();
        foreach (var option in options.OrderBy(o => o.Cost).ThenBy(o => o.Option.Changes).ThenByDescending(o => o.A + o.B))
        {
            if (!kept.Any(k => k.A >= option.A && k.B >= option.B))
                kept.Add(option);
        }

        return kept;
    }
}
