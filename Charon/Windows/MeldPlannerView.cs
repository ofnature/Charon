using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Charon.Features.Gear;
using Charon.Features.Gear.Meld;
using Charon.Services.Game;

namespace Charon.Windows;

/// <summary>
/// The meld planner (FLEET -> Melds). Moved from Daedalus's Meld Optimizer panel (the user's own code)
/// on 2026-12-20: priority banner, paperdoll, then for a COMBAT job the GCD breakpoints, the meld sweep
/// and the aggregate table as before; for a CRAFTER or GATHERER the stat goals, the planned sockets
/// with their overmeld odds, and the materia to buy (<see cref="CraftMeldPlanner"/>). Advice only:
/// Charon never melds. Reads only the published <see cref="GearSnapshot"/>; the combat sweep runs on a
/// background task against that immutable snapshot.
/// </summary>
public sealed class MeldPlannerView
{
    private readonly MeldGearReader _gear;
    private readonly CharonConfig _config;
    private readonly Action _save;

    // Crafter/gatherer plan, recomputed when the snapshot or the goals change (cheap, draw thread).
    private CraftPlan? _craftPlan;
    private GearSnapshot? _craftPlanFor;
    private string _craftPlanGoals = string.Empty;

    private const float CanvasHeight = 460f;
    private const float BoxWidth = 172f;
    private const float BoxHeight = 34f;

    // Sweep state — written by the background task, read by the draw thread.
    private volatile IReadOnlyList<MeldSweepOptimizer.MeldPlan>? _results;
    private volatile string? _sweepError;
    private volatile bool _sweeping;
    private DateTime _resultsUtc;

    /// <summary>Last time any host drew this panel — drives the gear refresh cadence.</summary>
    public DateTime LastDrawUtc { get; private set; } = DateTime.MinValue;

    private static readonly GearSlotId[] LeftColumn =
        { GearSlotId.MainHand, GearSlotId.Head, GearSlotId.Body, GearSlotId.Hands, GearSlotId.Legs, GearSlotId.Feet };

    private static readonly GearSlotId[] RightColumn =
        { GearSlotId.OffHand, GearSlotId.Ears, GearSlotId.Neck, GearSlotId.Wrists, GearSlotId.RingR, GearSlotId.RingL };

    public MeldPlannerView(MeldGearReader gear, CharonConfig config, Action save)
    {
        _gear = gear;
        _config = config;
        _save = save;
    }

    /// <summary>One line for the Debug section.</summary>
    public string Status
    {
        get
        {
            var plan = _craftPlan != null && ReferenceEquals(_craftPlanFor, _gear.Current) ? $"; plan: {_craftPlan.Summary}" : string.Empty;
            var sweep = _results is { Count: > 0 } results ? $"; sweep #1 {results[0].DeltaPercent:+0.00;-0.00}%" : string.Empty;
            var seen = LastDrawUtc == DateTime.MinValue ? "never opened" : $"last open {(DateTime.UtcNow - LastDrawUtc).TotalSeconds:0}s ago";
            return $"{_gear.Status} ({seen}){plan}{sweep}";
        }
    }

    public void Draw()
    {
        LastDrawUtc = DateTime.UtcNow;
        var snapshot = _gear.Current;

        DrawBanner(snapshot);
        ImGui.Spacing();

        // Crafter/gatherer gear has no damage model: it gets its own planner (goals, not DPS).
        var craft = snapshot.Family != JobFamily.Combat;
        if (craft)
        {
            _results = null;
            UpdateCraftPlan(snapshot);
        }
        else
        {
            _craftPlan = null; // a plan from a crafter/gatherer job must not reach a combat job's tooltips
        }

        CharonTheme.SectionHeader($"Gear — avg ilvl {AverageIlvl(snapshot)}");
        DrawPaperdoll(snapshot);

        if (craft)
        {
            ImGui.Spacing();
            DrawCraftSection(snapshot);
            return;
        }

        ImGui.Spacing();
        DrawMidRow(snapshot);

        ImGui.Spacing();
        DrawAggregatePanel(snapshot);
    }

    /// <summary>Plan #1's changed pieces (overlay highlight + tooltip recommendations).</summary>
    private MeldSweepOptimizer.MeldPlan? ActivePlan => _results is { Count: > 0 } results ? results[0] : null;

    // ── banner ──────────────────────────────────────────────────────────────

    private void DrawBanner(GearSnapshot snapshot)
    {
        ImGui.TextColored(CharonTheme.Accent, snapshot.JobName.Length > 0 ? snapshot.JobName : "—");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Advice only: Charon never melds. The gear is re-read every 2 seconds while this page is open.");

        if (snapshot.Pieces.Count == 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.StatusYellow, $"No gear read yet — {_gear.Status}");
            return;
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Copy gear details"))
            ImGui.SetClipboardText(MeldGearReader.Describe(snapshot));

        if (snapshot.Family != JobFamily.Combat)
        {
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextSecondary, snapshot.Family == JobFamily.Crafter
                ? "   Crafter: melds toward your goals, then CP > Craftsmanship > Control."
                : "   Gatherer: melds toward your goals, then Gathering > GP > Perception.");
            return;
        }

