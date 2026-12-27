using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading.Tasks;
using Charon.Features.DeepDungeon;
using Charon.Ipc;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;

namespace Charon.Services.Game;

/// <summary>
/// Likely trap and hoard spots in deep dungeons — Palace Pal's idea, Charon's own code. Palace Pal
/// is AGPL-3.0 (the FCCH/AntiAfkKick rule: no code taken) and decommissioned; its community server
/// is gone, but every client that ran it still holds the spots it downloaded in
/// <c>pluginConfigs/PalacePal/palace-pal.data.sqlite3</c>. This service:
///
///   1. IMPORTS that file once per machine (read-only, through <see cref="SqliteTableReader"/>),
///   2. RECORDS every trap and hoard this client sees from then on (traps after Sight, hoards after
///      Intuition — the same object ids the ESP draws),
///   3. reads the floor's pomander news from the log (<see cref="FloorNewsTexts"/>) so the guesses
///      disappear once the game has told us the truth,
///   4. hands the ESP the spots near the player.
///
/// The store is a file of its own (<c>palace-spots.json</c>), not Charon.json: ~38k spots would
/// bloat a config that is saved constantly. Charon's config directory is SHARED by every client on
/// the machine, so a save merges with what is on disk first — two clients in deep dungeons at once
/// must not erase each other's sightings.
///
/// The fleet SHARES spots over the LAN relay (<see cref="Charon.Ipc.SpotRelay"/>, channel
/// <c>charon.spots</c>) — the replacement for Palace Pal's dead server: a new sighting is broadcast at
/// once, and a box entering a floor set asks the fleet for what it is missing, so a PC with no Palace
/// Pal history still gets the other PC's. Spots are narrowed to the rooms THIS floor built
/// (<see cref="FloorRooms"/>, BossMod's approach).
///
/// Not ported: Palace Pal's "trap exploded" detection, which hooks a game function found by byte
/// pattern (the patch-day breakage this repo avoids).
/// </summary>
public sealed class PalaceSpotService : IDisposable
{
    private const string StoreFileName = "palace-spots.json";
    private static readonly TimeSpan ScanInterval = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(60);

    /// <summary>Palantir announces here (with the zone's traps, which Charon does not use) each time it
    /// has synced a floor set - the moment its file has something new.</summary>
    private const string PalantirWatchGate = "Palantir.WatchTraps";

    /// <summary>How often Palantir's file is read again while in a deep dungeon, announcement or not.</summary>
    private static readonly TimeSpan PalantirInterval = TimeSpan.FromSeconds(60);

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly IObjectTable _objectTable;
    private readonly IClientState _clientState;
    private readonly IChatGui _chat;
    private readonly IDataManager _data;
    private readonly IPluginLog _log;
    private readonly DeepDungeonReader _reader;
    private readonly CharonConfig _config;
    private readonly Action _saveConfig;
    private readonly RelayClient _relay;
    private readonly Func<string> _localName;
    private readonly DeepDungeonGeometry _geometry;
    private readonly Random _random = new();
    private readonly List<Spot> _newlySeen = new();

    /// <summary>Which of the floor set's two layouts this floor uses; -1 until the player is in a known box.</summary>
    private int _activeLayout = -1;

    private PendingAnswer? _pendingAnswer;
    private int _lastHidden;
    private int _sharedIn;

    /// <summary>An answer waiting out its jitter; cancelled if a box that knows as much answers first.</summary>
    private sealed class PendingAnswer(string id, uint territory, DateTime dueUtc)
    {
        public string Id { get; } = id;
        public uint Territory { get; } = territory;
        public DateTime DueUtc { get; } = dueUtc;
        public bool Cancelled { get; set; }
    }

    /// <summary>A transforming trap whose message we got, waiting to see whether WE are the one transformed (a check, not a gate).</summary>
    private sealed record PendingTrap(uint Row, uint Territory, int Floor, Vector3 At, int TransformBefore, DateTime SinceUtc);

    private PendingTrap? _pendingTrap;

    private readonly FloorIntel _intel = new();
    private SpotStore? _store;
    private FloorNewsTexts? _texts;
    private bool _dirty;
    private DateTime _nextScanUtc;
    private DateTime _lastSaveUtc = DateTime.UtcNow;
    private int _lastFloor = -1;
    private uint _lastTerritory;
    private int _seenThisSession;
    private bool _floorLogged;
    private DateTime _floorSinceUtc;

