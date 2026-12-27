using System;
using System.Collections.Generic;
using System.Linq;
using Charon.Features.Gear;
using Charon.Features.Gear.Meld;
using Xunit;

namespace Charon.Tests.Features.Gear.Meld;

public class OvermeldOddsTests
{
    [Fact]
    public void AGuaranteedSocketAlwaysTakes()
    {
        Assert.Equal(100, OvermeldOdds.Percent(12, -1, false));
        Assert.Equal(1, OvermeldOdds.SureCount(100));
        Assert.Equal(1.0, OvermeldOdds.Expected(100));
    }

    [Fact]
    public void GradeTwelve_FitsOnlyTheFirstOvermeld()
    {
        Assert.Equal(12, OvermeldOdds.Percent(12, 0, false));
        Assert.Equal(17, OvermeldOdds.Percent(12, 0, true));
        Assert.Equal(0, OvermeldOdds.Percent(12, 1, false));
        Assert.Equal(0, OvermeldOdds.Percent(12, 3, true));
    }

    [Fact]
    public void GradeEleven_FitsEveryOvermeld_LessLikelyEachTime()
    {
        Assert.Equal(new[] { 12, 6, 3, 2 }, Enumerable.Range(0, 4).Select(i => OvermeldOdds.Percent(11, i, false)));
        Assert.Equal(new[] { 17, 10, 7, 5 }, Enumerable.Range(0, 4).Select(i => OvermeldOdds.Percent(11, i, true)));
    }

    [Fact]
    public void LowGrades_AreTheGamesSheet()
    {
        // MateriaJoinRate row 0 (grade I), read with Lumina 2026-12-20.
        Assert.Equal(new[] { 80, 40, 20, 10 }, Enumerable.Range(0, 4).Select(i => OvermeldOdds.Percent(1, i, false)));
        Assert.Equal(new[] { 90, 48, 28, 16 }, Enumerable.Range(0, 4).Select(i => OvermeldOdds.Percent(1, i, true)));
    }

    [Fact]
    public void OffTheTable_IsZero()
    {
        Assert.Equal(0, OvermeldOdds.Percent(13, 0, false));
        Assert.Equal(0, OvermeldOdds.Percent(0, 0, false));
        Assert.Equal(0, OvermeldOdds.Percent(11, 4, false));
        Assert.Equal(int.MaxValue, OvermeldOdds.SureCount(0));
    }

    [Fact]
    public void Counts_ForATwelvePercentOvermeld()
    {
        Assert.Equal(100.0 / 12, OvermeldOdds.Expected(12), 6);
        Assert.Equal(19, OvermeldOdds.SureCount(12)); // 1 - 0.88^19 >= 0.9, 0.88^18 is not
    }
}

public class CraftMeldPlannerTests
{
    // Real grade I-XII values from the Materia sheet (2026-12-20).
    private static readonly int[] CraftValues = { 3, 4, 5, 6, 11, 16, 14, 21, 18, 27, 22, 33 };
    private static readonly int[] ControlValues = { 1, 2, 3, 4, 7, 10, 9, 13, 12, 18, 15, 23 };
    private static readonly int[] PointValues = { 1, 2, 3, 4, 6, 8, 7, 9, 8, 10, 9, 11 };
    private static readonly int[] GatherValues = { 3, 4, 5, 6, 10, 15, 12, 20, 14, 25, 20, 36 };

    private static MateriaGrades Grades(int[] values, int twelveNeeds = 1) =>
        new(values, Enumerable.Range(1, 12).Select(g => g == 12 ? twelveNeeds : 1).ToArray());

    private static Dictionary<uint, MateriaGrades> CrafterGrades(int twelveNeeds = 1) => new()
    {
        [GearStatIds.Craftsmanship] = Grades(CraftValues, twelveNeeds),
        [GearStatIds.Control] = Grades(ControlValues, twelveNeeds),
        [GearStatIds.Cp] = Grades(PointValues, twelveNeeds),
    };

    private static Dictionary<uint, MateriaGrades> GathererGrades() => new()
    {
        [GearStatIds.Gathering] = Grades(GatherValues),
        [GearStatIds.Perception] = Grades(GatherValues),
        [GearStatIds.Gp] = Grades(PointValues),
    };

