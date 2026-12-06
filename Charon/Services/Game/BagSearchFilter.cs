using System;
using System.Collections.Generic;
using Charon.Features.Tweaks;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Charon.Services.Game;

/// <summary>
/// Dims bag slots whose item does not match the search, the FC chest search's way (<see cref="ChestSearchFilter"/>:
/// the slot node's own alpha, 80 dim / 255 full, applied every frame, put back when the query clears). The grids
/// are the windows <c>InventoryGrid</c> (normal bags), <c>InventoryGrid0</c>/<c>1</c> (large) and
/// <c>InventoryGrid0E</c>-<c>3E</c> (expanded), 35 slots each (<c>AddonInventoryGrid.Slots</c>). Which bag page a
/// grid shows, and in what order, is NOT read from the window: the game draws the bags in the player's own order
/// (<c>ItemOrderModule.InventorySorter</c>), so every reading - each page, straight or through that table either
/// way round - is compared with the icons the grid shows (<see cref="BagGridCalibration"/>) and a grid is only
/// dimmed when exactly one reading matches. The idea is XASlave's Inventory Search Bar (AGPL: behaviour only).
/// </summary>
public sealed unsafe class BagSearchFilter : IDisposable
{
    private const int Pages = 4;
    private const int SlotsPerGrid = 35;
    private const byte DimAlpha = 80;
    private const byte FullAlpha = 255;

    private static readonly string[] GridNames =
        ["InventoryGrid", "InventoryGrid0", "InventoryGrid1", "InventoryGrid0E", "InventoryGrid1E", "InventoryGrid2E", "InventoryGrid3E"];

    private static readonly string[] ReadingNames = ["as stored", "through the order table", "through the order table, reversed"];

    private readonly IGameGui _gameGui;
    private readonly IDataManager _dataManager;
    private readonly IPluginLog _log;
    private readonly Dictionary<uint, (string Name, uint Icon)> _items = new();
    private readonly HashSet<string> _dimmed = new();
    private readonly Dictionary<string, string> _lastReading = new();

    public string Status { get; private set; } = "idle";

    public BagSearchFilter(IGameGui gameGui, IDataManager dataManager, IPluginLog log)
    {
        _gameGui = gameGui;
        _dataManager = dataManager;
        _log = log;
    }

