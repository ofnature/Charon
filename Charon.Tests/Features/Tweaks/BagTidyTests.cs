using System;
using System.Collections.Generic;
using Charon.Features.Tweaks;
using Xunit;

namespace Charon.Tests.Features.Tweaks;

public class BagTidyTests
{
    private const int Bag1 = 0, Bag2 = 1;

    private static BagSlot S(int container, int slot, uint item, int qty, int stack = 999, bool hq = false) =>
        new(container, slot, item, hq, qty, stack);

    [Fact]
    public void TheLastPartStack_GoesIntoTheFirst()
    {
        var move = BagMerge.Next([S(Bag2, 3, 10, 5), S(Bag1, 7, 10, 20), S(Bag1, 2, 99, 1)])!.Value;
        Assert.Equal((Bag1, 7), (move.To.Container, move.To.Slot));
        Assert.Equal((Bag2, 3), (move.From.Container, move.From.Slot));
        Assert.Equal(5, move.Quantity);
        Assert.True(move.WholeStack);
    }

    [Fact]
    public void OnlyWhatFits_Moves()
    {
        var move = BagMerge.Next([S(Bag1, 0, 10, 990), S(Bag1, 1, 10, 50)])!.Value;
        Assert.Equal(9, move.Quantity);
        Assert.False(move.WholeStack);
    }

    [Fact]
    public void HqAndNqNeverMerge() =>
        Assert.Null(BagMerge.Next([S(Bag1, 0, 10, 5), S(Bag1, 1, 10, 5, hq: true)]));

    [Fact]
    public void FullStacksAndUnstackables_AreLeftAlone() =>
        Assert.Null(BagMerge.Next([S(Bag1, 0, 10, 999), S(Bag1, 1, 10, 5), S(Bag1, 2, 20, 1, stack: 1), S(Bag1, 3, 20, 1, stack: 1)]));

    [Fact]
    public void ASkippedSlot_IsNotPlannedAgain()
    {
        var skip = new HashSet<(int, int)> { (Bag1, 1) };
        Assert.Null(BagMerge.Next([S(Bag1, 0, 10, 5), S(Bag1, 1, 10, 5)], skip));
    }

    [Fact]
    public void SlotsToFree_CountsWhatTheTotalDoesNotNeed()
    {
        // 3 part-stacks of 400 = 1,200 units = 2 stacks of 999: one slot freed.
        Assert.Equal(1, BagMerge.SlotsToFree([S(Bag1, 0, 10, 400), S(Bag1, 1, 10, 400), S(Bag2, 0, 10, 400)]));
        Assert.Equal(0, BagMerge.SlotsToFree([S(Bag1, 0, 10, 400)]));
    }

    [Fact]
    public void SortCommands_ClearTieBreakThenTheMainRuleLast_ThenExecute() =>
        Assert.Equal(
            ["/itemsort clear armoury", "/itemsort condition armoury id asc", "/itemsort condition armoury ilv des", "/itemsort execute armoury"],
            ItemSort.Commands(ItemSort.Armoury, "ilv", true));

    [Fact]
    public void ATabIsInOrder_OnlyWhenNoKeyGoesTheWrongWay()
    {
        Assert.True(ItemSort.InOrder([710, 710, 690, 1], descending: true));
        Assert.False(ItemSort.InOrder([690, 710], descending: true));
        Assert.True(ItemSort.InOrder([1, 5, 5, 9], descending: false));
        Assert.False(ItemSort.InOrder([9, 1], descending: false));
        Assert.True(ItemSort.InOrder([], descending: true));
        Assert.True(ItemSort.Checkable("ilv"));
        Assert.False(ItemSort.Checkable("category"));
    }

    [Fact]
    public void SortById_NeedsNoTieBreak() =>
        Assert.Equal(["/itemsort clear inventory", "/itemsort condition inventory id asc", "/itemsort execute inventory"],
            ItemSort.Commands(ItemSort.Inventory, "id", false));

    [Fact]
    public void AnUnknownWord_SendsNothing()
    {
        Assert.Empty(ItemSort.Commands("inventory; /quit", "id", false));
        Assert.Empty(ItemSort.Commands(ItemSort.Inventory, "tab", false));
    }

    [Fact]
    public void TheTidy_WaitsAfterLogin_ThenRunsEveryHalfHour()
    {
        var login = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
        Assert.False(BagTidySchedule.Due(login.AddSeconds(10), login, null));
        Assert.True(BagTidySchedule.Due(login.AddSeconds(20), login, null));
        Assert.False(BagTidySchedule.Due(login.AddMinutes(20), login, login.AddMinutes(1)));
        Assert.True(BagTidySchedule.Due(login.AddMinutes(31), login, login.AddMinutes(1)));
    }

    [Fact]
    public void AStrangersTrade_IsRefused_ButNeverOnAnUnreadName()
    {
        Assert.True(StrangerTrade.ShouldRefuse(true, "Some Stranger", false));
        Assert.False(StrangerTrade.ShouldRefuse(true, "Saar Ishere", true));
        Assert.False(StrangerTrade.ShouldRefuse(true, "", false));
        Assert.False(StrangerTrade.ShouldRefuse(false, "Some Stranger", false));
    }
}
