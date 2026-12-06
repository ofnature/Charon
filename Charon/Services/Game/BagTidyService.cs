using System;
using System.Collections.Generic;
using System.Linq;
using Charon.Features.Tweaks;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace Charon.Services.Game;

/// <summary>
/// Merges part-stacks in the main bags (<see cref="BagMerge"/>), then sorts the bags and the armoury chest with
/// the game's own <c>/itemsort</c> (<see cref="ItemSort"/>). Per character (<see cref="CharonConfig.BagTidyFor"/>):
/// automatically 20s after login and every 30 minutes, or on the button. One step at a time, re-planned from the
/// live bags after every move, each merge checked by re-reading both slots (two that do not land end the merging,
/// a refused slot is never planned again). Never while in combat, in a duty (automatic only), busy in a window or
/// zoning, or while any other Charon run is moving items - their plans are made from slot positions a sort would
/// scramble. The automatic run stands down while XASlave's Auto Merge / Auto Sort Items are on. The ideas are
/// XASlave's (AGPL: behaviour only).
/// </summary>
public sealed unsafe class BagTidyService
{
    public const string RunName = "bag tidy";

    private static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    private static readonly TimeSpan StepEvery = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan SettleAfterMove = TimeSpan.FromMilliseconds(700);
    private const int MaxUndelivered = 2;

    private enum Phase { Idle, Merge, Sort }

    private readonly CharonConfig _config;
    private readonly Func<ulong> _contentId;
    private readonly IClientState _clientState;
    private readonly ICondition _condition;
    private readonly IDataManager _data;
    private readonly InventoryQuantityMover _mover;
    private readonly Func<IReadOnlyList<string>> _otherRuns;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IPluginLog _log;
    private readonly Dictionary<uint, int> _stackSizes = new();

    private Phase _phase;
    private bool _manual;
    private bool _stopRequested;
    private readonly Queue<string> _commands = new();
    private readonly HashSet<(int Container, int Slot)> _skip = new();
    private MergeMove? _inFlight;
    private DateTime _checkAtUtc;
    private DateTime _nextStepUtc;
    private int _undelivered;
    private int _merged;

    private ulong _owner;
    private DateTime _loggedInUtc;
    private DateTime? _lastRunUtc;

    public string Status { get; private set; } = "off";
    public string LastResult { get; private set; } = "not run yet";
    public bool Busy => _phase != Phase.Idle;

    public BagTidyService(CharonConfig config, Func<ulong> contentId, IClientState clientState, ICondition condition,
        IDataManager data, InventoryQuantityMover mover, Func<IReadOnlyList<string>> otherRuns, XaSlaveSettings xaSlave,
        IPluginLog log)
    {
        _config = config;
        _contentId = contentId;
        _clientState = clientState;
        _condition = condition;
        _data = data;
        _mover = mover;
        _otherRuns = otherRuns;
        _xaSlave = xaSlave;
        _log = log;
    }

    /// <summary>The button: merge and sort now with this character's settings.</summary>
    public string Start()
    {
        if (Busy)
            return "already running";
        if (Blocker(automatic: false) is { } reason)
            return LastResult = $"not now — {reason}";
        Begin(manual: true);
        return "started";
    }

    /// <summary>Stop after the step in hand (a move is never left half-checked: it is simply not followed).</summary>
    public void Stop()
    {
        if (Busy)
            _stopRequested = true;
    }

    /// <summary>How many slots merging would free right now (for the page).</summary>
    public int SlotsToFree()
    {
        try
        {
            return BagMerge.SlotsToFree(ReadBags());
        }
        catch
        {
            return 0;
        }
    }

    public void Update(DateTime nowUtc)
    {
        try
        {
            Tick(nowUtc);
        }
        catch (Exception ex)
        {
            Finish($"failed: {ex.Message}");
            _log.Warning(ex, "Bag tidy failed");
        }
    }

    private void Tick(DateTime nowUtc)
    {
        var cid = _clientState.IsLoggedIn ? _contentId() : 0;
        if (cid == 0)
        {
            if (Busy)
                Finish("stopped — logged out");
            _owner = 0;
            Status = "not logged in";
            return;
        }

        if (cid != _owner)
        {
            _owner = cid;
            _loggedInUtc = nowUtc;
            _lastRunUtc = null;
        }

        if (!Busy)
        {
            Idle(nowUtc, _config.BagTidyFor(cid));
            return;
        }

        if (_stopRequested)
        {
            Finish("stopped on request");
            return;
        }

        if (nowUtc < _nextStepUtc)
            return;
        _nextStepUtc = nowUtc + StepEvery;

        if (Blocker(!_manual) is { } blocker)
        {
            Finish($"stopped — {blocker}");
            return;
        }

        if (_phase == Phase.Merge)
            MergeStep(nowUtc);
        else
            SortStep(nowUtc);
    }