    private readonly ICallGateSubscriber<List<Vector3>, object>? _palantirWatch;
    private volatile bool _palantirKick = true;
    private DateTime _nextPalantirUtc;
    private Task<(int Rows, List<PalantirMarkers.Marker>? Markers)>? _palantirRead;
    private int _palantirAddedTotal;

    public PalaceSpotService(
        IDalamudPluginInterface pluginInterface, IObjectTable objectTable, IClientState clientState,
        IChatGui chat, IDataManager data, IPluginLog log, DeepDungeonReader reader,
        CharonConfig config, Action saveConfig, RelayClient relay, Func<string> localName)
    {
        _pluginInterface = pluginInterface;
        _objectTable = objectTable;
        _clientState = clientState;
        _chat = chat;
        _data = data;
        _log = log;
        _reader = reader;
        _config = config;
        _saveConfig = saveConfig;
        _relay = relay;
        _localName = localName;
        _geometry = new DeepDungeonGeometry(data, log);

        _chat.ChatMessage += OnChatMessage;
        _chat.LogMessage += OnLogMessage;

        try
        {
            _palantirWatch = pluginInterface.GetIpcSubscriber<List<Vector3>, object>(PalantirWatchGate);
            _palantirWatch.Subscribe(OnPalantirSynced);
        }
        catch (Exception ex)
        {
            _palantirWatch = null;
            _log.Debug(ex, "Palace spots: could not listen to {0}", PalantirWatchGate);
        }
    }

    /// <summary>Palantir's spots on this client: what the last read found, or why there was none.</summary>
    public string PalantirStatus { get; private set; } = "not read yet (reads in a deep dungeon)";

    /// <summary>Palantir's database on this client, beside Charon's own config folder.</summary>
    private string? PalantirPath
    {
        get
        {
            var root = _pluginInterface.ConfigDirectory.Parent;
            return root == null ? null : Path.Combine(root.FullName, "Palantir", "palantir.db");
        }
    }

    public string Status { get; private set; } = "not in a deep dungeon";

    /// <summary>The last import's outcome, for the settings page.</summary>
    public string ImportStatus { get; private set; } = string.Empty;

    public int KnownSpots => _store?.Count ?? 0;

    private string StorePath => Path.Combine(_pluginInterface.ConfigDirectory.FullName, StoreFileName);

    /// <summary>Palace Pal's database on this machine, beside Charon's own config folder.</summary>
    private string? PalacePalPath
    {
        get
        {
            var root = _pluginInterface.ConfigDirectory.Parent;
            return root == null ? null : Path.Combine(root.FullName, "PalacePal", "palace-pal.data.sqlite3");
        }
    }

    public bool PalacePalFileExists => PalacePalPath is { } path && File.Exists(path);

    public void Update(DateTime nowUtc)
    {
        // Answers go out whether or not THIS box is in a deep dungeon — a toon idling in town is
        // exactly the one with time to answer.
        SendDueAnswer(nowUtc);

        var snapshot = _reader.GetSnapshot();
        if (!snapshot.Active)
        {
            if (_dirty)
                Save();
            _lastFloor = -1;
            Status = $"not in a deep dungeon · {KnownSpots:N0} spots known";
            return;
        }

        EnsureLoaded();
        ResolvePendingTrap(nowUtc);
        UpdatePalantir(nowUtc);

        // A new floor (or a new floor set) knows nothing yet — the pomanders are per floor.
        var territory = _clientState.TerritoryType;
        if (snapshot.Floor != _lastFloor || territory != _lastTerritory)
        {
            if (territory != _lastTerritory)
            {
                AskFleet(territory);
                _palantirKick = true;
            }

            _intel.Reset();
            _activeLayout = -1;
            _floorLogged = false;
            _floorSinceUtc = nowUtc;
            _lastFloor = snapshot.Floor;
            _lastTerritory = territory;
        }

        if (nowUtc >= _nextScanUtc)
        {
            _nextScanUtc = nowUtc + ScanInterval;
            Record(territory);
            FindActiveLayout(territory);
            LogFloorOnce(territory, snapshot, nowUtc);
        }

        if (_dirty && nowUtc - _lastSaveUtc >= SaveInterval)
            Save();

        var (traps, hoards) = _store!.CountIn(territory);
        var layout = _activeLayout < 0 ? "layout not placed yet" : $"layout {(char)('A' + _activeLayout)}, {_lastHidden} off this floor";
        Status = $"floor {snapshot.Floor} · {traps:N0} trap / {hoards:N0} hoard spots here · {layout} · {_intel.Describe()}"
                 + (_seenThisSession > 0 ? $" · {_seenThisSession} recorded this session" : "")
                 + (_sharedIn > 0 ? $" · {_sharedIn} from the fleet" : "");
    }

