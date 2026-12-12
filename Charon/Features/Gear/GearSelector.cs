using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Gear;

/// <summary>
/// Equipment slot, valued as the game's EquippedItems container index (verified layout) so the
/// adapter can cast straight to a slot number. SoulCrystal is deliberately absent — Charon never
/// swaps job stones.
/// </summary>
public enum GearSlot
{
    MainHand = 0,
    OffHand = 1,
    Head = 2,
    Body = 3,
    Hands = 4,
    Waist = 5,
    Legs = 6,
    Feet = 7,
    Ears = 8,
    Neck = 9,
    Wrists = 10,
    RingRight = 11,
    RingLeft = 12,
}

/// <summary>
/// One piece of gear, either currently worn or a candidate sitting in a bag/armoury container.
/// <paramref name="Container"/>/<paramref name="SourceSlot"/> are -1 for worn items.
///
/// The sheet lookups that need Lumina (job category, equip-slot category, stat weighting) are
/// resolved by the adapter and arrive here already reduced to <see cref="FitsJob"/>,
/// <see cref="Slot"/> and <see cref="StatScore"/> — that keeps selection pure and testable.
///
/// <see cref="FitsRace"/> is a separate gate again: some starting gear is locked to one race and
/// sex ("Roegadyn Bodice" is female-Roegadyn only) while still being "All Classes" at equip level 1,
/// so it looks like a perfect fit for a fresh alt with empty slots. The game just refuses the equip,
/// silently — nothing surfaces except the move not landing.
///
/// <see cref="StatScore"/> is the piece's OWN stats (base + HQ bonus) and <see cref="FullScore"/>
/// the same with its materia, each stat held to the piece's cap. <see cref="Instance"/> names this
/// exact copy (id, HQ, melds) so an equip of an HQ or melded copy of the item already worn can be
/// told apart from nothing happening.
///
/// <see cref="FitsJob"/> and <see cref="StatsFitJob"/> are two DIFFERENT gates and both are needed:
/// the first is whether the game lets this job equip it, the second whether the stats are for this
/// job at all. Gathering and crafting gear is routinely in the "All Classes" category, so the game
/// happily lets a Paladin wear a ring statted for Perception and GP — and being higher item level,
/// it would win on rank. Verified: ClassJobCategory row 1 is true for PLD and MIN alike.
/// </summary>
public sealed record GearItem(
    uint ItemId,
    string Name,
    GearSlot Slot,
    int ItemLevel,
    int EquipLevel,
    bool FitsJob,
    bool IsUnique,
    bool BlocksOffHand,
    int StatScore = 0,
    int Container = -1,
    short SourceSlot = -1,
    bool StatsFitJob = true,
    bool HasJobMainStat = true,
    bool FitsRace = true,
    int FullScore = 0,
    string Instance = "");

/// <summary>One planned equip: put <paramref name="Item"/> into <paramref name="Slot"/>.</summary>
public sealed record GearUpgrade(GearSlot Slot, GearItem Item, GearItem? Replacing)
{
    /// <summary>Item levels gained (the whole ilvl when filling an empty slot).</summary>
    public int IlvlGain => Item.ItemLevel - (Replacing?.ItemLevel ?? 0);
}

/// <summary>
/// Picks the best available gear per slot for the current job. Pure logic — no Dalamud types.
///
/// Ranking is item level descending, then a job-weighted stat score, then the score with materia,
/// then item id (so two boxes running the same inventory always agree). An EMPTY slot is always an
/// upgrade; so is a same-ilvl piece whose stats are clearly better for the job (see
/// <see cref="Beats"/>) — without that, a max-level toon whose gear is all one item level would
/// never see an upgrade again. Crafters and gatherers are ranked by the same rules with their own
/// stat weights (<see cref="GearScoring"/>).
///
/// The executor equips ONE upgrade per pass and re-plans afterwards, so this returning a whole
/// list is a preview convenience — nothing downstream replays a stale batch.
/// </summary>
public static class GearSelector
{
    /// <summary>Slots considered, in equip order. Rings come last so the pair resolves together.</summary>
    private static readonly GearSlot[] SingleSlots =
    [
        GearSlot.MainHand, GearSlot.OffHand, GearSlot.Head, GearSlot.Body, GearSlot.Hands,
        GearSlot.Waist, GearSlot.Legs, GearSlot.Feet, GearSlot.Ears, GearSlot.Neck, GearSlot.Wrists,
    ];

    public static bool IsRing(GearSlot slot) => slot is GearSlot.RingRight or GearSlot.RingLeft;

    /// <summary>
    /// Every upgrade available right now. <paramref name="equipped"/> maps a slot to the worn item
    /// (absent/null = empty slot); <paramref name="candidates"/> are bag + armoury stacks. Ring
    /// candidates may use either ring slot value — both are treated as "a ring".
    /// </summary>
    public static List<GearUpgrade> Plan(
        IReadOnlyDictionary<GearSlot, GearItem?> equipped,
        IEnumerable<GearItem> candidates,
        int jobLevel)
    {
        var eligible = candidates
            .Where(c => c.FitsJob && c.StatsFitJob && c.FitsRace && c.EquipLevel <= jobLevel && c.ItemId != 0)
            .ToList();

        var upgrades = new List<GearUpgrade>();

        foreach (var slot in SingleSlots)
        {
            // A two-handed weapon owns the offhand slot — anything we put there would be unequipped
            // again. Judge by the mainhand we are ABOUT to wear, falling back to the worn one.
            if (slot == GearSlot.OffHand)
            {
                var mainHand = upgrades.FirstOrDefault(u => u.Slot == GearSlot.MainHand)?.Item
                               ?? Worn(equipped, GearSlot.MainHand);
                if (mainHand?.BlocksOffHand == true)
                    continue;
            }

            var worn = Worn(equipped, slot);
            var best = eligible.Where(c => c.Slot == slot && Beats(c, worn))
                .OrderBy(c => c, Ranking).FirstOrDefault();
            if (best != null)
                upgrades.Add(new GearUpgrade(slot, best, worn));
        }

        upgrades.AddRange(PlanRings(equipped, eligible));
        return upgrades;
    }

