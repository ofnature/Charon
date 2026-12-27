using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Charon.Features.GrandCompany;
using Charon.Features.Retainers;
using Charon.Ipc;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace Charon.Services.Game;

/// <summary>
/// The retainer gear shopping list: what to buy or craft to reach each quantity tier. The choosing is
/// <see cref="GearShopping"/>; prices come from Plutus (<c>Plutus.GetPricesJson</c>), crafts go to
/// Hephaestus's queue. BUYING IS THE PLAYER'S: Charon never touches the market board.
///
/// Runs only on a click. Works away from the bell, from the gear remembered when she was last there.
/// </summary>
public sealed class GearShoppingService
{
    private const string PriceGate = "Plutus.GetPricesJson";
    private static readonly TimeSpan PriceTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan CountLife = TimeSpan.FromSeconds(1);

    private readonly IDataManager _data;
    private readonly IFramework _framework;
    private readonly ICommandManager _commands;
    private readonly IPluginLog _log;
    private readonly GearManager _gear;
    private readonly RetainerGearService _retainerGear;
    private readonly HephaestusClient _hephaestus;
    private readonly ICallGateSubscriber<uint[], Task<string>> _prices;

    private readonly Dictionary<string, Result> _results = new();
    private readonly Dictionary<(uint Item, bool Hq), (int Count, DateTime ReadUtc)> _counts = new();
    private Task<List<GearListing>>? _catalogue;

    public GearShoppingService(
        IDalamudPluginInterface pluginInterface, IDataManager data, IFramework framework, ICommandManager commands, IPluginLog log,
        GearManager gear, RetainerGearService retainerGear, HephaestusClient hephaestus)
    {
        _data = data;
        _framework = framework;
        _commands = commands;
        _log = log;
        _gear = gear;
        _retainerGear = retainerGear;
        _hephaestus = hephaestus;
        _prices = pluginInterface.GetIpcSubscriber<uint[], Task<string>>(PriceGate);
    }

    /// <param name="Before">How many of each row the player held when the list was made, so a bought piece can be ticked off.</param>
    /// <param name="Note">Anything the list leaves out or could not know, or empty.</param>
    public sealed record Result(
        GearGoal Goal, IReadOnlyList<ShoppingTier> Tiers, string World, string Note, DateTime FoundUtc,
        IReadOnlyDictionary<(uint Item, bool Hq), int> Before);

    public string Status { get; private set; } = "idle";

    public bool Busy { get; private set; }

    public bool PlutusLoaded => _prices.HasFunction;

    public bool HephaestusLoaded => _hephaestus.Available;

    public Result? For(string retainer) => _results.GetValueOrDefault(retainer);

    /// <summary>Makes the list for one retainer. Framework thread; the answer lands in <see cref="For"/>.</summary>
    public void Find(RetainerVenture row, GearGoal goal)
    {
        if (Busy)
            return;

        if (_retainerGear.WornBy(row.Name) is not { } worn)
        {
            Status = $"{row.Name}'s gear has not been read — open her at a bell once";
            return;
        }

        Busy = true;
        Status = $"{row.Name}: reading the gear lists…";
        var held = _retainerGear.HeldFor(row);
        var categories = _data.GetExcelSheet<ClassJobCategory>().Select(c => c.RowId).Where(c => _gear.FitsJob(c, row.JobId)).ToHashSet();
        _ = Run(row, goal, worn, held, categories);
    }

    /// <summary>True once the player holds a copy that was not there when the list was made. HQ also satisfies an NQ row.</summary>
    public bool Arrived(Result result, ShoppingTier tier, ShoppingRow row)
    {
        var earlier = tier.Rows.TakeWhile(r => !ReferenceEquals(r, row)).Count(r => r.Piece.ItemId == row.Piece.ItemId && r.Piece.Hq == row.Piece.Hq);
        return Gained(row.Piece.Hq) + (row.Piece.Hq ? 0 : Gained(true)) > earlier;

        int Gained(bool hq) => Held(row.Piece.ItemId, hq) - result.Before.GetValueOrDefault((row.Piece.ItemId, hq));
    }

