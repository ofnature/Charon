using System;
using System.Collections.Generic;
using System.Linq;
using Charon.Features.Camp;
using Charon.Services.Game;
using Dalamud.Bindings.ImGui;

namespace Charon.Windows;

/// <summary>
/// The camp's controls: set / break, the spread and the leash, who stays, and how each camper is doing.
/// One body, drawn by the main window's Camp page AND by the Camp edge tab, so the two never disagree.
/// </summary>
public static class CampView
{
    /// <param name="fleet">The LAN roster's toons (name, online), this toon excluded.</param>
    /// <param name="party">Names in this toon's party, for the "my party" button.</param>
    /// <param name="display">The main window's name scrambler, so screenshots stay safe.</param>
    public static void Draw(CharonConfig config, Action save, CampService camp,
        IReadOnlyList<(string Name, bool Online)> fleet, IReadOnlyList<string> party, Func<string, string> display)
    {
        var now = DateTime.UtcNow;

        // ---- this toon's own state ----
        if (camp.Camping)
        {
            ImGui.TextColored(CharonTheme.AccentCyan, $"● Staying at {display(camp.CampingUnder)}'s camp");
            ImGui.TextWrapped(Scramble(camp.Status, camp.CampingUnder, display));
            ImGui.Spacing();
            ImGui.TextColored(CharonTheme.TextDim, "The driver sets and breaks the camp. Follow is paused while camping.");
            DrawDebugSelf(camp, display);
            return;
        }

        // ---- driver controls ----
        if (camp.Driving)
        {
            ImGui.PushStyleColor(ImGuiCol.Button, CharonTheme.WithAlpha(CharonTheme.AccentRose, 0.55f));
            if (ImGui.Button("Break camp##camp", new System.Numerics.Vector2(130f, 0f)))
                camp.BreakCamp("broken by hand");
            ImGui.PopStyleColor();
            ImGui.SameLine();
            if (ImGui.Button("Move camp here##camp"))
                camp.SetCampHere();
            ImGui.TextColored(CharonTheme.StatusGreen, camp.Status);
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Button, CharonTheme.WithAlpha(CharonTheme.Accent, 0.55f));
            if (ImGui.Button("Set camp here##camp", new System.Numerics.Vector2(130f, 0f)))
                camp.SetCampHere();
            ImGui.PopStyleColor();
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextDim, camp.Status);
        }

        ImGui.TextColored(CharonTheme.TextDim, camp.MoverStatus);
        ImGui.Spacing();

        // ---- spread and leash ----
        ImGui.SetNextItemWidth(160f);
        var spread = CampPolicy.ClampSpread(config.CampSpread);
        if (ImGui.SliderFloat("Spread##camp", ref spread, CampPolicy.MinSpread, CampPolicy.MaxSpread, "±%.1f y"))
        {
            config.CampSpread = CampPolicy.ClampSpread(spread);
            config.CampLeash = CampPolicy.ClampLeash(config.CampLeash, config.CampSpread);
            save();
            camp.Resend();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Each toon gets its own random spot this far from the camp, a new one after every fight,\n"
                             + "so they do not stand stacked. Spots are always measured from the camp, never from\n"
                             + "where a toon ended up, so nobody drifts outward fight by fight.");

        ImGui.SetNextItemWidth(160f);
        var leash = CampPolicy.ClampLeash(config.CampLeash, config.CampSpread);
        if (ImGui.SliderFloat("Combat leash##camp", ref leash, Math.Max(CampPolicy.MinLeash, spread + 2f), CampPolicy.MaxLeash, "%.0f y"))
        {
            config.CampLeash = CampPolicy.ClampLeash(leash, config.CampSpread);
            save();
            camp.Resend();
        }

        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("In combat a toon stays inside this circle around the camp. It still dodges.\n"
                             + "Melee may walk to a mob that is inside the circle (to get behind it);\n"
                             + "everyone else fights from where they stand. When the fight ends they walk back to a spot.");

        ImGui.Spacing();

        // ---- who stays ----
        ImGui.TextColored(CharonTheme.TextSecondary, "Who stays at camp");
        ImGui.SameLine();
        if (ImGui.SmallButton("My party##camp"))
        {
            config.CampMembers = party.Where(n => fleet.Any(f => f.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).ToList();
            save();
            camp.Resend();
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("None##camp"))
        {
            config.CampMembers = new List<string>();
            save();
            camp.Resend();
        }

        if (fleet.Count == 0)
            ImGui.TextColored(CharonTheme.TextDim, "No fleet toons on the LAN roster (Daedalus).");

        var board = camp.Driving
            ? camp.Board(now).ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, CampBoardRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, online) in fleet)
        {
            var ticked = config.CampMembers.Contains(name, StringComparer.OrdinalIgnoreCase);
            if (ImGui.Checkbox($"{display(name)}##camp{name}", ref ticked))
            {
                config.CampMembers.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (ticked)
                    config.CampMembers.Add(name);
                save();
                camp.Resend();
            }

            ImGui.SameLine();
            if (!online)
                ImGui.TextColored(CharonTheme.TextMuted, "offline");
            else if (board.TryGetValue(name, out var row) && row.HeardUtc != null)
                ImGui.TextColored(row.Mode == "coming back in" ? CharonTheme.StatusYellow : CharonTheme.StatusGreen,
                    $"{row.Mode} · {row.Distance:F1}y from camp");
            else if (ticked && camp.Driving)
                ImGui.TextColored(CharonTheme.TextDim, "not heard");
        }

        // Ticked toons the roster does not list right now still count — show them so they can be unticked.
        foreach (var name in config.CampMembers.ToList())
        {
            if (fleet.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                continue;

            var ticked = true;
            if (ImGui.Checkbox($"{display(name)}##campx{name}", ref ticked) && !ticked)
            {
                config.CampMembers.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                save();
                camp.Resend();
            }

            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextMuted, "not on the roster");
        }

        DrawDebugBoard(camp, board.Values, display, now);
    }

    /// <summary>This toon's Camp Debug line and its working detail. Debug builds only: the compiler removes the
    /// call (arguments included) from a Release build, the <see cref="Components.TracePanel"/> pattern.</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void DrawDebugSelf(CampService camp, Func<string, string> display)
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(CharonTheme.AccentAmber, "Debug");
        ImGui.TextWrapped("Camp: " + Scramble(camp.Status, camp.CampingUnder, display));
        if (camp.Detail.Length > 0)
            ImGui.TextColored(CharonTheme.TextDim, camp.Detail);
    }

    /// <summary>On the driver: the Debug line each camper last sent, so all of them can be watched from one tab.
    /// Debug builds only.</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void DrawDebugBoard(CampService camp, IEnumerable<CampBoardRow> rows, Func<string, string> display,
        DateTime nowUtc)
    {
        ImGui.Spacing();
        ImGui.Separator();
        ImGui.TextColored(CharonTheme.AccentAmber, "Debug");
        ImGui.TextWrapped("Camp: " + camp.Status);
        foreach (var row in rows)
        {
            if (row.HeardUtc is not { } heard)
                continue;

            ImGui.TextColored(CharonTheme.TextSecondary, $"{display(row.Name)} ({(nowUtc - heard).TotalSeconds:F0}s ago)");
            ImGui.TextColored(CharonTheme.TextDim, "  " + (row.Detail.Length > 0 ? row.Detail : row.Mode));
        }
    }

    private static string Scramble(string text, string name, Func<string, string> display) =>
        name.Length == 0 ? text : text.Replace(name, display(name), StringComparison.OrdinalIgnoreCase);
}