    /// <summary>
    /// The spots worth drawing around <paramref name="center"/>, given what the floor has revealed. Each
    /// kind has its own reach: a trap matters where you are about to step, a hoard spot is somewhere you
    /// would walk TO, so the caller can draw those across the whole floor.
    /// </summary>
    public IReadOnlyList<Spot> Near(Vector3 center, float trapRange, float hoardRange, bool traps, bool hoards)
    {
        var snapshot = _reader.GetSnapshot();
        if (_store == null || !snapshot.Active)
            return Array.Empty<Spot>();

        var territory = _clientState.TerritoryType;
        var layouts = _geometry.Layouts(territory);
        var list = new List<Spot>();
        var hidden = 0;
        foreach (var spot in _store.In(territory))
        {
            if (spot.Kind == SpotKind.Trap ? !traps : !hoards)
                continue;
            if (!_intel.Shows(spot.Kind))
                continue;
            if (!FloorRooms.OnThisFloor(layouts, _activeLayout, snapshot.Rooms, spot.X, spot.Z))
            {
                hidden++;
                continue;
            }

            var range = spot.Kind == SpotKind.Trap ? trapRange : hoardRange;
            if (Vector3.DistanceSquared(center, new Vector3(spot.X, spot.Y, spot.Z)) <= range * range)
                list.Add(spot);
        }

        _lastHidden = hidden;
        return list;
    }

    /// <summary>A frame from another box on <c>charon.spots</c>.</summary>
    public void OnRelayMessage(string json)
    {
        var message = SpotRelay.Parse(json);
        if (message == null || message.From == _localName())
            return;

        EnsureLoaded();
        switch (message.Act)
        {
            case SpotRelay.ActSeen:
            case SpotRelay.ActSpots:
                foreach (var spot in SpotRelay.SpotsOf(message))
                {
                    // A shared spot keeps its own Seen flag: an imported guess stays a guess on the
                    // receiving PC too, and a live sighting is a sighting wherever it lands.
                    var seen = message.Act == SpotRelay.ActSeen || spot.Seen;
                    if (_store!.Add(message.Territory, spot.Kind, spot.X, spot.Y, spot.Z, seen))
                    {
                        _dirty = true;
                        _sharedIn++;
                    }
                }

                // Someone who knows at least as much has answered this ask — ours would only repeat it.
                if (message.Act == SpotRelay.ActSpots && _pendingAnswer is { } pending
                    && pending.Id == message.Id && message.Known >= _store!.In(pending.Territory).Count)
                    pending.Cancelled = true;
                break;

            case SpotRelay.ActAsk:
                var mine = _store!.In(message.Territory).Count;
                if (SpotRelay.ShouldAnswer(mine, message.Known, bestOtherAnswer: 0))
                {
                    // Jitter, so the box that knows most usually speaks first and the rest stand down.
                    var delay = TimeSpan.FromMilliseconds(300 + _random.Next(1500));
                    _pendingAnswer = new PendingAnswer(message.Id, message.Territory, DateTime.UtcNow + delay);
                }

                break;
        }
    }

