using System.Collections.Generic;
using System.Linq;
using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class MsqProgressTests
{
    private static MsqQuest Q(uint id, bool any = false, params uint[] previous) => new(id, previous, any);

    private static MsqStanding Measure(IReadOnlyList<MsqQuest> quests, params uint[] done) =>
        MsqProgress.Measure(quests, done.ToHashSet().Contains);

    [Fact]
    public void AChain_CountsTheCurrentQuestAndEverythingAfterIt()
    {
        var quests = new[] { Q(1), Q(2, false, 1), Q(3, false, 2), Q(4, false, 3) };
        Assert.Equal(new MsqStanding(3, 1), Measure(quests, 1));
    }

    /// <summary>The starting cities: three openings, any one of which leads on.</summary>
    [Fact]
    public void TheBranchesNotTaken_AreNeverCounted()
    {
        var quests = new[] { Q(10), Q(20), Q(30), Q(40, true, 10, 20, 30), Q(50, false, 40) };
        Assert.Equal(new MsqStanding(2, 1), Measure(quests, 20));
    }

    [Fact]
    public void WithNoBranchStarted_TheShortestIsCounted()
    {
        var quests = new[]
        {
            Q(1), Q(2, false, 1), Q(3, false, 2), // a branch of three
            Q(7), // a branch of one
            Q(8, true, 3, 7),
        };
        Assert.Equal(2, Measure(quests).Remaining);
    }

    [Fact]
    public void AQuestNeedingAllOfItsPredecessors_WaitsForEach()
    {
        var quests = new[] { Q(1), Q(2), Q(3, false, 1, 2) };
        Assert.Equal(new MsqStanding(2, 1), Measure(quests, 1));
    }

    [Fact]
    public void ASharedEarlierQuest_IsCountedOnce()
    {
        var quests = new[] { Q(1), Q(2, false, 1), Q(3, false, 1), Q(4, false, 2, 3) };
        Assert.Equal(4, Measure(quests).Remaining);
    }

    [Fact]
    public void TheNewestQuestIsTheGoal_NotAnOlderDeadEnd()
    {
        // 5 leads nowhere but is older than 9, the real end.
        var quests = new[] { Q(1), Q(5, false, 1), Q(9, false, 1) };
        Assert.Equal(1, Measure(quests, 1).Remaining);
    }

    [Fact]
    public void AllDone_HasNoSuffix()
    {
        var quests = new[] { Q(1), Q(2, false, 1) };
        var standing = Measure(quests, 1, 2);
        Assert.Equal(0, standing.Remaining);
        Assert.Equal(string.Empty, standing.Suffix);
    }

    [Fact]
    public void TheSuffix_MatchesThePlayersScreenshot() =>
        Assert.Equal(" (3 / 99.7%)", new MsqStanding(3, 997).Suffix);

    [Fact]
    public void ThePercentage_NeverRoundsUpTo100WithQuestsLeft() =>
        Assert.Equal(" (1 / 99.9%)", new MsqStanding(1, 9999).Suffix);

    [Fact]
    public void ACycleInTheData_DoesNotHang()
    {
        var quests = new[] { Q(1, false, 3), Q(2, false, 1), Q(3, false, 2), Q(4, false, 3) };
        Assert.True(Measure(quests).Remaining >= 1);
    }
}
