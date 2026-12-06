using System;
using System.Collections.Generic;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Charon.Services.Game;

/// <summary>
/// No UI fade: keeps the game's full-screen black / white / event fades from being drawn. They are the game's
/// own windows <c>FadeMiddle</c> and <c>FadeBack</c> (addon names in the game executable; they have no layout
/// file, so they are built in code). Right before each one is drawn its root node's alpha is set to 0, so
/// the fade still runs - the game's own timing is untouched - but paints nothing. When switched off the
/// alpha Charon found is put back, only while the node still reads Charon's 0.
/// XASlave's No UI Fade hooks the native fade functions instead (AGPL: the idea only; its signatures are not
/// readable and were not used). Whether hiding the window's nodes is enough for these windows is NOT
/// verified in game: the first time each one is seen its node count and root alpha are logged, and a window
/// with no nodes cannot be hidden this way - the status says so.
/// </summary>
public sealed unsafe class UiFadeSuppressor : IDisposable
{
    public static readonly string[] Addons = ["FadeMiddle", "FadeBack"];

    private readonly IAddonLifecycle _lifecycle;
    private readonly IGameGui _gameGui;
    private readonly Func<bool> _enabled;
    private readonly Func<bool> _xaSlaveOn;
    private readonly IPluginLog _log;
    private readonly Dictionary<string, byte> _saved = new();
    private readonly HashSet<string> _seen = new();
    private readonly Dictionary<string, int> _hidden = new();
    private string _noNodes = string.Empty;

    public UiFadeSuppressor(IAddonLifecycle lifecycle, IGameGui gameGui, Func<bool> enabled, Func<bool> xaSlaveOn,
        IPluginLog log)
    {
        _lifecycle = lifecycle;
        _gameGui = gameGui;
        _enabled = enabled;
        _xaSlaveOn = xaSlaveOn;
        _log = log;
        _lifecycle.RegisterListener(AddonEvent.PreDraw, Addons, OnPreDraw);
    }

    public string Status
    {
        get
        {
            if (!_enabled())
                return "off";
            if (_xaSlaveOn())
                return "standing down — XASlave's No UI Fade is on in this client";
            var parts = new List<string>();
            foreach (var name in Addons)
                parts.Add($"{name} {(_hidden.TryGetValue(name, out var n) ? $"hidden {n}x" : "not seen yet")}");
            var text = "on — " + string.Join(", ", parts);
            return _noNodes.Length == 0 ? text : text + $" · {_noNodes} has no nodes, so it cannot be hidden this way";
        }
    }

    /// <summary>Puts back what Charon changed once the switch is off. Call every frame (cheap).</summary>
    public void Update()
    {
        if (_saved.Count > 0 && (!_enabled() || _xaSlaveOn()))
            RestoreAll();
    }

    public void Dispose()
    {
        _lifecycle.UnregisterListener(AddonEvent.PreDraw, Addons, OnPreDraw);
        RestoreAll();
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args)
    {
        try
        {
            var unit = (AtkUnitBase*)args.Addon.Address;
            if (unit == null)
                return;
            var name = args.AddonName;
            var root = unit->RootNode;

            if (_seen.Add(name))
                _log.Info($"No UI fade: {name} seen — {unit->UldManager.NodeListCount} nodes, root alpha {(root == null ? -1 : root->Color.A)}, visible {unit->IsVisible}");

            if (!_enabled() || _xaSlaveOn())
                return;
            if (root == null || unit->UldManager.NodeListCount == 0)
            {
                _noNodes = name;
                return;
            }

            if (root->Color.A == 0)
                return;
            if (!_saved.ContainsKey(name))
                _saved[name] = root->Color.A;
            root->Color.A = 0;
            _hidden[name] = _hidden.TryGetValue(name, out var n) ? n + 1 : 1;
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "No UI fade: hiding a fade failed");
        }
    }

    private void RestoreAll()
    {
        foreach (var (name, alpha) in _saved)
        {
            var addon = _gameGui.GetAddonByName(name);
            if (addon.IsNull)
                continue;
            var root = ((AtkUnitBase*)addon.Address)->RootNode;
            if (root != null && root->Color.A == 0)
                root->Color.A = alpha;
        }

        _saved.Clear();
    }
}