    /// <summary>
    /// Reads Palace Pal's saved spots into ours. Idempotent: the grid dedupe means a second import
    /// adds nothing, so the button is safe to press again.
    /// </summary>
    public int ImportFromPalacePal()
    {
        EnsureLoaded();
        var path = PalacePalPath;
        if (path == null || !File.Exists(path))
        {
            ImportStatus = "no Palace Pal database on this machine";
            return 0;
        }

        try
        {
            // Palace Pal may be running: read without locking it out, its -wal included.
            var table = SqliteTableReader.Read(SqliteWal.ReadFile(path), "Locations");
            int territoryCol = table.IndexOf("TerritoryType"), typeCol = table.IndexOf("Type"),
                xCol = table.IndexOf("X"), yCol = table.IndexOf("Y"), zCol = table.IndexOf("Z"),
                seenCol = table.IndexOf("Seen");
            if (new[] { territoryCol, typeCol, xCol, yCol, zCol }.Any(i => i < 0))
            {
                ImportStatus = "Palace Pal's database has an unexpected layout — nothing imported";
                return 0;
            }

            var added = 0;
            foreach (var row in table.Rows)
            {
                if (row[territoryCol] is not long territory || row[typeCol] is not long type)
                    continue;

                var seen = seenCol >= 0 && row[seenCol] is long s && s != 0;
                if (_store!.Add((uint)territory, (SpotKind)(byte)type,
                        ToFloat(row[xCol]), ToFloat(row[yCol]), ToFloat(row[zCol]), seen))
                    added++;
            }

            ImportStatus = $"read {table.Rows.Count:N0} rows from Palace Pal, {added:N0} new";
            _log.Info("Palace spots: {0}", ImportStatus);

            _config.PalacePalImported = true;
            _saveConfig();
            if (added > 0)
            {
                _dirty = true;
                Save();
            }

            return added;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                                       or IndexOutOfRangeException or ArgumentException)
        {
            ImportStatus = $"could not read Palace Pal's database: {ex.Message}";
            _log.Warning(ex, "Palace spots: import failed");
            return 0;
        }
    }

    /// <summary>
    /// Takes the spots Palantir has synced into its own file (see <see cref="PalantirMarkers"/>): read off
    /// the framework thread on entering a floor set, when Palantir says it has synced one, and every
    /// minute while in a deep dungeon. New spots join the store as guesses (a spot this player saw in
    /// Palantir comes in as Seen) and are sent to the fleet at once, so one client with Palantir feeds
    /// every box. Nothing is written to Palantir's file.
    /// </summary>
    private void UpdatePalantir(DateTime nowUtc)
    {
        if (_palantirRead is { IsCompleted: true } done)
        {
            _palantirRead = null;
            ApplyPalantir(done);
        }

        if (!_config.PalantirImportEnabled)
        {
            PalantirStatus = "off";
            return;
        }

        if (_palantirRead != null || (!_palantirKick && nowUtc < _nextPalantirUtc))
            return;

        _palantirKick = false;
        _nextPalantirUtc = nowUtc + PalantirInterval;
        var path = PalantirPath;
        if (path == null || !File.Exists(path))
        {
            PalantirStatus = "Palantir is not installed on this client (its spots still arrive from a box that has it)";
            return;
        }

        _palantirRead = Task.Run(() =>
        {
            var table = SqliteTableReader.Read(SqliteWal.ReadFile(path), PalantirMarkers.Table);
            return (table.Rows.Count, PalantirMarkers.Read(table));
        });
    }

    private void ApplyPalantir(Task<(int Rows, List<PalantirMarkers.Marker>? Markers)> read)
    {
        var at = DateTime.Now.ToString("HH:mm");
        if (read.IsFaulted)
        {
            var error = read.Exception?.GetBaseException();
            PalantirStatus = $"{at}: could not read Palantir's database: {error?.Message}";
            _log.Warning(error, "Palace spots: Palantir read failed");
            return;
        }

        var (rows, markers) = read.Result;
        if (markers == null)
        {
            PalantirStatus = $"{at}: Palantir's database has an unexpected layout - nothing taken";
            return;
        }

        var added = new Dictionary<uint, List<Spot>>();
        foreach (var m in markers)
        {
            if (!_store!.Add(m.Territory, m.Kind, m.X, m.Y, m.Z, m.Seen))
                continue;
            if (!added.TryGetValue(m.Territory, out var list))
                added[m.Territory] = list = new();
            list.Add(new Spot(m.Kind, m.X, m.Y, m.Z, m.Seen));
        }

        var count = added.Values.Sum(l => l.Count);
        _palantirAddedTotal += count;
        var me = _localName();
        if (count > 0)
        {
            _dirty = true;
            if (me.Length > 0)
            {
                foreach (var (territory, spots) in added)
                {
                    foreach (var frame in SpotRelay.Answer(me, "palantir", territory, spots))
                        _relay.Publish(RelayClient.SpotsChannel, frame);
                }
            }

            _log.Info("Palace spots: took {0} new spot(s) from Palantir ({1} usable of {2} markers), sent to the fleet", count, markers.Count, rows);
        }

        PalantirStatus = $"{at}: {markers.Count:N0} usable of {rows:N0} markers in Palantir's database, {count:N0} new"
                         + (_palantirAddedTotal > 0 ? $" · {_palantirAddedTotal:N0} taken this session, shared with the fleet" : "");
    }

