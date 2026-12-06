using System;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Charon.Services.Game;

/// <summary>
/// Keeps the title screen on its menu: the game plays its intro movie once the title screen has been idle a
/// while, counted in <c>AgentLobby.IdleTime</c> (ClientStructs, 0x12A8), so the counter is held at zero while
/// logged out. A relaunched client sitting at the title screen then never covers the menu with the movie (auto
/// login presses Start on it). The mechanism is the one XASlave's Disable Title Screen Movie describes
/// (AGPL: behaviour only); it stands down while that option is on in this client.
/// </summary>
public sealed unsafe class TitleMovieGuard
{
    private readonly Func<bool> _enabled;
    private readonly IClientState _clientState;
    private readonly XaSlaveSettings _xaSlave;
    private long _highest;

    public string Status { get; private set; } = "off";

    public TitleMovieGuard(Func<bool> enabled, IClientState clientState, XaSlaveSettings xaSlave)
    {
        _enabled = enabled;
        _clientState = clientState;
        _xaSlave = xaSlave;
    }

    public void Update()
    {
        if (!_enabled())
        {
            Status = "off";
            return;
        }

        if (_xaSlave.IsOn("DisableTitleScreenMovieEnabled"))
        {
            Status = "standing down — XASlave's Disable Title Screen Movie is on in this client";
            return;
        }

        if (_clientState.IsLoggedIn)
        {
            Status = "on — acts on the title screen";
            return;
        }

        var agent = AgentLobby.Instance();
        if (agent == null || !agent->IsAgentActive())
        {
            Status = "on — the lobby is not open";
            return;
        }

        if (agent->IdleTime != 0)
        {
            _highest = Math.Max(_highest, agent->IdleTime);
            agent->IdleTime = 0;
        }

        Status = $"holding the title screen's idle timer at zero (highest reset from: {_highest})";
    }
}
