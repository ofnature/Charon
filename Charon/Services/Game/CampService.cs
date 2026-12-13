using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Charon.Features.Camp;
using Charon.Ipc;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>A camper as the driver last heard it.</summary>
public sealed record CampBoardRow(string Name, string Mode, float Distance, DateTime? HeardUtc, string Detail = "");

/// <summary>
/// The camp, both halves (see <see cref="CampPolicy"/> for the rules and why).
///
/// DRIVER: "Set camp here" takes this toon's position as the anchor and broadcasts it on
/// <c>charon.camp</c> with the spread, the leash and the list of toons that should stay — re-sent every
/// <see cref="ResendEvery"/> while it stands, because the relay is an unguaranteed broadcast. It breaks on
/// "Break camp" or when the driver leaves the zone. The driver never camps at its own camp.
///
/// CAMPER: a toon named on a trusted driver's list, in the same zone, picks its own spot around the anchor
/// and keeps to it. Movement goes to MINERVA first (<c>Minerva.RequestStandNear</c>, from its provider
/// contract: "be within this many yalms of that spot", it replaces the walk to the target while it lasts,
/// and danger still wins — so the toon still dodges, then comes back), re-asserted every second with a
/// short expiry so a Charon that dies cannot leave it set. Charon's own nav walks only when Minerva is
/// absent, or has not moved the toon within <see cref="CampPolicy.MinervaGrace"/> (its AI switched off).
/// A camp not re-sent for <see cref="ExpireAfter"/> ends by itself. While camping, fleet follow stands
/// down on this toon (<see cref="Camping"/>).
/// </summary>
public sealed class CampService : IDisposable
{
    private static readonly TimeSpan ResendEvery = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ExpireAfter = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan StateEvery = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan AssertEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ProbeEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan NavEvery = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan BoardForget = TimeSpan.FromSeconds(20);
    private const double StandNearSeconds = 3.0;

    private readonly CharonConfig _config;
    private readonly IObjectTable _objects;
    private readonly IClientState _clientState;
    private readonly ICondition _condition;
    private readonly RelayClient _relay;
    private readonly NavClient _nav;
    private readonly BossAiClient _bossAi;
    private readonly Func<string, bool> _isTrusted;
    private readonly Func<bool> _ridingPillion;
    private readonly IChatGui _chat;
    private readonly IPluginLog _log;
    private readonly ICallGateSubscriber<Vector3, float, double, bool> _standNear;
    private readonly ICallGateSubscriber<bool> _steering;
    private readonly ICallGateSubscriber<bool> _connected;
    private readonly Random _random = new();
    private readonly CampPolicy _policy = new();
    private readonly Dictionary<string, CampBoardRow> _board = new(StringComparer.OrdinalIgnoreCase);

    // Driver side.
    private bool _driving;
    private int _driveId;
    private uint _driveTerritory;
    private Vector3 _driveAnchor;
    private DateTime _lastSentUtc;

    // Camper side.
    private CampMessage? _camp;
    private DateTime _campHeardUtc;
    private Vector3 _spot;
    private bool _wasInCombat;
    private CampMode? _lastMode;
    private DateTime _lastStateUtc;
    private DateTime _lastAssertUtc;
    private bool _asserted;
    private DateTime? _walkWantedSinceUtc;
    private bool _navIssued;
    private Vector3? _navTarget;
    private DateTime _lastNavUtc;

    private DateTime _lastProbeUtc = DateTime.MinValue;
    private bool _minervaPresent;

    public CampService(CharonConfig config, IObjectTable objects, IClientState clientState, ICondition condition,
        IDalamudPluginInterface pluginInterface, RelayClient relay, NavClient nav, BossAiClient bossAi,
        Func<string, bool> isTrusted, Func<bool> ridingPillion, IChatGui chat, IPluginLog log)
    {
        _config = config;
        _objects = objects;
        _clientState = clientState;
        _condition = condition;
        _relay = relay;
        _nav = nav;
        _bossAi = bossAi;
        _isTrusted = isTrusted;
        _ridingPillion = ridingPillion;
        _chat = chat;
        _log = log;
        _standNear = pluginInterface.GetIpcSubscriber<Vector3, float, double, bool>("Minerva.RequestStandNear");
        _steering = pluginInterface.GetIpcSubscriber<bool>("Minerva.IsSteering");
        _connected = pluginInterface.GetIpcSubscriber<bool>("Minerva.IsConnected");
    }

    /// <summary>This toon has set a camp and is the driver.</summary>
    public bool Driving => _driving;

