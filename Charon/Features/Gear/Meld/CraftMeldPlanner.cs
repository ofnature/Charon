using System;
using System.Collections.Generic;
using System.Linq;

namespace Charon.Features.Gear.Meld;

/// <summary>
/// Stat goals for crafters and gatherers, as CHARACTER totals (what the Character window shows). 0 =
/// no goal for that stat. The gatherer defaults are the 7.4–7.58 breakpoints (Gathering 5886 is the
/// top of 5400 / 5643 / 5886, Perception 5090, GP 1000); a crafter's goal depends on the recipe, so
/// crafters have none by default and their melds go by worth (CP, then Craftsmanship, then Control).
/// </summary>
public sealed record MeldTargets(int Craftsmanship, int Control, int Cp, int Gathering, int Perception, int Gp)
{
    public static readonly MeldTargets Defaults = new(0, 0, 0, 5886, 5090, 1000);

    public int For(uint stat) => stat switch
    {
        GearStatIds.Craftsmanship => Craftsmanship,
        GearStatIds.Control => Control,
        GearStatIds.Cp => Cp,
        GearStatIds.Gathering => Gathering,
        GearStatIds.Perception => Perception,
        GearStatIds.Gp => Gp,
        _ => 0,
    };
}

/// <summary>One socket of a planned piece.</summary>
/// <param name="Index">Socket position, 0-based.</param>
/// <param name="Percent">Chance it takes: 100 for a guaranteed socket.</param>
/// <param name="Effective">What it adds after the piece's cap.</param>
public sealed record PlannedSocket(int Index, uint StatId, int Grade, int Value, int Effective, int Percent)
{
    public bool Overmeld => Percent < 100;
}

/// <summary>A piece's planned sockets against what it holds now.</summary>
/// <param name="Keep">Sockets from the front that already hold the planned materia.</param>
public sealed record PiecePlan(GearSlotId Slot, string Name, bool Hq, IReadOnlyList<PlannedSocket> Sockets,
    IReadOnlyList<MateriaMeld> Current, int Keep)
{
    public bool Changed => Keep < Sockets.Count || Keep < Current.Count;

    /// <summary>The piece holds materia that is not in the plan: it has to be retrieved first.</summary>
    public bool NeedsRetrieval => Current.Count > Keep;
}

/// <summary>Materia to buy: one kind and grade, how many sockets take it, and how many that costs.</summary>
/// <param name="Expected">Materia used on average (guaranteed sockets count 1).</param>
/// <param name="Sure">Materia to have on hand to be 90% sure of each socket.</param>
public sealed record MateriaNeed(uint StatId, int Grade, int Sockets, double Expected, int Sure);

/// <summary>A stat now, after the plan, and its goal (0 = none).</summary>
public sealed record StatLine(uint StatId, int Now, int Planned, int Target)
{
    public bool Reached => Target <= 0 || Planned >= Target;
}

public sealed record CraftPlan(
    JobFamily Family,
    IReadOnlyList<StatLine> Stats,
    IReadOnlyList<PiecePlan> Pieces,
    IReadOnlyList<MateriaNeed> Materia,
    /// <summary>The character's live totals were not readable: every figure is gear only.</summary>
    bool GearOnly,
    string Summary);

/// <summary>
/// Plans materia for a crafter's or gatherer's equipped set. Pure. Advice only: Charon never melds.
///
/// Every socket an item can take is planned — the guaranteed ones and, on gear that allows
/// overmelding, the rest up to five, each with the best grade its item level and its overmeld
/// position allow (from grade V on, an even grade only fits the first overmeld; see
/// <see cref="OvermeldOdds"/>). Sockets are handed out one at a time to whichever stat gains the most:
/// first by how much of a stat's remaining gap to its goal the socket closes, then, once goals are met
/// or for stats without one, by <see cref="GearScoring.Weight"/>. A piece's cap is respected — a stat
/// with no room left on a piece gains nothing there — and a socket already holding the planned materia
/// is kept, so the advice changes as little as it can.
/// </summary>
public static class CraftMeldPlanner
{
    private static readonly uint[] CrafterStats = { GearStatIds.Craftsmanship, GearStatIds.Control, GearStatIds.Cp };
    private static readonly uint[] GathererStats = { GearStatIds.Gathering, GearStatIds.Perception, GearStatIds.Gp };

    public static IReadOnlyList<uint> StatsFor(JobFamily family) => family switch
    {
        JobFamily.Crafter => CrafterStats,
        JobFamily.Gatherer => GathererStats,
        _ => Array.Empty<uint>(),
    };

    private sealed class Option
    {
        public int Grade;
        public int Value;
        public int Percent;
    }