    private void Idle(DateTime nowUtc, CharonConfig.BagTidySetting setting)
    {
        if (!setting.Auto)
        {
            Status = $"automatic off for this character — {LastResult}";
            return;
        }

        var xa = new List<string>();
        if (setting.Merge && _xaSlave.IsOn("AutoMergeEnabled"))
            xa.Add("Auto Merge");
        if ((setting.SortInventory || setting.SortArmoury) && _xaSlave.IsOn("AutoSortItemsEnabled"))
            xa.Add("Auto Sort Items");
        if (xa.Count > 0)
        {
            Status = $"standing down — XASlave's {string.Join(" and ", xa)} is on in this client";
            return;
        }

        if (!BagTidySchedule.Due(nowUtc, _loggedInUtc, _lastRunUtc))
        {
            var next = _lastRunUtc == null ? _loggedInUtc + BagTidySchedule.AfterLogin : _lastRunUtc.Value + BagTidySchedule.Every;
            Status = $"next run in {Math.Max(0, (int)(next - nowUtc).TotalMinutes)} min — {LastResult}";
            return;
        }

        if (Blocker(automatic: true) is { } reason)
        {
            Status = $"due, waiting — {reason}";
            return;
        }

        Begin(manual: false);
    }

    private void Begin(bool manual)
    {
        var setting = _config.BagTidyFor(_contentId());
        _manual = manual;
        _stopRequested = false;
        _commands.Clear();
        _skip.Clear();
        _inFlight = null;
        _undelivered = 0;
        _merged = 0;
        if (setting.SortInventory)
            foreach (var command in ItemSort.Commands(ItemSort.Inventory, setting.InventoryBy, setting.InventoryDescending))
                _commands.Enqueue(command);
        if (setting.SortArmoury)
            foreach (var command in ItemSort.Commands(ItemSort.Armoury, setting.ArmouryBy, setting.ArmouryDescending))
                _commands.Enqueue(command);
        _phase = setting.Merge ? Phase.Merge : Phase.Sort;
        Status = setting.Merge ? "merging part-stacks" : "sorting";
        _log.Info($"Bag tidy: started ({(manual ? "by hand" : "automatic")})");
    }

    private void MergeStep(DateTime nowUtc)
    {
        if (InventoryQuantityMover.HasPendingOperation())
            return;

        if (_inFlight is { } move)
        {
            if (nowUtc < _checkAtUtc)
                return;
            _inFlight = null;
            if (Landed(move))
            {
                _merged++;
                _undelivered = 0;
            }
            else
            {
                _undelivered++;
                _skip.Add((move.From.Container, move.From.Slot));
                _log.Info($"Bag tidy: a merge of item {move.From.ItemId} did not land ({_undelivered}/{MaxUndelivered})");
                if (_undelivered >= MaxUndelivered)
                {
                    LastResult = "two merges did not land — merging stopped";
                    _phase = Phase.Sort;
                    return;
                }
            }
        }

        if (BagMerge.Next(ReadBags(), _skip) is not { } next)
        {
            _phase = Phase.Sort;
            Status = "sorting";
            return;
        }

        bool sent;
        if (next.WholeStack)
        {
            InventoryManager.Instance()->MoveItemSlot((InventoryType)next.From.Container, (ushort)next.From.Slot,
                (InventoryType)next.To.Container, (ushort)next.To.Slot, true);
            sent = true;
        }
        else
        {
            sent = _mover.Move((InventoryType)next.From.Container, (ushort)next.From.Slot,
                (InventoryType)next.To.Container, (ushort)next.To.Slot, next.Quantity);
        }

        if (!sent)
        {
            _skip.Add((next.From.Container, next.From.Slot)); // a part-move with no quantity mover: leave it
            return;
        }

        _inFlight = next;
        _checkAtUtc = nowUtc + SettleAfterMove;
        Status = $"merging part-stacks ({_merged} done)";
    }

