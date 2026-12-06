using System;
using Charon.Features.Tweaks;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;

namespace Charon.Services.Game;

/// <summary>
/// Repeats a teleport the game refused with LogMessage 1665 "Another teleport is already underway" while
/// nothing is under way (<see cref="TeleportLock"/>). The request being repeated is the last one anyone made -
/// Charon, another plugin or the player - seen by a hook on <c>Telepo.Teleport</c> (ClientStructs address;
/// the original always runs). The refusal comes from Dalamud's typed log-message event, never chat text.
/// A teleport that really is under way (casting, between areas, the zone changed) is never repeated, a
/// party teleport offer on screen keeps its flag, and two repeats per request is the limit. Each refusal is
/// logged with the state that decided it, since what holds the lock is not proven.
/// The idea is XASlave's Clear Teleportation Lock (AGPL: behaviour only).
/// </summary>
public sealed unsafe class TeleportLockFixer : IDisposable
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(1);

    private readonly Func<bool> _enabled;
    private readonly IChatGui _chat;
    private readonly ICondition _condition;
    private readonly IClientState _clientState;
    private readonly IObjectTable _objectTable;
    private readonly IGameGui _gameGui;
    private readonly Func<string> _offerAddonName;
    private readonly IPluginLog _log;
    private readonly Hook<Telepo.Delegates.Teleport>? _hook;

    private DateTime? _requestUtc;
    private uint _aetheryte;
    private byte _subIndex;
    private uint _requestTerritory;
    private int _attempts;
    private bool _retrying;
    private DateTime? _retryAtUtc;
    private string _last = string.Empty;

    public string Status { get; private set; } = "off";

    public TeleportLockFixer(Func<bool> enabled, IChatGui chat, ICondition condition, IClientState clientState,
        IObjectTable objectTable, IGameGui gameGui, Func<string> offerAddonName, IGameInteropProvider interop,
        IPluginLog log)
    {
        _enabled = enabled;
        _chat = chat;
        _condition = condition;
        _clientState = clientState;
        _objectTable = objectTable;
        _gameGui = gameGui;
        _offerAddonName = offerAddonName;
        _log = log;
        try
        {
            _hook = interop.HookFromAddress<Telepo.Delegates.Teleport>(Telepo.Addresses.Teleport.Value, Detour);
            _hook.Enable();
        }
        catch (Exception ex)
        {
            _hook = null;
            _log.Warning(ex, "Teleport lock: could not hook Telepo.Teleport");
        }

        _chat.LogMessage += OnLogMessage;
    }

    public void Dispose()
    {
        _chat.LogMessage -= OnLogMessage;
        _hook?.Dispose();
    }

    private bool Detour(Telepo* thisPtr, uint aetheryteId, byte subIndex)
    {
        try
        {
            if (!_retrying)
                _attempts = 0; // a new request, not one of ours
            _requestUtc = DateTime.UtcNow;
            _aetheryte = aetheryteId;
            _subIndex = subIndex;
            _requestTerritory = _clientState.TerritoryType;
        }
        catch
        {
            // recording is best effort; the teleport itself must always go through
        }

        return _hook!.Original(thisPtr, aetheryteId, subIndex);
    }

    private void OnLogMessage(ILogMessage message)
    {
        if (message.LogMessageId != TeleportLock.LockedMessageId || !_enabled())
            return;

        try
        {
            var now = DateTime.UtcNow;
            var telepo = Telepo.Instance();
            var flag = telepo != null && telepo->ActiveTeleportRequest;
            var offer = OfferShown();
            var busy = Busy();
            var action = TeleportLock.Decide(_requestUtc, now, _attempts, busy, flag, offer);
            _log.Info($"Teleport lock: the game said another teleport is under way (request to aetheryte {_aetheryte} "
                      + $"{(_requestUtc == null ? "never seen" : $"{(now - _requestUtc.Value).TotalSeconds:F1}s ago")}, "
                      + $"pending-request flag {flag}, offer dialog {(offer ? "up" : "not up")}, busy {busy}, try {_attempts}) -> {action}");

            switch (action)
            {
                case TeleportLockAction.ClearAndRetry:
                    telepo->ActiveTeleportRequest = false;
                    _retryAtUtc = now + RetryAfter;
                    _last = $"cleared the pending-request flag and repeating the teleport ({DateTime.Now:HH:mm:ss})";
                    break;
                case TeleportLockAction.Retry:
                    _retryAtUtc = now + RetryAfter;
                    _last = $"repeating the teleport ({DateTime.Now:HH:mm:ss})";
                    break;
                case TeleportLockAction.GiveUp:
                    _retryAtUtc = null;
                    _last = $"still refused after {TeleportLock.MaxAttempts} repeats — left alone ({DateTime.Now:HH:mm:ss})";
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Teleport lock: handling the refusal failed");
        }
    }

    public void Update(DateTime nowUtc)
    {
        if (!_enabled())
        {
            _retryAtUtc = null;
            Status = "off";
            return;
        }

        if (_hook == null)
        {
            Status = "Telepo.Teleport could not be hooked (see the log)";
            return;
        }

        if (_retryAtUtc != null && nowUtc >= _retryAtUtc)
        {
            _retryAtUtc = null;
            if (Busy() || _clientState.TerritoryType != _requestTerritory)
            {
                _last = "not repeated — a teleport started or the zone changed meanwhile";
            }
            else
            {
                _attempts++;
                _retrying = true;
                try
                {
                    var telepo = Telepo.Instance();
                    var ok = telepo != null && telepo->Teleport(_aetheryte, _subIndex);
                    _log.Info($"Teleport lock: repeated the teleport to aetheryte {_aetheryte} (try {_attempts}) — game answered {ok}");
                }
                finally
                {
                    _retrying = false;
                }
            }
        }

        Status = _last.Length == 0 ? "on — no teleport refused yet" : $"on — last: {_last}";
    }

    private bool Busy()
    {
        var player = _objectTable.LocalPlayer;
        return (player != null && player.IsCasting)
               || _condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51]
               || _clientState.TerritoryType != _requestTerritory;
    }

    private bool OfferShown()
    {
        var name = _offerAddonName();
        if (name.Length == 0)
            name = "SelectYesno"; // offer dialog not learned yet: any yes/no counts, to be safe
        var addon = _gameGui.GetAddonByName(name);
        return !addon.IsNull && addon.IsVisible;
    }
}
