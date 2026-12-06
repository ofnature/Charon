using System;
using Charon.Features.Tweaks;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Charon.Services.Game;

/// <summary>
/// Cancels a trade window opened with anyone who is not a trusted fleet toon, for characters that have it on
/// (<see cref="CharonConfig.RefuseStrangerTradesFor"/>; no entry = off - an unattended bot has no business
/// trading with strangers, a played character may). The partner is the name <see cref="TradeInterop"/> reads
/// from the window (node 17, verified in game); an unread name is never refused. Cancel is the window's callback
/// 1, read from the same node dump as the mirror's 0 - the mirror itself never fires it. Waits half a second
/// after the window appears, tries at most three times a second apart, and says so if the window stays. The
/// idea is XASlave's Refuse Trade Request (AGPL: behaviour only).
/// </summary>
public sealed unsafe class StrangerTradeRefuser
{
    private const string TradeAddon = "Trade";
    private const int CancelCallback = 1;
    private const int MaxAttempts = 3;
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(1);

    private readonly CharonConfig _config;
    private readonly Func<ulong> _contentId;
    private readonly IGameGui _gameGui;
    private readonly Func<string> _partner;
    private readonly Func<string, bool> _isTrusted;
    private readonly IPluginLog _log;

    private DateTime? _seenUtc;
    private DateTime _nextTryUtc;
    private int _attempts;
    private string _refusing = string.Empty;

    public string Status { get; private set; } = "off";

    public StrangerTradeRefuser(CharonConfig config, Func<ulong> contentId, IGameGui gameGui, Func<string> partner,
        Func<string, bool> isTrusted, IPluginLog log)
    {
        _config = config;
        _contentId = contentId;
        _gameGui = gameGui;
        _partner = partner;
        _isTrusted = isTrusted;
        _log = log;
    }

    public void Update(DateTime nowUtc)
    {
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
        var enabled = _config.RefuseStrangerTradesFor(_contentId());
        var manager = InventoryManager.Instance();
        var trading = manager != null
                      && (IsTrading(manager->TradeLocalState) || IsTrading(manager->TradeRemoteState));
        var unit = (AtkUnitBase*)_gameGui.GetAddonByName(TradeAddon).Address;
        var windowUp = unit != null && unit->IsVisible;
        if (!trading && !windowUp)
        {
            if (_refusing.Length > 0 && _attempts > 0)
            {
                Status = $"refused a trade from {_refusing} at {DateTime.Now:HH:mm}";
                _log.Info($"Refuse trades: refused a trade from {_refusing}");
            }
            else if (!enabled)
            {
                Status = "off for this character";
            }
            else if (_refusing.Length == 0 && !Status.StartsWith("refused", StringComparison.Ordinal))
            {
                Status = "on — no trade open";
            }

            _seenUtc = null;
            _attempts = 0;
            _refusing = string.Empty;
            return;
        }

        var partner = _partner();
        if (!StrangerTrade.ShouldRefuse(enabled, partner, partner.Length > 0 && _isTrusted(partner)))
        {
            if (enabled)
                Status = partner.Length == 0 ? "a trade is open, partner not read yet — left alone" : "trading with a fleet toon";
            return;
        }

        _seenUtc ??= nowUtc;
        _refusing = partner;
        if (nowUtc - _seenUtc.Value < FirstDelay || nowUtc < _nextTryUtc || !windowUp)
            return;

        if (_attempts >= MaxAttempts)
        {
            Status = $"cancelling the trade with {partner} did not take — left to you";
            return;
        }

        _attempts++;
        _nextTryUtc = nowUtc + Retry;
        unit->FireCallbackInt(CancelCallback);
        Status = $"cancelling a trade from {partner} (try {_attempts})";
    }

    private static bool IsTrading(TradeState state) => state is TradeState.TradeRequestPending
        or TradeState.SelectingTradeGoods or TradeState.LockedIn or TradeState.WaitingForConfirmation or TradeState.Confirmed;
}
