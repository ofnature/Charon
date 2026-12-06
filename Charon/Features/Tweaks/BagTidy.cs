using System;
using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Tweaks;

/// <summary>One occupied slot of the main bags. <see cref="Container"/> is the game's InventoryType
/// value; <see cref="StackSize"/> comes from the Item sheet (0 or 1 = does not stack).</summary>
public readonly record struct BagSlot(int Container, int Slot, uint ItemId, bool Hq, int Quantity, int StackSize)
{
    public bool IsPartial => StackSize > 1 && Quantity > 0 && Quantity < StackSize;
    public int Room => Math.Max(0, StackSize - Quantity);
}

public readonly record struct MergeMove(BagSlot From, BagSlot To, int Quantity)
{
    /// <summary>The whole stack fits: a plain slot move merges it (the FC chest's proven path).</summary>
    public bool WholeStack => Quantity == From.Quantity;
}

/// <summary>
/// Merging part-stacks in the main bags: the same item (and quality - an HQ stack never takes NQ) split
/// over several slots is gathered into the first of them, one move at a time, re-planned from the live bags
/// after every move. The idea is XASlave's Auto Merge (AGPL: behaviour only).
/// </summary>
public static class BagMerge
{
    /// <summary>The next move: the LAST part-stack of an item into the FIRST one with room, or null when
    /// nothing is left to merge. Bag order is container then slot.</summary>
    public static MergeMove? Next(IEnumerable<BagSlot> slots, ISet<(int Container, int Slot)>? skip = null)
    {
        foreach (var group in Groups(slots))
        {
            var partials = group.Where(s => skip == null || !skip.Contains((s.Container, s.Slot))).ToList();
            if (partials.Count < 2)
                continue;
            var to = partials[0];
            var from = partials[^1];
            return new MergeMove(from, to, Math.Min(from.Quantity, to.Room));
        }

        return null;
    }

    /// <summary>How many slots merging would free at most (part-stacks beyond what the total needs).</summary>
    public static int SlotsToFree(IEnumerable<BagSlot> slots) =>
        Groups(slots).Sum(g =>
        {
            var total = g.Sum(s => s.Quantity);
            var needed = (total + g[0].StackSize - 1) / g[0].StackSize;
            return g.Count - needed;
        });

    private static IEnumerable<List<BagSlot>> Groups(IEnumerable<BagSlot> slots) =>
        slots.Where(s => s.IsPartial)
            .OrderBy(s => s.Container).ThenBy(s => s.Slot)
            .GroupBy(s => (s.ItemId, s.Hq))
            .Select(g => g.ToList())
            .Where(g => g.Count >= 2);
}

/// <summary>
/// The game's own <c>/itemsort</c> command (TextCommand row 210, read from the game data on 2026-12-05):
/// <c>clear [category]</c>, <c>condition [category] [condition] [asc|des]</c> (each call adds a rule),
/// <c>execute [category]</c>. Only words from the command's own lists are ever put in a command.
///
/// THE LAST CONDITION DECIDES. The game sorts in passes, one per rule, first rule first, each pass keeping the
/// order the previous one left among equals - so the rule added LAST is the main key and the earlier ones only
/// break its ties. Seen live 2026-12-06 in the order table (<c>ItemOrderModuleSorter</c>): 'condition armoury ilv
/// des' then 'condition armoury id asc' left 5 rules (id adds three: id, id, category), execute started at pass 1
/// and ran upward, and the armoury came out grouped by category with item level only a tie-break. The tie-break is
/// therefore sent FIRST and the chosen condition LAST.
/// </summary>
public static class ItemSort
{
    public const string Inventory = "inventory";
    public const string Armoury = "armoury";

    /// <summary>The conditions worth offering ("tab" is excluded: the command refuses it with others).</summary>
    public static readonly IReadOnlyList<string> Conditions =
    [
        "category", "id", "ilv", "lv", "stack", "hq", "spiritbond", "materia",
    ];

    private static readonly HashSet<string> Categories = [Inventory, Armoury];

    /// <summary>The conditions whose order Charon can read back from an item alone, to check a sort landed.</summary>
    public static bool Checkable(string condition) => condition is "ilv" or "lv" or "id";

    /// <summary>
    /// Whether a tab's items (in slot order, empty slots left out) are in order by the condition's key. A tab of
    /// fewer than two items is in order.
    /// </summary>
    public static bool InOrder(IReadOnlyList<uint> keys, bool descending)
    {
        for (var i = 1; i < keys.Count; i++)
        {
            if (descending ? keys[i] > keys[i - 1] : keys[i] < keys[i - 1])
                return false;
        }

        return true;
    }

    /// <summary>Clear, one condition per rule, then the tie-break by item id, then execute. Empty when a word
    /// is not one the command knows.</summary>
    public static IReadOnlyList<string> Commands(string category, string condition, bool descending)
    {
        if (!Categories.Contains(category) || !Conditions.Contains(condition))
            return [];
        var commands = new List<string> { $"/itemsort clear {category}" };
        if (condition != "id")
            commands.Add($"/itemsort condition {category} id asc");
        commands.Add($"/itemsort condition {category} {condition} {(descending ? "des" : "asc")}");
        commands.Add($"/itemsort execute {category}");
        return commands;
    }
}

/// <summary>When the automatic tidy is due: once a little after logging in, then every half hour.</summary>
public static class BagTidySchedule
{
    public static readonly TimeSpan AfterLogin = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(30);

    public static bool Due(DateTime nowUtc, DateTime loggedInUtc, DateTime? lastRunUtc) =>
        nowUtc - loggedInUtc >= AfterLogin && (lastRunUtc == null || nowUtc - lastRunUtc.Value >= Every);
}

/// <summary>Refusing a trade from someone who is not a trusted fleet toon. An unread name is never a
/// stranger: nothing is refused on a guess.</summary>
public static class StrangerTrade
{
    public static bool ShouldRefuse(bool enabled, string partnerName, bool trusted) =>
        enabled && partnerName.Length > 0 && !trusted;
}
