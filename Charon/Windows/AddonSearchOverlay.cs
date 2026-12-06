using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Charon.Services.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Charon.Windows;

/// <summary>
/// A search bar riding a game window's title bar - the Free Company chest (the FCCH idea, reimplemented)
/// and the bags: a frameless ImGui input anchored over the first VISIBLE window of the names given;
/// whatever is typed dims the slots that don't match (<see cref="ChestSearchFilter"/>,
/// <see cref="BagSearchFilter"/>). Opened/closed by the plugin from the window's visibility, so it can
/// never outlive the window it decorates.
/// </summary>
public sealed unsafe class AddonSearchOverlay : Window
{
    private const float BarWidth = 200f;

    private readonly IGameGui _gameGui;
    private readonly string[] _addonNames;
    private readonly string _hint;

    public AddonSearchOverlay(IGameGui gameGui, string id, string hint, params string[] addonNames)
        : base($"##{id}")
    {
        _gameGui = gameGui;
        _addonNames = addonNames;
        _hint = hint;

        Flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoBackground
                | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings
                | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav
                | ImGuiWindowFlags.NoMove;
        RespectCloseHotkey = false;
        IsOpen = false;
    }

    /// <summary>The live query, read by the plugin tick and fed to the filter.</summary>
    public string Query { get; private set; } = string.Empty;

    /// <summary>True while one of the windows it rides is on screen.</summary>
    public bool AnyVisible() => Visible() != null;

    private AtkUnitBase* Visible()
    {
        foreach (var name in _addonNames)
        {
            var addon = _gameGui.GetAddonByName(name);
            if (!addon.IsNull && addon.IsVisible)
                return (AtkUnitBase*)addon.Address;
        }

        return null;
    }

    public override void PreDraw()
    {
        var unit = Visible();
        if (unit == null)
            return;

        var header = unit->WindowHeaderCollisionNode;
        var root = unit->RootNode;
        if (header == null || root == null)
            return;

        // Centered on the title bar, like the game's own retainer/inventory search fields.
        var scale = unit->Scale;
        var barWidth = MathF.Min(BarWidth * scale, header->Width * scale * 0.5f);
        var x = unit->X + (root->Width / 2f) * scale - barWidth / 2f;
        var y = unit->Y + (header->Y + header->Height / 2f) * scale - 12f;

        Position = new Vector2(x, y);
        PositionCondition = ImGuiCond.Always;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(barWidth, 0),
            MaximumSize = new Vector2(barWidth, 60f),
        };
    }

    public override void Draw()
    {
        ImGui.SetNextItemWidth(-1);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 10f);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.05f, 0.05f, 0.07f, 0.85f));
        var query = Query;
        if (ImGui.InputTextWithHint("##search", _hint, ref query, 64))
            Query = query;
        ImGui.PopStyleColor();
        ImGui.PopStyleVar();
    }

    public override void OnClose() => Query = string.Empty;
}