    /// <summary>This toon is staying at somebody's camp. Fleet follow stands down while it is.</summary>
    public bool Camping => _camp != null;

    /// <summary>Whose camp this toon is at, or "".</summary>
    public string CampingUnder => _camp?.From ?? string.Empty;

    /// <summary>What it is doing, for the Debug line and the tab.</summary>
    public string Status { get; private set; } = "no camp";

    /// <summary>The working detail behind <see cref="Status"/> (who is moving the toon, how far off its spot) —
    /// sent to the driver with each report and shown in a Debug build.</summary>
    public string Detail { get; private set; } = string.Empty;

    /// <summary>Who answers for movement on this box, for the tab.</summary>
    public string MoverStatus => _minervaPresent ? "Minerva keeps the toons in place and dodges" : "Charon walks (Minerva not loaded)";

    // ---------- driver ----------

    /// <summary>Set the camp where this toon stands and tell the fleet. False with the reason in <see cref="Status"/>.</summary>
    public bool SetCampHere()
    {
        var local = _objects.LocalPlayer;
        if (local == null)
        {
            Status = "cannot set a camp — not logged in";
            return false;
        }

        if (_camp != null)
            StopCamping("set a camp of my own");

        _driving = true;
        _driveId = _random.Next(1, int.MaxValue);
        _driveTerritory = _clientState.TerritoryType;
        _driveAnchor = local.Position;
        _board.Clear();
        SendSet(DateTime.UtcNow);

        var count = Members().Count;
        Status = count == 0
            ? "camp set — but no toons are ticked to stay"
            : $"camp set — {count} toon(s) asked to stay";
        _log.Info("Camp: set at {0:F1}, {1:F1} in zone {2} — {3} toon(s), spread {4:F0}y, leash {5:F0}y",
            _driveAnchor.X, _driveAnchor.Z, _driveTerritory, count, Spread, Leash);
        _chat.Print($"[Charon] Camp set here — {count} toon(s) asked to stay.");
        return true;
    }

    public void BreakCamp(string why)
    {
        if (!_driving)
            return;

        _driving = false;
        var me = LocalName();
        if (me.Length > 0)
            _relay.Publish(RelayClient.CampChannel, CampRelay.Break(me, _driveId));
        Status = $"camp broken ({why})";
        _log.Info("Camp: broken ({0})", why);
        _chat.Print($"[Charon] Camp broken ({why}).");
    }

    /// <summary>Send the camp again now — after the list, the spread or the leash changes.</summary>
    public void Resend()
    {
        if (_driving)
            SendSet(DateTime.UtcNow);
    }

    /// <summary>Each ticked toon as the driver last heard from it.</summary>
    public IReadOnlyList<CampBoardRow> Board(DateTime nowUtc) =>
        Members().Select(name => _board.TryGetValue(name, out var row) && nowUtc - row.HeardUtc < BoardForget
                ? row
                : new CampBoardRow(name, "not heard", 0f, null))
            .ToList();

    private float Spread => CampPolicy.ClampSpread(_config.CampSpread);
    private float Leash => CampPolicy.ClampLeash(_config.CampLeash, _config.CampSpread);