        var priority = BalancePriorities.For(snapshot.JobId);
        for (var i = 0; i < priority.Order.Length; i++)
        {
            ImGui.SameLine();
            if (i > 0)
            {
                ImGui.TextColored(CharonTheme.TextSecondary, ">");
                ImGui.SameLine();
            }

            ImGui.TextColored(CharonTheme.Accent, GearStatIds.Name(priority.Order[i]));
        }

        if (Array.IndexOf(priority.Order, priority.SpeedStat) < 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextSecondary, ">");
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextDisabled, GearStatIds.Name(priority.SpeedStat));
        }

        ImGui.SameLine();
        ImGui.TextColored(CharonTheme.TextSecondary, $"   {priority.Note}");

    }

    private static string AverageIlvl(GearSnapshot snapshot)
    {
        if (snapshot.Pieces.Count == 0)
            return "—";
        var total = 0;
        foreach (var piece in snapshot.Pieces)
            total += piece.Ilvl;
        return (total / snapshot.Pieces.Count).ToString();
    }

    // ── paperdoll ───────────────────────────────────────────────────────────

    private void DrawPaperdoll(GearSnapshot snapshot)
    {
        var drawList = ImGui.GetWindowDrawList();
        var origin = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, CanvasHeight);

        drawList.AddRectFilled(origin, origin + size, ImGui.ColorConvertFloat4ToU32(new Vector4(0.84f, 0.83f, 0.78f, 1f)), 4f);

        var anchors = DrawSilhouette(drawList, origin, size, snapshot.GenderId == 1);

        var pieces = new Dictionary<GearSlotId, GearPiece>();
        foreach (var piece in snapshot.Pieces)
            pieces[piece.Slot] = piece;

        // Overlay: slots plan #1 wants changed.
        var changedSlots = new HashSet<GearSlotId>();
        if (ActivePlan is { } plan)
        {
            foreach (var change in plan.Changes)
                changedSlots.Add(change.Slot);
        }

        if (snapshot.Family != JobFamily.Combat && _craftPlan != null)
        {
            foreach (var piece in _craftPlan.Pieces.Where(p => p.Changed))
                changedSlots.Add(piece.Slot);
        }

        DrawColumn(drawList, origin, size, LeftColumn, pieces, anchors, changedSlots, left: true);
        DrawColumn(drawList, origin, size, RightColumn, pieces, anchors, changedSlots, left: false);

        // The slot InvisibleButtons moved the cursor to the canvas bottom — rewind to the canvas
        // origin before reserving, or Dummy() stacks a SECOND canvas height of dead space below.
        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(size);
    }

    private static Dictionary<GearSlotId, Vector2> DrawSilhouette(
        ImDrawListPtr drawList, Vector2 origin, Vector2 size, bool female)
    {
        var ink = ImGui.ColorConvertFloat4ToU32(new Vector4(0.09f, 0.09f, 0.10f, 1f));
        var cx = origin.X + (size.X / 2f);
        var top = origin.Y + 24f;
        const float headR = 30f;
        var headC = new Vector2(cx, top + headR);
        drawList.AddCircleFilled(headC, headR, ink);

        var anchors = new Dictionary<GearSlotId, Vector2>();
        if (!female)
        {
            var tY = headC.Y + 38f; const float tW = 112f, tH = 136f, aW = 24f, aH = 118f, lW = 38f, lH = 152f;
            drawList.AddRectFilled(new(cx - tW / 2, tY), new(cx + tW / 2, tY + tH), ink, 16f);
            drawList.AddRectFilled(new(cx - tW / 2 - aW - 6, tY + 6), new(cx - tW / 2 - 6, tY + 6 + aH), ink, 10f);
            drawList.AddRectFilled(new(cx + tW / 2 + 6, tY + 6), new(cx + tW / 2 + aW + 6, tY + 6 + aH), ink, 10f);
            drawList.AddRectFilled(new(cx - lW - 5, tY + tH + 4), new(cx - 5, tY + tH + 4 + lH), ink, 12f);
            drawList.AddRectFilled(new(cx + 5, tY + tH + 4), new(cx + lW + 5, tY + tH + 4 + lH), ink, 12f);

            anchors[GearSlotId.Head] = new(cx, headC.Y - headR + 6);
            anchors[GearSlotId.Ears] = new(cx + headR - 6, headC.Y);
            anchors[GearSlotId.Neck] = new(cx, tY + 6);
            anchors[GearSlotId.Body] = new(cx, tY + tH * 0.42f);
            anchors[GearSlotId.MainHand] = new(cx - tW / 2 - aW / 2 - 6, tY + aH);
            anchors[GearSlotId.Hands] = new(cx - tW / 2 - aW / 2 - 6, tY + aH - 20);
            anchors[GearSlotId.OffHand] = new(cx + tW / 2 + aW / 2 + 6, tY + aH);
            anchors[GearSlotId.Wrists] = new(cx + tW / 2 + aW / 2 + 6, tY + aH - 16);
            anchors[GearSlotId.RingL] = new(cx - tW / 2 - aW / 2 - 6, tY + aH + 8);
            anchors[GearSlotId.RingR] = new(cx + tW / 2 + aW / 2 + 6, tY + aH + 8);
            anchors[GearSlotId.Legs] = new(cx, tY + tH + lH * 0.35f);
            anchors[GearSlotId.Feet] = new(cx - lW / 2 - 5, tY + tH + lH);
        }
        else
        {
            var tY = headC.Y + 38f; const float tW = 96f, tH = 88f, skH = 98f, aW = 22f, aH = 112f, lW = 32f, lH = 116f;
            drawList.AddRectFilled(new(cx - tW / 2, tY), new(cx + tW / 2, tY + tH), ink, 14f);
            drawList.AddTriangleFilled(
                new(cx - tW / 2 - 4, tY + tH - 6), new(cx + tW / 2 + 4, tY + tH - 6), new(cx + tW / 2 + 28, tY + tH + skH), ink);
            drawList.AddTriangleFilled(
                new(cx - tW / 2 - 4, tY + tH - 6), new(cx - tW / 2 - 28, tY + tH + skH), new(cx + tW / 2 + 28, tY + tH + skH), ink);
            drawList.AddRectFilled(new(cx - tW / 2 - aW - 6, tY + 6), new(cx - tW / 2 - 6, tY + 6 + aH), ink, 10f);
            drawList.AddRectFilled(new(cx + tW / 2 + 6, tY + 6), new(cx + tW / 2 + aW + 6, tY + 6 + aH), ink, 10f);
            drawList.AddRectFilled(new(cx - lW - 4, tY + tH + skH - 4), new(cx - 4, tY + tH + skH - 4 + lH), ink, 11f);
            drawList.AddRectFilled(new(cx + 4, tY + tH + skH - 4), new(cx + lW + 4, tY + tH + skH - 4 + lH), ink, 11f);

            anchors[GearSlotId.Head] = new(cx, headC.Y - headR + 6);
            anchors[GearSlotId.Ears] = new(cx + headR - 6, headC.Y);
            anchors[GearSlotId.Neck] = new(cx, tY + 6);
            anchors[GearSlotId.Body] = new(cx, tY + tH * 0.5f);
            anchors[GearSlotId.MainHand] = new(cx - tW / 2 - aW / 2 - 6, tY + aH);
            anchors[GearSlotId.Hands] = new(cx - tW / 2 - aW / 2 - 6, tY + aH - 20);
            anchors[GearSlotId.OffHand] = new(cx + tW / 2 + aW / 2 + 6, tY + aH);
            anchors[GearSlotId.Wrists] = new(cx + tW / 2 + aW / 2 + 6, tY + aH - 16);
            anchors[GearSlotId.RingL] = new(cx - tW / 2 - aW / 2 - 6, tY + aH + 8);
            anchors[GearSlotId.RingR] = new(cx + tW / 2 + aW / 2 + 6, tY + aH + 8);
            anchors[GearSlotId.Legs] = new(cx, tY + tH + skH * 0.55f);
            anchors[GearSlotId.Feet] = new(cx - lW / 2 - 4, tY + tH + skH + lH - 6);
        }

        return anchors;
    }

    private void DrawColumn(
        ImDrawListPtr drawList,
        Vector2 origin,
        Vector2 size,
        GearSlotId[] slots,
        Dictionary<GearSlotId, GearPiece> pieces,
        Dictionary<GearSlotId, Vector2> anchors,
        HashSet<GearSlotId> changedSlots,
        bool left)
    {
        var boxX = left ? origin.X + 8f : origin.X + size.X - BoxWidth - 8f;
        var rowStride = (size.Y - 16f) / slots.Length;
        var lineColor = ImGui.ColorConvertFloat4ToU32(CharonTheme.TextDim);
        var dotColor = ImGui.ColorConvertFloat4ToU32(CharonTheme.Accent);
        var boxBg = ImGui.ColorConvertFloat4ToU32(CharonTheme.BgPanel);
        var ink = ImGui.ColorConvertFloat4ToU32(new Vector4(0.09f, 0.09f, 0.10f, 1f));

        for (var i = 0; i < slots.Length; i++)
        {
            var slot = slots[i];
            var boxMin = new Vector2(boxX, origin.Y + 8f + (i * rowStride));
            var boxMax = boxMin + new Vector2(BoxWidth, BoxHeight);
            pieces.TryGetValue(slot, out var piece);
            var suboptimal = piece != null && changedSlots.Contains(slot);

            if (anchors.TryGetValue(slot, out var anchor))
            {
                var lineEnd = new Vector2(left ? boxMax.X : boxMin.X, (boxMin.Y + boxMax.Y) / 2f);
                drawList.AddLine(anchor, lineEnd, lineColor, 1.4f);
                drawList.AddCircleFilled(anchor, 4.5f, dotColor);
                drawList.AddCircle(anchor, 4.5f, ink, 0, 1.5f);
            }

            ImGui.SetCursorScreenPos(boxMin);
            ImGui.InvisibleButton($"##meldslot_{slot}", new Vector2(BoxWidth, BoxHeight));
            var hovered = ImGui.IsItemHovered();

            drawList.AddRectFilled(boxMin, boxMax, boxBg, 3f);
            var borderColor = hovered ? CharonTheme.Accent
                : suboptimal ? CharonTheme.Accent
                : CharonTheme.StatusGrey;
            drawList.AddRect(boxMin, boxMax, ImGui.ColorConvertFloat4ToU32(borderColor),
                3f, ImDrawFlags.None, hovered || suboptimal ? 1.6f : 1f);

            var label = piece != null ? Truncate($"{SlotLabel(slot)}: {piece.Name}", 26) : $"{SlotLabel(slot)}: —";
            var sub = piece != null ? $"ilvl {piece.Ilvl}" : "";
            drawList.AddText(boxMin + new Vector2(6f, 3f), ImGui.ColorConvertFloat4ToU32(CharonTheme.TextPrimary), label);
            if (sub.Length > 0)
                drawList.AddText(boxMin + new Vector2(6f, 18f), ImGui.ColorConvertFloat4ToU32(CharonTheme.TextSecondary), sub);
            if (suboptimal)
                drawList.AddText(boxMin + new Vector2(BoxWidth - 58f, 18f), ImGui.ColorConvertFloat4ToU32(CharonTheme.Accent), "re-meld");

            if (hovered && piece != null)
            {
                if (_craftPlan != null && _craftPlan.Pieces.FirstOrDefault(p => p.Slot == slot) is { } craftPiece)
                    DrawCraftTooltip(piece, craftPiece);
                else
                    DrawPieceTooltip(piece, suboptimal ? ActivePlan : null);
            }
        }
    }

    private static void DrawPieceTooltip(GearPiece piece, MeldSweepOptimizer.MeldPlan? plan)
    {
        ImGui.BeginTooltip();
        ImGui.TextColored(CharonTheme.Accent, piece.Name);
        ImGui.TextColored(CharonTheme.TextSecondary, $"Item Level {piece.Ilvl}");
        ImGui.Separator();

        ImGui.TextColored(CharonTheme.TextDim, "BASE STATS");
        foreach (var (statId, value) in piece.BaseStats)
            ImGui.Text($"{GearStatIds.Name(statId)} {value}");

        if (piece.Melds.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(CharonTheme.TextDim, "MELDS");
            for (var i = 0; i < piece.Melds.Count; i++)
            {
                var meld = piece.Melds[i];
                ImGui.Text($"socket {i + 1}: +{meld.Value} {GearStatIds.Name(meld.StatId)} (G{meld.Grade})");
                if (meld.IsFixedOvermeld)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(CharonTheme.TextSecondary, "fixed XI");
                }

                var waste = piece.OvercapWaste(meld.StatId);
                if (waste > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(CharonTheme.StatusRed, $"OVERCAP ({waste} wasted)");
                }
            }
        }

        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextDim, "CAPS (THIS PIECE)");
        var caps = string.Empty;
        foreach (var (statId, cap) in piece.Caps)
            caps += $"{GearStatIds.Name(statId)} {cap}  ";
        ImGui.TextColored(CharonTheme.TextSecondary, caps);

        // Materia grade this piece's ilvl allows (grade requirements from the game sheets).
        ImGui.TextColored(piece.SweepMeldGrade >= 12 ? CharonTheme.TextSecondary : CharonTheme.StatusYellow,
            piece.SweepMeldGrade >= 12
                ? $"max materia: G{piece.SweepMeldGrade} (+{piece.SweepMeldValue})"
                : $"max materia: G{piece.SweepMeldGrade} (+{piece.SweepMeldValue}) — ilvl {piece.Ilvl} too low for XII");

        if (plan != null)
        {
            ImGui.Spacing();
            ImGui.TextColored(CharonTheme.TextDim, "RECOMMENDED (PLAN #1)");
            foreach (var change in plan.Changes)
            {
                if (change.Slot != piece.Slot)
                    continue;
                var from = change.FromStat == 0 ? "empty" : GearStatIds.Name(change.FromStat);
                ImGui.TextColored(CharonTheme.StatusGreen, $"{from} → {GearStatIds.Name(change.ToStat)}");
            }
        }

        ImGui.EndTooltip();
    }

    // ── GCD breakpoints + optimizer row ─────────────────────────────────────

    private void DrawMidRow(GearSnapshot snapshot)
    {
        var half = (ImGui.GetContentRegionAvail().X - 8f) / 2f;

        ImGui.BeginChild("##meldbreakpoints", new Vector2(half, 190f), true);
        DrawBreakpointsPanel(snapshot);
        ImGui.EndChild();

        ImGui.SameLine();
        ImGui.BeginChild("##meldoptimize", new Vector2(half, 190f), true);
        DrawOptimizePanel(snapshot);
        ImGui.EndChild();
    }

    private void DrawOptimizePanel(GearSnapshot snapshot)
    {
        CharonTheme.SectionHeader("Optimize Melds");

        var canSweep = snapshot.Pieces.Count > 0 && !_sweeping;
        if (!canSweep) ImGui.BeginDisabled();
        if (ImGui.Button("Optimize Melds", new Vector2(ImGui.GetContentRegionAvail().X, 26f)))
            StartSweep(snapshot);
        if (!canSweep) ImGui.EndDisabled();

        if (_sweeping)
        {
            ImGui.TextColored(CharonTheme.TextSecondary,
                $"sweeping {snapshot.Pieces.Sum(p => p.SweepableSockets)} sockets at each piece's best grade… (XI overmelds fixed)");
            return;
        }

        if (_sweepError != null)
        {
            ImGui.TextColored(CharonTheme.StatusRed, $"sweep failed: {_sweepError}");
            return;
        }

        if (_results is not { Count: > 0 } results)
        {
            ImGui.TextColored(CharonTheme.TextSecondary,
                "Sweeps every XII socket across the job's priority stats, respecting per-piece caps.");
            return;
        }

        ImGui.TextColored(CharonTheme.TextSecondary, $"computed {_resultsUtc:HH:mm:ss} — plan #1 overlays the paperdoll");
        for (var i = 0; i < results.Count; i++)
        {
            var plan = results[i];
            var deltaColor = plan.DeltaPercent > 0.005 ? CharonTheme.StatusGreen : CharonTheme.TextSecondary;
            ImGui.TextColored(i == 0 ? CharonTheme.Accent : CharonTheme.TextPrimary, $"#{i + 1}");
            ImGui.SameLine();
            ImGui.TextColored(deltaColor, $"{(plan.DeltaPercent >= 0 ? "+" : "")}{plan.DeltaPercent:F2}%");
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextSecondary, Truncate(plan.Summary, 60));
            if (ImGui.IsItemHovered() && plan.Summary.Length > 60)
            {
                ImGui.BeginTooltip();
                ImGui.TextUnformatted(plan.Summary);
                ImGui.EndTooltip();
            }
        }
    }

    private void StartSweep(GearSnapshot snapshot)
    {
        _sweeping = true;
        _sweepError = null;
        Task.Run(() =>
        {
            try
            {
                _results = MeldSweepOptimizer.Sweep(snapshot);
                _resultsUtc = DateTime.UtcNow;
            }
            catch (Exception ex)
            {
                _sweepError = ex.Message;
            }
            finally
            {
                _sweeping = false;
            }
        });
    }

    private static void DrawBreakpointsPanel(GearSnapshot snapshot)
    {
        var priority = BalancePriorities.For(snapshot.JobId);
        var speedStat = priority.SpeedStat;
        CharonTheme.SectionHeader($"GCD Breakpoints — {GearStatIds.Name(speedStat)}");

        if (snapshot.Pieces.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextSecondary, "No gear data.");
            return;
        }

        var aggregate = GearStatAggregator.Aggregate(snapshot);
        // Tier tables live in character-total terms: prefer the LIVE attribute (food-inclusive),
        // fall back to naked floor + gear.
        var speed = snapshot.LiveStats?.TryGetValue(speedStat, out var live) == true && live > 0
            ? live
            : MeldDpsModel.CharacterTotal(aggregate.Totals, speedStat, snapshot.Level);

        foreach (var tier in GcdBreakpoints.Window(speed, snapshot.Level))
        {
            var isCurrent = speed >= tier.SpeedFrom && speed <= tier.SpeedTo;
            var color = isCurrent ? CharonTheme.Accent : CharonTheme.TextSecondary;
            var range = tier.SpeedTo >= 5999 ? $"{tier.SpeedFrom}+" : $"{tier.SpeedFrom} – {tier.SpeedTo}";
            ImGui.TextColored(color, $"{tier.GcdSeconds:F2}   {range}{(isCurrent ? $"   ← current: {speed}" : "")}");
        }

        DrawTierVerdict(aggregate.Totals, speed, snapshot.Level, priority);
    }

    private static void DrawTierVerdict(
        IReadOnlyDictionary<uint, int> totals, int speed, int level, BalancePriorities.JobPriority priority)
    {
        var points = GcdBreakpoints.PointsToNextTier(speed, level);
        if (points == int.MaxValue)
            return;

        var melds = (points + 53) / 54;
        var topStat = priority.Order[0];
        if (topStat == priority.SpeedStat)
        {
            ImGui.TextColored(CharonTheme.StatusGreen,
                $"Next tier: +{points} {GearStatIds.Name(priority.SpeedStat)} ≈ {melds} meld{(melds == 1 ? "" : "s")} — speed-first job, take it.");
            return;
        }

        var candidate = new Dictionary<uint, int>(totals);
        candidate.TryGetValue(priority.SpeedStat, out var speedNow);
        candidate[priority.SpeedStat] = Math.Max(speedNow, speed) + (melds * 54);
        candidate.TryGetValue(topStat, out var topNow);
        candidate[topStat] = topNow - (melds * 54);

        var delta = MeldDpsModel.DeltaPercent(totals, candidate, level, priority.SpeedStat);
        var worth = delta > 0;
        ImGui.TextColored(worth ? CharonTheme.StatusGreen : CharonTheme.StatusYellow,
            $"Next tier: +{points} {GearStatIds.Name(priority.SpeedStat)} ≈ {melds} meld{(melds == 1 ? "" : "s")} from {GearStatIds.Name(topStat)} → {(delta >= 0 ? "+" : "")}{delta:F2}% — {(worth ? "worth it" : "not worth it")}");
    }

    // ── aggregate stats ─────────────────────────────────────────────────────

    private static readonly uint[] AggregateRows =
    {
        GearStatIds.Strength, GearStatIds.Dexterity, GearStatIds.Vitality,
        GearStatIds.Intelligence, GearStatIds.Mind,
        GearStatIds.CriticalHit, GearStatIds.Determination, GearStatIds.DirectHit,
        GearStatIds.SkillSpeed, GearStatIds.SpellSpeed,
        GearStatIds.Tenacity, GearStatIds.Piety,
    };

    private static void DrawAggregatePanel(GearSnapshot snapshot)
    {
        CharonTheme.SectionHeader("Aggregate Stats (substats shown as character totals: naked base + gear + melds)");
        if (snapshot.Pieces.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextSecondary, "No gear data.");
            return;
        }

        var aggregate = GearStatAggregator.Aggregate(snapshot);
        var relevant = GearStatRelevance.For(snapshot.JobId);

        if (!ImGui.BeginTable("##meldagg", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
            return;

        ImGui.TableSetupColumn("Stat", ImGuiTableColumnFlags.WidthFixed, 130f);
        ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, 70f);
        ImGui.TableSetupColumn("Derived", ImGuiTableColumnFlags.WidthFixed, 230f);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();

        foreach (var statId in AggregateRows)
        {
            if (!aggregate.Totals.TryGetValue(statId, out var total) || total == 0)
                continue;

            var isRelevant = relevant.Contains(statId);
            var color = isRelevant ? CharonTheme.TextPrimary : CharonTheme.TextDisabled;

            // Everything displays as CHARACTER totals so the table matches the in-game Character
            // window: the LIVE attribute when available (includes naked base, job/clan modifiers,
            // traits, food — none gear-derivable), else the best gear-side estimate (floor + gear
            // for substats, gear-only for mains).
            var isSubstat = Array.IndexOf(GearStatIds.MeldableSubstats, statId) >= 0;
            var displayTotal = snapshot.LiveStats?.TryGetValue(statId, out var liveValue) == true && liveValue > 0
                ? liveValue
                : isSubstat ? total + StatConversions.SubstatFloor(statId, snapshot.Level) : total;

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(color, StatDisplayName(statId));
            ImGui.TableNextColumn();
            ImGui.TextColored(color, displayTotal.ToString());
            ImGui.TableNextColumn();
            ImGui.TextColored(isRelevant ? new Vector4(0.72f, 0.78f, 0.85f, 1f) : CharonTheme.TextDisabled,
                DerivedText(statId, displayTotal, snapshot.Level));
            ImGui.TableNextColumn();
            DrawStatusCell(statId, aggregate, isRelevant);
        }

        ImGui.EndTable();
    }

    private static string DerivedText(uint statId, int total, int level) => statId switch
    {
        GearStatIds.CriticalHit =>
            $"chance {StatConversions.CritChancePercent(total, level):F1}% · dmg {StatConversions.CritDamagePercent(total, level):F1}%",
        GearStatIds.Determination =>
            $"+{StatConversions.DeterminationBonusPercent(total, level):F1}% dmg",
        GearStatIds.DirectHit =>
            $"rate {StatConversions.DirectHitRatePercent(total, level):F1}%",
        GearStatIds.SkillSpeed or GearStatIds.SpellSpeed =>
            $"GCD {StatConversions.GcdSeconds(total, level):F2} · +{StatConversions.SpeedBonusPercent(total, level):F1}%",
        GearStatIds.Tenacity =>
            $"+{StatConversions.TenacityBonusPercent(total, level):F1}% dmg/mit",
        GearStatIds.Piety =>
            $"{StatConversions.PietyMpPerTick(total, level)} MP/tick",
        _ => "—",
    };

    private static void DrawStatusCell(uint statId, GearStatAggregator.AggregateResult aggregate, bool isRelevant)
    {
        string? overcapText = null;
        foreach (var overcap in aggregate.Overcaps)
        {
            if (overcap.StatId != statId)
                continue;
            overcapText = overcapText == null
                ? $"overcap: {SlotLabel(overcap.Slot)} +{overcap.WastedPoints}"
                : overcapText + $", {SlotLabel(overcap.Slot)} +{overcap.WastedPoints}";
        }

        if (overcapText != null)
            ImGui.TextColored(CharonTheme.StatusRed, overcapText + " wasted");
        else if (isRelevant)
            ImGui.TextColored(CharonTheme.StatusGreen, "good");
        else
            ImGui.TextColored(CharonTheme.TextDisabled, "—");
    }

    private static string StatDisplayName(uint statId) => statId switch
    {
        GearStatIds.Strength => "Strength",
        GearStatIds.Dexterity => "Dexterity",
        GearStatIds.Vitality => "Vitality",
        GearStatIds.Intelligence => "Intelligence",
        GearStatIds.Mind => "Mind",
        GearStatIds.CriticalHit => "Critical Hit",
        GearStatIds.Determination => "Determination",
        GearStatIds.DirectHit => "Direct Hit",
        GearStatIds.SkillSpeed => "Skill Speed",
        GearStatIds.SpellSpeed => "Spell Speed",
        GearStatIds.Tenacity => "Tenacity",
        GearStatIds.Piety => "Piety",
        _ => GearStatIds.Name(statId),
    };

    private static string SlotLabel(GearSlotId slot) => slot switch
    {
        GearSlotId.MainHand => "Weapon",
        GearSlotId.OffHand => "Offhand",
        GearSlotId.RingL => "Ring L",
        GearSlotId.RingR => "Ring R",
        _ => slot.ToString(),
    };

    // ── crafter / gatherer planner ──────────────────────────────────────────

    private void UpdateCraftPlan(GearSnapshot snapshot)
    {
        var goals = _config.Melds;
        var key = $"{goals.Craftsmanship}/{goals.Control}/{goals.Cp}/{goals.Gathering}/{goals.Perception}/{goals.Gp}/{goals.Overmelds}";
        if (_craftPlan != null && ReferenceEquals(_craftPlanFor, snapshot) && key == _craftPlanGoals)
            return;
        _craftPlan = snapshot.Pieces.Count == 0 ? null : CraftMeldPlanner.Plan(snapshot, goals.ToTargets(), goals.Overmelds);
        _craftPlanFor = snapshot;
        _craftPlanGoals = key;
    }

    private void DrawCraftSection(GearSnapshot snapshot)
    {
        var goals = _config.Melds;
        CharonTheme.SectionHeader(snapshot.Family == JobFamily.Crafter ? "Crafter goals" : "Gatherer goals");
        ImGui.TextColored(CharonTheme.TextDim,
            "Character totals, as the Character window shows them. 0 = no goal: that stat just gets what is left over.");

        var changed = false;
        if (snapshot.Family == JobFamily.Crafter)
        {
            changed |= GoalInput("Craftsmanship", goals.Craftsmanship, v => goals.Craftsmanship = v);
            changed |= GoalInput("Control", goals.Control, v => goals.Control = v);
            changed |= GoalInput("CP", goals.Cp, v => goals.Cp = v);
        }
        else
        {
            changed |= GoalInput("Gathering", goals.Gathering, v => goals.Gathering = v);
            changed |= GoalInput("Perception", goals.Perception, v => goals.Perception = v);
            changed |= GoalInput("GP", goals.Gp, v => goals.Gp = v);
            ImGui.SameLine();
            CharonTheme.HelpMarker("Defaults are the 7.4–7.58 gatherer breakpoints: Gathering 5400 / 5643 / 5886, Perception 5090, GP 1000. They move with each patch.");
        }

        var overmelds = goals.Overmelds;
        if (ImGui.Checkbox("Plan overmelds (up to five sockets on gear that allows it)", ref overmelds))
        {
            goals.Overmelds = overmelds;
            changed = true;
        }

        if (changed)
        {
            _save();
            UpdateCraftPlan(snapshot);
        }

        if (_craftPlan is not { } plan)
            return;

        ImGui.Spacing();
        ImGui.TextColored(plan.Stats.All(l => l.Reached) ? CharonTheme.StatusGreen : CharonTheme.StatusYellow, plan.Summary);
        if (plan.GearOnly)
            ImGui.TextColored(CharonTheme.StatusYellow, "Live stats were not readable: figures are the gear's share only, without the character's own base.");

        if (ImGui.BeginTable("##craftstats", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("Stat", ImGuiTableColumnFlags.WidthFixed, 130f);
            ImGui.TableSetupColumn("Now", ImGuiTableColumnFlags.WidthFixed, 80f);
            ImGui.TableSetupColumn("After the plan", ImGuiTableColumnFlags.WidthFixed, 110f);
            ImGui.TableSetupColumn("Goal", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();
            foreach (var line in plan.Stats)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(GearStatIds.Name(line.StatId));
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(line.Now.ToString());
                ImGui.TableNextColumn();
                var delta = line.Planned - line.Now;
                ImGui.TextColored(delta > 0 ? CharonTheme.StatusGreen : delta < 0 ? CharonTheme.StatusRed : CharonTheme.TextSecondary,
                    delta == 0 ? line.Planned.ToString() : $"{line.Planned} ({delta:+0;-0})");
                ImGui.TableNextColumn();
                if (line.Target <= 0)
                    ImGui.TextColored(CharonTheme.TextDim, "—");
                else
                    ImGui.TextColored(line.Reached ? CharonTheme.StatusGreen : CharonTheme.StatusYellow,
                        line.Reached ? $"{line.Target} reached" : $"{line.Target} — {line.Target - line.Planned} short");
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        CharonTheme.SectionHeader("Sockets");
        if (ImGui.BeginTable("##craftsockets", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("Piece", ImGuiTableColumnFlags.WidthFixed, 200f);
            ImGui.TableSetupColumn("Planned sockets", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("To do", ImGuiTableColumnFlags.WidthFixed, 150f);
            ImGui.TableHeadersRow();
            foreach (var piece in plan.Pieces)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Truncate($"{SlotLabel(piece.Slot)}: {piece.Name}{(piece.Hq ? " (HQ)" : "")}", 30));
                ImGui.TableNextColumn();
                for (var i = 0; i < piece.Sockets.Count; i++)
                {
                    if (i > 0)
                        ImGui.SameLine();
                    var socket = piece.Sockets[i];
                    var kept = i < piece.Keep;
                    ImGui.TextColored(kept ? CharonTheme.TextSecondary : socket.Overmeld ? CharonTheme.StatusYellow : CharonTheme.StatusGreen,
                        $"{Short(socket.StatId)} {Roman(socket.Grade)}{(socket.Overmeld ? $" {socket.Percent}%" : "")}");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip(SocketText(socket, kept));
                }

                if (piece.Sockets.Count == 0)
                    ImGui.TextColored(CharonTheme.TextDim, "nothing to meld");
                ImGui.TableNextColumn();
                if (!piece.Changed)
                    ImGui.TextColored(CharonTheme.TextDim, "already right");
                else if (piece.NeedsRetrieval)
                    ImGui.TextColored(CharonTheme.StatusRed, $"retrieve, then meld {piece.Sockets.Count - piece.Keep}");
                else
                    ImGui.TextColored(CharonTheme.StatusGreen, $"meld {piece.Sockets.Count - piece.Keep}");
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        CharonTheme.SectionHeader("Materia to buy");
        if (plan.Materia.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextDim, "None — nothing left to meld.");
            return;
        }

        if (ImGui.BeginTable("##craftmateria", 4, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH))
        {
            ImGui.TableSetupColumn("Materia", ImGuiTableColumnFlags.WidthFixed, 180f);
            ImGui.TableSetupColumn("Sockets", ImGuiTableColumnFlags.WidthFixed, 70f);
            ImGui.TableSetupColumn("On average", ImGuiTableColumnFlags.WidthFixed, 90f);
            ImGui.TableSetupColumn("To be 90% sure", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();
            foreach (var need in plan.Materia)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted($"{GearStatIds.Name(need.StatId)} {Roman(need.Grade)}");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(need.Sockets.ToString());
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(double.IsInfinity(need.Expected) ? "—" : $"{need.Expected:0.#}");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(need.Sure == int.MaxValue ? "—" : need.Sure.ToString());
            }

            ImGui.EndTable();
        }

        ImGui.TextColored(CharonTheme.TextDim,
            "Overmeld odds: the game's MateriaJoinRate sheet (grades I–X) and Teamcraft's table (XI, XII); HQ gear takes them more often.");
    }

    private static bool GoalInput(string label, int value, Action<int> set)
    {
        ImGui.SetNextItemWidth(110f);
        var edited = value;
        if (!ImGui.InputInt($"{label}##meldgoal", ref edited, 10, 100))
            return false;
        set(Math.Clamp(edited, 0, 99999));
        return true;
    }

    private static void DrawCraftTooltip(GearPiece piece, PiecePlan plan)
    {
        ImGui.BeginTooltip();
        ImGui.TextColored(CharonTheme.Accent, piece.Name + (piece.Hq ? " (HQ)" : ""));
        ImGui.TextColored(CharonTheme.TextSecondary,
            $"Item Level {piece.Ilvl} · {piece.GuaranteedSockets} guaranteed socket(s){(piece.AdvancedMeldingPermitted ? ", overmelds allowed" : "")}");
        ImGui.Separator();
        ImGui.TextColored(CharonTheme.TextDim, "NOW");
        if (piece.Melds.Count == 0)
            ImGui.TextColored(CharonTheme.TextDim, "no materia");
        for (var i = 0; i < piece.Melds.Count; i++)
            ImGui.Text($"socket {i + 1}: +{piece.Melds[i].Value} {GearStatIds.Name(piece.Melds[i].StatId)} ({Roman(piece.Melds[i].Grade)})");
        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextDim, "PLANNED");
        for (var i = 0; i < plan.Sockets.Count; i++)
            ImGui.TextColored(i < plan.Keep ? CharonTheme.TextSecondary : CharonTheme.StatusGreen, SocketText(plan.Sockets[i], i < plan.Keep));
        if (plan.NeedsRetrieval)
            ImGui.TextColored(CharonTheme.StatusRed, "Holds materia outside the plan: retrieve it first.");
        ImGui.EndTooltip();
    }

    private static string SocketText(PlannedSocket socket, bool kept)
    {
        var odds = socket.Overmeld
            ? $" — overmeld {socket.Percent}%, ~{OvermeldOdds.Expected(socket.Percent):0.#} materia on average, {OvermeldOdds.SureCount(socket.Percent)} to be 90% sure"
            : " — guaranteed";
        var capped = socket.Effective < socket.Value ? $" (only +{socket.Effective} fits under the cap)" : "";
        return $"socket {socket.Index + 1}: +{socket.Value} {GearStatIds.Name(socket.StatId)} ({Roman(socket.Grade)}){capped}{odds}{(kept ? " — already there" : "")}";
    }

    private static string Short(uint statId) => statId switch
    {
        GearStatIds.Craftsmanship => "Craft",
        GearStatIds.Control => "Ctrl",
        GearStatIds.Gathering => "Gath",
        GearStatIds.Perception => "Perc",
        _ => GearStatIds.Name(statId),
    };

    private static readonly string[] Numerals = { "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII" };

    private static string Roman(int grade) => grade >= 1 && grade <= Numerals.Length ? Numerals[grade - 1] : grade.ToString();

    private static string Truncate(string text, int max)
        => text.Length <= max ? text : text[..(max - 1)] + "…";
}