    private void OnPalantirSynced(List<Vector3> _) => _palantirKick = true;

    public void Dispose()
    {
        try
        {
            _palantirWatch?.Unsubscribe(OnPalantirSynced);
        }
        catch (Exception)
        {
            // Palantir's gate may already be gone; nothing to undo then.
        }

        _chat.ChatMessage -= OnChatMessage;
        _chat.LogMessage -= OnLogMessage;
        if (_dirty)
            Save();
    }

    private void AskFleet(uint territory)
    {
        var me = _localName();
        if (me.Length == 0)
            return;

        _relay.Publish(RelayClient.SpotsChannel,
            SpotRelay.Ask(me, Guid.NewGuid().ToString("N")[..12], territory, _store!.In(territory).Count));
    }

    private void SendDueAnswer(DateTime nowUtc)
    {
        if (_pendingAnswer is not { } pending || nowUtc < pending.DueUtc)
            return;

        _pendingAnswer = null;
        var me = _localName();
        if (pending.Cancelled || _store == null || me.Length == 0)
            return;

        var spots = _store.In(pending.Territory);
        foreach (var frame in SpotRelay.Answer(me, pending.Id, pending.Territory, spots))
            _relay.Publish(RelayClient.SpotsChannel, frame);
        _log.Debug("Palace spots: answered ask {0} with {1} spots for territory {2}", pending.Id, spots.Count, pending.Territory);
    }

    /// <summary>The floor's layout, read from where we are standing (the two layouts sit apart).</summary>
    /// <summary>
    /// Once per floor, at Info: what the set holds and what the floor filter does with it - the evidence
    /// for "the spots are there but not drawn". Written once the layout is placed, or after 10s without.
    /// </summary>
    private void LogFloorOnce(uint territory, DeepDungeonReader.Snapshot snapshot, DateTime nowUtc)
    {
        if (_floorLogged || (_activeLayout < 0 && nowUtc - _floorSinceUtc < TimeSpan.FromSeconds(10))
            || _objectTable.LocalPlayer is not { } me)
            return;

        _floorLogged = true;
        var layouts = _geometry.Layouts(territory);
        int traps = 0, hoards = 0, offFloor = 0, inNoBox = 0, trapsNear = 0;
        foreach (var spot in _store!.In(territory))
        {
            if (spot.Kind == SpotKind.Trap) traps++; else hoards++;
            if (FloorRooms.LayoutAt(layouts, spot.X, spot.Z) < 0)
                inNoBox++;
            if (!FloorRooms.OnThisFloor(layouts, _activeLayout, snapshot.Rooms, spot.X, spot.Z))
            {
                offFloor++;
                continue;
            }

            if (spot.Kind == SpotKind.Trap
                && Vector3.Distance(me.Position, new Vector3(spot.X, spot.Y, spot.Z)) <= 40f)
                trapsNear++;
        }

        var builtRooms = snapshot.Rooms.Count(r => r != 0);
        _log.Info("Palace spots: floor {0} of territory {1} — {2} trap / {3} hoard spots in the set; {4} off this floor, "
                  + "{5} in no room box; {6} trap spots within 40y of us; layout {7} of {8}, {9} rooms built; "
                  + "traps shown {10}, hoards shown {11}; ESP traps {12}, hoards {13}",
            snapshot.Floor, territory, traps, hoards, offFloor, inNoBox, trapsNear,
            _activeLayout < 0 ? "not placed" : ((char)('A' + _activeLayout)).ToString(), layouts.Count, builtRooms,
            _intel.Shows(SpotKind.Trap), _intel.Shows(SpotKind.Hoard),
            _config.DeepDungeonEspLikelyTraps, _config.DeepDungeonEspLikelyHoards);
    }