    /// <summary>Delivered when the destination gained the units or the source lost them.</summary>
    private bool Landed(MergeMove move)
    {
        var to = Slot(move.To.Container, move.To.Slot);
        var from = Slot(move.From.Container, move.From.Slot);
        var toGained = to is { } t && t.ItemId == move.To.ItemId && t.Quantity >= move.To.Quantity + move.Quantity;
        var fromLost = from is not { } f || f.ItemId != move.From.ItemId || f.Quantity <= move.From.Quantity - move.Quantity;
        return toGained || fromLost;
    }

    private void SortStep(DateTime nowUtc)
    {
        if (_commands.Count == 0)
        {
            var sorted = new List<string>();
            var setting = _config.BagTidyFor(_contentId());
            if (setting.SortInventory)
                sorted.Add("bags");
            if (setting.SortArmoury)
                sorted.Add("armoury");
            var merged = _merged > 0 ? $"merged {_merged} part-stack(s)" : "nothing to merge";
            var keep = LastResult.StartsWith("two merges", StringComparison.Ordinal) ? $" ({LastResult})" : string.Empty;
            Finish($"{merged}{keep}{(sorted.Count > 0 ? $", sorted {string.Join(" + ", sorted)}" : string.Empty)} at {DateTime.Now:HH:mm}");
            _lastRunUtc = nowUtc;
            return;
        }

        var command = _commands.Dequeue();
        if (!GameCommand.Send(command, _log))
        {
            Finish($"stopped — the game did not take '{command}'");
            return;
        }

        _log.Debug($"Bag tidy: sent {command}");
        Status = "sorting";
    }

    private void Finish(string result)
    {
        if (_phase != Phase.Idle)
            _log.Info($"Bag tidy: {result}");
        _phase = Phase.Idle;
        _inFlight = null;
        _commands.Clear();
        _stopRequested = false;
        LastResult = result;
        Status = result;
        if (!_manual)
            _lastRunUtc = DateTime.UtcNow; // a stopped automatic run waits for the next slot, not the next tick
    }

    /// <summary>Why nothing may move now, or null.</summary>
    private string? Blocker(bool automatic)
    {
        if (_clientState.IsLoggedIn == false)
            return "not logged in";
        if (_condition[ConditionFlag.InCombat])
            return "in combat";
        if (automatic && _condition[ConditionFlag.BoundByDuty])
            return "in a duty";
        if (_condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51])
            return "zoning";
        if (_condition[ConditionFlag.Occupied] || _condition[ConditionFlag.OccupiedInEvent]
            || _condition[ConditionFlag.OccupiedInQuestEvent] || _condition[ConditionFlag.OccupiedSummoningBell]
            || _condition[ConditionFlag.Occupied30] || _condition[ConditionFlag.Occupied33]
            || _condition[ConditionFlag.Occupied38] || _condition[ConditionFlag.Occupied39]
            || _condition[ConditionFlag.OccupiedInCutSceneEvent] || _condition[ConditionFlag.WatchingCutscene])
            return "busy in a window or event";
        var others = _otherRuns().Where(n => n != RunName).ToList();
        if (others.Count > 0)
            return $"another Charon run is moving items ({string.Join(", ", others)})";
        return null;
    }

    private List<BagSlot> ReadBags()
    {
        var slots = new List<BagSlot>();
        var manager = InventoryManager.Instance();
        if (manager == null)
            return slots;
        foreach (var type in Bags)
        {
            var container = manager->GetInventoryContainer(type);
            if (container == null || !container->IsLoaded)
                continue;
            for (var i = 0; i < container->Size; i++)
            {
                var item = container->GetInventorySlot(i);
                if (item == null || item->ItemId == 0)
                    continue;
                var hq = (item->Flags & InventoryItem.ItemFlags.HighQuality) != 0;
                slots.Add(new BagSlot((int)type, i, item->ItemId, hq, (int)item->Quantity, StackSize(item->ItemId)));
            }
        }

        return slots;
    }

    private (uint ItemId, int Quantity)? Slot(int container, int slot)
    {
        var item = InventoryManager.Instance()->GetInventoryContainer((InventoryType)container)->GetInventorySlot(slot);
        return item == null || item->ItemId == 0 ? null : (item->ItemId, (int)item->Quantity);
    }

    private int StackSize(uint itemId)
    {
        if (_stackSizes.TryGetValue(itemId, out var size))
            return size;
        size = _data.GetExcelSheet<Item>().TryGetRow(itemId, out var row) ? (int)row.StackSize : 1; // unknown = never merged
        _stackSizes[itemId] = size;
        return size;
    }
}
