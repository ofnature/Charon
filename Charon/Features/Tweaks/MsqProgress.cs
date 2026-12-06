using System;
using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Tweaks;

/// <summary>One main scenario quest: the quests before it (main scenario ones only) and whether any one
/// of them is enough (the Quest sheet's PreviousQuestJoin 2) or all are needed (1).</summary>
public sealed record MsqQuest(uint Id, IReadOnlyList<uint> Previous, bool AnyPrevious);

/// <summary>How far through the main scenario a character is.</summary>
public readonly record struct MsqStanding(int Remaining, int Completed)
{
    /// <summary>Share done, rounded DOWN to a tenth so it never reads 100.0% with quests left.</summary>
    public double Percent => Remaining + Completed == 0
        ? 0
        : Math.Floor(Completed * 1000.0 / (Completed + Remaining)) / 10;

    /// <summary>What goes after the quest's name in the scenario guide: <c> (3 / 99.7%)</c>. Empty once
    /// the main scenario is done.</summary>
    public string Suffix => Remaining <= 0 ? string.Empty : $" ({Remaining} / {Percent:0.0}%)";
}

/// <summary>
/// Counts the main scenario quests still to do. The idea (a quest count and a percentage beside the
/// next quest) is XASlave's; the counting is Charon's own: walk back from the newest main scenario
/// quest through the quests it needs, stopping at completed ones. Where the story branches (starting
/// city, Grand Company) a quest needs ANY one of its predecessors, so the branches not taken are never
/// counted; with none of them done yet, the shortest is.
/// <para>Checked against the game data 2026-12-05: "A Rush of Cold Wind" (71012) has two quests after
/// it, so a character on it has 3 left, matching XASlave's "(3 / 99.7%)".</para>
/// </summary>
public static class MsqProgress
{
    public static MsqStanding Measure(IReadOnlyList<MsqQuest> quests, Func<uint, bool> isComplete)
    {
        var completed = quests.Count(q => isComplete(q.Id));
        var byId = quests.ToDictionary(q => q.Id);
        var referenced = quests.SelectMany(q => q.Previous).ToHashSet();
        var final = quests.Where(q => !referenced.Contains(q.Id)).OrderByDescending(q => q.Id).FirstOrDefault();
        if (final == null)
            return new MsqStanding(0, completed);

        var memo = new Dictionary<uint, HashSet<uint>>();
        return new MsqStanding(Required(final.Id).Count, completed);

        HashSet<uint> Required(uint id)
        {
            if (memo.TryGetValue(id, out var known))
                return known;

            var set = new HashSet<uint>();
            memo[id] = set; // a cycle in the data reads as nothing more to do, never as a hang
            if (isComplete(id) || !byId.TryGetValue(id, out var quest))
                return set;

            set.Add(id);
            var previous = quest.Previous.Where(byId.ContainsKey).ToList();
            if (previous.Count == 0)
                return set;

            if (quest.AnyPrevious)
            {
                if (previous.Any(isComplete))
                    return set;
                set.UnionWith(previous.Select(Required).OrderBy(s => s.Count).First());
            }
            else
            {
                foreach (var before in previous)
                    set.UnionWith(Required(before));
            }

            return set;
        }
    }
}