    private sealed class Socket
    {
        public int Piece;
        public int Index;
        public Option?[] Options = Array.Empty<Option?>();
        public int Chosen = -1;
        public int Effective;
    }

    /// <param name="overmelds">Plan the overmeld sockets too; off = guaranteed sockets only.</param>
    public static CraftPlan Plan(GearSnapshot snapshot, MeldTargets targets, bool overmelds = true)
    {
        var family = snapshot.Family;
        var stats = StatsFor(family);
        var job = new JobProfile(family, 0, 0);
        var pieces = snapshot.Pieces;
        var grades = snapshot.Grades ?? new Dictionary<uint, MateriaGrades>();

        // What each stat is worth without any materia: the base (and HQ) stats, each held to its cap.
        var baseGear = new Dictionary<uint, int>();
        var headroom = new int[pieces.Count][];
        for (var p = 0; p < pieces.Count; p++)
        {
            headroom[p] = new int[stats.Count];
            for (var s = 0; s < stats.Count; s++)
            {
                var stat = stats[s];
                var own = pieces[p].BaseStats.TryGetValue(stat, out var b) ? b : 0;
                var hasCap = pieces[p].Caps.TryGetValue(stat, out var cap) && cap > 0;
                if (hasCap && own > cap)
                    own = cap;
                headroom[p][s] = hasCap ? cap - own : int.MaxValue / 4;
                baseGear[stat] = baseGear.GetValueOrDefault(stat) + own;
            }
        }

        // The character's own share (base CP/GP, food …) = live total minus what the gear gives now.
        var currentGear = GearStatAggregator.Aggregate(snapshot).Totals;
        var gearOnly = false;
        var nonGear = new Dictionary<uint, int>();
        foreach (var stat in stats)
        {
            if (snapshot.LiveStats != null && snapshot.LiveStats.TryGetValue(stat, out var live) && live > 0)
                nonGear[stat] = Math.Max(0, live - currentGear.GetValueOrDefault(stat));
            else
            {
                nonGear[stat] = 0;
                gearOnly = true;
            }
        }

        // Every socket each piece can take, with the best grade per stat that fits there.
        var sockets = new List<Socket>();
        for (var p = 0; p < pieces.Count; p++)
        {
            var piece = pieces[p];
            var total = piece.AdvancedMeldingPermitted && overmelds ? OvermeldOdds.MaxSockets : piece.GuaranteedSockets;
            for (var i = 0; i < total; i++)
            {
                var overmeldIndex = i - piece.GuaranteedSockets;
                var socket = new Socket { Piece = p, Index = i, Options = new Option?[stats.Count] };
                for (var s = 0; s < stats.Count; s++)
                    socket.Options[s] = grades.TryGetValue(stats[s], out var table)
                        ? BestGrade(table, piece.Ilvl, overmeldIndex, piece.Hq)
                        : null;
                sockets.Add(socket);
            }
        }

        // Hand sockets out one at a time to the best (socket, stat) pair.
        var running = stats.ToDictionary(stat => stat, stat => nonGear[stat] + baseGear.GetValueOrDefault(stat));
        while (true)
        {
            Socket? best = null;
            var bestStat = -1;
            var bestScore = 0.0;
            var bestEffective = 0;
            foreach (var socket in sockets)
            {
                if (socket.Chosen >= 0)
                    continue;
                for (var s = 0; s < stats.Count; s++)
                {
                    if (socket.Options[s] is not { } option)
                        continue;
                    var effective = Math.Min(option.Value, Math.Max(0, headroom[socket.Piece][s]));
                    if (effective <= 0)
                        continue;

                    var stat = stats[s];
                    var target = targets.For(stat);
                    var gap = Math.Max(0, target - running[stat]);
                    var toward = Math.Min(effective, gap);
                    var score = (target > 0 ? (double)toward / target * 1_000_000 : 0)
                                + (effective - toward) * GearScoring.Weight(stat, job)
                                + option.Percent / 1000.0
                                + (Holds(pieces[socket.Piece], socket.Index, stat, option.Grade) ? 0.5 : 0);
                    if (score > bestScore)
                    {
                        best = socket;
                        bestStat = s;
                        bestScore = score;
                        bestEffective = effective;
                    }
                }
            }

            if (best == null)
                break;

            best.Chosen = bestStat;
            best.Effective = bestEffective;
            headroom[best.Piece][bestStat] -= best.Options[bestStat]!.Value;
            running[stats[bestStat]] += bestEffective;
        }

        var piecePlans = new List<PiecePlan>();
        for (var p = 0; p < pieces.Count; p++)
        {
            var planned = sockets
                .Where(socket => socket.Piece == p && socket.Chosen >= 0)
                .OrderBy(socket => socket.Index)
                .Select(socket =>
                {
                    var option = socket.Options[socket.Chosen]!;
                    return new PlannedSocket(socket.Index, stats[socket.Chosen], option.Grade, option.Value,
                        socket.Effective, option.Percent);
                })
                .ToList();

            // Only a run from the front counts: a socket past the last planned one stays empty.
            planned = planned.TakeWhile((socket, i) => socket.Index == i).ToList();
            planned = AlignGuaranteed(planned, pieces[p]);
            var current = pieces[p].Melds;
            var keep = 0;
            while (keep < planned.Count && keep < current.Count
                   && current[keep].StatId == planned[keep].StatId && current[keep].Grade == planned[keep].Grade)
                keep++;

            if (planned.Count > 0 || current.Count > 0)
                piecePlans.Add(new PiecePlan(pieces[p].Slot, pieces[p].Name, pieces[p].Hq, planned, current, keep));
        }

        var materia = piecePlans
            .SelectMany(plan => plan.Sockets.Skip(plan.Keep))
            .GroupBy(socket => (socket.StatId, socket.Grade))
            .Select(group => new MateriaNeed(group.Key.StatId, group.Key.Grade, group.Count(),
                group.Sum(socket => OvermeldOdds.Expected(socket.Percent)),
                group.Sum(socket => OvermeldOdds.SureCount(socket.Percent))))
            .OrderBy(need => Array.IndexOf(stats.ToArray(), need.StatId))
            .ThenByDescending(need => need.Grade)
            .ToList();

        var lines = stats
            .Select(stat => new StatLine(stat, nonGear[stat] + currentGear.GetValueOrDefault(stat), running[stat], targets.For(stat)))
            .ToList();

        return new CraftPlan(family, lines, piecePlans, materia, gearOnly, Summarise(lines, piecePlans));
    }