    private static GearPiece Piece(int guaranteed, bool overmelds = false, bool hq = false, int ilvl = 710,
        Dictionary<uint, int>? caps = null, List<MateriaMeld>? melds = null, GearSlotId slot = GearSlotId.Body) =>
        new(slot, 1, $"Test {slot}", ilvl, new Dictionary<uint, int>(), melds ?? new List<MateriaMeld>(),
            guaranteed, overmelds, caps ?? new Dictionary<uint, int>(), Hq: hq);

    private static GearSnapshot Snapshot(JobFamily family, IReadOnlyDictionary<uint, MateriaGrades> grades,
        IReadOnlyDictionary<uint, int>? live, params GearPiece[] pieces) =>
        new(pieces, 0, family == JobFamily.Crafter ? 8u : 16u, DateTime.UtcNow, 100, live, family, grades, "TST");

    [Fact]
    public void GathererDefaults_AreTheBreakpoints()
    {
        Assert.Equal(new MeldTargets(0, 0, 0, 5886, 5090, 1000), MeldTargets.Defaults);
    }

    [Fact]
    public void AStatShortOfItsGoal_TakesTheSockets()
    {
        var live = new Dictionary<uint, int> { [GearStatIds.Gathering] = 5810, [GearStatIds.Perception] = 5200, [GearStatIds.Gp] = 1100 };
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Gatherer, GathererGrades(), live, Piece(2)),
            new MeldTargets(0, 0, 0, 5886, 5090, 1000));

        Assert.All(plan.Pieces.Single().Sockets, socket => Assert.Equal(GearStatIds.Gathering, socket.StatId));
        Assert.Equal(5882, plan.Stats.Single(l => l.StatId == GearStatIds.Gathering).Planned); // 5810 + 36 + 36
    }

    [Fact]
    public void OnceAGoalIsMet_TheRestGoesByWorth()
    {
        // Gathering needs exactly one XII to reach its goal; Perception and GP are already past theirs.
        var live = new Dictionary<uint, int> { [GearStatIds.Gathering] = 5850, [GearStatIds.Perception] = 6000, [GearStatIds.Gp] = 1100 };
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Gatherer, GathererGrades(), live, Piece(2)),
            new MeldTargets(0, 0, 0, 5886, 5090, 1000));

        var sockets = plan.Pieces.Single().Sockets;
        Assert.Equal(GearStatIds.Gathering, sockets[0].StatId);
        // With every goal met: Gathering 36 x 5 = 180 is still worth the most per socket.
        Assert.Equal(GearStatIds.Gathering, sockets[1].StatId);
        Assert.True(plan.Stats.All(l => l.Reached));
    }

    [Fact]
    public void APiecesCap_IsRespected()
    {
        var caps = new Dictionary<uint, int> { [GearStatIds.Gathering] = 40, [GearStatIds.Perception] = 400, [GearStatIds.Gp] = 400 };
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Gatherer, GathererGrades(), null, Piece(2, caps: caps)),
            new MeldTargets(0, 0, 0, 0, 0, 0));

        var sockets = plan.Pieces.Single().Sockets;
        Assert.Equal(GearStatIds.Gathering, sockets[0].StatId);
        Assert.NotEqual(GearStatIds.Gathering, sockets[1].StatId); // only 4 more Gathering would fit
        Assert.Equal(36, plan.Stats.Single(l => l.StatId == GearStatIds.Gathering).Planned);
    }

    [Fact]
    public void Overmelds_TakeTwelveFirst_ThenEleven_WithTheirOdds()
    {
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), null, Piece(2, overmelds: true)),
            new MeldTargets(0, 0, 0, 0, 0, 0));

        var sockets = plan.Pieces.Single().Sockets;
        Assert.Equal(5, sockets.Count);
        Assert.Equal(new[] { 12, 12, 12, 11, 11 }, sockets.Select(s => s.Grade));
        Assert.Equal(new[] { 100, 100, 12, 6, 3 }, sockets.Select(s => s.Percent));
    }

    [Fact]
    public void HqGear_HasBetterOdds()
    {
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), null, Piece(1, overmelds: true, hq: true)),
            new MeldTargets(0, 0, 0, 0, 0, 0));

        Assert.Equal(new[] { 100, 17, 10, 7, 5 }, plan.Pieces.Single().Sockets.Select(s => s.Percent));
    }

    [Fact]
    public void WithOvermeldsOff_OnlyGuaranteedSocketsArePlanned()
    {
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), null, Piece(2, overmelds: true)),
            new MeldTargets(0, 0, 0, 0, 0, 0), overmelds: false);

        Assert.Equal(2, plan.Pieces.Single().Sockets.Count);
    }

    [Fact]
    public void TooLowAnItemLevel_ForGradeTwelve_GetsTheNextBest_WhichIsTen()
    {
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(twelveNeeds: 700), null, Piece(1, ilvl: 690)),
            new MeldTargets(100, 0, 0, 0, 0, 0));

        var socket = plan.Pieces.Single().Sockets.Single();
        Assert.Equal(GearStatIds.Craftsmanship, socket.StatId);
        Assert.Equal(10, socket.Grade); // X (+27) is worth more than XI (+22) in a guaranteed socket
        Assert.Equal(27, socket.Value);
    }

    [Fact]
    public void MateriaAlreadyInPlace_IsKept_AndNothingIsToBuy()
    {
        var melds = new List<MateriaMeld>
        {
            new(GearStatIds.Control, 23, 12, false),
            new(GearStatIds.Craftsmanship, 33, 12, false),
        };
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), null, Piece(2, melds: melds)),
            new MeldTargets(33, 23, 0, 0, 0, 0));

        var piece = plan.Pieces.Single();
        Assert.False(piece.Changed);
        Assert.Equal(2, piece.Keep);
        Assert.Empty(plan.Materia);
        Assert.Contains("already match", plan.Summary);
    }

    [Fact]
    public void TheWrongMateria_HasToBeRetrieved()
    {
        var melds = new List<MateriaMeld> { new(GearStatIds.Cp, 11, 12, false) };
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), null, Piece(1, melds: melds)),
            new MeldTargets(500, 0, 0, 0, 0, 0));

        var piece = plan.Pieces.Single();
        Assert.Equal(GearStatIds.Craftsmanship, piece.Sockets.Single().StatId);
        Assert.Equal(0, piece.Keep);
        Assert.True(piece.NeedsRetrieval);
    }

    [Fact]
    public void TheShoppingList_CountsOvermeldsByTheirOdds()
    {
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), null, Piece(1, overmelds: true)),
            new MeldTargets(0, 0, 0, 0, 0, 0), overmelds: true);

        // Socket 1 guaranteed (1 materia), socket 2 XII at 12%, sockets 3-5 XI at 6/3/2%.
        var twelves = plan.Materia.Where(m => m.Grade == 12).ToList();
        var expected = twelves.Sum(m => m.Expected);
        Assert.Equal(1 + 100.0 / 12, expected, 6);
        Assert.Equal(1 + 19, twelves.Sum(m => m.Sure));
    }

    [Fact]
    public void TheCharactersOwnShare_ComesFromLiveStats()
    {
        var piece = Piece(0) with { BaseStats = new Dictionary<uint, int> { [GearStatIds.Cp] = 100 } };
        var live = new Dictionary<uint, int> { [GearStatIds.Cp] = 280, [GearStatIds.Craftsmanship] = 1, [GearStatIds.Control] = 1 };
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), live, piece), MeldTargets.Defaults);

        Assert.False(plan.GearOnly);
        var cp = plan.Stats.Single(l => l.StatId == GearStatIds.Cp);
        Assert.Equal(280, cp.Now);
        Assert.Equal(280, cp.Planned); // 180 of the character's own + 100 from gear, nothing to meld
    }

    [Fact]
    public void WithoutLiveStats_ItSaysTheFiguresAreGearOnly()
    {
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), null, Piece(1)), MeldTargets.Defaults);

        Assert.True(plan.GearOnly);
    }

    [Fact]
    public void NoGoals_CrafterSocketsGoToTheMostWorth()
    {
        // CP XII 11 x 15 = 165 ties Craftsmanship XII 33 x 5 = 165; Control 23 x 4 = 92 never wins.
        var plan = CraftMeldPlanner.Plan(Snapshot(JobFamily.Crafter, CrafterGrades(), null, Piece(2)), MeldTargets.Defaults);

        Assert.DoesNotContain(plan.Pieces.Single().Sockets, s => s.StatId == GearStatIds.Control);
        Assert.Contains("no goals set", plan.Summary);
    }
}