    private void FindActiveLayout(uint territory)
    {
        if (_activeLayout >= 0 || _objectTable.LocalPlayer is not { } me)
            return;

        _activeLayout = FloorRooms.LayoutAt(_geometry.Layouts(territory), me.Position.X, me.Position.Z);
    }

    private void Record(uint territory)
    {
        foreach (var obj in _objectTable)
        {
            SpotKind kind;
            if (DeepDungeonIds.Traps.ContainsKey(obj.BaseId))
                kind = SpotKind.Trap;
            else if (obj.BaseId is DeepDungeonIds.AccursedHoard or DeepDungeonIds.AccursedHoardCoffer)
                kind = SpotKind.Hoard;
            else
                continue;

            var p = obj.Position;
            if (p.LengthSquared() < 0.01f)
                continue; // an object not placed yet reads as the origin

            if (_store!.Add(territory, kind, p.X, p.Y, p.Z, seen: true))
            {
                _dirty = true;
                _seenThisSession++;
                _newlySeen.Add(new Spot(kind, p.X, p.Y, p.Z, true));
            }
        }

        // Tell the fleet at once — one Sight reveals a whole floor's traps, which fits a frame or two.
        if (_newlySeen.Count > 0)
        {
            var me = _localName();
            if (me.Length > 0)
            {
                foreach (var batch in _newlySeen.Chunk(SpotRelay.BatchSize))
                    _relay.Publish(RelayClient.SpotsChannel, SpotRelay.Seen(me, territory, batch));
            }

            _newlySeen.Clear();
        }
    }

    /// <summary>
    /// A trap went off (<see cref="TrapTrigger"/>). The message comes only to the client of the player who
    /// stepped on it, so the spot under us is recorded and told to the fleet like a sighting. Where everyone
    /// stood is logged with it, and a transforming trap is checked against who it transformed.
    /// </summary>
    private void OnLogMessage(Dalamud.Game.Chat.ILogMessage message)
    {
        if (_lastFloor < 0 || !TrapTrigger.IsTriggered(message.LogMessageId))
            return;

        try
        {
            if (_objectTable.LocalPlayer is not { } me)
                return;

            var snapshot = _reader.GetSnapshot();
            var players = snapshot.Party.Count(p => p.EntityId != 0);
            var at = me.Position;
            var territory = _clientState.TerritoryType;

            var others = string.Join(", ", snapshot.Party
                .Where(p => p.EntityId != 0 && p.EntityId != me.EntityId)
                .Select(p => _objectTable.SearchByEntityId(p.EntityId) is { } o
                    ? $"{o.Name.TextValue} {Vector3.Distance(o.Position, at):0.0}y"
                    : "one out of sight"));
            var revealed = _objectTable
                .Where(o => DeepDungeonIds.Traps.ContainsKey(o.BaseId))
                .Select(o => Vector3.Distance(o.Position, at))
                .DefaultIfEmpty(-1f)
                .Min();

            var outcome = RecordTrapUnderUs(territory, at);

            // A transforming trap hits only its stepper, so it should transform US: note whether it does.
            if (players > 1 && TrapTrigger.HitsOnlyTheStepper(message.LogMessageId))
                _pendingTrap = new PendingTrap(message.LogMessageId, territory, snapshot.Floor, at, TransformOf(me), DateTime.UtcNow);

            _log.Info($"Palace spots: trap triggered (message {message.LogMessageId}) on floor {snapshot.Floor} — we stand at {at.X:0.0}, {at.Y:0.0}, {at.Z:0.0}; "
                      + $"{players} in the dungeon{(others.Length > 0 ? $" ({others})" : string.Empty)}; "
                      + $"nearest revealed trap {(revealed < 0 ? "none" : $"{revealed:0.0}y")} — {outcome}");
        }
        catch (Exception ex)
        {
            // A log hook must never throw into the game's message path.
            _log.Warning(ex, "Palace spots: could not read a trap message");
        }
    }

    private string RecordTrapUnderUs(uint territory, Vector3 at)
    {
        if (_store == null || !_store.Add(territory, SpotKind.Trap, at.X, at.Y, at.Z, seen: true))
            return "already a known spot";

        _dirty = true;
        _seenThisSession++;
        var name = _localName();
        if (name.Length > 0)
            _relay.Publish(RelayClient.SpotsChannel, SpotRelay.Seen(name, territory, [new Spot(SpotKind.Trap, at.X, at.Y, at.Z, true)]));
        return "recorded under us and told to the fleet";
    }