    private List<string> Members() =>
        _config.CampMembers.Where(n => n.Length > 0 && !n.Equals(LocalName(), StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private void SendSet(DateTime nowUtc)
    {
        var me = LocalName();
        if (me.Length == 0)
            return;

        _lastSentUtc = nowUtc;
        _relay.Publish(RelayClient.CampChannel, CampRelay.Set(me, _driveId, _driveTerritory,
            _driveAnchor.X, _driveAnchor.Y, _driveAnchor.Z, Spread, Leash, Members()));
    }

    // ---------- relay ----------

    public void OnRelayMessage(string json, DateTime nowUtc)
    {
        var message = CampRelay.Parse(json);
        if (message == null)
            return;

        var me = LocalName();
        switch (message.Act)
        {
            case CampRelay.ActState:
                if (_driving && message.Driver.Equals(me, StringComparison.OrdinalIgnoreCase))
                    _board[message.From] = new CampBoardRow(message.From, message.Mode, message.Distance, nowUtc, message.Detail);
                return;

            case CampRelay.ActBreak:
                if (_camp != null && message.From.Equals(_camp.From, StringComparison.OrdinalIgnoreCase))
                    StopCamping($"{message.From} broke camp");
                return;

            case CampRelay.ActSet:
                OnCampSet(message, me, nowUtc);
                return;
        }
    }

    private void OnCampSet(CampMessage message, string me, DateTime nowUtc)
    {
        if (_driving || me.Length == 0 || !_isTrusted(message.From))
            return;

        var mine = _camp != null && message.From.Equals(_camp.From, StringComparison.OrdinalIgnoreCase);
        var index = CampSpots.IndexOf(message.Members, me);
        if (index < 0 || message.Territory != _clientState.TerritoryType)
        {
            if (mine)
                StopCamping(index < 0 ? $"{message.From} took me off the camp list" : $"{message.From}'s camp is in another zone");
            return;
        }

        // Another driver's camp while at one already: the camp we are at stands until it ends.
        if (_camp != null && !mine)
            return;

        var isNew = _camp == null || _camp.Id != message.Id;
        var moved = _camp != null && (_camp.Spread != message.Spread || _camp.Members.Count != message.Members.Count
                                      || CampSpots.IndexOf(_camp.Members, me) != index);
        _camp = message;
        _campHeardUtc = nowUtc;
        if (isNew || moved)
        {
            PickSpot();
            if (isNew)
                _log.Info("Camp: staying at {0}'s camp — my spot is {1:F1}y from it",
                    message.From, CampPolicy.Flat(_spot, Anchor(message)));
        }
    }

    // ---------- tick ----------

    public void Update(DateTime nowUtc)
    {
        Probe(nowUtc);

        if (_driving)
        {
            if (!_clientState.IsLoggedIn)
                BreakCamp("logged out");
            else if (_clientState.TerritoryType != _driveTerritory)
                BreakCamp("left the zone");
            else
            {
                if (nowUtc - _lastSentUtc >= ResendEvery)
                    SendSet(nowUtc);
                var heard = Board(nowUtc).Count(r => r.HeardUtc != null);
                Status = $"camp set — {Members().Count} toon(s) asked, {heard} answering";
            }

            return;
        }

        if (_camp == null)
        {
            if (!Status.StartsWith("camp broken", StringComparison.Ordinal)
                && !Status.StartsWith("left the camp", StringComparison.Ordinal))
                Status = "no camp";
            return;
        }

        if (nowUtc - _campHeardUtc > ExpireAfter)
        {
            StopCamping($"{_camp.From}'s camp went quiet");
            return;
        }

        if (_clientState.TerritoryType != _camp.Territory)
        {
            StopCamping("left the zone");
            return;
        }

        var local = _objects.LocalPlayer;
        if (local == null)
        {
            Status = $"at {_camp.From}'s camp — no player";
            return;
        }

        var inCombat = _condition[ConditionFlag.InCombat];
        if (_wasInCombat && !inCombat)
            PickSpot(); // a fresh spot after every fight: the return is where the spread comes from
        _wasInCombat = inCombat;

        var busy = local.IsDead
                   || _condition[ConditionFlag.BetweenAreas]
                   || _condition[ConditionFlag.BetweenAreas51]
                   || _condition[ConditionFlag.OccupiedInCutSceneEvent]
                   || _condition[ConditionFlag.WatchingCutscene]
                   || _condition[ConditionFlag.Mounted]
                   || _ridingPillion();

        var role = (local.ClassJob.ValueNullable?.Role ?? 0) is 1 or 2 ? CampRole.Melee : CampRole.Ranged;
        Vector3? target = local.TargetObject is IBattleNpc npc ? npc.Position : null;
        var anchor = Anchor(_camp);

        var decision = _policy.Decide(new CampInputs(anchor, _spot, local.Position,
            CampPolicy.ClampLeash(_camp.Leash, _camp.Spread), inCombat, role, target,
            busy, _bossAi.MustNotMove, local.IsCasting));

        ApplyMinerva(decision, nowUtc);
        var walking = ApplyWalk(decision, nowUtc);

        var line = decision.Status
                   + (walking ? " [Charon walking]" : decision.WalkTo != null && _minervaPresent ? " [Minerva walking]" : string.Empty);
        Status = $"at {_camp.From}'s camp — {line}";
        Detail = $"{line} · spot {CampPolicy.Flat(local.Position, _spot):F1}y away · "
                 + (_minervaPresent
                     ? $"Minerva {(MinervaSteering() ? "steering" : "not steering")}, stand-near {(_asserted ? "asked" : "released")}"
                     : "no Minerva")
                 + (_navIssued ? $" · Charon path {(_nav.IsPathRunning ? "running" : "idle")}" : string.Empty);

        if (_lastMode != decision.Mode || nowUtc - _lastStateUtc >= StateEvery)
        {
            _lastMode = decision.Mode;
            _lastStateUtc = nowUtc;
            var me = LocalName();
            if (me.Length > 0)
                _relay.Publish(RelayClient.CampChannel,
                    CampRelay.State(me, _camp.From, ModeText(decision.Mode), CampPolicy.Flat(local.Position, anchor), Detail));
        }
    }

    private void ApplyMinerva(CampDecision decision, DateTime nowUtc)
    {
        if (!_minervaPresent)
        {
            _asserted = false;
            return;
        }

        if (decision.StandNear is { } ask)
        {
            if (nowUtc - _lastAssertUtc < AssertEvery && _asserted)
                return;
            _lastAssertUtc = nowUtc;
            _asserted = TryStandNear(ask.Point, ask.Range, StandNearSeconds);
        }
        else if (_asserted)
        {
            ReleaseMinerva();
        }
    }

    /// <summary>Charon's own walk. True while it is walking this tick.</summary>
    private bool ApplyWalk(CampDecision decision, DateTime nowUtc)
    {
        if (decision.WalkTo is not { } to)
        {
            _walkWantedSinceUtc = null;
            StopOurNav();
            return false;
        }

        _walkWantedSinceUtc ??= nowUtc;
        var steering = _minervaPresent && MinervaSteering();
        if (!CampPolicy.CharonWalks(_minervaPresent, steering, nowUtc - _walkWantedSinceUtc.Value))
        {
            StopOurNav(); // Minerva has the feet (or is about to) — never two pathers at once
            return false;
        }

        if (!_nav.IsAvailable)
            return false;

        var stale = _navTarget is not { } last || CampPolicy.Flat(last, to) > 0.5f;
        if ((stale || !_nav.IsPathRunning) && nowUtc - _lastNavUtc >= NavEvery)
        {
            _lastNavUtc = nowUtc;
            if (_nav.MoveCloseTo(to, CampPolicy.ArriveYalms * 0.6f))
            {
                _navIssued = true;
                _navTarget = to;
            }
        }

        return _navIssued;
    }

    // ---------- helpers ----------

    private void StopCamping(string why)
    {
        if (_camp == null)
            return;

        _log.Info("Camp: left {0}'s camp ({1})", _camp.From, why);
        _camp = null;
        Detail = string.Empty;
        _policy.Reset();
        _lastMode = null;
        _walkWantedSinceUtc = null;
        ReleaseMinerva();
        StopOurNav();
        Status = $"left the camp ({why})";
    }

    private void PickSpot()
    {
        if (_camp == null)
            return;

        var me = LocalName();
        var index = Math.Max(0, CampSpots.IndexOf(_camp.Members, me));
        _spot = CampSpots.Pick(Anchor(_camp), _camp.Spread, index, _camp.Members.Count,
            _random.NextDouble(), _random.NextDouble());
        _policy.Reset();
    }

    private static Vector3 Anchor(CampMessage camp) => new(camp.X, camp.Y, camp.Z);

    private static string ModeText(CampMode mode) => mode switch
    {
        CampMode.Waiting => "waiting",
        CampMode.AtSpot => "on its spot",
        CampMode.Returning => "walking back",
        CampMode.Holding => "holding in the circle",
        CampMode.Free => "fighting at the mob",
        CampMode.PullingBack => "coming back in",
        _ => mode.ToString(),
    };

    private void StopOurNav()
    {
        if (!_navIssued)
            return;

        _navIssued = false;
        _navTarget = null;
        if (_nav.IsPathRunning)
            _nav.Stop();
    }

    private bool TryStandNear(Vector3 point, float range, double seconds)
    {
        try
        {
            return _standNear.InvokeFunc(point, range, seconds);
        }
        catch
        {
            _minervaPresent = false;
            return false;
        }
    }

    private void ReleaseMinerva()
    {
        if (!_asserted)
            return;

        _asserted = false;
        TryStandNear(Vector3.Zero, 1f, 0d); // 0 seconds releases it (Minerva's own contract)
    }

    private bool MinervaSteering()
    {
        try
        {
            return _steering.InvokeFunc();
        }
        catch
        {
            return false;
        }
    }

    private void Probe(DateTime nowUtc)
    {
        if (nowUtc - _lastProbeUtc < ProbeEvery)
            return;

        _lastProbeUtc = nowUtc;
        try
        {
            _minervaPresent = _connected.InvokeFunc();
        }
        catch
        {
            _minervaPresent = false;
        }
    }

    private string LocalName() => _objects.LocalPlayer?.Name.TextValue ?? string.Empty;

    public void Dispose()
    {
        if (_driving)
            BreakCamp("plugin unloading");
        ReleaseMinerva();
        StopOurNav();
    }
}