    /// <summary>
    /// Rings are one pool feeding two slots: fill the WORSE ring slot first with the best ring, then
    /// the other slot with the best of what's left. A unique ring can only be worn once, so once it
    /// is spoken for (or already on the other hand) every stack of it leaves the pool.
    /// </summary>
    private static List<GearUpgrade> PlanRings(
        IReadOnlyDictionary<GearSlot, GearItem?> equipped,
        List<GearItem> eligible)
    {
        var upgrades = new List<GearUpgrade>();
        var pool = eligible.Where(c => IsRing(c.Slot)).OrderBy(c => c, Ranking).ToList();

        // A unique ring already on one hand can never be doubled up on the other.
        var wornUnique = new HashSet<uint>();
        foreach (var slot in new[] { GearSlot.RingRight, GearSlot.RingLeft })
        {
            var worn = Worn(equipped, slot);
            if (worn is { IsUnique: true })
                wornUnique.Add(worn.ItemId);
        }

        // Worst hand first — that is where the best ring belongs.
        var targets = new[] { GearSlot.RingRight, GearSlot.RingLeft }
            .OrderBy(s => Worn(equipped, s)?.ItemLevel ?? 0)
            .ToList();

        foreach (var slot in targets)
        {
            var worn = Worn(equipped, slot);
            var best = pool.FirstOrDefault(c => !wornUnique.Contains(c.ItemId) && Beats(c, worn));
            if (best == null)
                continue;

            upgrades.Add(new GearUpgrade(slot, best, worn));

            // This exact stack is spoken for; a unique ring takes every copy of itself with it.
            pool.Remove(best);
            if (best.IsUnique)
            {
                wornUnique.Add(best.ItemId);
                pool.RemoveAll(c => c.ItemId == best.ItemId);
            }
        }

        return upgrades;
    }

    /// <summary>
    /// How far apart two same-ilvl pieces' OWN stats must be before they alone decide (5%). Inside
    /// that band the pieces are as good as each other, and their materia decides instead.
    /// </summary>
    private const double StatUpgradeMargin = 0.05;

    /// <summary>
    /// Item level first, then the piece's own stats, then its melds (the user's order, 2026-12-09:
    /// "the item level would determine your stats and then the melds just push it a little bit
    /// further" — and an HQ copy is the same item level with better stats).
    ///
    /// Empty slot = always an upgrade. Higher item level = always; LOWER never, however good the
    /// stats or melds: ilvl gates duty entry. At the SAME item level, own stats (base + HQ bonus)
    /// that are clearly better (over 5%) win and clearly worse lose; inside that band the total
    /// with materia must be strictly higher — so a melded piece is not traded for a bare one with
    /// a few more base points, an HQ copy beats an NQ one when neither is melded, and two pieces
    /// that score the same stay put. Scores are fixed per copy, so nothing can bounce back.
    /// </summary>
    internal static bool Beats(GearItem candidate, GearItem? worn)
    {
        if (worn == null)
            return true;

        if (candidate.ItemLevel != worn.ItemLevel)
            return candidate.ItemLevel > worn.ItemLevel;

        if (candidate.StatScore > worn.StatScore * (1 + StatUpgradeMargin))
            return true;
        if (worn.StatScore > candidate.StatScore * (1 + StatUpgradeMargin))
            return false;

        return candidate.FullScore > worn.FullScore;
    }

    private static GearItem? Worn(IReadOnlyDictionary<GearSlot, GearItem?> equipped, GearSlot slot) =>
        equipped.TryGetValue(slot, out var item) ? item : null;

    /// <summary>
    /// Main stat FIRST, then ilvl, then job-weighted own stats, then the same with materia, then item
    /// id — total and deterministic across boxes. Only candidates that already beat the worn piece
    /// are ranked (see <see cref="Beats"/>).
    ///
    /// Gear carrying the wrong main stat ranks below everything else regardless of item level. A lot
    /// of accessories are "All Classes" with a specific main stat (Augmented Shire Conservator's
    /// Choker is ilvl 270 with Dexterity — dead weight on a Paladin), so ilvl-first ranking would
    /// pick one of those over a lower-ilvl piece carrying the job's actual stat. Off-stat items are
    /// still ranked, just last, so they can fill an EMPTY slot when nothing better exists — some
    /// vitality beats a bare slot.
    /// </summary>
    private static readonly IComparer<GearItem> Ranking = Comparer<GearItem>.Create((a, b) =>
    {
        var byMainStat = b.HasJobMainStat.CompareTo(a.HasJobMainStat);
        if (byMainStat != 0)
            return byMainStat;

        var byIlvl = b.ItemLevel.CompareTo(a.ItemLevel);
        if (byIlvl != 0)
            return byIlvl;

        var byStats = b.StatScore.CompareTo(a.StatScore);
        if (byStats != 0)
            return byStats;

        var byMelds = b.FullScore.CompareTo(a.FullScore);
        return byMelds != 0 ? byMelds : a.ItemId.CompareTo(b.ItemId);
    });
}
