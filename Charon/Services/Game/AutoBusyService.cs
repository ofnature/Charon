using System;
using System.Collections.Generic;
using System.Linq;
using Charon.Features.Tweaks;
using Charon.Ipc;
using Dalamud.Game.Chat;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Info;

namespace Charon.Services.Game;

/// <summary>
/// Auto Busy for this character (<see cref="CharonConfig.AutoBusyFor"/>): keeps the online status on Busy so
/// strangers' trade requests, party invites and tells are turned away by the game itself
/// (<see cref="AutoBusyState"/> decides, the game's <c>/busy on|off</c> does it, the game's own
/// <c>InfoModule.OnlineStatusFlags</c> bit 12 is the proof).
///
/// Busy also turns away the FLEET, so it lifts itself for two minutes, on every Auto Busy toon, when:
///   - this box is about to send party invites to a toon that said it is Busy, or while Charon's Busy is on
///     here (<see cref="PrepareInvites"/> - the invites then wait <see cref="InviteLead"/>);
///   - this box was refused a trade or an invite because the other player is Busy (LogMessage 48 / 334 ...),
///     while some fleet toon has said it is Busy - a chat line says to try again;
///   - this box tried to invite while Charon's Busy is on here (4621 / 7342).
/// Toons announce their Busy on the <c>charon.busy</c> relay channel; a release is accepted from trusted
/// fleet toons only. Busy the player set is never lifted. Charon's Busy is left on when the plugin unloads
/// (a dev build reloads it constantly) and remembered per character, so it is known as Charon's next time.
/// The idea is XASlave's Auto Busy Status (AGPL: behaviour only).
/// </summary>
public sealed unsafe class AutoBusyService : IDisposable
{
    public static readonly TimeSpan InviteLead = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan TickEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan AnnounceEvery = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RefusalHintEvery = TimeSpan.FromSeconds(10);

    private readonly CharonConfig _config;
    private readonly Action _save;
    private readonly Func<ulong> _contentId;
    private readonly Func<string> _localName;
    private readonly Func<string, bool> _isTrusted;
    private readonly RelayClient _relay;
    private readonly XaSlaveSettings _xaSlave;
    private readonly IChatGui _chat;
    private readonly ICondition _condition;
    private readonly IObjectTable _objectTable;
    private readonly IPluginLog _log;
    private readonly BusyFleetBoard _fleet = new();

    private AutoBusyState _state = new(false);
    private ulong _owner;
    private DateTime _nextTickUtc;
    private DateTime _lastAnnounceUtc;
    private DateTime _lastRefusalUtc;
    private string _last = string.Empty;

    public AutoBusyService(CharonConfig config, Action save, Func<ulong> contentId, Func<string> localName,
        Func<string, bool> isTrusted, RelayClient relay, XaSlaveSettings xaSlave, IChatGui chat, ICondition condition,
        IObjectTable objectTable, IPluginLog log)
    {
        _config = config;
        _save = save;
        _contentId = contentId;
        _localName = localName;
        _isTrusted = isTrusted;
        _relay = relay;
        _xaSlave = xaSlave;
        _chat = chat;
        _condition = condition;
        _objectTable = objectTable;
        _log = log;
        _chat.LogMessage += OnLogMessage;
    }

    public string Status { get; private set; } = "off";

    /// <summary>Fleet toons that said they hold Charon's Busy recently, for the UI.</summary>
    public IReadOnlyList<string> FleetBusy => _fleet.Names(DateTime.UtcNow);

    public void Dispose() => _chat.LogMessage -= OnLogMessage;

    public void Update(DateTime nowUtc)
    {
        if (nowUtc < _nextTickUtc)
            return;
        _nextTickUtc = nowUtc + TickEvery;

        try
        {
            Tick(nowUtc);
        }
        catch (Exception ex)
        {
            Status = $"failed ({ex.Message})";
        }
    }