    /// <summary>The highest-value grade that fits this socket; on a tie the likelier one. Null = none fits.</summary>
    private static Option? BestGrade(MateriaGrades table, int itemLevel, int overmeldIndex, bool hq)
    {
        Option? best = null;
        for (var grade = 1; grade <= table.Values.Count; grade++)
        {
            if (!table.Fits(grade, itemLevel))
                continue;
            var percent = OvermeldOdds.Percent(grade, overmeldIndex, hq);
            if (percent <= 0)
                continue;
            var value = table.Value(grade);
            if (best == null || value > best.Value || (value == best.Value && percent > best.Percent))
                best = new Option { Grade = grade, Value = value, Percent = percent };
        }

        return best;
    }

    private static bool Holds(GearPiece piece, int index, uint stat, int grade) =>
        index < piece.Melds.Count && piece.Melds[index].StatId == stat && piece.Melds[index].Grade == grade;

    /// <summary>
    /// The guaranteed sockets all take the same grades, so their order is free: put the materia the
    /// piece already holds first, which keeps the most of it.
    /// </summary>
    private static List<PlannedSocket> AlignGuaranteed(List<PlannedSocket> planned, GearPiece piece)
    {
        var guaranteed = planned.Where(socket => socket.Percent >= 100 && socket.Index < piece.GuaranteedSockets).ToList();
        if (guaranteed.Count < 2)
            return planned;

        var pool = guaranteed.ToList();
        var ordered = new List<PlannedSocket>();
        for (var i = 0; i < guaranteed.Count; i++)
        {
            var match = i < piece.Melds.Count
                ? pool.FirstOrDefault(socket => socket.StatId == piece.Melds[i].StatId && socket.Grade == piece.Melds[i].Grade)
                : null;
            if (match == null)
                break;
            ordered.Add(match);
            pool.Remove(match);
        }

        ordered.AddRange(pool);
        var result = ordered.Select((socket, i) => socket with { Index = i }).ToList();
        result.AddRange(planned.Skip(guaranteed.Count));
        return result;
    }

    private static string Summarise(IReadOnlyList<StatLine> lines, IReadOnlyList<PiecePlan> pieces)
    {
        var withGoal = lines.Where(line => line.Target > 0).ToList();
        var changed = pieces.Count(piece => piece.Changed);
        var goals = withGoal.Count == 0
            ? "no goals set — melds go by worth"
            : withGoal.All(line => line.Reached)
                ? "every goal reached"
                : "short: " + string.Join(", ", withGoal.Where(line => !line.Reached)
                    .Select(line => $"{GearStatIds.Name(line.StatId)} {line.Target - line.Planned}"));
        return changed == 0 ? $"{goals}; the current melds already match the plan" : $"{goals}; {changed} piece(s) to meld";
    }
}
