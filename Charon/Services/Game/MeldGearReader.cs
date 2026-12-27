using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Charon.Features.Gear;
using Charon.Features.Gear.Meld;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace Charon.Services.Game;

/// <summary>
/// Reads the equipped set (items, HQ, melds, per-piece caps) and the character's live stats into an
/// immutable <see cref="GearSnapshot"/> for the meld planner. Moved from Daedalus's GearSnapshotService
/// (the user's own code) on 2026-12-20 and widened to crafters and gatherers: caps for every meldable
/// stat (<see cref="GearManager.ItemLevelAllowance"/>), the HQ flag, the job family, and each stat's
/// materia grades.
///
/// FRAMEWORK THREAD ONLY for <see cref="Refresh"/>; everything else reads <see cref="Current"/>, which
/// is swapped whole, never a live game pointer.
/// </summary>
public sealed unsafe class MeldGearReader
{
    /// <summary>Grade XII, 0-based (the combat sweep's top grade).</summary>
    private const int GradeXiiIndex = 11;

    /// <summary>Every stat a materia exists for that the planner looks at.</summary>
    private static readonly uint[] GradeStats =
    {
        GearStatIds.CriticalHit, GearStatIds.Determination, GearStatIds.DirectHit, GearStatIds.SkillSpeed,
        GearStatIds.SpellSpeed, GearStatIds.Tenacity, GearStatIds.Piety,
        GearStatIds.Craftsmanship, GearStatIds.Control, GearStatIds.Cp,
        GearStatIds.Gathering, GearStatIds.Perception, GearStatIds.Gp,
    };

    private readonly IDataManager _data;
    private readonly IObjectTable _objects;
    private readonly IPluginLog _log;
    private Dictionary<uint, MateriaGrades>? _grades;
    private readonly Dictionary<(int Ilvl, GearSlotId Slot, bool TwoHanded), IReadOnlyDictionary<uint, int>> _caps = new();

    public MeldGearReader(IDataManager data, IObjectTable objects, IPluginLog log)
    {
        _data = data;
        _objects = objects;
        _log = log;
    }

    public GearSnapshot Current { get; private set; } = GearSnapshot.Empty;

    /// <summary>What the last refresh found, or why it found nothing.</summary>
    public string Status { get; private set; } = "not read yet";

    /// <summary>Rebuild and publish the snapshot. Framework thread only.</summary>
    public GearSnapshot Refresh()
    {
        try
        {
            var manager = InventoryManager.Instance();
            var container = manager == null ? null : manager->GetInventoryContainer(InventoryType.EquippedItems);
            var items = _data.GetExcelSheet<Item>();
            var player = _objects.LocalPlayer;
            if (container == null || items == null || player == null)
            {
                Status = "not logged in";
                return Current;
            }

            var grades = Grades();

            // A two-handed main hand blocks the off hand — trust the sheet, skip the slot.
            var twoHanded = false;
            var mainhand = container->GetInventorySlot(0);
            if (mainhand != null && mainhand->ItemId != 0 && items.TryGetRow(mainhand->ItemId, out var mainRow))
                twoHanded = mainRow.EquipSlotCategory.ValueNullable?.OffHand == -1;

            var pieces = new List<GearPiece>(12);
            foreach (var slot in Enum.GetValues<GearSlotId>())
            {
                if (slot == GearSlotId.OffHand && twoHanded)
                    continue;
                var index = (int)slot;
                if (index >= container->Size)
                    continue;
                var item = container->GetInventorySlot(index);
                if (item == null || item->ItemId == 0 || !items.TryGetRow(item->ItemId, out var row))
                    continue;
                pieces.Add(BuildPiece(slot, item, row, twoHanded && slot == GearSlotId.MainHand, grades));
            }

            var jobId = player.ClassJob.RowId;
            var job = player.ClassJob.ValueNullable;
            var family = job == null ? JobFamily.Combat : GearScoring.FamilyOf(job.Value.ClassJobCategory.RowId);
            var gender = player.Customize[(int)Dalamud.Game.ClientState.Objects.Enums.CustomizeIndex.Gender];

            // Live totals (food included) — the planner takes the character's own share from them.
            var live = new Dictionary<uint, int>();
            var state = PlayerState.Instance();
            if (state != null)
            {
                foreach (var stat in GearStatIds.MeldableSubstats.Concat(GearStatIds.MainStats).Concat(GradeStats).Distinct())
                {
                    var value = stat < (uint)state->Attributes.Length ? state->Attributes[(int)stat] : 0;
                    if (value > 0)
                        live[stat] = value;
                }
            }

            Current = new GearSnapshot(pieces, gender, jobId, DateTime.UtcNow, player.Level,
                live.Count > 0 ? live : null, family, grades, job?.Abbreviation.ExtractText() ?? string.Empty);
            Status = $"{Current.JobName} ({family}) — {pieces.Count} piece(s), {pieces.Sum(p => p.Melds.Count)} materia, "
                     + (live.Count > 0 ? "live stats read" : "live stats NOT readable (gear only)");
            return Current;
        }
        catch (Exception ex)
        {
            // Zone-transition reads can hit half-initialised structs — keep the last snapshot.
            _log.Debug(ex, "Melds: gear refresh failed; keeping the previous snapshot");
            Status = $"refresh failed ({ex.Message}) — showing the previous read";
            return Current;
        }
    }

