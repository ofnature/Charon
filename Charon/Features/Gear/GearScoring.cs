using System;
using System.Collections.Generic;

namespace Charon.Features.Gear;

/// <summary>Which kind of job is being geared — each one wants different stats.</summary>
public enum JobFamily
{
    Combat,

    /// <summary>Disciples of the Hand (CRP … CUL).</summary>
    Crafter,

    /// <summary>Disciples of the Land (MIN, BTN, FSH).</summary>
    Gatherer,
}

/// <summary>The facts about a job that scoring needs, read from the ClassJob sheet by the adapter.</summary>
public readonly record struct JobProfile(JobFamily Family, uint PrimaryStat, byte Role);

/// <summary>
/// How good a piece's stats are for a job, and whether its stats are for that job at all. Pure.
///
/// COMBAT weights are the equipper's long-standing ones: main stat ×10, crit/det/DH ×3, the
/// role stats (tenacity for tanks, piety for healers) only where they mean something, speed and
/// vitality ×1.
///
/// CRAFTER and GATHERER weights follow the 7.5x guides (Icy Veins, 2026-06): for crafters CP is
/// worth the most per point ("CP continues to be king"), then Craftsmanship, then Control; for
/// gatherers Gathering leads while levelling (it is the success-rate gate), then GP, then
/// Perception. The exact multipliers are a judgement — the guides give an ORDER, not numbers —
/// and they only ever separate pieces of the SAME item level (see <see cref="GearSelector"/>).
/// </summary>
public static class GearScoring
{
    // BaseParam row ids (verified against the sheet).
    public const uint Strength = 1;
    public const uint Dexterity = 2;
    public const uint Vitality = 3;
    public const uint Intelligence = 4;
    public const uint Mind = 5;
    public const uint Piety = 6;
    public const uint GatheringPoints = 10;
    public const uint CraftingPoints = 11;
    public const uint Tenacity = 19;
    public const uint DirectHit = 22;
    public const uint CriticalHit = 27;
    public const uint Determination = 44;
    public const uint SkillSpeed = 45;
    public const uint SpellSpeed = 46;
    public const uint MainAttribute = 55;
    public const uint SecondaryAttribute = 56;
    public const uint Craftsmanship = 70;
    public const uint Control = 71;
    public const uint Gathering = 72;
    public const uint Perception = 73;

    // ClassJob.Role values (verified).
    public const byte RoleTank = 1;
    public const byte RoleHealer = 4;

    /// <summary>ClassJobCategory rows a job belongs to (verified with Lumina, 2026-12-09: CRP-CUL = 33, MIN/BTN/FSH = 32).</summary>
    public const uint DiscipleOfTheHand = 33;
    public const uint DiscipleOfTheLand = 32;

    private static readonly HashSet<uint> CrafterStats = [Craftsmanship, Control, CraftingPoints];
    private static readonly HashSet<uint> GathererStats = [Gathering, Perception, GatheringPoints];

    public static JobFamily FamilyOf(uint classJobCategory) => classJobCategory switch
    {
        DiscipleOfTheHand => JobFamily.Crafter,
        DiscipleOfTheLand => JobFamily.Gatherer,
        _ => JobFamily.Combat,
    };

    /// <summary>What one point of <paramref name="param"/> is worth to this job. 0 = useless to it.</summary>
    public static int Weight(uint param, JobProfile job) => job.Family switch
    {
        JobFamily.Crafter => param switch
        {
            CraftingPoints => 15,
            Craftsmanship => 5,
            Control => 4,
            _ => 0,
        },
        JobFamily.Gatherer => param switch
        {
            Gathering => 5,
            GatheringPoints => 8,
            Perception => 3,
            _ => 0,
        },
        _ => param switch
        {
            _ when param == job.PrimaryStat && param != 0 => 10,
            MainAttribute => 10,
            CriticalHit or Determination or DirectHit => 3,
            SecondaryAttribute => 3,
            Tenacity when job.Role == RoleTank => 3,
            Piety when job.Role == RoleHealer => 2,
            SkillSpeed or SpellSpeed => 1,
            Vitality => 1,
            _ => 0,
        },
    };

    /// <summary>The weighted sum of a piece's stats for this job.</summary>
    public static int Score(IEnumerable<KeyValuePair<uint, int>> stats, JobProfile job)
    {
        var score = 0;
        foreach (var (param, value) in stats)
            score += value * Weight(param, job);
        return score;
    }

    /// <summary>
    /// Whether a piece's stats belong to this job's family. <paramref name="carried"/> is every
    /// BaseParam the item carries with a non-zero value.
    ///
    /// Combat: anything without a crafting/gathering stat (those never appear on combat gear, so a
    /// real combat piece can never be rejected). Crafter/gatherer: it must carry one of the
    /// family's own stats — a combat ring or a gatherer's earring is dead weight on a crafter —
    /// except a piece with no stats at all, which can still fill an empty slot.
    /// </summary>
    public static bool StatsFit(IReadOnlyCollection<uint> carried, JobFamily family)
    {
        switch (family)
        {
            case JobFamily.Crafter:
                return carried.Count == 0 || Overlaps(carried, CrafterStats);
            case JobFamily.Gatherer:
                return carried.Count == 0 || Overlaps(carried, GathererStats);
            default:
                return !Overlaps(carried, CrafterStats) && !Overlaps(carried, GathererStats);
        }
    }

    private static bool Overlaps(IReadOnlyCollection<uint> carried, HashSet<uint> set)
    {
        foreach (var param in carried)
        {
            if (set.Contains(param))
                return true;
        }

        return false;
    }
}

/// <summary>
/// The most of one stat a piece may carry, base + HQ bonus + materia together. Pure.
///
/// <c>cap = round(ItemLevel[stat] × BaseParam.&lt;Slot&gt;Percent / 1000)</c>, rounding half UP —
/// the formula Daedalus's meld optimizer validated against live pieces (rounding down is off by
/// one). The full formula divides by <c>BaseParam.MeldParam[…] × 10</c>, which is 100 for every
/// stat Charon scores, so 1000 is exact here. Checked against the 7.51 crafter set: ItemLevel 750
/// CP 400 × earring 250 / 1000 = 100, and the published set melds exactly to it.
/// </summary>
public static class StatCap
{
    /// <summary>0 = unknown (no cap is applied).</summary>
    public static int Cap(int itemLevelAllowance, int slotPercent)
    {
        if (itemLevelAllowance <= 0 || slotPercent <= 0)
            return 0;

        return (int)Math.Floor(itemLevelAllowance * (long)slotPercent / 1000.0 + 0.5);
    }

    /// <summary>Base + HQ bonus (when HQ) + materia, held to the cap (0 = no cap).</summary>
    public static int Total(int baseValue, int hqBonus, bool hq, IEnumerable<int> materia, int cap)
    {
        var total = baseValue + (hq ? hqBonus : 0);
        foreach (var meld in materia)
            total += meld;
        return cap > 0 && total > cap ? cap : total;
    }
}