    /// <summary>Adds crafts to Hephaestus's queue. Nothing starts. Returns what happened, in words.</summary>
    public string QueueCrafts(IReadOnlyList<(uint ItemId, int Quantity)> crafts)
    {
        var json = CraftHandoff.Request(crafts);
        var accepted = _hephaestus.AddToQueue(json);
        _log.Information("Retainer gear: {0} craft(s) to Hephaestus: {1} — {2}", crafts.Count, json, accepted ? "accepted" : "refused");
        return Status = _hephaestus.DescribeResult(accepted, started: false);
    }

    /// <summary>Opens Plutus's Market Board section on an item.</summary>
    public void ShowMarket(string itemName) => _commands.ProcessCommand($"/plutus market {itemName}");

    /// <summary>Opens Plutus's item window, which names the NPCs who sell it.</summary>
    public void ShowItem(string itemName) => _commands.ProcessCommand($"/plutus item {itemName}");

    private async Task Run(
        RetainerVenture row, GearGoal goal, IReadOnlyList<RetainerPiece> worn, IReadOnlyList<RetainerPiece> held,
        HashSet<uint> categories)
    {
        try
        {
            var excel = _data.Excel;
            _catalogue ??= Task.Run(() => GearCatalogueReader.Read(excel));
            var catalogue = await _catalogue.ConfigureAwait(false);
            var shortlist = GearShopping.Shortlist(catalogue, categories.Contains, row.Level, goal);

            Status = $"{row.Name}: asking Plutus for {shortlist.Count} prices…";
            var prices = await Prices(shortlist).ConfigureAwait(false);

            Status = $"{row.Name}: choosing…";
            var tiers = await Task.Run(() => GearShopping.Plan(worn, held, shortlist, prices.Quotes, goal)).ConfigureAwait(false);

            await _framework.RunOnFrameworkThread(() =>
            {
                _counts.Clear();
                var before = tiers.SelectMany(t => t.Rows)
                    .SelectMany(r => new[] { (r.Piece.ItemId, false), (r.Piece.ItemId, true) })
                    .Distinct()
                    .ToDictionary(k => k, k => Held(k.ItemId, k.Item2));
                _results[row.Name] = new Result(goal, tiers, prices.World, Note(prices), DateTime.UtcNow, before);
                Status = $"{row.Name}: {tiers.Count} list(s) from {shortlist.Count} pieces";
                _log.Information("Retainer gear shopping: {0} for {1} — {2}; prices: {3}", row.Name, goal.VentureName,
                    tiers.Count == 0 ? "nothing reaches a new tier"
                        : string.Join(" | ", tiers.Select(t => $"tier {t.Tier + 1}: {t.Rows.Count} piece(s), {t.Cost:N0} gil, {t.Unpriced} unpriced")),
                    prices.Status);
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Retainer gear shopping failed");
            if (_catalogue is { IsFaulted: true })
                _catalogue = null;
            Status = $"could not make the list: {ex.Message}";
        }
        finally
        {
            Busy = false;
        }
    }

    private async Task<PlutusPrices> Prices(IReadOnlyList<GearListing> shortlist)
    {
        var ids = shortlist.Where(g => g.Marketable).Select(g => g.ItemId).Distinct().ToArray();
        if (!_prices.HasFunction)
            return PlutusPrices.Failed("Plutus is not loaded, or is too old to share its prices");

        try
        {
            // Plutus reads the home world inside the call, which wants the framework thread.
            Task<string>? asked = null;
            await _framework.RunOnFrameworkThread(() => { asked = _prices.InvokeFunc(ids); }).ConfigureAwait(false);
            return PlutusPrices.Parse(await asked!.WaitAsync(PriceTimeout).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Retainer gear: Plutus could not be asked");
            return PlutusPrices.Failed("Plutus did not answer");
        }
    }

    private static string Note(PlutusPrices prices) => prices.Ok
        ? string.Empty
        : $"No complete price list ({prices.Status}), so pieces only the market board has may be missing.";

    private unsafe int Held(uint itemId, bool hq)
    {
        var now = DateTime.UtcNow;
        if (_counts.TryGetValue((itemId, hq), out var known) && now - known.ReadUtc < CountLife)
            return known.Count;

        var manager = InventoryManager.Instance();
        var count = manager == null ? 0 : manager->GetInventoryItemCount(itemId, hq, checkEquipped: false, checkArmory: true);
        _counts[(itemId, hq)] = (count, now);
        return count;
    }
}