    private GearPiece BuildPiece(GearSlotId slot, InventoryItem* item, Item row, bool twoHanded,
        IReadOnlyDictionary<uint, MateriaGrades> grades)
    {
        var ilvl = (int)row.LevelItem.RowId;
        var hq = (item->Flags & InventoryItem.ItemFlags.HighQuality) != 0;

        var baseStats = new Dictionary<uint, int>();
        for (var i = 0; i < row.BaseParam.Count; i++)
            Add(baseStats, row.BaseParam[i].RowId, row.BaseParamValue[i]);
        if (hq)
        {
            for (var i = 0; i < row.BaseParamSpecial.Count; i++)
                Add(baseStats, row.BaseParamSpecial[i].RowId, row.BaseParamValueSpecial[i]);
        }

        // Melds in socket order. Sockets past the sweepable count are the combat sweep's fixed overmelds.
        var guaranteed = row.MateriaSlotCount;
        var advanced = row.IsAdvancedMeldingPermitted;
        var sweepable = advanced ? guaranteed + 1 : guaranteed;
        var materiaSheet = _data.GetExcelSheet<Materia>();
        var melds = new List<MateriaMeld>(5);
        for (byte socket = 0; socket < 5; socket++)
        {
            var materiaId = item->GetMateriaId(socket);
            if (materiaId == 0 || materiaSheet == null || !materiaSheet.TryGetRow(materiaId, out var materia))
                continue;
            var gradeIndex = item->GetMateriaGrade(socket);
            var value = gradeIndex < materia.Value.Count ? (int)materia.Value[gradeIndex] : 0;
            melds.Add(new MateriaMeld(materia.BaseParam.RowId, value, gradeIndex + 1,
                melds.Count >= sweepable || (advanced && gradeIndex < GradeXiiIndex && melds.Count >= guaranteed)));
        }

        var (sweepGrade, sweepValue) = CombatGrade(ilvl, grades);
        return new GearPiece(slot, item->ItemId, row.Name.ExtractText(), ilvl, baseStats, melds, guaranteed, advanced,
            CapsFor(ilvl, slot, twoHanded, row), sweepGrade, sweepValue, hq);
    }

    private static void Add(Dictionary<uint, int> stats, uint param, int value)
    {
        if (param == 0 || value == 0)
            return;
        stats[param] = stats.TryGetValue(param, out var held) ? held + value : value;
    }

    /// <summary>The highest grade a combat substat materia this item level holds, and its value (the Crit row stands for all).</summary>
    private static (int Grade, int Value) CombatGrade(int ilvl, IReadOnlyDictionary<uint, MateriaGrades> grades)
    {
        if (!grades.TryGetValue(GearStatIds.CriticalHit, out var crit))
            return (GradeXiiIndex + 1, 54); // sheet unavailable — the XII model
        for (var grade = Math.Min(GradeXiiIndex + 1, crit.Values.Count); grade >= 1; grade--)
        {
            if (crit.Fits(grade, ilvl))
                return (grade, crit.Value(grade));
        }

        return (1, Math.Max(1, crit.Value(1)));
    }

