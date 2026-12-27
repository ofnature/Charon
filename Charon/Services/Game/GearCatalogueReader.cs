using System.Collections.Generic;
using System.Linq;
using Charon.Features.Gear;
using Charon.Features.Retainers;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace Charon.Services.Game;

/// <summary>
/// Every piece of gear that can be bought on the market board, bought from an NPC for gil, or crafted —
/// read once from the game's sheets. Touches no game memory, so it runs off the framework thread.
///
/// Left out: gear for one race or sex only (a retainer's is not known here), Grand Company gear, and shop
/// goods behind a quest (whether it is done cannot be asked off the framework thread, and "buy it from an
/// NPC" must be true). An NPC price needs an NPC who runs that shop: the sheets still list retired ones.
/// </summary>
public static class GearCatalogueReader
{
    private const uint GatheringParam = 72;
    private const uint PerceptionParam = 73;

    /// <summary>ENpcData handler kind (id >> 16) of a gil shop.</summary>
    private const uint GilShopHandler = 4;

    public static List<GearListing> Read(ExcelModule excel)
    {
        var craftable = excel.GetSheet<Recipe>().Select(r => r.ItemResult.RowId).ToHashSet();
        var vendors = SoldForGil(excel);
        var gear = new List<GearListing>();

        foreach (var row in excel.GetSheet<Item>())
        {
            var marketable = !row.IsUntradable && row.ItemSearchCategory.RowId != 0;
            var sold = vendors.Contains(row.RowId) && row.PriceMid > 0;
            var made = craftable.Contains(row.RowId);
            if (row.EquipSlotCategory.RowId == 0 || (!marketable && !sold && !made)
                || row.EquipRestriction.RowId > 1 || row.GrandCompany.RowId != 0)
                continue;

            var slot = GearManager.SlotOf(row.EquipSlotCategory.Value);
            if (slot is null or GearSlot.Waist)
                continue;

            int gathering = Base(row, GatheringParam), perception = Base(row, PerceptionParam);
            gear.Add(new GearListing(
                row.RowId, row.Name.ExtractText(), slot.Value, (int)row.LevelItem.RowId, row.LevelEquip, row.ClassJobCategory.RowId,
                slot == GearSlot.MainHand && row.EquipSlotCategory.Value.OffHand == -1, row.IsUnique,
                gathering, perception, gathering + HqBonus(row, GatheringParam), perception + HqBonus(row, PerceptionParam),
                row.CanBeHq, marketable, made, sold ? row.PriceMid : 0));
        }

        return gear;
    }

    private static int Base(Item row, uint param) =>
        Enumerable.Range(0, row.BaseParam.Count).Where(i => row.BaseParam[i].RowId == param).Sum(i => row.BaseParamValue[i]);

    private static int HqBonus(Item row, uint param) =>
        Enumerable.Range(0, row.BaseParamSpecial.Count).Where(i => row.BaseParamSpecial[i].RowId == param).Sum(i => row.BaseParamValueSpecial[i]);

    private static HashSet<uint> SoldForGil(ExcelModule excel)
    {
        var staffed = excel.GetSheet<ENpcBase>()
            .SelectMany(npc => npc.ENpcData)
            .Where(handler => handler.RowId >> 16 == GilShopHandler)
            .Select(handler => handler.RowId)
            .ToHashSet();

        var shops = excel.GetSheet<GilShop>();
        var sold = new HashSet<uint>();
        foreach (var shop in excel.GetSubrowSheet<GilShopItem>())
        {
            if (!staffed.Contains(shop.RowId) || (shops.GetRowOrDefault(shop.RowId)?.Quest.RowId ?? 0) != 0)
                continue;

            foreach (var entry in shop)
            {
                if (entry.Item.RowId != 0 && entry.QuestRequired.All(q => q.RowId == 0))
                    sold.Add(entry.Item.RowId);
            }
        }

        return sold;
    }
}