    private void Tick(DateTime nowUtc)
    {
        var id = _contentId();
        if (id == 0 || _objectTable.LocalPlayer == null)
        {
            Status = "not logged in";
            return;
        }

        if (id != _owner)
        {
            _owner = id;
            _state = new AutoBusyState(_config.AutoBusyApplied.Contains(id));
        }

        if (_condition[ConditionFlag.BetweenAreas] || _condition[ConditionFlag.BetweenAreas51]
            || _condition[ConditionFlag.OccupiedInCutSceneEvent] || _condition[ConditionFlag.WatchingCutscene78])
        {
            Status = $"waiting (loading or a cutscene) — {_state.Status}";
            return;
        }

        var enabled = _config.AutoBusyFor(id);
        if (enabled && _xaSlave.IsOn("AutoBusyStatusEnabled"))
        {
            Status = "standing down — XASlave's Auto Busy Status is on in this client";
            return;
        }

        var busy = BusyNow();
        var command = _state.Tick(enabled, busy, nowUtc);
        if (command != BusyCommand.None)
        {
            var text = command == BusyCommand.On ? "/busy on" : "/busy off";
            var sent = GameCommand.Send(text, _log);
            _log.Info($"Auto Busy: sent {text} ({_state.Status}){(sent ? string.Empty : " — the command could not be sent")}");
        }

        SyncApplied(id);

        if (_state.AppliedByUs && busy && nowUtc - _lastAnnounceUtc >= AnnounceEvery)
        {
            _lastAnnounceUtc = nowUtc;
            var me = _localName();
            if (me.Length > 0)
                _relay.Publish(RelayClient.BusyChannel, BusyRelay.Serialize(BusyRelay.ActBusy, me));
        }
        else if (!_state.AppliedByUs)
        {
            _lastAnnounceUtc = default; // announce at once the next time it goes on
        }

        Status = _state.Status + (_last.Length == 0 ? string.Empty : $" — last: {_last}");
    }

    /// <summary>
    /// Called before party invites are queued. Lifts Busy where it would refuse them and returns how long the
    /// invites should wait for that to land (zero when nobody involved is Busy).
    /// </summary>
    public TimeSpan PrepareInvites(IReadOnlyList<string> targets)
    {
        var now = DateTime.UtcNow;
        var lead = TimeSpan.Zero;
        if (_state.AppliedByUs && BusyNow())
        {
            _state.Release(now);
            lead = InviteLead;
            Note("lifted for 2 minutes — this character is sending party invites");
        }

        var busyTargets = targets.Where(t => _fleet.IsBusy(t, now)).ToList();
        if (busyTargets.Count > 0)
        {
            PublishRelease();
            lead = InviteLead;
            Note($"asked the fleet to lift Busy — inviting {string.Join(", ", busyTargets)}");
        }

        return lead;
    }

    public void OnRelayMessage(string json, DateTime nowUtc)
    {
        var message = BusyRelay.Parse(json);
        if (message == null)
            return;

        if (message.Act == BusyRelay.ActBusy)
        {
            _fleet.Heard(message.Name, nowUtc);
            return;
        }

        if (!_isTrusted(message.Name))
            return;

        _state.Release(nowUtc);
        if (_state.AppliedByUs)
            Note($"lifted for 2 minutes — asked by {message.Name}");
        else
            _log.Debug($"Auto Busy: {message.Name} asked the fleet to lift Busy (not set by Charon here)");
    }

    private void OnLogMessage(ILogMessage message)
    {
        try
        {
            var id = message.LogMessageId;
            var now = DateTime.UtcNow;
            if (BusyMessages.IsWeAreBusy(id))
            {
                if (!_state.AppliedByUs)
                    return;
                _state.Release(now);
                Note("lifted for 2 minutes — an invite from this character was refused");
                _chat.Print("[Charon] Charon's Busy was in the way, so it is lifted for 2 minutes — invite again.");
                return;
            }

            if (!BusyMessages.IsTheyAreBusy(id) || _fleet.Names(now).Count == 0 || now - _lastRefusalUtc < RefusalHintEvery)
                return;

            _lastRefusalUtc = now;
            PublishRelease();
            Note($"asked the fleet to lift Busy — the game refused (message {id})");
            _chat.Print("[Charon] They are set to Busy. Fleet toons with Charon's Auto Busy lift it for 2 minutes — try again.");
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Auto Busy: handling a log message failed");
        }
    }

    private void PublishRelease()
    {
        var me = _localName();
        if (me.Length > 0)
            _relay.Publish(RelayClient.BusyChannel, BusyRelay.Serialize(BusyRelay.ActRelease, me));
    }

    private void SyncApplied(ulong id)
    {
        var listed = _config.AutoBusyApplied.Contains(id);
        if (listed == _state.AppliedByUs)
            return;
        if (_state.AppliedByUs)
            _config.AutoBusyApplied.Add(id);
        else
            _config.AutoBusyApplied.Remove(id);
        _save();
    }

    private void Note(string what)
    {
        _last = $"{what} at {DateTime.Now:HH:mm:ss}";
        _log.Info($"Auto Busy: {what}");
    }

    private static bool BusyNow()
    {
        var info = InfoModule.Instance();
        return info != null && (info->OnlineStatusFlags & (1UL << BusyMessages.OnlineStatusId)) != 0;
    }
}