    /// <summary>Each stat's materia: value and item-level need per grade, from the Materia sheet (cached).</summary>
    private IReadOnlyDictionary<uint, MateriaGrades> Grades()
    {
        if (_grades != null)
            return _grades;

        var found = new Dictionary<uint, MateriaGrades>();
        var materiaSheet = _data.GetExcelSheet<Materia>();
        var items = _data.GetExcelSheet<Item>();
        if (materiaSheet != null && items != null)
        {
            foreach (var row in materiaSheet)
            {
                var stat = row.BaseParam.RowId;
                if (Array.IndexOf(GradeStats, stat) < 0 || found.ContainsKey(stat))
                    continue;
                var count = Math.Min(row.Item.Count, row.Value.Count);
                var values = new int[count];
                var minIlvl = new int[count];
                for (var g = 0; g < count; g++)
                {
                    var itemId = row.Item[g].RowId;
                    values[g] = itemId != 0 ? row.Value[g] : 0;
                    minIlvl[g] = itemId != 0 && items.TryGetRow(itemId, out var materiaItem)
                        ? (int)materiaItem.LevelItem.RowId
                        : int.MaxValue;
                }

                // The sheet lists one row per stat that carries values; an empty row is not that stat's materia.
                if (values.Any(v => v > 0))
                    found[stat] = new MateriaGrades(values, minIlvl);
            }
        }

        _grades = found;
        if (found.Count < GradeStats.Length)
            _log.Info($"Melds: materia found for {found.Count} of {GradeStats.Length} stats");
        return found;
    }

    /// <summary>Per-piece caps for every meldable stat (the item level's allowance × the slot's share).</summary>
    private IReadOnlyDictionary<uint, int> CapsFor(int ilvl, GearSlotId slot, bool twoHanded, Item row)
    {
        var key = (ilvl, slot, twoHanded);
        if (_caps.TryGetValue(key, out var cached))
            return cached;

        var caps = new Dictionary<uint, int>();
        var level = row.LevelItem.ValueNullable;
        var baseParams = _data.GetExcelSheet<BaseParam>();
        if (level != null && baseParams != null)
        {
            foreach (var stat in GradeStats)
            {
                if (!baseParams.TryGetRow(stat, out var share))
                    continue;
                var cap = StatCap.Cap(GearManager.ItemLevelAllowance(level.Value, stat),
                    GearManager.SlotPercent(share, (GearSlot)(int)slot, twoHanded));
                if (cap > 0)
                    caps[stat] = cap;
            }
        }

        _caps[key] = caps;
        return caps;
    }

    /// <summary>A plain-text dump of the snapshot (Daedalus's /daedalus dumpgear), for the Copy button.</summary>
    public static string Describe(GearSnapshot snapshot)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Gear @ {snapshot.CapturedUtc:HH:mm:ss}Z — {snapshot.JobName} ({snapshot.Family}), level {snapshot.Level}, {snapshot.Pieces.Count} pieces");
        foreach (var piece in snapshot.Pieces)
        {
            sb.AppendLine($"[{piece.Slot}] {piece.Name}{(piece.Hq ? " (HQ)" : "")} i{piece.Ilvl} sockets {piece.GuaranteedSockets}{(piece.AdvancedMeldingPermitted ? "+overmeld" : "")}");
            sb.AppendLine("  base: " + string.Join("  ", piece.BaseStats.Select(s => $"{GearStatIds.Name(s.Key)} {s.Value}")));
            for (var i = 0; i < piece.Melds.Count; i++)
            {
                var meld = piece.Melds[i];
                var waste = piece.OvercapWaste(meld.StatId);
                sb.AppendLine($"  socket {i + 1}: +{meld.Value} {GearStatIds.Name(meld.StatId)} (G{meld.Grade}){(waste > 0 ? $" OVERCAP {waste}" : "")}");
            }

            sb.AppendLine("  caps: " + string.Join("  ", piece.Caps.Select(c => $"{GearStatIds.Name(c.Key)} {c.Value}")));
        }

        var totals = GearStatAggregator.Aggregate(snapshot);
        sb.AppendLine("GEAR TOTALS: " + string.Join("  ", totals.Totals.Select(t => $"{GearStatIds.Name(t.Key)} {t.Value}")));
        if (snapshot.LiveStats != null)
            sb.AppendLine("LIVE: " + string.Join("  ", snapshot.LiveStats.Select(t => $"{GearStatIds.Name(t.Key)} {t.Value}")));
        return sb.ToString();
    }
}