    public void Update(string query)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                RestoreAll();
                _lastReading.Clear();
                Status = "idle";
                return;
            }

            Apply(query.Trim());
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Bag search filter threw");
            Status = "threw (see log)";
        }
    }

    public void Dispose()
    {
        try
        {
            RestoreAll();
        }
        catch
        {
            // best effort
        }
    }

    private void Apply(string query)
    {
        var candidates = Candidates();
        var shown = new uint[SlotsPerGrid];
        var matches = 0;
        var grids = 0;
        var unread = new List<string>();

        foreach (var name in GridNames)
        {
            var grid = Grid(name);
            if (grid == null)
            {
                _dimmed.Remove(name);
                continue;
            }

            grids++;
            for (var i = 0; i < shown.Length; i++)
                shown[i] = ShownIcon(grid->Slots[i].Value);

            var pick = candidates == null ? null : BagGridCalibration.Pick(shown, candidates);
            NoteReading(name, pick, shown, candidates);
            if (pick == null)
            {
                Restore(grid);
                _dimmed.Remove(name);
                unread.Add(name);
                continue;
            }

            var guess = candidates![pick.Value];
            for (var i = 0; i < shown.Length; i++)
            {
                var slot = grid->Slots[i].Value;
                if (slot == null || slot->OwnerNode == null)
                    continue;

                var alpha = FullAlpha;
                if (guess[i].ItemId != 0)
                {
                    if (BagSearchQuery.Matches(Item(guess[i].ItemId).Name, query))
                        matches++;
                    else
                        alpha = DimAlpha;
                }

                slot->OwnerNode->AtkResNode.Color.A = alpha;
            }

            _dimmed.Add(name);
        }

        Status = grids == 0
            ? $"'{query}' — no bag window open"
            : $"'{query}' — {matches} match(es) in {grids - unread.Count} of {grids} grid(s)"
              + (unread.Count == 0 ? string.Empty : $"; could not tell what {string.Join(", ", unread)} shows, left undimmed");
    }

    /// <summary>Every reading of every page: [page * 3 + reading][slot]. Null when the bags are not loaded.</summary>
    private List<IReadOnlyList<SlotGuess>>? Candidates()
    {
        var inventory = InventoryManager.Instance();
        if (inventory == null)
            return null;

        var stored = new SlotGuess[Pages][];
        for (var p = 0; p < Pages; p++)
        {
            var container = inventory->GetInventoryContainer((InventoryType)((int)InventoryType.Inventory1 + p));
            if (container == null || !container->IsLoaded)
                return null;

            stored[p] = new SlotGuess[container->Size];
            for (var s = 0; s < container->Size; s++)
            {
                var item = container->GetInventorySlot(s);
                stored[p][s] = item == null || item->ItemId == 0
                    ? default
                    : new SlotGuess(item->ItemId, Item(item->ItemId).Icon
                                                  + (item->Flags.HasFlag(InventoryItem.ItemFlags.HighQuality) ? BagGridCalibration.HqIconOffset : 0));
            }
        }

        SlotGuess At(int page, int slot) =>
            page >= 0 && page < Pages && slot >= 0 && slot < stored[page].Length ? stored[page][slot] : default;

        var ui = UIModule.Instance();
        var order = ui == null ? null : ui->GetItemOrderModule();
        var sorter = order == null ? null : order->InventorySorter;
        var perPage = sorter == null ? 0 : sorter->ItemsPerPage;
        var count = sorter == null ? 0 : (int)sorter->Items.LongCount;

        var result = new List<IReadOnlyList<SlotGuess>>();
        for (var p = 0; p < Pages; p++)
        {
            var asStored = new SlotGuess[SlotsPerGrid];
            var direct = new SlotGuess[SlotsPerGrid];
            var reversed = new SlotGuess[SlotsPerGrid];
            for (var i = 0; i < SlotsPerGrid; i++)
            {
                asStored[i] = At(p, i);
                var k = p * perPage + i;
                if (perPage > 0 && k < count)
                {
                    var entry = sorter->Items[k].Value;
                    if (entry != null)
                        direct[i] = At(entry->Page, entry->Slot);
                }
            }

            if (perPage > 0)
            {
                for (var k = 0; k < count; k++)
                {
                    var entry = sorter->Items[k].Value;
                    if (entry != null && entry->Page == p && entry->Slot < reversed.Length)
                        reversed[entry->Slot] = At(k / perPage, k % perPage);
                }
            }

            result.Add(asStored);
            result.Add(direct);
            result.Add(reversed);
        }

        return result;
    }

    private void NoteReading(string grid, int? pick, uint[] shown, List<IReadOnlyList<SlotGuess>>? candidates)
    {
        var text = pick == null
            ? $"matches no reading of the bags (first icons on screen: {string.Join(" ", shown[..Math.Min(8, shown.Length)])}"
              + (candidates == null ? "; bags not loaded)" : ")")
            : $"shows page {pick.Value / ReadingNames.Length + 1} read {ReadingNames[pick.Value % ReadingNames.Length]}";
        if (_lastReading.TryGetValue(grid, out var last) && last == text)
            return;

        _lastReading[grid] = text;
        _log.Info($"Bag search: {grid} {text}");
    }

    private static uint ShownIcon(AtkComponentDragDrop* slot)
    {
        if (slot == null || slot->AtkComponentIcon == null)
            return 0;

        var icon = slot->AtkComponentIcon;
        return icon->IconImage != null && icon->IconImage->AtkResNode.IsVisible() ? icon->IconId : 0;
    }

    private AddonInventoryGrid* Grid(string name)
    {
        var addon = _gameGui.GetAddonByName(name);
        if (addon.IsNull || !addon.IsVisible)
            return null;

        var unit = (AtkUnitBase*)addon.Address;
        return unit->IsReady ? (AddonInventoryGrid*)unit : null;
    }

    private void RestoreAll()
    {
        foreach (var name in _dimmed)
        {
            var addon = _gameGui.GetAddonByName(name);
            if (!addon.IsNull)
                Restore((AddonInventoryGrid*)addon.Address);
        }

        _dimmed.Clear();
    }

    private static void Restore(AddonInventoryGrid* grid)
    {
        for (var i = 0; i < SlotsPerGrid; i++)
        {
            var slot = grid->Slots[i].Value;
            if (slot != null && slot->OwnerNode != null)
                slot->OwnerNode->AtkResNode.Color.A = FullAlpha;
        }
    }

    private (string Name, uint Icon) Item(uint itemId)
    {
        if (!_items.TryGetValue(itemId, out var item))
        {
            var sheet = _dataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>();
            item = sheet.TryGetRow(itemId, out var row) ? (row.Name.ExtractText(), (uint)row.Icon) : (string.Empty, 0u);
            _items[itemId] = item;
        }

        return item;
    }
}
