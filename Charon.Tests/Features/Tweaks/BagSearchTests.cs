using System.Collections.Generic;
using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class BagSearchTests
{
    private static List<SlotGuess> Guess(params (uint Item, uint Icon)[] slots)
    {
        var list = new List<SlotGuess>();
        foreach (var (item, icon) in slots)
            list.Add(new SlotGuess(item, icon));
        return list;
    }

    [Fact]
    public void TheReadingThatShowsTheSameIcons_IsPicked()
    {
        uint[] shown = [20001, 0, 20003];
        var candidates = new List<IReadOnlyList<SlotGuess>>
        {
            Guess((5, 20005), (0, 0), (3, 20003)),
            Guess((1, 20001), (0, 0), (3, 20003)),
        };

        Assert.Equal(1, BagGridCalibration.Pick(shown, candidates));
    }

    [Fact]
    public void HqIcons_MatchTheirItem()
    {
        uint[] shown = [1_020_001];
        Assert.Equal(0, BagGridCalibration.Pick(shown, [Guess((1, 20001))]));
    }

    [Fact]
    public void AnEmptySlotOnScreen_MustBeEmptyInTheReading()
    {
        uint[] shown = [20001, 0];
        Assert.Null(BagGridCalibration.Pick(shown, [Guess((1, 20001), (2, 20002))]));
    }

    [Fact]
    public void AnEmptyGrid_IsNeverCalibrated() =>
        Assert.Null(BagGridCalibration.Pick([0, 0], [Guess((0, 0), (0, 0))]));

    [Fact]
    public void TwoReadingsThatAgreeOnScreenButNameDifferentItems_AreAmbiguous()
    {
        // Two items with one icon (dyes, materia of one grade) can make two readings look alike.
        uint[] shown = [20001, 20001];
        var candidates = new List<IReadOnlyList<SlotGuess>>
        {
            Guess((1, 20001), (2, 20001)),
            Guess((2, 20001), (1, 20001)),
        };

        Assert.Null(BagGridCalibration.Pick(shown, candidates));
    }

    [Fact]
    public void TwoReadingsThatNameTheSameItems_AreTheSameAnswer()
    {
        uint[] shown = [20001];
        Assert.Equal(0, BagGridCalibration.Pick(shown, [Guess((1, 20001)), Guess((1, 20001))]));
    }

    [Fact]
    public void AReadingShorterThanTheGrid_NeverAgrees() =>
        Assert.False(BagGridCalibration.Agrees([20001, 0], Guess((1, 20001))));

    [Fact]
    public void TheQuery_IsACaseInsensitiveSubstring()
    {
        Assert.True(BagSearchQuery.Matches("Grade 8 Tincture of Strength", "tincture"));
        Assert.False(BagSearchQuery.Matches("Duck Bones", "tincture"));
    }

    [Fact]
    public void ABlankQuery_MatchesNothing() => Assert.False(BagSearchQuery.Matches("Duck Bones", "  "));
}