    /// <summary>
    /// Checks a transforming trap's message against what happened: we should be the one transformed. The
    /// spot is already recorded; this only says whether the "message goes to the stepper alone" rule held.
    /// </summary>
    private void ResolvePendingTrap(DateTime nowUtc)
    {
        if (_pendingTrap is not { } pending)
            return;

        var now = _objectTable.LocalPlayer is { } me ? TransformOf(me) : 0;
        if (TrapTrigger.WeSteppedOnIt(pending.Row, pending.TransformBefore, now))
        {
            _pendingTrap = null;
            _log.Info($"Palace spots: the trap on floor {pending.Floor} (message {pending.Row}) transformed us (transformation {now}) — as expected of the one who stepped on it");
        }
        else if (nowUtc - pending.SinceUtc > TrapTrigger.TransformWindow)
        {
            _pendingTrap = null;
            _log.Warning($"Palace spots: the trap on floor {pending.Floor} (message {pending.Row}) did NOT transform us (transformation {pending.TransformBefore} then, {now} now) — either the message is not the stepper's alone, or this is not how a transformation reads. The spot at {pending.At.X:0.0}, {pending.At.Y:0.0}, {pending.At.Z:0.0} was recorded and may be wrong");
        }
    }

    /// <summary>The character's transformation, 0 when it is itself (ClientStructs <c>Character.TransformationId</c>).</summary>
    private static unsafe int TransformOf(Dalamud.Game.ClientState.Objects.Types.IGameObject character) =>
        character.Address == 0
            ? 0
            : ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)character.Address)->TransformationId;

    private void OnChatMessage(Dalamud.Game.Chat.IHandleableChatMessage message)
    {
        if (_lastFloor < 0)
            return; // not in a deep dungeon — nothing here can be floor news

        _texts ??= LoadTexts();
        var news = _texts.Classify(message.Message.TextValue);
        if (news != FloorNews.None)
            _intel.Apply(news);
    }

    private FloorNewsTexts LoadTexts()
    {
        string Row(uint id)
        {
            try
            {
                return _data.GetExcelSheet<Lumina.Excel.Sheets.LogMessage>()?.GetRowOrDefault(id)?.Text.ExtractText() ?? string.Empty;
            }
            catch (Exception ex)
            {
                _log.Warning(ex, "Palace spots: LogMessage row {0} unreadable", id);
                return string.Empty; // blank never matches — the spots simply stay up
            }
        }

        return new FloorNewsTexts(
            Row(FloorNewsTexts.TrapsRevealedRow), Row(FloorNewsTexts.TrapsRemovedRow),
            Row(FloorNewsTexts.HoardHereRow), Row(FloorNewsTexts.NoHoardRow), Row(FloorNewsTexts.HoardFoundRow));
    }

    private void EnsureLoaded()
    {
        if (_store != null)
            return;

        _store = ReadStoreFile() ?? new SpotStore();
        if (!_config.PalacePalImported && PalacePalFileExists)
            ImportFromPalacePal();
    }

    private SpotStore? ReadStoreFile()
    {
        try
        {
            if (!File.Exists(StorePath))
                return null;

            var rows = JsonSerializer.Deserialize<Dictionary<string, List<float[]>>>(File.ReadAllText(StorePath));
            return SpotStore.FromRows(rows);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "Palace spots: could not read {0}", StorePath);
            return null;
        }
    }

    /// <summary>Merge with whatever another client on this machine saved, then write atomically.</summary>
    private void Save()
    {
        if (_store == null)
            return;

        try
        {
            var onDisk = ReadStoreFile();
            if (onDisk != null)
                _store.Merge(onDisk);

            var temp = StorePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_store.ToRows()));
            File.Move(temp, StorePath, overwrite: true);
            _dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "Palace spots: save failed, will retry");
        }

        _lastSaveUtc = DateTime.UtcNow;
    }

    private static float ToFloat(object? value) => value switch
    {
        double d => (float)d,
        long l => l,
        _ => float.NaN, // rejected by the store
    };
}
