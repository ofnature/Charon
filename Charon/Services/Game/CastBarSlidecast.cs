using System;
using System.Numerics;
using Charon.Features.Tweaks;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Charon.Services.Game;

/// <summary>
/// Draws the slidecast marker over the game's own cast bar (<c>_CastBar</c>) while the local player is
/// casting: a line where the remaining cast time equals the slidecast window, amber until the cast has
/// passed it, then green ("you can move now"). Nothing of the game's window is changed; the marker is
/// drawn underneath every ImGui window, over the game. The bar's fill is found by watching it grow
/// (<see cref="CastFillFinder"/>) during the first cast, so nothing is drawn until then. Stands down
/// while XASlave's Better cast bar is on.
/// </summary>
public sealed unsafe class CastBarSlidecast
{
    private const uint Amber = 0xFF3FB8FF; // ABGR
    private const uint Green = 0xFF6EE06E;
    private const float LineWidth = 3f;

    private readonly CharonConfig _config;
    private readonly IGameGui _gameGui;
    private readonly IObjectTable _objects;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IPluginLog _log;
    private readonly CastFillFinder _finder = new();

    private bool _casting;
    private float _lastCurrent;
    private uint _lastAction;

    public string Status { get; private set; } = "off";

    public CastBarSlidecast(CharonConfig config, IGameGui gameGui, IObjectTable objects, XaSlaveSettings xaSlave,
        IPluginLog log)
    {
        _config = config;
        _gameGui = gameGui;
        _objects = objects;
        _xaSlave = xaSlave;
        _log = log;
    }

    /// <summary>Call from the ImGui draw callback.</summary>
    public void Draw()
    {
        try
        {
            DrawMarker();
        }
        catch (Exception ex)
        {
            Status = $"failed ({ex.Message})";
        }
    }

    private void DrawMarker()
    {
        if (!_config.CastBarSlidecastEnabled)
        {
            Status = "off";
            return;
        }

        if (_xaSlave.IsOn("BetterCastBarEnabled"))
        {
            Status = "standing down — XASlave's Better cast bar is on in this client";
            return;
        }

        var player = _objects.LocalPlayer;
        if (player == null || !player.IsCasting || player.TotalCastTime <= 0)
        {
            _casting = false;
            Status = _finder.Index is { } found
                ? $"waiting for a cast (fill is node #{found}, {_finder.FullWidth:0} px)"
                : "waiting for a cast — the first one finds the bar";
            return;
        }

        var current = player.CurrentCastTime;
        var total = player.TotalCastTime;
        if (!_casting || current < _lastCurrent || player.CastActionId != _lastAction)
            _finder.NewCast();
        _casting = true;
        _lastCurrent = current;
        _lastAction = player.CastActionId;

        var unit = (AtkUnitBase*)_gameGui.GetAddonByName("_CastBar").Address;
        if (unit == null || !unit->IsReady || !unit->IsVisible)
        {
            Status = "casting, but the game's cast bar is hidden";
            return;
        }

        var nodes = unit->UldManager.NodeList;
        var count = unit->UldManager.NodeListCount;
        if (nodes == null)
            return;

        var fraction = current / total;
        if (_finder.Index == null)
        {
            for (var i = 0; i < count; i++)
            {
                var node = nodes[i];
                if (node == null || !node->IsVisible())
                    continue;
                if (node->Type is not (NodeType.Image or NodeType.NineGrid))
                    continue;
                _finder.Observe(i, fraction, node->Width * node->ScaleX);
            }

            if (_finder.Index is { } index)
                _log.Info($"Cast bar: the fill is node #{index} of {count} ({_finder.FullWidth:0} px full)");
            Status = "casting — finding the bar's fill";
            return;
        }

        if (_finder.Index >= count || nodes[_finder.Index.Value] == null)
        {
            Status = "the cast bar changed shape; finding the fill again";
            _finder.Reset();
            return;
        }

        var ms = Math.Clamp(_config.CastBarSlidecastMs, Slidecast.MinMs, Slidecast.MaxMs);
        if (Slidecast.MarkerFraction(total, ms) is not { } marker)
        {
            Status = $"casting — too short for a marker (under {ms} ms)";
            return;
        }

        var fill = nodes[_finder.Index.Value];
        var scale = unit->Scale;
        var left = new Vector2(fill->ScreenX, fill->ScreenY);
        var width = _finder.FullWidth * scale;
        var height = fill->Height * fill->ScaleY * scale;
        var x = left.X + (width * marker);
        var past = Slidecast.PastMarker(current, total, ms);

        var draw = ImGui.GetBackgroundDrawList();
        draw.AddLine(new Vector2(x, left.Y - 2), new Vector2(x, left.Y + height + 2), past ? Green : Amber, LineWidth);
        Status = past ? "casting — past the marker, free to move" : $"casting — marker at {marker:P0} of the bar";
    }
}
