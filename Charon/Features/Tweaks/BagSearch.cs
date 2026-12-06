using System;
using System.Collections.Generic;

namespace Charon.Features.Tweaks;

/// <summary>What one way of reading the bags says is in one slot of a grid: the item and its icon.</summary>
public readonly record struct SlotGuess(uint ItemId, uint IconId);

/// <summary>
/// Which way of reading the bags matches what a bag grid on screen is showing. The game draws the bags in
/// the player's own order (ClientStructs <c>ItemOrderModule.InventorySorter</c>), not in container order,
/// and which way round that table runs is not documented - so each candidate reading (a page of the
/// containers, read straight or through the order table either way) is compared with the icons the grid
/// actually shows, and only a reading that agrees on every slot is used. Two readings that both agree but
/// name different items for the same slot are ambiguous, and then nothing is dimmed: a wrong reading
/// would dim the very item being searched for.
/// </summary>
public static class BagGridCalibration
{
    /// <summary>HQ icons are the NQ icon plus this.</summary>
    public const uint HqIconOffset = 1_000_000;

    /// <summary>
    /// The index of the candidate that matches <paramref name="shownIcons"/>, or null when none does,
    /// when the grid shows nothing to compare against, or when matching candidates disagree.
    /// </summary>
    public static int? Pick(IReadOnlyList<uint> shownIcons, IReadOnlyList<IReadOnlyList<SlotGuess>> candidates)
    {
        var shownFilled = 0;
        foreach (var icon in shownIcons)
        {
            if (icon != 0)
                shownFilled++;
        }

        if (shownFilled == 0)
            return null;

        int? picked = null;
        for (var c = 0; c < candidates.Count; c++)
        {
            if (!Agrees(shownIcons, candidates[c]))
                continue;

            if (picked == null)
            {
                picked = c;
                continue;
            }

            if (!SameItems(candidates[picked.Value], candidates[c], shownIcons.Count))
                return null;
        }

        return picked;
    }

    /// <summary>Slots shown filled and empty must both agree; icons compare without the HQ offset.</summary>
    public static bool Agrees(IReadOnlyList<uint> shownIcons, IReadOnlyList<SlotGuess> guess)
    {
        if (guess.Count < shownIcons.Count)
            return false;

        for (var i = 0; i < shownIcons.Count; i++)
        {
            var shown = shownIcons[i] % HqIconOffset;
            var predicted = guess[i].ItemId == 0 ? 0 : guess[i].IconId % HqIconOffset;
            if (shown != predicted)
                return false;
        }

        return true;
    }

    private static bool SameItems(IReadOnlyList<SlotGuess> a, IReadOnlyList<SlotGuess> b, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (a[i].ItemId != b[i].ItemId)
                return false;
        }

        return true;
    }
}

/// <summary>The query side of the bag search: what counts as a match.</summary>
public static class BagSearchQuery
{
    /// <summary>Case-insensitive substring of the item's name; a blank query matches nothing (no filter).</summary>
    public static bool Matches(string itemName, string query) =>
        !string.IsNullOrWhiteSpace(query) && itemName.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase);
}
