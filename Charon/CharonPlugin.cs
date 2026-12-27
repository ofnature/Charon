using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Charon.Features.AutoAccept;
using Charon.Features.Automation;
using Charon.Features.Containers;
using Charon.Features.Dailies;
using Charon.Features.AutoPillion;
using Charon.Features.GrandCompany;
using Charon.Features.Fleet;
using Charon.Features.Follow;
using Charon.Features.Gear;
using Charon.Features.GroupManagement;
using Charon.Features.HealWatch;
using Charon.Features.Loot;
using Charon.Ipc;
using Charon.Services;
using Charon.Services.Game;
using Charon.Services.Game.CharacterPanel;
using Charon.Windows;

namespace Charon;

public sealed class CharonPlugin : IDalamudPlugin
{
    public const string PluginVersion = "0.1.82";
    private const string CommandName = "/charon";

    /// <summary>
    /// Short alias, matching the fleet's convention (/daedalus → /dae, /sealbreaker → /seal).
    /// Verified free of native text commands: every /ch* the game ships is longer (/chatlog,
    /// /charmed, /character, /changepose) and FFXIV does not prefix-match commands.
    /// </summary>
    private const string CommandAlias = "/cha";

    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICommandManager _commandManager;
    private readonly IFramework _framework;
    private readonly IObjectTable _objectTable;
    private readonly IPartyList _partyList;
    private readonly IClientState _clientState;
    private readonly IAetheryteList _aetheryteList;
    private readonly ICondition _condition;
    private readonly ITargetManager _targetManager;
    private readonly INotificationManager _notifications;
    private readonly IPluginLog _log;

    private readonly CharonConfig _config;
    private readonly WhitelistService _whitelist;
    private readonly DaedalusIpcClient _daedalusIpc;
    private readonly RelayClient _relay;
    private readonly PillionManager _pillionManager;
    private readonly GroupInviteManager _inviteManager;
    private readonly GroupInviteInterop _inviteInterop;
    private readonly TeleportOfferInterop _teleportOffer;
    private readonly RevivalPromptInterop _revivalPrompt;
    private readonly DutyPopInterop _dutyPop;
    private readonly TradeInterop _trade;
    private readonly MountStateReader _mountReader;
    private readonly NavClient _nav;
    private TrapAwareFollow? _trapFollow;
    private LikelyTrapAvoidance? _trapAvoid;
    private readonly HealWatchManager _healWatch;
    private readonly HealExecutor _healExecutor;
    private readonly InviteManager _groupInvites;
    private readonly FcChestManager _fcChest;
    private readonly GearManager _gear;
    private readonly CollectionScanner _collection;
    private readonly LootWatcher _lootWatcher;
    private readonly GearEquipperIpc _gearIpc;
    private readonly JobLevelReader _jobLevels;
    private readonly JobSwitcher _jobSwitcher;
    private readonly GilCapSeller _gilSeller;
    private readonly DomanDonator _doman;
    private readonly ChestOpener _chests;
    private readonly SaddlebagOverlay _saddlebagOverlay;
    private readonly QteSolver _qte;
    private readonly SaddlebagEntruster _saddlebag;
    private readonly CommendationVoter _commend;
    private readonly TurnInFiller _turnIn;
    private readonly DeepDungeonReader _ddReader;
    private readonly InventoryQuantityMover _qtyMover;
    private readonly QuickKillExecutor _quickKill;
    private readonly SpawnScanner _spawnScanner;
    private bool _spawnWindowShown;
    private readonly SpawnTrackerWindow _spawnWindow;
    private readonly DomanWindow _domanWindow;
    private readonly LoginWindow _loginWindow;
    private bool _domanWindowShown;
    private readonly ChestSearchFilter _chestSearch;
    private readonly AddonSearchOverlay _fcSearchOverlay;
    private readonly AddonSearchOverlay _bagSearchOverlay;
    private readonly BagSearchFilter _bagSearch;
    private readonly FieldInstanceService _fieldInstance;
    private readonly UnattendedHelper _unattended;
    private readonly TeleportLockFixer _teleportLock;
    private readonly XaSlaveSettings _xaSlave;
    private readonly AutoBusyService _autoBusy;
    private readonly CampService _camp;
    private readonly PluginLogQuieter _logQuiet;
    private readonly UiFadeSuppressor _uiFade;
    private readonly ChatCleaner _chatCleaner;
    private readonly PillionRidersWindow _pillionRidersWindow;
    private readonly DeepDungeonMapWindow _ddMapWindow;
    private readonly AetherpoolShare _aetherpool;
    private readonly AutoPomander _autoPomander;
    private readonly EspOverlayWindow _ddEsp;
    private readonly EurekaEspOverlay _eurekaEsp;
    private readonly CursorFinderOverlay _cursorFinder;
    private readonly VariantService _variant;
    private readonly VariantGuideWindow _variantGuide;
    private readonly VariantMarkerOverlay _variantMarkers;

    /// <summary>The variant dungeon the guide last opened itself for (0 = none) — the edge it opens on.</summary>
    private uint _variantGuideShownFor;
    private readonly EdgeDockWindow _edgeDock;
    private readonly Charon.Features.Dock.DockLayoutShare _dockLayout;

    /// <summary>The company chest's game window is open (set by its addon lifecycle) — the Chest tab's moment.</summary>
    private bool _fcChestAddonOpen;
    private readonly PalaceSpotService _palaceSpots;
    private readonly PomanderTracker _pomanders;
    private readonly LevelingIpc _levelingIpc;
    private readonly WeekliesReader _weeklies;
    private readonly RetainerReader _retainers;
    private readonly ConsumableUser _consumables;
    private readonly FleetItemService _fleetItems;
    private readonly RetainerSelector _retainerSelector;
    private readonly VentureRunner _ventureRunner;
    private bool _ventureWasArmed;
    private readonly TextAdvancer _textAdvance;
    private readonly CutsceneSkipper _cutsceneSkipper;
    private readonly TextAdvanceIpc _textAdvanceIpc;
    private readonly FollowManager _followManager;
    private readonly BossAiClient _bossAi;
    private readonly InteractHelper _interact;

    // Who each fleet toon is following, as reported by that toon's own box. Follow state is local to
    // each client, so the only way to show it here is for every box to say so.
    private readonly Dictionary<string, (string Leader, DateTime SeenUtc)> _followStates =
        new(StringComparer.OrdinalIgnoreCase);

    private DateTime _lastFollowStateBroadcastUtc = DateTime.MinValue;

    /// <summary>Re-announce periodically so a box that started late still learns the others.</summary>
    private static readonly TimeSpan FollowStateInterval = TimeSpan.FromSeconds(30);

    /// <summary>A report older than this is dropped rather than shown as current.</summary>
    private static readonly TimeSpan FollowStateStale = TimeSpan.FromSeconds(95);

    // Fleet Follow: our own nav-path bookkeeping (separate from the pillion path state).
    private bool _followNavIssued;
    private DateTime _lastFollowNavUtc = DateTime.MinValue;
    private string _followFleetStatus = "idle";

    /// <summary>Where our current path was aimed, so we can tell when the leader has walked away from it.</summary>
    private System.Numerics.Vector3? _lastFollowNavTarget;

    /// <summary>Leader drift past this from the point we pathed to = re-aim, even mid-path.</summary>
    private const float NavRetargetYalms = 5f;

    // Reachability cache — the navmesh query flood-fills, so it runs on a throttle rather than
    // every frame, and is forced immediately when the leader teleports (portal/lift).
    private bool _leaderReachable = true;
    private DateTime _lastReachabilityCheckUtc = DateTime.MinValue;
    private static readonly TimeSpan ReachabilityCheckInterval = TimeSpan.FromSeconds(1.5);

    // Portal taking: when the leader ports between raid arenas, walk to the object they used
    // and click it ourselves rather than stranding the follower.
    private DateTime _lastPortalAttemptUtc = DateTime.MinValue;
    private int _portalAttempts;
    private const int MaxPortalAttempts = 6;
    private const float PortalSearchRadius = 12f;   // how far from the leader's pre-jump spot to look
    private const float PortalInteractRange = 4.5f; // game interact range

    // Announcing OUR OWN transitions so followers don't have to infer them (see FollowRelay.ActPortal).
    private System.Numerics.Vector3? _lastSelfPos;
    private uint _lastSelfTerritory;
    private const float SelfJumpYalms = 30f;        // same threshold the follower's inference uses
    private const float SelfObjectRadius = 10f;     // an interactable this close = what we used

    // A leader's announced transition, as received. Authoritative, so it overrides the inferred
    // hint — and unlike the inference it fires even when the leader is still walkable, which is
    // the case inference can never catch.
    private System.Numerics.Vector3? _announcedPortalPos;
    private uint _announcedPortalDataId;
    private DateTime _announcedPortalUtc = DateTime.MinValue;
    private static readonly TimeSpan AnnouncedPortalLife = TimeSpan.FromSeconds(25);

    // Fleet leave-duty: scheduled exit (staggered) and the Debug status line.
    private DateTime? _pendingDutyLeaveUtc;
    private string _dutyExitStatus = "idle";

    // Leadership hand-back. Checked on a slow throttle: leadership changes are rare, and /leader is
    // a chat command — retrying it every frame would spam.
    private DateTime _lastPromoteCheckUtc = DateTime.MinValue;
    private DateTime _lastPromoteAttemptUtc = DateTime.MinValue;
    private int _promoteAttempts;
    private string _promoteStatus = "idle";
    private static readonly TimeSpan PromoteCheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan PromoteRetryInterval = TimeSpan.FromSeconds(20);

    /// <summary>A failing /leader writes a red chat error every time — cap it rather than spam.</summary>
    private const int MaxPromoteAttempts = 3;

    /// <summary>The cap expires: a permanent give-up stops all logging too, leaving nothing to read.</summary>
    private static readonly TimeSpan PromoteGiveUpCooldown = TimeSpan.FromMinutes(5);

    /// <summary>Fleet leader the attempt counter belongs to — re-picking one means "try again".</summary>
    private string _promoteLeaderSeen = string.Empty;

    // Promoting needs the leader targeted (/leader takes placeholders, not names), so the previous
    // target is put back a tick later.
    private Dalamud.Game.ClientState.Objects.Types.IGameObject? _targetToRestore;
    private DateTime? _restoreTargetAtUtc;

    // Auto sprint: out of combat, only while actually moving. Position is sampled on a throttle to
    // decide "moving" — sprinting on the spot burns a 60s cooldown for nothing.
    private DateTime _lastSprintCheckUtc = DateTime.MinValue;
    private System.Numerics.Vector3? _lastSprintSamplePos;
    private string _sprintStatus = "idle";
    private static readonly TimeSpan SprintCheckInterval = TimeSpan.FromSeconds(1);

    /// <summary>Movement between samples below this is standing still (drift, turning on the spot).</summary>
    private const float SprintMovementEpsilon = 1.5f;

    // Heal Watch runs at 1 Hz; status surfaced in the window.
    private DateTime _lastHealScanUtc = DateTime.MinValue;
    private string _healStatus = "idle";

    private readonly WindowSystem _windowSystem = new("Charon");
    private readonly MainWindow _mainWindow;
    private readonly FcChestWindow _fcChestWindow;
    private readonly IAddonLifecycle _addonLifecycle;
    private const string FcChestAddonName = "FreeCompanyChest";
    private readonly VentureOverlay _ventureOverlay;

    /// <summary>The retainer catalog: the item-location database is the game's own sheets, read once.</summary>
    private readonly VentureSheetReader _ventureSheet;

    /// <summary>Shared by the retainer board and the bell overlay, so a plan means one thing.</summary>
    private readonly RetainerPlanner _retainerPlanner;
    private readonly RetainerGearService _retainerGear;
    private readonly GearShoppingService _gearShopping;
    private readonly RetainerEntruster _entruster;

    /// <summary>What each retainer holds, as last seen — the store Hephaestus asks for over IPC.</summary>
    private readonly RetainerContentsReader _retainerContents;

    /// <summary>The Grand Company delivery board: Supply, Provisioning and Expert Delivery.</summary>
    private readonly GcDailiesReader _gcDailies;

    /// <summary>Reads an open window's text so a layout can be RECORDED instead of guessed.</summary>
    private readonly WindowTextDump _windowText;

    /// <summary>The game's own allowance lines, out of its Timers window.</summary>
    private readonly AllowanceReader _allowances;

    /// <summary>In-game feedback for the commands (the log alone is not an answer anyone sees).</summary>
    private readonly IChatGui _chat;

    private readonly RetainerContentsIpc _retainerContentsIpc;
    private readonly GcRequestsIpc _gcRequestsIpc;
    private readonly ChestContentsReader _chestContents;
    private readonly ChestContentsIpc _chestIpc;
    private readonly AutomationIpc _automationIpc;
    private readonly HephaestusClient _hephaestus;

    private readonly RetainersWindow _retainersWindow;
    private readonly RetainerBellOverlay _retainerBell;

    /// <summary>Keeps an unattended client logged in — see the class for why a busy box is still idle.</summary>
    private readonly AfkGuard _afkGuard;
    private readonly FrameWatch _frameWatch;
    private readonly FpsDtr _fpsDtr;
    private readonly FrameLimiter _frameLimiter;
    private readonly CharacterPanelService _characterPanel;
    private readonly PlayerDrawLimiter _playerRange;
    private readonly BotRenderProfile _botRender;
    private readonly PerfRecorder _perf;
    private readonly WindowDockService _windowDock;
    private readonly MeldGearReader _meldReader;
    private readonly MeldPlannerView _meldView;
    private DateTime _meldRefreshUtc;
    private readonly MoreClients _moreClients;
    private readonly WindowTitleService _windowTitle;
    private readonly PingDtr _pingDtr;
    private readonly DalamudLogCleaner _logCleaner;
    private readonly TitleMovieGuard _titleMovie;
    private readonly BagTidyService _bagTidy;
    private readonly StrangerTradeRefuser _tradeRefuser;
    private AutomationRuns? _runs;
    private readonly MsqProgressService _msqProgress;
    private readonly CastBarSlidecast _castBar;
    private readonly AutoLoginService _autoLogin;
    private readonly StyxReportIpc _styxReportIpc;

    /// <summary>The board's last pushed visibility: a user close is a change to RECORD, not to undo.</summary>
    private bool _retainerWindowShown;

    /// <summary>
    /// Market value per item id, for the venture ranking. Not wired to a feed yet: 0 means "unknown", and
    /// the catalog then orders by experience per hour instead of by gil — a real answer, not a broken one.
    /// </summary>
    private static long MarketPrice(uint itemId) => 0;
    private const string RetainerListAddonName = "RetainerList";

    /// <summary>Previous per-seat occupant entity ids (index 0 = seat 1) — diffed each frame.</summary>
    private uint[] _previousOccupants = Array.Empty<uint>();
    private DateTime _lastCandidateRefreshUtc = DateTime.MinValue;

    // Passenger-side self-boarding state (one boarding session per detected owner mount-up).
    private uint _boardingOwnerEntityId;
    private DateTime _boardingDetectedUtc;
    private DateTime _lastBoardingAttemptUtc;
    // Attempts are cheap no-ops when they lose a race (rider mid-animation on the target seat),
    // so retry quickly and generously rather than predicting boarding animations.
    private int _boardingAttempts;
    private const int MaxBoardingAttempts = 8;
    private static readonly TimeSpan BoardingRetryInterval = TimeSpan.FromSeconds(1.25);

    /// <summary>Fired once per mount-up when every seat fills, so the driver knows to ride off.</summary>
    private bool _notifiedMountFull;

    /// <summary>Human-readable passenger-boarding state, shown in the Debug section.</summary>
    private string _boardingStatus = "idle";

    /// <summary>Pillion scan cadence — object-table sweeps are too heavy for every frame.</summary>
    private static readonly TimeSpan PillionTickInterval = TimeSpan.FromMilliseconds(250);
    private DateTime _lastPillionTickUtc = DateTime.MinValue;

    /// <summary>Local mount snapshot from the last pillion tick — shared by session, boarding, and UI.</summary>
    private MountSnapshot? _cachedLocalMount;

    /// <summary>Seat we last attempted — a shifting computed seat resets the attempt budget.</summary>
    private int _lastAttemptedSeat;

    /// <summary>Latest owner-issued seat assignment from the relay (null = observe-and-pick).</summary>
    private SeatCommand? _seatCommand;
    private static readonly TimeSpan SeatCommandLifetime = TimeSpan.FromSeconds(10);

    // Follow-teleport state: last seen territory per party member, and the pending follow.
    private readonly Dictionary<string, uint> _partyTerritories = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _lastFollowScanUtc = DateTime.MinValue;
    private DateTime? _pendingTeleportAtUtc;
    private uint _pendingAetheryteId;
    private byte _pendingAetheryteSubIndex;
    private string _followStatus = "idle";
    private readonly Random _followJitter = new();

    /// <summary>
    /// Boarding can only succeed near the mount — nav in when further than this.
    /// Compared on HORIZONTAL distance: the owner sits meters above ground on tall mounts,
    /// and 3D distance never converged there (toons walked in circles under the mount).
    /// </summary>
    private const float BoardingRangeYalms = 5.0f;

    /// <summary>True while a vnavmesh path WE issued is (or may be) running — never stop user paths.</summary>
    private bool _navIssuedByUs;
    private DateTime _lastNavIssueUtc = DateTime.MinValue;

    public CharonPlugin(
        IDalamudPluginInterface pluginInterface,
        ISigScanner sigScanner,
        IGameInteropProvider gameInterop,
        ICommandManager commandManager,
        IFramework framework,
        IObjectTable objectTable,
        IPartyList partyList,
        IClientState clientState,
        IAetheryteList aetheryteList,
        ICondition condition,
        ITargetManager targetManager,
        IDataManager dataManager,
        IAddonLifecycle addonLifecycle,
        IGameGui gameGui,
        IGameConfig gameConfig,
        IChatGui chatGui,
        INotificationManager notifications,
        IPluginLog log,
        IFateTable fateTable,
        IDtrBar dtrBar,
        IKeyState keyState)
    {
        _pluginInterface = pluginInterface;
        _commandManager = commandManager;
        _framework = framework;
        _objectTable = objectTable;
        _partyList = partyList;
        _clientState = clientState;
        _aetheryteList = aetheryteList;
        _condition = condition;
        _targetManager = targetManager;
        _notifications = notifications;
        _log = log;

        _config = pluginInterface.GetPluginConfig() as CharonConfig ?? new CharonConfig();
        if (_config.Migrate())
            SaveConfig();

        _whitelist = new WhitelistService(_config.ManualWhitelist, SaveConfig);
        _daedalusIpc = new DaedalusIpcClient(pluginInterface, log);
        _relay = new RelayClient(pluginInterface, log);
        _relay.OnMessage += OnRelayMessage;

        _mountReader = new MountStateReader(objectTable, dataManager, partyList);
        _nav = new NavClient(pluginInterface, () => _config.NavProvider, log);
        _healWatch = new HealWatchManager(HealWatchConfig.From(_config));
        _healExecutor = new HealExecutor(objectTable, log);
        _groupInvites = new InviteManager(
            toon =>
            {
                var here = FindPlayerByName(toon.CharacterName) is { } pc && pc.HomeWorld.RowId == toon.WorldId;
                var inInstance = InviteRoute.UseInInstanceCall(_condition[ConditionFlag.BoundByDuty],
                    PartyInviteHelper.InInstanceArea(), here);
                var ok = PartyInviteHelper.TryInvite(toon.CharacterName, toon.ContentId, toon.WorldId, inInstance,
                    out var detail);
                return (ok, detail);
            },
            log: message => _log.Debug("[GroupMgmt] {0}", message),
            prepare: PrepareInvites);
        _qtyMover = new InventoryQuantityMover(sigScanner, log);
        _fcChest = new FcChestManager(gameGui, dataManager, _qtyMover, chatGui, log);
        _collection = new CollectionScanner(dataManager, clientState, condition, log);
        _gear = new GearManager(clientState, objectTable, dataManager, condition,
            () => !_config.GearArmouryOnly, () => _config.GearUpdateGearsetAfterPass,
            () => _config.GearNeverEvictItemIds, log);
        _lootWatcher = new LootWatcher(dataManager, _gear, _collection,
            () => _config.LootRollEnabled,
            () => !_condition[ConditionFlag.OnFreeTrial],
            HasNonFleetPartyMembers,
            () => _config.LootPassBelowIlvlGap,
            log);
        _gearIpc = new GearEquipperIpc(pluginInterface, _gear,
            () => _config.GearIpcEnabled, () => _config.GearIpcExecuteEnabled, log);
        _bossAi = new BossAiClient(pluginInterface);
        _interact = new InteractHelper(log);
        _followManager = new FollowManager(FollowConfig.From(_config));
        if (_config.FollowLeaderName.Length > 0)
            _followManager.StartFollowing(_config.FollowLeaderName); // resume a follow interrupted by reload

        _jobLevels = new JobLevelReader(dataManager, _condition, log);
        // The lambdas cross-reference: IPC forwards commands to the operations, the operations
        // publish completions through IPC, and each refuses while the others run (one leveling
        // operation at a time, per contract). All are fields resolved at CALL time — nothing can
        // invoke an IPC gate before this constructor returns, so the null-forgiveness is sound.
        // This block sits AFTER _nav/_interact/_followManager: those are passed BY VALUE.
        _levelingIpc = new LevelingIpc(pluginInterface, _jobLevels, () => _config.LevelingIpcEnabled,
            row => _jobSwitcher!.Request(row), item => _gilSeller!.Request(item),
            () => _jobSwitcher!.Busy ? "switchJob"
                : _gilSeller!.Busy ? "sellToCap"
                : _doman!.Busy ? "domanDonate" : string.Empty,
            () => _doman!.DonationAvailable,
            log);
        _jobSwitcher = new JobSwitcher(_objectTable, _condition,
            () => _gilSeller!.Busy || _doman!.Busy || _saddlebag!.Busy,
            (op, ok, detail) => _levelingIpc.PublishCompleted(op, ok, detail), log);
        _gilSeller = new GilCapSeller(gameGui, dataManager, _objectTable, _nav, _interact,
            () => _condition[ConditionFlag.OnFreeTrial],
            () => _jobSwitcher.Busy || _doman!.Busy || _saddlebag!.Busy,
            () => _followManager.Following || _boardingOwnerEntityId != 0,
            (op, ok, detail) => _levelingIpc.PublishCompleted(op, ok, detail), log);
        _doman = new DomanDonator(gameGui, dataManager, addonLifecycle, _condition,
            () => _jobSwitcher.Busy || _gilSeller.Busy || _saddlebag!.Busy,
            HasDonatedThisWeek, RecordDonatedThisWeek,
            ReadDomanEnclaveCache, WriteDomanEnclaveCache,
            (op, ok, detail) => _levelingIpc.PublishCompleted(op, ok, detail), log);
        // The reader is built first: the chest opener asks it which coffer colour can be a mimic.
        _ddReader = new DeepDungeonReader(log);
        _trapFollow = new TrapAwareFollow(_nav, _objectTable, () => _ddReader.GetSnapshot().Active, log);
        _chests = new ChestOpener(_objectTable, _condition, dataManager, _interact,
            () => _config.AutoOpenChestsEnabled, () => _config.ChestOpenRange, log,
            () => _ddReader.GetSnapshot().ContentId, _partyList);
        _qte = new QteSolver(gameGui, gameConfig, () => _config.AutoQteEnabled, log);
        // Shares the context-menu machinery with the sellers — one of them at a time.
        _saddlebag = new SaddlebagEntruster(gameGui, dataManager,
            () => _jobSwitcher.Busy || _gilSeller.Busy || _doman.Busy, log);
        _commend = new CommendationVoter(addonLifecycle, _partyList, _objectTable, _clientState,
            _condition, chatGui,
            () => _config.AutoCommendEnabled, () => _config.CommendPriority,
            () => _config.CommendHideChat, () => _config.CommendExcludeDeaths, log);
        _turnIn = new TurnInFiller(gameGui,
            () => _config.AutoTurnInEnabled, () => _config.AutoTurnInConfirm, log);
        _pomanders = new PomanderTracker(chatGui, dataManager, log, _ddReader);
        _aetherpool = new AetherpoolShare(_ddReader, _relay,
            () => _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty, chatGui,
            () => _config.AnnounceAetherpoolIncreases, log);
        _palaceSpots = new PalaceSpotService(pluginInterface, _objectTable, _clientState, chatGui, dataManager,
            log, _ddReader, _config, SaveConfig, _relay, () => _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty);
        _trapAvoid = new LikelyTrapAvoidance(_nav, _palaceSpots, _objectTable,
            () => _config.AvoidLikelyTrapSpots, () => _ddReader.GetSnapshot().Active, log);
        _variant = new VariantService(_clientState, dataManager, log, _relay,
            () => _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty, PartyMemberNames);
        _weeklies = new WeekliesReader(log);
        _retainers = new RetainerReader(log);
        _consumables = new ConsumableUser(dataManager, _condition,
            () => _config.UseConsumablesEnabled, log);
        _ventureRunner = new VentureRunner(gameGui, dataManager, log);
        _retainerContents = new RetainerContentsReader(
            gameGui,
            _objectTable,
            _condition,
            _retainers,
            _config,
            SaveConfig,
            () => _jobLevels.LocalContentId,
            log);
        _spawnScanner = new SpawnScanner(_objectTable, _clientState,
            () => _config.SpawnTrackerEnabled, () => _config.SpawnWatchNames, log);
        _quickKill = new QuickKillExecutor(_objectTable, _partyList, _targetManager,
            () => _config.QuickKillFor(_jobLevels.LocalContentId).Enabled,
            () => _config.QuickKillFor(_jobLevels.LocalContentId).Mode, () => _daedalusIpc.IsRotationEnabled,
            () => _condition[ConditionFlag.InCombat],
            () => _daedalusIpc.GetLanPartyMembers().Select(t => t.EntityId).ToList(), log);
        _textAdvance = new TextAdvancer(gameGui, () => _config.TextAdvanceEnabled, log);
        _cutsceneSkipper = new CutsceneSkipper(gameGui, _condition, dataManager, log, gameInterop, sigScanner,
            () => _config.CutsceneSkipEnabled);
        _textAdvanceIpc = new TextAdvanceIpc(pluginInterface, _textAdvance, _cutsceneSkipper, _turnIn);

        // The other store: the free company chest, same snapshot honesty, so a crafter can ask where an item is
        // without either window being open.
        _chestContents = new ChestContentsReader(gameGui, _config, () => _jobLevels.LocalContentId, SaveConfig, log);

        // Selection only: it opens the retainer a pass is waiting for at a bell the player is
        // ALREADY at, and never walks anyone to one.
        // Built before the selector: the selector asks it which retainer an entrust round wants next.
        _entruster = new RetainerEntruster(gameGui, dataManager, _condition, log, _retainers,
            () => _retainerContents.Bags(), () => _jobLevels.LocalContentId, () => _retainerContents.OpenRetainer);

        _retainerSelector = new RetainerSelector(
            gameGui, dataManager,
            () => _config.RetainerAutoSelectEnabled,
            () => _retainerContents.WantedRetainer ?? _entruster.WantedRetainer,
            () => _retainerContents.OpenRetainer,
            () => _retainerContents.RetainerAtBell,
            log);

        // Built after BOTH stores: it reads them through lambdas, so the call is lazy, but a field
        // captured before it is assigned is still a nullable warning and the baseline is zero.
        _fleetItems = new FleetItemService(_relay, _condition,
            () => _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty,
            () => _chestContents.Local,
            () => _retainerContents.Bags(),
            log);

        _chestIpc = new ChestContentsIpc(
            pluginInterface,
            () => _chestContents.Local,
            () => _retainerContents.Bags(),
            _fcChest,
            () => _config.ChestIpcExecuteEnabled,
            _fleetItems,
            log);

        _retainerContentsIpc = new RetainerContentsIpc(
            pluginInterface,
            _retainerContents,
            () => _config.RetainerIpcExecuteEnabled,
            log);
        _teleportOffer = new TeleportOfferInterop(
            addonLifecycle,
            gameGui,
            () => _config.FollowTeleportEnabled,
            () => _config.TeleportOfferAddonName,
            name => { _config.TeleportOfferAddonName = name; SaveConfig(); },
            log);
        _revivalPrompt = new RevivalPromptInterop(
            addonLifecycle,
            gameGui,
            () => _config.AutoAcceptRevival,
            IsRaisePendingOnLocal,
            () => _config.RevivalPromptAddonName,
            name => { _config.RevivalPromptAddonName = name; SaveConfig(); },
            log);
        _pillionManager = new PillionManager(
            Features.AutoPillion.PillionConfig.From(_config),
            SendPillionInvite,
            message => _log.Debug("[Pillion] {0}", message));

        _inviteManager = new GroupInviteManager(
            AutoAcceptConfig.From(_config),
            _whitelist,
            _daedalusIpc,
            AcceptPendingInvite,
            log: message => _log.Debug("[AutoAccept] {0}", message));
        _inviteInterop = new GroupInviteInterop(dataManager, _inviteManager, log);
        _dutyPop = new DutyPopInterop(addonLifecycle, gameGui, ShouldAutoCommenceDuty, log);
        _trade = new TradeInterop(gameGui, () => _config.AutoTradeEnabled, IsTrustedToon, log);

        // Built before the main window: its Retainers settings section shows the plans the board uses,
        // and its Tweaks section shows the idle timer the guard is working from.
        _ventureSheet = new VentureSheetReader(dataManager, log);
        _retainerPlanner = new RetainerPlanner(_config, _ventureSheet, MarketPrice, SaveConfig);
        _retainerGear = new RetainerGearService(gameGui, dataManager, log, _gear, _retainers, _retainerContents,
            _retainerPlanner, _config, SaveConfig, () => _jobLevels.LocalContentId, () => _ventureRunner.Armed, chatGui);
        _frameWatch = new FrameWatch(gameConfig, condition, pluginInterface);
        _frameLimiter = new FrameLimiter(condition, clientState, dataManager, pluginInterface, _config,
            () => _jobLevels.LocalContentId, _frameWatch, () => _botRender!.InCombat, () => _perf!.SweepRunning);
        _fpsDtr = new FpsDtr(dtrBar, () => _config.FpsDtrEnabled, _frameLimiter, ToggleForegroundLimit, log);
        _characterPanel = new CharacterPanelService(addonLifecycle, keyState, pluginInterface, sigScanner,
            dataManager, gameGui, objectTable, _config, log);
        _playerRange = new PlayerDrawLimiter(objectTable, targetManager, clientState, condition,
            () => _config.PlayerRangeFor(_jobLevels.LocalContentId),
            () => _daedalusIpc.GetLanPartyMembers().Select(t => t.EntityId).ToList(), log);
        _botRender = new BotRenderProfile(gameConfig, condition, _config, SaveConfig,
            () => _jobLevels.LocalContentId, _frameWatch, log);
        _perf = new PerfRecorder(gameConfig, condition, clientState, _frameWatch, () => _botRender.InCombat,
            () => _botRender.Applied, System.IO.Path.Combine(pluginInterface.ConfigDirectory.FullName, "perf"), log);
        _botRender.Override = () => _perf.OverrideChoice;
        _windowDock = new WindowDockService(_config, () => _jobLevels.LocalContentId, _frameWatch, _botRender, SaveConfig, log);
        _moreClients = new MoreClients(() => _config.MoreClientsEnabled, log);
        var xaSlave = new XaSlaveSettings(pluginInterface);
        _xaSlave = xaSlave;
        _fieldInstance = new FieldInstanceService(() => _config.FieldInstanceEnabled, clientState, dataManager, chatGui,
            dtrBar, gameInterop, xaSlave, log);
        _bagSearch = new BagSearchFilter(gameGui, dataManager, log);
        _unattended = new UnattendedHelper(_config, () => _jobLevels.LocalContentId, gameGui, dataManager, log);
        _teleportLock = new TeleportLockFixer(() => _config.TeleportLockRetryEnabled, chatGui, condition, clientState,
            objectTable, gameGui, () => _config.TeleportOfferAddonName, gameInterop, log);
        _pingDtr = new PingDtr(dtrBar, () => _config.PingDtrEnabled, xaSlave, log);
        _msqProgress = new MsqProgressService(() => _config.MsqProgressEnabled, dataManager, gameGui, clientState,
            xaSlave, log);
        _castBar = new CastBarSlidecast(_config, gameGui, objectTable, xaSlave, log);
        _logCleaner = new DalamudLogCleaner(pluginInterface, () => _config.LogCleanerEnabled, xaSlave, log);
        _logQuiet = new PluginLogQuieter(pluginInterface, _config, xaSlave, log);
        _uiFade = new UiFadeSuppressor(addonLifecycle, gameGui, () => _config.NoUiFadeEnabled,
            () => xaSlave.IsOn("NoUiFadeEnabled"), log);
        _chatCleaner = new ChatCleaner(chatGui, dataManager, _config, IsTrustedToon, xaSlave, log);
        _autoBusy = new AutoBusyService(_config, SaveConfig, () => _jobLevels.LocalContentId,
            () => _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty, IsTrustedToon, _relay, xaSlave, chatGui,
            condition, objectTable, log);
        _camp = new CampService(_config, objectTable, clientState, condition, pluginInterface, _relay, _nav, _bossAi,
            IsTrustedToon, () => _mountReader.IsLocalRidingPillion(), chatGui, log);
        _titleMovie = new TitleMovieGuard(() => _config.TitleMovieOff, clientState, xaSlave);
        _bagTidy = new BagTidyService(_config, () => _jobLevels.LocalContentId, clientState, condition, dataManager,
            _qtyMover, () => _runs?.BusyNames() ?? [], xaSlave, chatGui, log);
        _tradeRefuser = new StrangerTradeRefuser(_config, () => _jobLevels.LocalContentId, gameGui,
            () => _trade.PartnerName, IsTrustedToon, log);
        _windowTitle = new WindowTitleService(_config, xaSlave,
            () => _objectTable.LocalPlayer?.Name.TextValue, log);
        _autoLogin = new AutoLoginService(clientState, gameGui, objectTable, gameInterop, pluginInterface, dataManager, _config,
            () => _jobLevels.LocalContentId, log);
        _afkGuard = new AfkGuard(
            () => _config.AfkGuardEnabled,
            () => _config.AfkGuardThresholdSeconds,
            clientState,
            log,
            () => _condition[ConditionFlag.BoundByDuty]);


        _windowText = new WindowTextDump(gameGui, log);
        _allowances = new AllowanceReader(_windowText, log);
        _gcDailies = new GcDailiesReader(_retainerContents, _ventureSheet, _allowances, _windowText,
            () => _jobLevels.LocalContentId, log);

        _hephaestus = new HephaestusClient(pluginInterface);
        _gearShopping = new GearShoppingService(pluginInterface, dataManager, framework, commandManager, log, _gear, _retainerGear, _hephaestus);

        // The day's Grand Company request list, for a crafter to read. Read-only: taking a snapshot is the
        // player's action (the button on the page or /charon snapshot), never something another plugin triggers.
        _gcRequestsIpc = new GcRequestsIpc(
            pluginInterface,
            () => LocalGcRequests,
            itemId => _gcDailies.InBags(itemId) + _gcDailies.InRetainers(itemId),
            log);
        _chat = chatGui;

        // The suite's "stop after this run" (Argus asks before it moves the character). One entry per run that
        // drives the character or its windows; standing switches that react to events are not runs (see AutomationIpc).
        // Built before the main window, whose Debug line reads it.
        _runs = new AutomationRuns(
        [
            new(BagTidyService.RunName, () => _bagTidy.Busy, _bagTidy.Stop),
            new("claim consumables", () => _consumables.Claiming, () => _consumables.StopClaiming("stopped after this use")),
            new("FC chest", () => _fcChest.Busy, _fcChest.StopAfterCurrentMove),
            new("retainer fetch", () => _retainerContents.Busy, _retainerContents.StopAfterCurrentMove),
            new("ventures", () => _ventureRunner.Armed, _ventureRunner.StopAfterCurrentRetainer),
            new("entrust", () => _entruster.Armed, _entruster.StopAfterCurrentRetainer),
            // After a pass it drove, the selector closes the last bags and quits; the bell flag bounds it.
            new("bell tidy-up", () => _retainerSelector.Driving && _condition[ConditionFlag.OccupiedSummoningBell],
                AutomationRun.LetItFinish),
            new("retainer gear", () => _retainerGear.Busy, AutomationRun.LetItFinish),
            new("saddlebag", () => _saddlebag.Busy, _saddlebag.StopAfterCurrentStack),
            new("gear pass", () => _gear.Busy, AutomationRun.LetItFinish),
            new("job switch", () => _jobSwitcher.Busy, AutomationRun.LetItFinish),
            new("gil cap sale", () => _gilSeller.Busy, AutomationRun.LetItFinish),
            new("Doman", () => _doman.Busy, AutomationRun.LetItFinish),
            new("party invites", () => _groupInvites.PendingCount > 0, AutomationRun.LetItFinish),
            new("duty exit", () => _pendingDutyLeaveUtc != null, AutomationRun.LetItFinish),
            new("follow teleport", () => _pendingTeleportAtUtc != null, () => _pendingTeleportAtUtc = null),
            new("fleet follow", () => _followManager.Following, StopLocalFollow),
        ]);
        _automationIpc = new AutomationIpc(pluginInterface, _runs, log);
        _styxReportIpc = new StyxReportIpc(pluginInterface, _autoLogin, log);

        _mainWindow = new MainWindow(_config, SaveConfig, _whitelist, _daedalusIpc, _pillionManager, _inviteManager,
            _healWatch, _groupInvites, _fcChest, _gear, _followManager, ReadRawSeatOccupancy, () => _boardingStatus,
            () => $"{_followStatus} · offer: {_teleportOffer.Status} · boss AI: {_bossAi.Status}",
            () => _revivalPrompt.Status,
            () => _healStatus,
            () => _followFleetStatus,
            () => _dutyPop.Status,
            () => _trade.PartnerName.Length > 0 ? $"{_trade.Status} (partner: {_trade.PartnerName})" : _trade.Status,
            () => $"{_gear.Status} · scoring: {GearScoringText(_gear.Scoring)} · IPC: {_gearIpc.Status}",
            () => $"{_dutyExitStatus} · lead: {_promoteStatus}",
            DescribeAccount,
            () => $"{_collection.Status} · auto: {_collection.AutoStatus}",
            () => _sprintStatus,
            () => $"{_nav.ProviderName}: {(_nav.IsAvailable ? "ready" : "not ready/installed")}"
                  + $" · path {(_nav.IsPathRunning ? "running" : "idle")}",
            () => $"chests: {_chests.Status} · ATM: {_qte.Status} · saddlebag: {_saddlebag.Status} · commend: {_commend.Status} · turn-in: {_turnIn.Status} · talk: {_textAdvance.Status} · cutscene: {_cutsceneSkipper!.Status} · cursor: {(_config.CursorFinderEnabled || _config.CursorDotEnabled ? _cursorFinder!.Status : "off")} · spawns: {_spawnScanner.Status} · quick kill: {_quickKill.Status} · chest search: {_chestSearch!.Status} · DD: {_ddReader.Status} · ESP: {(_ddEsp!.IsOpen ? _ddEsp.Status : "closed")} · spots: {_palaceSpots.Status} · palantir: {_palaceSpots.PalantirStatus} · trap avoid: {_trapAvoid!.Status} · pomanders: {_pomanders.Status} · aetherpool: {_aetherpool.Status} · auto pomander: {_autoPomander!.Status} · retainer gear: {_retainerGear.Status} · gear shopping: {_gearShopping.Status} · entrust: {_entruster.Status} · dock: {(_config.EdgeDockEnabled || _config.MainWindowMinimized ? _edgeDock!.Status : "off")}",
            () => _lootWatcher.Status,
            // Reading the line IS the refresh: the reader is lazy (nothing local polls it — it
            // exists for IPC), so without this nudge Debug would say "not read yet" forever.
            // Cheap: 500ms cache, read-only.
            () =>
            {
                _jobLevels.GetTracks();
                return $"{_jobLevels.Status} · switch: {_jobSwitcher.Status} · sell: {_gilSeller.Status} · donate: {_doman.Status} · IPC: {_levelingIpc.Status}";
            },
            _quickKill,
            () => _jobLevels.LocalContentId,
            _spawnScanner,
            _gilSeller,
            _doman,
            _weeklies,
            _retainers,
            _ventureRunner,
            _consumables,
            _fleetItems,
            _retainerSelector,
            _retainerPlanner,
            OpenRetainerBoard,
            _retainerContents,
            _gcDailies,
            _afkGuard,
            () => _condition[ConditionFlag.OnFreeTrial],
            _lootWatcher,
            _collection,
            () => _partyList.Length,
            IsInMyParty,
            () => _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty,
            new MainWindow.FollowCommands(CommandFollow, CommandStopFollow, CommandFollowAll, CommandStopFollowAll),
            GetReportedFollowLeader,
            new MainWindow.FleetCommands(CommandSetFleetLeader, CommandFleetLeaveDuty),
            HandOffToHephaestus,
            _palaceSpots,
            _variant,
            () => _variantGuide!.IsOpen = true,
            SetMainMinimized,
            () => $"{_frameWatch.Status} · server bar: {_fpsDtr.Status}",
            _frameLimiter,
            _botRender,
            _perf,
            _windowDock,
            _moreClients,
            _windowTitle,
            _pingDtr,
            _msqProgress,
            _castBar,
            _logCleaner,
            _titleMovie,
            _bagTidy,
            _tradeRefuser,
            _fieldInstance,
            BagSearchStatus,
            _unattended,
            _teleportLock,
            _autoLogin,
            _characterPanel,
            _playerRange,
            EurekaStatus,
            EurekaNow,
            () => _automationIpc.Status,
            _autoBusy,
            _logQuiet,
            _uiFade,
            _chatCleaner,
            OpenDalamudLog);
        _mainWindow.IsOpen = _config.MainWindowVisible && !_config.MainWindowMinimized;
        _windowSystem.AddWindow(_mainWindow);
        _mainWindow.DrawCampBody = DrawCampPanel;
        _mainWindow.CampStatus = () => _camp.Status;
        _mainWindow.CampLive = () => _camp.Driving || _camp.Camping;
        _meldReader = new MeldGearReader(dataManager, objectTable, log);
        _meldView = new MeldPlannerView(_meldReader, _config, SaveConfig);
        _mainWindow.Melds = _meldView;

        _fcChestWindow = new FcChestWindow(_config, SaveConfig, _fcChest);
        _windowSystem.AddWindow(_fcChestWindow);

        _ventureOverlay = new VentureOverlay(_retainers, _ventureRunner);
        _windowSystem.AddWindow(_ventureOverlay);

        // The retainer board is the AutoRetainer-parity surface; the overlay is the same plans at the bell.
        _retainersWindow = new RetainersWindow(
            _retainers,
            _retainerPlanner,
            _retainerContents,
            _ventureRunner,
            () => _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty,
            () => _jobLevels.LocalContentId,
            () => _config.RetainerAutoSelectEnabled,
            () => _retainerSelector.Status,
            _retainerGear,
            _gearShopping);
        _retainersWindow.IsOpen = _config.RetainerWindowVisible; // Dalamud windows default to OPEN
        _retainerWindowShown = _config.RetainerWindowVisible;
        _windowSystem.AddWindow(_retainersWindow);

        _retainerBell = new RetainerBellOverlay(
            gameGui,
            _retainers,
            _retainerPlanner,
            _ventureRunner,
            () => _jobLevels.LocalContentId,
            () => _retainersWindow.IsOpen = true,
            log,
            _entruster,
            () => _ventureRunner.Armed || _retainerContents.Busy || _retainerGear.Busy);
        _windowSystem.AddWindow(_retainerBell);

        _saddlebagOverlay = new SaddlebagOverlay(gameGui, _saddlebag);
        _windowSystem.AddWindow(_saddlebagOverlay);

        _autoPomander = new AutoPomander(chatGui, _objectTable, _partyList, dataManager, _ddReader,
            () => _config.AutoPomanderFor(_jobLevels.LocalContentId),
            itemId => _config.AutoPomanderSkipItems.Contains(itemId),
            () => _condition[ConditionFlag.InCombat], log);
        DeepDungeonSettingsView.PomanderNames = _autoPomander.AllNames;
        _ddMapWindow = new DeepDungeonMapWindow(_ddReader, _objectTable, _pomanders, _aetherpool,
            name => _mainWindow.Display(name), dataManager);
        _windowSystem.AddWindow(_ddMapWindow);

        _domanWindow = new DomanWindow(_config, SaveConfig, _doman, _gilSeller);
        _windowSystem.AddWindow(_domanWindow);

        _loginWindow = new LoginWindow(_autoLogin, name => _mainWindow.Display(name));
        _windowSystem.AddWindow(_loginWindow);

        _pillionRidersWindow = new PillionRidersWindow(
            ReadRawSeatOccupancy,
            () => _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty,
            () => _cachedLocalMount?.MountName ?? string.Empty,
            _pillionManager);
        _windowSystem.AddWindow(_pillionRidersWindow);

        _spawnWindow = new SpawnTrackerWindow(_spawnScanner)
        {
            IsOpen = _config.SpawnWindowVisible,
        };
        _spawnWindowShown = _config.SpawnWindowVisible;
        _windowSystem.AddWindow(_spawnWindow);

        _chestSearch = new ChestSearchFilter(gameGui, dataManager, log);
        _fcSearchOverlay = new AddonSearchOverlay(gameGui, "CharonFcChestSearch", "search chest…", "FreeCompanyChest");
        _windowSystem.AddWindow(_fcSearchOverlay);
        _bagSearchOverlay = new AddonSearchOverlay(gameGui, "CharonBagSearch", "search bags…",
            "InventoryExpansion", "InventoryLarge", "Inventory");
        _windowSystem.AddWindow(_bagSearchOverlay);

        _ddEsp = new EspOverlayWindow(_objectTable, gameGui, _clientState, log,
            new Charon.Features.DeepDungeon.MobDatabase(),
            () => _config.DeepDungeonEspMobs, () => _config.DeepDungeonEspChests,
            () => _config.DeepDungeonEspTraps, () => _config.DeepDungeonEspMobNames,
            () => _config.DeepDungeonEspHoardLine,
            center => _palaceSpots.Near(center, EspOverlayWindow.LikelyTrapRange, EspOverlayWindow.LikelyHoardRange,
                _config.DeepDungeonEspLikelyTraps, _config.DeepDungeonEspLikelyHoards),
            () => _ddReader.GetSnapshot().ContentId);
        _windowSystem.AddWindow(_ddEsp);

        _eurekaEsp = new EurekaEspOverlay(_objectTable, gameGui, _clientState, fateTable,
            () => _config.EurekaEspMobs, () => _config.EurekaEspMobNames,
            () => _config.EurekaEspElementalSpots, () => _config.EurekaEspCofferSpots,
            () => _config.EurekaEspFates, () => _config.EurekaEspExp, () => _config.EurekaEspNmTriggers);
        _windowSystem.AddWindow(_eurekaEsp);

        _cursorFinder = new CursorFinderOverlay(
            () => !_config.CursorFinderCombatOnly || _condition[ConditionFlag.InCombat],
            () => _config.CursorFinderEnabled, () => _config.CursorDotEnabled, () => _config.CursorFinderColor,
            () => _config.CursorDotSize, () => _config.CursorDotOpacity);
        _windowSystem.AddWindow(_cursorFinder);

        _variantGuide = new VariantGuideWindow(_variant, name => _mainWindow.Display(name));
        _windowSystem.AddWindow(_variantGuide);
        _variantMarkers = new VariantMarkerOverlay(_objectTable, gameGui, _variant);
        _windowSystem.AddWindow(_variantMarkers);

        // The edge dock: one tab per context window, each drawing that window's own body in its pop-out.
        // A tab also honours its window's own on/off setting, so switching a window off removes its tab.
        // Each tab has its own edge and spot along it; dragging a tab stores the new ones. The layout is shared
        // with Daedalus's tabs so none cover each other; tabs wanting the same spot put Daedalus's first
        // (order 10, Charon 20).
        _dockLayout = new Charon.Features.Dock.DockLayoutShare(_pluginInterface, "Charon", order: 20);
        _edgeDock = new EdgeDockWindow(
        [
            // The main window minimised to the edge - there whether or not the context tabs are on.
            new EdgeDockWindow.Tab(Charon.Features.Dock.DockTab.Main,
                () => _config.MainWindowMinimized && _clientState.IsLoggedIn,
                () => _mainWindow.DrawDocked(),
                new System.Numerics.Vector2(980f, 640f), // its sidebar and content are stretch children
                () => SetMainMinimized(false)),
            // The camp's controls: there whenever its own setting is on and a character is logged in.
            new EdgeDockWindow.Tab(Charon.Features.Dock.DockTab.Camp,
                () => _config.CampTabEnabled && _clientState.IsLoggedIn,
                DrawCampPanel),
            // A shortcut, not a context tab: there on every screen, the title screen included.
            new EdgeDockWindow.Tab(Charon.Features.Dock.DockTab.Plugins,
                () => _config.PluginsTabEnabled,
                DrawPluginsTabPanel,
                OnClick: OpenPluginInstaller),
            new EdgeDockWindow.Tab(Charon.Features.Dock.DockTab.Retainers,
                () => _config.EdgeDockEnabled && _config.RetainerOverlayEnabled && _condition[ConditionFlag.OccupiedSummoningBell],
                () => _retainerBell.Draw()),
            new EdgeDockWindow.Tab(Charon.Features.Dock.DockTab.Floor,
                // Not gated on the floor map's own switch: the tab also holds the deep dungeon switches,
                // and unticking the map inside it must not take the panel away from under the pointer.
                () => _config.EdgeDockEnabled && _ddReader.GetSnapshot().Active,
                DrawDeepDungeonTabPanel),
            new EdgeDockWindow.Tab(Charon.Features.Dock.DockTab.Chest,
                () => _config.EdgeDockEnabled && _config.FcChestWindowAutoOpen && _fcChestAddonOpen,
                () => _fcChestWindow.Draw(),
                new System.Numerics.Vector2(440f, 480f)), // its table stretches, so it needs a real width
            new EdgeDockWindow.Tab(Charon.Features.Dock.DockTab.Riders,
                () => _config.EdgeDockEnabled && _config.PillionRidersWindowEnabled && ReadRawSeatOccupancy().Count > 0,
                () => _pillionRidersWindow.Draw()),
            new EdgeDockWindow.Tab(Charon.Features.Dock.DockTab.Route,
                () => _config.EdgeDockEnabled && _config.VariantGuideEnabled && _variant.Current != null,
                () => _variantGuide.Draw()),
        ],
        tab => _config.DockPlacementFor(tab),
        (tab, edge, along) =>
        {
            _config.EdgeDockTabs[tab.ToString()] = new Charon.Features.Dock.DockPlacement { Edge = edge, Along = along };
            SaveConfig();
        },
        _dockLayout);
        _windowSystem.AddWindow(_edgeDock);

        _commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = "Toggle the Charon window (short alias: /cha). "
                          + "/charon follow <name> to follow a toon, /charon follow stop to stop. "
                          + "/charon camp sets a camp where you stand, /charon camp break ends it. "
                          + "/charon log opens the Dalamud log.",
        });
        _commandManager.AddHandler(CommandAlias, new CommandInfo(OnCommand)
        {
            HelpMessage = "Short alias for /charon.",
        });

        // Auto-open the FC chest window when the game's Free Company chest opens (and close it
        // when the chest closes). The chest is the same FreeCompanyChest addon FcChestManager
        // gates on — reuse the injected addon lifecycle.
        _addonLifecycle = addonLifecycle;
        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, FcChestAddonName, OnFcChestOpen);
        _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, FcChestAddonName, OnFcChestClose);
        _addonLifecycle.RegisterListener(AddonEvent.PostSetup, RetainerListAddonName, OnRetainerListOpen);
        _addonLifecycle.RegisterListener(AddonEvent.PreFinalize, RetainerListAddonName, OnRetainerListClose);

        _pluginInterface.UiBuilder.Draw += _windowSystem.Draw;
        _pluginInterface.UiBuilder.Draw += _castBar.Draw;
        _pluginInterface.UiBuilder.OpenMainUi += OpenMainWindow;
        _pluginInterface.UiBuilder.OpenConfigUi += OpenMainWindow;
        _framework.Update += OnFrameworkUpdate;
        _framework.Update += _frameLimiter.OnFrameworkUpdate; // after ours: it waits out the rest of the frame

        _log.Info("Charon v{0} loaded", PluginVersion);
    }

    /// <summary>The frame rate readout in the server info bar was clicked.</summary>
    private void ToggleForegroundLimit()
    {
        var contentId = _jobLevels.LocalContentId;
        if (contentId == 0)
            return;
        var setting = _config.FrameLimitFor(contentId);
        setting.ForegroundEnabled = !setting.ForegroundEnabled;
        SaveConfig();
    }

    public void Dispose()
    {
        _framework.Update -= _frameLimiter.OnFrameworkUpdate;
        _framework.Update -= OnFrameworkUpdate;
        _pluginInterface.UiBuilder.Draw -= _windowSystem.Draw;
        _pluginInterface.UiBuilder.Draw -= _castBar.Draw;
        _pluginInterface.UiBuilder.OpenMainUi -= OpenMainWindow;
        _pluginInterface.UiBuilder.OpenConfigUi -= OpenMainWindow;

        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, FcChestAddonName, OnFcChestOpen);
        _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, FcChestAddonName, OnFcChestClose);
        _addonLifecycle.UnregisterListener(AddonEvent.PostSetup, RetainerListAddonName, OnRetainerListOpen);
        _addonLifecycle.UnregisterListener(AddonEvent.PreFinalize, RetainerListAddonName, OnRetainerListClose);

        _commandManager.RemoveHandler(CommandName);
        _commandManager.RemoveHandler(CommandAlias);
        _windowSystem.RemoveAllWindows();
        _dockLayout.Dispose();

        _relay.OnMessage -= OnRelayMessage;
        _commend.Dispose();
        _autoLogin.Dispose();
        _windowDock.Dispose(); // leaves a docked window in place while the dock is on, else puts it back
        _windowTitle.Dispose(); // puts the game's own title back
        _pingDtr.Dispose(); // stops the ping thread, takes the entry off the server info bar
        _fieldInstance.Dispose(); // unhooks the zone packet, takes the entry off the server info bar
        _teleportLock.Dispose(); // unhooks Telepo.Teleport and the log-message event
        _bagTidy.Dispose();
        _camp.Dispose(); // breaks a camp this toon drives, releases Minerva's stand-near
        _autoBusy.Dispose(); // leaves Charon's Busy on (remembered per character); unhooks the log-message event
        _logQuiet.Dispose(); // puts back every plugin log level it raised
        _chatCleaner.Dispose();
        _uiFade.Dispose(); // puts the fade windows' alpha back
        _bagSearch.Dispose(); // undims the bag slots
        _msqProgress.Dispose(); // puts the plain quest name back in the scenario guide
        _fpsDtr.Dispose(); // takes the entry off the server info bar
        _frameLimiter.Dispose();
        _characterPanel.Dispose();
        _playerRange.Dispose(); // shows every player it hid
        _perf.Dispose(); // closes a capture; before the profile, which then puts the game's settings back
        _botRender.Dispose(); // puts the game's own settings back
        _trapAvoid?.Dispose();
        _palaceSpots.Dispose();
        _retainerGear.Dispose();
        _pomanders.Dispose();
        _autoPomander.Dispose();
        _doman.Dispose();
        _fcChest.Dispose();
        _chestSearch.Dispose();
        _textAdvanceIpc.Dispose();
        _cutsceneSkipper.Dispose();
        _levelingIpc.Dispose();
        _gearIpc.Dispose();
        _retainerContentsIpc.Dispose();
        _gcRequestsIpc.Dispose();
        _chestIpc.Dispose();
        _automationIpc.Dispose();
        _styxReportIpc.Dispose();
        _hephaestus.Dispose();
        _dutyPop.Dispose();
        _revivalPrompt.Dispose();
        _teleportOffer.Dispose();
        _inviteInterop.Dispose();
        _relay.Dispose();
        _daedalusIpc.Dispose();

        _config.MainWindowVisible = _mainWindow.IsOpen;
        SaveConfig();
    }

    /// <summary>The local character's last request-list snapshot, or null when none was ever taken.</summary>
    private GcRequestSnapshot? LocalGcRequests =>
        _config.GcRequests.TryGetValue(_jobLevels.LocalContentId.ToString(), out var snapshot) ? snapshot : null;

    /// <summary>
    /// Take a snapshot of the day's request list and keep it. Null when the delivery board is not open — a
    /// snapshot of a board nobody is looking at would read as an empty list, which is a different answer.
    /// </summary>
    private GcRequestSnapshot? TakeGcSnapshot()
    {
        var snapshot = _gcDailies.CaptureRequests(DateTime.Now);
        if (snapshot == null)
            return null;

        _config.GcRequests[snapshot.Character] = snapshot;

        try
        {
            SaveConfig();
        }
        catch (Exception ex)
        {
            // The snapshot is still usable in memory; a config write that fails must not kill the frame that
            // asked for it (which is exactly how a serialization bug surfaced last time).
            _log.Error(ex, "[GC] the request list could not be saved");
        }

        return snapshot;
    }

    /// <summary>
    /// Hand the day's crafts to Hephaestus, and say in the operator's words what happened.
    ///
    /// Queue by default, start only on the explicit request: appending to the player's list is reversible and
    /// starts nothing, whereas running it drives the character — and no plugin of ours takes the wheel without
    /// being asked.
    /// </summary>
    private string HandOffToHephaestus(bool startNow)
    {
        var snapshot = LocalGcRequests;
        var handoff = CraftHandoff.Build(snapshot, id => _gcDailies.InBags(id) + _gcDailies.InRetainers(id));

        if (!handoff.Any)
            return CraftHandoff.Describe(handoff);

        var accepted = startNow ? _hephaestus.CraftNow(handoff.Json) : _hephaestus.AddToQueue(handoff.Json);

        _log.Information("[GC] hand-off to Hephaestus ({0}): {1}",
            startNow ? "craft now" : "queue", handoff.Json);

        return $"{CraftHandoff.Describe(handoff)} — {_hephaestus.DescribeResult(accepted, startNow)}";
    }

    private void OnCommand(string command, string args)
    {
        var trimmed = args.Trim();

        // "/charon follow <name>" drives the LOCAL box directly (no relay) — handy for testing.
        // "/charon follow stop" (or unfollow) clears it. Bare "/charon" toggles the window.
        if (trimmed.StartsWith("follow", StringComparison.OrdinalIgnoreCase))
        {
            var rest = trimmed[6..].Trim();
            if (rest.Length == 0 || rest.Equals("stop", StringComparison.OrdinalIgnoreCase)
                                 || rest.Equals("off", StringComparison.OrdinalIgnoreCase))
                StopLocalFollow();
            else
                StartLocalFollow(rest);
            return;
        }

        if (trimmed.Equals("unfollow", StringComparison.OrdinalIgnoreCase))
        {
            StopLocalFollow();
            return;
        }

        // "/charon camp" sets a camp where this toon stands; "/charon camp break" ends it.
        if (trimmed.StartsWith("camp", StringComparison.OrdinalIgnoreCase))
        {
            var rest = trimmed[4..].Trim();
            if (rest.Equals("break", StringComparison.OrdinalIgnoreCase) || rest.Equals("stop", StringComparison.OrdinalIgnoreCase)
                || rest.Equals("off", StringComparison.OrdinalIgnoreCase))
                _camp.BreakCamp("broken by command");
            else
                _camp.SetCampHere();
            return;
        }

        // "/charon chest" — the free company chest store: what was captured, how old, and the exact payload a
        // caller reads. "chest capture" forces a read, which only works with the chest open.
        if (trimmed.StartsWith("chest", StringComparison.OrdinalIgnoreCase))
        {
            var mode = trimmed.Length > 5 ? trimmed[5..].Trim() : string.Empty;

            if (mode.Equals("capture", StringComparison.OrdinalIgnoreCase))
            {
                var ok = _chestContents.Capture(DateTime.UtcNow);
                _chat.Print($"[Charon] chest capture {(ok ? "done" : "did nothing")}: {_chestContents.Status}");
                return;
            }

            var snapshot = _chestContents.Local;

            _chat.Print($"[Charon] chest: {(snapshot == null ? ChestContents.Describe(null, DateTime.UtcNow)
                : ChestContents.Describe(snapshot, DateTime.UtcNow))}");
            _chat.Print($"  chest open now = {_chestContents.ChestOpen} · store: {_chestContents.Status}");

            foreach (var page in (snapshot?.Pages ?? []).OrderBy(p => p.Page))
                _chat.Print($"  page {page.Page}: {page.Slots} stack(s), {page.Units} item(s)");

            _chat.Print($"  payload: {ChestContents.ToJson(snapshot, DateTime.UtcNow)}");
            return;
        }

        // "/charon handoff" reports what WOULD go to Hephaestus; "handoff queue" appends it to the player's
        // list; "handoff craft" also starts it. Nothing is sent without being asked for.
        if (trimmed.StartsWith("handoff", StringComparison.OrdinalIgnoreCase))
        {
            var mode = trimmed.Length > 7 ? trimmed[7..].Trim() : string.Empty;

            if (mode.Length == 0)
            {
                var handoff = CraftHandoff.Build(LocalGcRequests,
                    id => _gcDailies.InBags(id) + _gcDailies.InRetainers(id));

                _chat.Print($"[Charon] Hephaestus hand-off: {CraftHandoff.Describe(handoff)}");
                _chat.Print(handoff.Any
                    ? $"  would send: {handoff.Json}"
                    : "  nothing to send — take a snapshot at the delivery board first");
                _chat.Print($"  Hephaestus: {(_hephaestus.Available ? $"loaded, v{_hephaestus.Version}" : "not loaded")}"
                            + $", busy={_hephaestus.Busy}");
                return;
            }

            if (mode.Equals("queue", StringComparison.OrdinalIgnoreCase)
                || mode.Equals("craft", StringComparison.OrdinalIgnoreCase))
            {
                _chat.Print($"[Charon] {HandOffToHephaestus(mode.Equals("craft", StringComparison.OrdinalIgnoreCase))}");
                return;
            }

            _chat.Print("[Charon] usage: /charon handoff [queue|craft] — no argument reports only");
            return;
        }

        // "/charon snapshot" — take the day's Grand Company request list from the open delivery board. This is
        // the list a crafter works from: per item, what is asked for and what is still short.
        if (trimmed.Equals("snapshot", StringComparison.OrdinalIgnoreCase))
        {
            var snapshot = TakeGcSnapshot();

            if (snapshot == null)
            {
                _chat.Print("[Charon] no snapshot taken — open the Grand Company delivery board first "
                            + "(the rows are only readable while it is up)");
                return;
            }

            _chat.Print($"[Charon] request list captured: {GcRequests.Describe(snapshot, DateTime.UtcNow)}");

            foreach (var (entry, shortfall) in GcRequests.Demand(snapshot, id => _gcDailies.InBags(id) + _gcDailies.InRetainers(id)))
                _chat.Print($"  {entry.Name} — {entry.Kind} ({entry.Job}) asked {entry.Requested}, need {shortfall}");

            return;
        }

        // "/charon gc" — every loaded Grand Company window with its rows. The request list (what is left to hand
        // in) is a different addon from the delivery board, so this names it and prints its rows, including the
        // label/value pairs the client passes as AtkValues.
        if (trimmed.Equals("gc", StringComparison.OrdinalIgnoreCase))
        {
            var candidates = _windowText.LoadedAddons(visibleOnly: false)
                .Where(n => n.Contains("Company", StringComparison.OrdinalIgnoreCase)
                            || n.Contains("Supply", StringComparison.OrdinalIgnoreCase)
                            || n.Contains("Mission", StringComparison.OrdinalIgnoreCase))
                .ToList();

            var board = _gcDailies.Read();
            _chat.Print($"[Charon] board: {board.Missions.Count} row(s), open={board.Open}, "
                        + $"tab={board.SelectedTab}, seals={board.Seals:N0}/{board.MaxSeals:N0} — {board.Status}");

            foreach (var mission in board.Missions.Take(6))
                _chat.Print($"  row #{mission.Position} {mission.Kind} item {mission.ItemId} "
                            + $"requested={mission.Requested} possessed={mission.Possessed}");

            _chat.Print($"[Charon] {candidates.Count} Grand Company window(s) loaded");

            foreach (var name in candidates)
            {
                var texts = _windowText.Read(name, requireVisible: false);
                var pairs = Allowances.Pairs(_windowText.ValueTexts).Take(14).ToList();

                _chat.Print($"[Charon] {name}: {texts.Count} text node(s), {pairs.Count} value pair(s)");
                foreach (var node in texts.Take(5))
                    _chat.Print($"  text ({node.X:0},{node.Y:0}) \"{node.Text}\"");
                foreach (var pair in pairs)
                    _chat.Print($"  pair \"{pair.Label}\" -> \"{pair.Value}\"");
            }

            return;
        }

        // "/charon allowances" — what the Timers-window read actually produced: each line's label, the raw
        // value text it attached, and the state parsed from it. A state that comes back "not recognised" with
        // an empty value means the association failed, with a raw value means the wording did, and that is a
        // different fix each time — so the page should not be the only place that knows.
        if (trimmed.Equals("allowances", StringComparison.OrdinalIgnoreCase))
        {
            var age = _allowances.SeenUtc == DateTime.MinValue
                ? "never"
                : $"{(DateTime.UtcNow - _allowances.SeenUtc).TotalSeconds:0}s ago";

            _chat.Print($"[Charon] Timers window '{_allowances.Addon}' "
                        + $"({_allowances.LastScanCount} in the client's list), read {age} — "
                        + $"{_allowances.Lines.Count} line(s)");

            foreach (var line in _allowances.Lines)
                _chat.Print($"  {line.Label} -> \"{line.Value}\" ({line.State}"
                            + (line.State == AllowanceState.Countdown ? $", {line.Hours}h {line.Minutes:00}m" : string.Empty)
                            + ")");

            // What each window offered on the last pass: "the window is not open" and "it is open and the rows
            // are unreadable" are different problems, and this is what tells them apart without a screenshot.
            if (_allowances.LastProbe.Count > 0)
            {
                _chat.Print("[Charon] last scan:");
                foreach (var probe in _allowances.LastProbe)
                    _chat.Print($"  {probe}");
            }

            // Nothing found yet: show what the Timers window IS holding. A window whose rows come from a list
            // component keeps them as the component's DATA (Items / ItemLabels) rather than as child text
            // nodes, and those arrive as the addon's AtkValues — so the values are the next place to look, and
            // printing them here means the question is answered in one command instead of one per guess.
            if (_allowances.Lines.Count == 0)
            {
                var texts = _windowText.Read("ContentsInfo", requireVisible: false);

                _chat.Print($"[Charon] ContentsInfo: {_windowText.LastDiagnostics}");

                foreach (var node in texts.Take(8))
                    _chat.Print($"  text ({node.X:0},{node.Y:0}) \"{node.Text}\"");

                foreach (var value in _windowText.AtkValueDump.Take(16))
                    _chat.Print($"  atk {value}");
            }

            return;
        }

        if (trimmed.Equals("log", StringComparison.OrdinalIgnoreCase))
        {
            OpenDalamudLog();
            return;
        }

        // "/charon text [window]" RECORDS a window instead of guessing its layout: the full dump goes to the
        // log, the first lines are echoed in chat, and with no argument it lists what windows are open — which
        // answers "what is this window called?" from the client rather than from a guess.
        if (trimmed.StartsWith("text", StringComparison.OrdinalIgnoreCase))
        {
            var query = trimmed[4..].Trim();
            if (query.Length == 0)
            {
                PrintAddons();
                return;
            }

            // "/charon text watch [seconds]" — reports window names as they APPEAR, so opening the window you
            // care about tells us its name instead of us racing a command against your hands.
            if (query.StartsWith("watch", StringComparison.OrdinalIgnoreCase))
            {
                var arg = query[5..].Trim();
                if (arg.Equals("stop", StringComparison.OrdinalIgnoreCase))
                {
                    _windowText.StopWatch();
                    _chat.Print("[Charon] watch stopped.");
                    return;
                }

                var seconds = int.TryParse(arg, out var parsed) && parsed > 0 ? parsed : 120;
                _windowText.StartWatch(seconds, DateTime.UtcNow);
                _chat.Print($"[Charon] watching for {seconds}s — open the window you want identified now; "
                            + "its name will appear here with its text count.");
                return;
            }

            // "/charon text find <phrase>" — asks which window is showing that text, which is the question
            // when the window's name is unknown. This is how the Timers window gets named for good.
            if (query.StartsWith("find ", StringComparison.OrdinalIgnoreCase))
            {
                var term = query[5..].Trim();
                if (term.Length == 0)
                {
                    _chat.Print("[Charon] /charon text find <phrase> — e.g. /charon text find allowance");
                    return;
                }

                var hits = _windowText.Find(term);
                if (hits.Count == 0)
                {
                    // Names every loaded window (not just the readable ones) — this is the list that says what
                    // the window you are looking at is CALLED, which is the other half of the question.
                    var loaded = _windowText.LoadedAddons(visibleOnly: false);
                    _chat.Print($"[Charon] no loaded window shows \"{term}\". {loaded.Count} loaded:");
                    foreach (var chunk in loaded.Chunk(6))
                        _chat.Print("  " + string.Join(", ", chunk));
                    return;
                }

                _chat.Print($"[Charon] \"{term}\" appears in {hits.Count} node(s) across "
                            + $"{hits.Select(h => h.Addon).Distinct().Count()} window(s):");
                foreach (var hit in hits.Take(10))
                    _chat.Print($"  {hit.Addon} #{hit.Index} y={(int)hit.Y} \"{hit.Text}\"");

                _log.Information("[TextDump] find \"{0}\": {1}", term,
                    string.Join(" | ", hits.Select(h => $"{h.Addon}#{h.Index} ({h.X:0},{h.Y:0}) \"{h.Text}\"")));
                return;
            }

            var resolved = _windowText.Resolve(query);
            if (resolved == null)
            {
                _chat.Print($"[Charon] nothing loaded matches \"{query}\". Run /charon text to list the "
                            + "windows that are open.");
                return;
            }

            if (!_windowText.Dump(resolved))
            {
                _chat.Print($"[Charon] '{resolved}' is loaded but not visible — open it and run the command again.");
                return;
            }

            var dump = _windowText.LastDump;
            if (dump.Count == 0)
            {
                _chat.Print($"[Charon] {_windowText.LastDiagnostics}");

                // No text on the node tree is a real answer for a list-driven window: what it is showing is in
                // its AtkValues, so those go to chat rather than only to the log.
                foreach (var value in _windowText.AtkValueDump.Take(12))
                    _chat.Print($"  atk {value}");

                if (_windowText.AtkValueDump.Count == 0)
                    _chat.Print("  nothing on the node tree and no AtkValues — this window draws its content "
                                + "some other way");

                return;
            }

            _chat.Print($"[Charon] '{resolved}': {dump.Count} text node(s) — full dump in /xllog");

            // A preview, so the answer is visible without opening a log at all.
            foreach (var line in dump.Take(8))
                _chat.Print($"  #{line.Index} y={(int)line.Y} \"{line.Text}\"");

            if (dump.Count > 8)
                _chat.Print($"  … {dump.Count - 8} more in the log");
            return;
        }

        if (_config.MainWindowMinimized)
        {
            SetMainMinimized(false); // /charon brings a minimised window back
            return;
        }

        _mainWindow.IsOpen = !_mainWindow.IsOpen;
        _config.MainWindowVisible = _mainWindow.IsOpen;
        SaveConfig();
    }

    private void OpenMainWindow()
    {
        if (_config.MainWindowMinimized)
            SetMainMinimized(false);
        else
            _mainWindow.IsOpen = true;
    }

    /// <summary>The Eureka ESP's Debug line: what it drew, or why it is not drawing.</summary>
    /// <summary>The zone for the Eureka page, and the FATEs live there - null when the overlay is not
    /// running in Eureka, since its set would be stale.</summary>
    private (uint Territory, IReadOnlySet<ushort>? Live) EurekaNow()
    {
        var territory = (uint)_clientState.TerritoryType;
        var live = _config.EurekaEspEnabled && _eurekaEsp.IsOpen && Charon.Features.Eureka.EurekaZones.IsEureka(territory)
            ? _eurekaEsp.LiveFateIds
            : null;
        return (territory, live);
    }

    private bool BagSearchWanted() => _config.BagSearchEnabled && !_xaSlave.IsOn("InventorySearchBarEnabled");

    private string BagSearchStatus() =>
        !_config.BagSearchEnabled ? "off"
        : !BagSearchWanted() ? "standing down — XASlave's inventory search bar is on in this client"
        : !_bagSearchOverlay.IsOpen ? "on — no bag window open"
        : _bagSearch.Status;

    private string EurekaStatus()
    {
        if (!_config.EurekaEspEnabled)
            return "off";
        if (!Charon.Features.Eureka.EurekaZones.IsEureka(_clientState.TerritoryType))
            return "not in Eureka";
        return _eurekaEsp.Status;
    }

    /// <summary>
    /// Minimise the main window to its edge tab, or restore it - Odysseus's minimise-to-tab. Minimised, the
    /// window is a "Charon" tab on the edge (stacked with Daedalus's and Odysseus's via the shared layout)
    /// that pops the whole window out while pointed at; clicking the tab, /charon or the installer's open
    /// button restores it. It works whether or not the context tabs are switched on.
    /// </summary>
    private void SetMainMinimized(bool minimized)
    {
        _config.MainWindowMinimized = minimized;
        _config.MainWindowVisible = !minimized;
        _mainWindow.IsOpen = !minimized;
        SaveConfig();
    }

    /// <summary>What the client has loaded right now, so a window's addon name never has to be guessed.</summary>
    private void PrintAddons()
    {
        var visible = _windowText.LoadedAddons(visibleOnly: true);

        _chat.Print($"[Charon] {visible.Count} window(s) open. /charon text <name> dumps one — a fragment "
                    + "of the name is enough.");

        foreach (var chunk in visible.Chunk(6))
            _chat.Print("  " + string.Join(", ", chunk));

        _log.Information("[TextDump] visible addons: {0}", string.Join(", ", visible));
    }

    /// <summary>
    /// The board, opened from the main window's Retainers section or the bell overlay's Board button.
    /// A method rather than a lambda at the construction site: the window is built after the main window,
    /// and the closer the action is to the thing it touches, the less there is to get out of order.
    /// </summary>
    private void OpenRetainerBoard() => _retainersWindow.IsOpen = true;

    /// <summary>FC chest opened — pop the standalone window (unless auto-open is disabled).</summary>
    private void OnFcChestOpen(AddonEvent type, AddonArgs args)
    {
        _fcChestAddonOpen = true;
        if (_config.FcChestWindowAutoOpen && !_config.EdgeDockEnabled)
            _fcChestWindow.IsOpen = true;
    }

    /// <summary>FC chest closed — the transfer session is gone, so close the window with it.</summary>
    private void OnFcChestClose(AddonEvent type, AddonArgs args)
    {
        _fcChestAddonOpen = false;
        _fcChestWindow.IsOpen = false;
    }

    /// <summary>
    /// The variant route guide opens ONCE per entry into a variant dungeon (edge-triggered on the
    /// territory, so closing it by hand sticks for the run — a window forced open every tick cannot be
    /// shut); with the edge dock on it stays behind its Route tab instead. The markers simply follow the
    /// territory: they are a no-input overlay with nothing to close.
    /// </summary>
    private void UpdateVariantWindows(bool docked)
    {
        var dungeon = _variant.Current;
        var here = dungeon?.TerritoryId ?? 0;
        if (here != _variantGuideShownFor)
        {
            _variantGuideShownFor = here;
            if (here != 0)
                _variant.Ask(); // the party's records, fresh, for the run about to start
            if (here != 0 && _config.VariantGuideEnabled && !docked)
                _variantGuide.IsOpen = true;
        }

        _variantMarkers.IsOpen = _config.VariantMarkersEnabled && dungeon != null;
    }

    /// <summary>
    /// The Doman donation window rides the basket, but NOT as a plain mirror of it. Prepare closes the
    /// basket on purpose (the game blocks inventory splits while it is open) and the split stack still has
    /// to be staged, so a running operation or a ready stack keeps the window up after the basket goes —
    /// closing it there would take the Stage button away exactly when it is the next move.
    ///
    /// Opening happens ONCE per basket session rather than every tick, so closing it by hand while
    /// standing at the basket sticks (the spawn window's lesson: a window forced open every frame cannot
    /// be shut).
    /// </summary>
    private void UpdateDomanWindow()
    {
        if (!_config.DomanWindowEnabled)
        {
            _domanWindowShown = false;
            _domanWindow.IsOpen = false;
            return;
        }

        // 500ms-cached read of the addon, so the tick can ask every frame for free.
        if (!_doman.GetSnapshot().Open)
        {
            _domanWindowShown = false;
            if (!_doman.Busy && !_doman.StackReady)
                _domanWindow.IsOpen = false;

            return;
        }

        if (_domanWindowShown)
            return;

        _domanWindowShown = true;
        _domanWindow.IsOpen = true;
    }

    /// <summary>
    /// At a bell — show the venture tools. Nothing runs until the button is pressed.
    ///
    /// The new bell overlay carries the same bell surface (plans, Send/Collect, Stop), so the older
    /// assist panel only opens when that overlay is switched off: two panels at one bell is a collision,
    /// not a feature, and turning the overlay off restores this one rather than losing anything.
    /// </summary>
    private void OnRetainerListOpen(AddonEvent type, AddonArgs args)
    {
        _ventureOverlay.IsOpen = !_config.RetainerOverlayEnabled;
    }

    /// <summary>
    /// The retainer list closed. This does NOT end the session: SELECTING a retainer closes the
    /// list too, and treating that as the end disarmed the assist the moment anyone was picked
    /// (found in testing). The runner decides when the session is really over; all this does is
    /// put the window away when there is nothing running, so Stop stays reachable while there is.
    /// </summary>
    private void OnRetainerListClose(AddonEvent type, AddonArgs args)
    {
        if (!_ventureRunner.Armed)
            _ventureOverlay.IsOpen = false;
    }

    private void SaveConfig() => _pluginInterface.SavePluginConfig(_config);

    /// <summary>Opens the plugin installer the way /xlplugins does (on the page Dalamud is set to
    /// open it on); if the command is not taken, through the plugin interface instead.</summary>
    private void OpenPluginInstaller()
    {
        if (!_commandManager.ProcessCommand("/xlplugins"))
            _pluginInterface.OpenPluginInstallerTo(Dalamud.Interface.PluginInstallerOpenKind.AllPlugins);
    }

    /// <summary>Opens Dalamud's log window, the same as typing /xllog.</summary>
    private void OpenDalamudLog()
    {
        if (!_commandManager.ProcessCommand("/xllog"))
            _chat.PrintError("[Charon] Dalamud did not take /xllog.");
    }

    /// <summary>The Plugins tab's pop-out: the installer's other pages and Dalamud's settings, one
    /// click each. The tab itself opens the installer the way /xlplugins does.</summary>
    private void DrawPluginsTabPanel()
    {
        if (Dalamud.Bindings.ImGui.ImGui.Button("Plugin installer"))
            OpenPluginInstaller();
        if (Dalamud.Bindings.ImGui.ImGui.Button("Installed plugins"))
            _pluginInterface.OpenPluginInstallerTo(Dalamud.Interface.PluginInstallerOpenKind.InstalledPlugins);
        if (Dalamud.Bindings.ImGui.ImGui.Button("Plugins with updates"))
            _pluginInterface.OpenPluginInstallerTo(Dalamud.Interface.PluginInstallerOpenKind.UpdateablePlugins);
        if (Dalamud.Bindings.ImGui.ImGui.Button("Dalamud settings"))
            _commandManager.ProcessCommand("/xlsettings");
        if (Dalamud.Bindings.ImGui.ImGui.Button("Dalamud log"))
            OpenDalamudLog();
    }

    /// <summary>The Deep Dungeon tab's pop-out: the floor window's own body, then the Deep Dungeon page's
    /// switches (the same shared view) folded away under it. With the map switched off the switches are
    /// the whole panel, so they are drawn open — a folded header alone would be a panel with nothing in it.</summary>
    /// <summary>The Camp tab's panel and the main window's Camp page: one body (<see cref="CampView"/>).</summary>
    private void DrawCampPanel()
    {
        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        var fleet = _daedalusIpc.GetLanPartyMembers()
            .Where(t => t.CharacterName.Length > 0 && !t.CharacterName.Equals(me, StringComparison.OrdinalIgnoreCase))
            .Select(t => (t.CharacterName, t.IsOnline))
            .DistinctBy(t => t.CharacterName, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(t => t.IsOnline).ThenBy(t => t.CharacterName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        CampView.Draw(_config, SaveConfig, _camp, fleet, PartyMemberNames(), name => _mainWindow.Display(name));
    }

    private void DrawDeepDungeonTabPanel()
    {
        if (!_config.DeepDungeonMapEnabled)
        {
            DeepDungeonSettingsView.Draw(_config, SaveConfig, _palaceSpots, _jobLevels.LocalContentId);
            return;
        }

        _ddMapWindow.Draw();
        Dalamud.Bindings.ImGui.ImGui.Spacing();
        if (Dalamud.Bindings.ImGui.ImGui.CollapsingHeader("Settings##dddock"))
            DeepDungeonSettingsView.Draw(_config, SaveConfig, _palaceSpots, _jobLevels.LocalContentId);
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        var now = DateTime.UtcNow;

        // Config snapshots — cheap records, safe to rebuild every frame.
        _pillionManager.UpdateConfig(Features.AutoPillion.PillionConfig.From(_config));
        _inviteManager.UpdateConfig(AutoAcceptConfig.From(_config));

        _daedalusIpc.Refresh(now);

        // The pillion paths do full object-table scans with name resolution — far too heavy for
        // every frame with 8 clients running. 4 Hz is plenty for mount/seat state.
        if (now - _lastPillionTickUtc >= PillionTickInterval)
        {
            _lastPillionTickUtc = now;
            _cachedLocalMount = _mountReader.ReadLocalMount();
            UpdatePillionSession(now);
            UpdatePassengerBoarding(now);
        }

        _inviteInterop.Poll(now);
        _teleportOffer.Update(now);
        _revivalPrompt.Update(now);
        _dutyPop.Update(now);
        _trade.Update(now);
        _tradeRefuser.Update(now);
        UpdateFollowTeleport(now);
        PublishOwnTransition(); // before the follower runs: our own jump is news for everyone else
        _camp.Update(now); // before follow: a camping toon's follow stands down
        UpdateFleetFollow(now);
        UpdateDutyExit(now);
        UpdateAutoSprint(now);
        UpdateFollowStateBroadcast(now);
        UpdateLeaderPromotion(now);
        _jobSwitcher.Update(now);
        _gilSeller.Update(now);
        _doman.Update(now);
        _collection.UpdateAutoCollect(now, _config.AutoCollectEnabled);
        _chests.Update(now);
        _qte.Update(now);
        _afkGuard.Update(now);
        _frameWatch.Update(framework, now);
        _fpsDtr.Update(framework);
        _characterPanel.Update(now);
        _playerRange.Update(now);
        _botRender.Update(now); // after the frame watch: it reads the focus state from there
        _perf.Update(framework, now);
        _windowDock.Update(now);

        // The meld planner's gear read: every 2s, only while its page has been drawn in the last 5s.
        if (now - _meldView.LastDrawUtc < TimeSpan.FromSeconds(5) && now >= _meldRefreshUtc)
        {
            _meldRefreshUtc = now + TimeSpan.FromSeconds(2);
            _meldReader.Refresh();
        }
        _moreClients.Update();
        _windowTitle.Update(now);
        _pingDtr.Update();
        _fieldInstance.Update();
        _unattended.Update(now);
        _teleportLock.Update(now);
        _msqProgress.Update(now);
        _logCleaner.Update(now);
        _logQuiet.Update(now);
        _uiFade.Update();
        _autoBusy.Update(now);
        _titleMovie.Update();
        _bagTidy.Update(now);
        _autoLogin.Update(now);
        _retainerContents.Update(now);
        _retainerSelector.Update(now);
        _retainerGear.Update(now);
        _entruster.Update(now);
        _chestContents.Update(now);
        _allowances.Update(now);
        _windowText.UpdateWatch(now, message => _chat.Print(message));
        _saddlebag.Update(now);
        _saddlebagOverlay.IsOpen = _saddlebag.IsSaddlebagOpen();
        _commend.Update();
        _turnIn.Update(now);
        _textAdvance.Update(now);
        _cutsceneSkipper.Update(now);
        _quickKill.Update(now);
        _spawnScanner.Update(now);
        _bossAi.Update(now);
        _consumables.Update(now);
        _ventureRunner.Update(now);

        // Edge-triggered, never forced every frame - driving IsOpen from state each tick is what
        // made the spawn window impossible to close. Only the moment the assist stops, with the
        // bell gone, puts the overlay away.
        if (_ventureWasArmed && !_ventureRunner.Armed && !_ventureRunner.RetainerListOpen)
            _ventureOverlay.IsOpen = false;
        _ventureWasArmed = _ventureRunner.Armed;
        // A sighting pops the log open (opt-in); the window writes the flag back when closed.
        if (_spawnScanner.SightedThisTick && _config.SpawnWindowAutoOpen && !_config.SpawnWindowVisible)
        {
            _config.SpawnWindowVisible = true;
            SaveConfig();
        }

        // Two-way and EDGE-triggered: whichever side changed wins. Forcing IsOpen from the config
        // every tick made the window impossible to close — it reopened the instant it was shut.
        if (_config.SpawnWindowVisible != _spawnWindowShown)
        {
            _spawnWindow.IsOpen = _config.SpawnWindowVisible; // the button, or an auto-open
            _spawnWindowShown = _config.SpawnWindowVisible;
        }
        else if (_spawnWindow.IsOpen != _spawnWindowShown)
        {
            _spawnWindowShown = _spawnWindow.IsOpen;          // the user opened or closed it
            _config.SpawnWindowVisible = _spawnWindow.IsOpen;
            SaveConfig();
        }
        // Shown ONLY while a deep-dungeon instance is live — the director pointer is the signal,
        // so no territory list to go stale.
        var ddActive = _ddReader.GetSnapshot().Active;
        // With the edge dock on, these context windows live behind their tabs instead of opening themselves.
        var docked = _config.EdgeDockEnabled;
        _ddMapWindow.IsOpen = _config.DeepDungeonMapEnabled && ddActive && !docked;
        _ddEsp.IsOpen = _config.DeepDungeonEspEnabled && ddActive;
        _eurekaEsp.IsOpen = _config.EurekaEspEnabled && _objectTable.LocalPlayer != null
                            && Charon.Features.Eureka.EurekaZones.IsEureka(_clientState.TerritoryType);
        _cursorFinder.IsOpen = _config.CursorFinderEnabled || _config.CursorDotEnabled;
        UpdateVariantWindows(docked);
        _variant.Update(now);
        _aetherpool.Update(now);
        _autoPomander.Update(now);
        _palaceSpots.Update(now);
        _trapAvoid?.Update(now);
        _pomanders.Update();
        // The riders window follows the mount: open while driving a multi-seat mount, gone on
        // dismount (the occupancy read is the tick-cached snapshot — no rescan).
        _pillionRidersWindow.IsOpen = _config.PillionRidersWindowEnabled && ReadRawSeatOccupancy().Count > 0 && !docked;
        if (docked)
            _fcChestWindow.IsOpen = false;
        _edgeDock.IsOpen = (docked || _config.MainWindowMinimized || _config.PluginsTabEnabled || _config.CampTabEnabled)
                           && _edgeDock.AnyTab();
        _loginWindow.IsOpen = _config.AutoLoginWindowEnabled && _autoLogin.WindowWanted(now);
        UpdateDomanWindow();

        // The overlay lives exactly as long as the bell's list is up - it is a decision aid for the window
        // that is open, never a panel that lingers over the world.
        // Kept up for an entrust round too: the list closes when each retainer opens, and Stop must stay reachable.
        _retainerBell.IsOpen = _config.RetainerOverlayEnabled && (_ventureRunner.RetainerListOpen || _entruster.Armed)
                               && !_config.EdgeDockEnabled;

        // Two-way and EDGE-triggered, the spawn-window pattern exactly: the first branch compares the
        // config against the state WE last pushed, not against IsOpen. Comparing against IsOpen makes the
        // user's close look like a state change to push back, and the window reopens the instant it is shut.
        if (_config.RetainerWindowVisible != _retainerWindowShown)
        {
            _retainersWindow.IsOpen = _config.RetainerWindowVisible;
            _retainerWindowShown = _config.RetainerWindowVisible;
        }
        else if (_retainersWindow.IsOpen != _retainerWindowShown)
        {
            _retainerWindowShown = _retainersWindow.IsOpen;
            _config.RetainerWindowVisible = _retainersWindow.IsOpen;
            SaveConfig();
        }


        // Search bar rides the FC chest window; the filter also runs while it closes (restores alpha).
        _fcSearchOverlay.IsOpen = _config.FcChestSearchEnabled && _fcChest.IsChestOpen();
        _chestSearch.Update(_fcSearchOverlay.IsOpen ? _fcSearchOverlay.Query : string.Empty);
        _bagSearchOverlay.IsOpen = BagSearchWanted() && _bagSearchOverlay.AnyVisible();
        _bagSearch.Update(_bagSearchOverlay.IsOpen ? _bagSearchOverlay.Query : string.Empty);
        RestoreTargetIfDue(now);
        UpdateHealWatch(now);
        _groupInvites.Update(now);
        _fcChest.Update(now);
        _gear.Update(now);
        _lootWatcher.Update(now);
        _pillionManager.Update(now);
        _inviteManager.Update(now);
    }

    /// <summary>
    /// Heal Watch: fleet vitals from the LAN roster → at most one heal per pass on the most
    /// urgent toon. Stands down while the local Daedalus rotation is enabled. 1 Hz.
    /// </summary>
    private void UpdateHealWatch(DateTime now)
    {
        _healWatch.UpdateConfig(HealWatchConfig.From(_config));

        if (!_config.HealWatchEnabled)
        {
            _healStatus = "disabled";
            return;
        }

        if (now - _lastHealScanUtc < TimeSpan.FromSeconds(1))
            return;
        _lastHealScanUtc = now;

        if (_daedalusIpc.IsRotationEnabled)
        {
            _healStatus = "standing down (Daedalus rotation enabled)";
            return;
        }

        var kit = _healExecutor.GetLocalKit();
        if (kit == null || kit.HealAction == 0)
        {
            _healStatus = "inert (not a healer job)";
            return;
        }

        var localName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        var candidates = _daedalusIpc.GetLanPartyMembers()
            .Where(t => t.IsOnline && !t.CharacterName.Equals(localName, StringComparison.OrdinalIgnoreCase))
            .Select(t => new HealCandidate(t.CharacterName, t.EntityId, t.Hp, IsInMyParty(t.CharacterName)));

        var intents = _healWatch.Evaluate(candidates, _daedalusIpc.IsRotationEnabled,
            canHot: kit.HotAction != 0, canRaise: kit.RaiseAction != 0, now);
        if (intents.Count == 0)
        {
            _healStatus = "watching";
            return;
        }

        // One CAST per pass (global cooldown ≈ one GCD), but walk the ranked intents until one
        // lands — the executor's live re-checks legitimately refuse stale ones (already topped
        // up, HoT still running, raise already pending).
        foreach (var intent in intents.Take(4))
        {
            var cast = intent.Kind switch
            {
                HealKind.Heal => _healExecutor.TryHeal(kit.HealAction, intent.EntityId, _config.HealThreshold),
                HealKind.Hot => _healExecutor.TryApplyHot(kit.HotAction, kit.HotStatusId, intent.EntityId),
                HealKind.Raise => _healExecutor.TryRaise(kit.RaiseAction, intent.EntityId),
                _ => false,
            };

            if (!cast)
                continue;

            _healWatch.OnHealCast(intent, now);
            _healStatus = intent.Kind switch
            {
                HealKind.Hot => $"HoT → {intent.Name}",
                HealKind.Raise => $"raising {intent.Name} (hardcast)",
                _ => $"healed {intent.Name}{(intent.Emergency ? " (EMERGENCY)" : "")}",
            };
            _log.Info("Heal Watch: {0}", _healStatus);
            return;
        }

        _healStatus = "watching (live checks refused this pass)";
    }

    /// <summary>
    /// Follow-teleport: when a TRUSTED party member who was in our zone changes territory,
    /// teleport to an unlocked aetheryte in their new zone after a short randomized delay.
    /// Party-only by construction (we watch the party list), scans at 1 Hz.
    /// </summary>
    private void UpdateFollowTeleport(DateTime now)
    {
        if (!_config.FollowTeleportEnabled)
        {
            _partyTerritories.Clear();
            _pendingTeleportAtUtc = null;
            _followStatus = "disabled";
            return;
        }

        // Execute a scheduled follow (checked every frame — cheap).
        if (_pendingTeleportAtUtc != null && now >= _pendingTeleportAtUtc)
        {
            _pendingTeleportAtUtc = null;
            var ok = TeleportHelper.TryTeleport(_pendingAetheryteId, _pendingAetheryteSubIndex);
            _followStatus = ok ? "teleport cast" : "teleport FAILED (combat/unavailable?)";
            _log.Info("Follow teleport: {0} (aetheryte {1})", _followStatus, _pendingAetheryteId);
        }

        if (now - _lastFollowScanUtc < TimeSpan.FromSeconds(1))
            return;
        _lastFollowScanUtc = now;

        var local = _objectTable.LocalPlayer;
        var localName = local?.Name.TextValue ?? string.Empty;
        if (local == null || _partyList.Length == 0)
        {
            _partyTerritories.Clear();
            _followStatus = "no party";
            return;
        }

        var localTerritory = _clientState.TerritoryType;
        var trusted = BuildTrustedNames(localName);

        foreach (var member in _partyList)
        {
            var name = member.Name.TextValue;
            if (name.Length == 0 || name.Equals(localName, StringComparison.OrdinalIgnoreCase))
                continue;

            var territory = member.Territory.RowId;
            var previous = _partyTerritories.GetValueOrDefault(name);
            _partyTerritories[name] = territory;

            // Follow only a trusted member who just LEFT OUR zone for another one.
            // Stand down when we just accepted a native teleport offer — we're already going.
            if (previous == 0
                || territory == previous
                || previous != localTerritory
                || territory == localTerritory
                || !trusted.Contains(name)
                || _pendingTeleportAtUtc != null
                || now - _teleportOffer.LastAcceptUtc < TimeSpan.FromSeconds(15))
                continue;

            var aetheryte = FindUnlockedAetheryteIn(territory);
            if (aetheryte == null)
            {
                _followStatus = $"{name} zoned — no unlocked aetheryte there";
                continue;
            }

            // Small random stagger so 7 toons don't all start casting on the same server tick.
            var delay = TimeSpan.FromSeconds(0.8 + _followJitter.NextDouble() * 1.7);
            _pendingAetheryteId = aetheryte.Value.Id;
            _pendingAetheryteSubIndex = aetheryte.Value.SubIndex;
            _pendingTeleportAtUtc = now + delay;
            _followStatus = $"following {name} in {delay.TotalSeconds:F1}s";
            _log.Info("Follow teleport: {0} zoned to territory {1} — teleporting in {2:F1}s",
                name, territory, delay.TotalSeconds);
        }
    }

    private (uint Id, byte SubIndex)? FindUnlockedAetheryteIn(uint territoryId)
    {
        foreach (var entry in _aetheryteList)
        {
            if (entry.TerritoryId == territoryId)
                return (entry.AetheryteId, entry.SubIndex);
        }

        return null;
    }

    /// <summary>
    /// Fleet Follow (receiver side): trail the commanded leader via vnavmesh. Every gate is
    /// re-checked each tick, so a paused follower resumes when the gate clears — no reissue.
    /// On ANY non-Move outcome we actively stop our path, so movement is released cleanly the
    /// instant a boss fight engages (BMR then owns movement).
    /// </summary>
    private void UpdateFleetFollow(DateTime now)
    {
        _followManager.UpdateConfig(FollowConfig.From(_config));

        if (!_followManager.Following)
        {
            _followFleetStatus = "idle";
            StopFollowNavIfOurs();
            return;
        }

        // At a camp the camp owns this toon's feet; following the driver out to the pull is the very
        // thing it exists to stop. Follow picks up again when the camp breaks.
        if (_camp.Camping)
        {
            _followFleetStatus = $"paused — staying at {_camp.CampingUnder}'s camp";
            _followManager.ForgetLeaderPosition(); // resume as a first sighting, never as a "portal jump"
            StopFollowNavIfOurs();
            return;
        }

        var local = _objectTable.LocalPlayer;
        if (local == null)
        {
            _followFleetStatus = "no player";
            StopFollowNavIfOurs();
            return;
        }

        var leader = FindPlayerByName(_followManager.LeaderName);
        System.Numerics.Vector3? leaderPos = leader?.Position;

        // A big one-tick position jump — or vanishing from right beside us — = portal / spatial
        // rift / lift, not walking. Re-verify reachability at once rather than pathing at a spot
        // we may not be able to walk to.
        var teleported = _followManager.NoteLeaderPosition(leaderPos, local.Position);
        if (teleported)
            _log.Debug("Follow: {0} jumped position (portal?) — re-checking reachability", _followManager.LeaderName);

        UpdateLeaderReachability(leaderPos, teleported, now);

        // Yield movement to the game/other features: dead, cutscene/zoning, being carried, or
        // an active pillion boarding session (which drives the shared vnav path itself).
        var localBusy = local.IsDead
                        || _condition[ConditionFlag.BetweenAreas]
                        || _condition[ConditionFlag.OccupiedInCutSceneEvent]
                        || _condition[ConditionFlag.WatchingCutscene]
                        || _mountReader.IsLocalRidingPillion()
                        || _boardingOwnerEntityId != 0;

        var decision = _followManager.Evaluate(
            leaderPos, local.Position,
            _condition[ConditionFlag.InCombat], _bossAi.MovementHandedOver, localBusy, _leaderReachable,
            casting: local.IsCasting);
        _followFleetStatus = decision.Status;

        // Leader ported somewhere we can't walk (raid arena transition): take the same portal
        // instead of stranding here. Only in exactly that state, and only near where they stood.
        // Not while busy: mid-zone the object table is being torn down, and clicking then would
        // burn attempts on the transition we already started.
        var canTakePortal = _config.FollowTakePortals && !localBusy;

        // The leader SAID they used something. That beats every inference: it needs no jump to
        // measure, survives them leaving the object table, and fires even when they landed
        // somewhere we could still technically walk to — the case inference cannot detect at all.
        if (canTakePortal && HasFreshAnnouncedPortal(now))
        {
            if (TryTakeLeaderPortal(local.Position, _announcedPortalPos!.Value, now, _announcedPortalDataId))
                return;
        }

        // Fallback for anything unannounced. Two ways a portal strands us and either qualifies:
        // the leader is visible but on a disconnected navmesh island, OR they are gone from the
        // object table entirely. The second used to be excluded — reachability reads fail-open
        // true when there is no position to test — so a rift left the follower parked forever.
        var strandedByPortal = !_leaderReachable || leaderPos == null;

        if (decision.Action == FollowAction.Hold && strandedByPortal && canTakePortal
            && _followManager.PortalHint != null)
        {
            if (TryTakeLeaderPortal(local.Position, _followManager.PortalHint.Value, now))
                return; // driving toward / clicking the portal this tick
        }

        if (decision.Action == FollowAction.Move)
            FollowNavTo(decision.Target, now);
        else
            StopFollowNavIfOurs(); // Idle or Hold — release the path (the boss-fight handoff)
    }

    /// <summary>
    /// Watch our OWN position for a transition and tell the fleet where it happened. Runs on every
    /// box, follower or not, because any toon can be somebody's leader.
    ///
    /// Gated on an interactable actually being there: a position jump with no EventObj beside it is
    /// an aetheryte teleport, a duty entry or a return — none of which a follower can reproduce by
    /// clicking something, and announcing them would just burn attempts. (Aetherytes are their own
    /// ObjectKind, so they never match.)
    /// </summary>
    private void PublishOwnTransition()
    {
        var local = _objectTable.LocalPlayer;
        if (local == null)
        {
            _lastSelfPos = null;
            return;
        }

        var previous = _lastSelfPos;
        var previousTerritory = _lastSelfTerritory;
        _lastSelfPos = local.Position;
        _lastSelfTerritory = _clientState.TerritoryType;

        if (previous == null)
            return; // first tick after login/zone — nothing to compare

        var changedZone = previousTerritory != _lastSelfTerritory;
        var jumped = System.Numerics.Vector3.Distance(previous.Value, local.Position) > SelfJumpYalms;
        if (!changedZone && !jumped)
            return;

        // The object we used is at the spot we LEFT, which is where our followers still are.
        var used = FindInteractableNear(previous.Value, SelfObjectRadius);
        if (used == null)
            return;

        var me = local.Name.TextValue;
        if (me.Length == 0)
            return;

        _relay.Publish(RelayClient.FollowChannel,
            FollowRelay.SerializePortal(me, previous.Value.X, previous.Value.Y, previous.Value.Z, used.BaseId));
        _log.Info("Announced transition via '{0}' (base {1}) to the fleet", used.Name.TextValue, used.BaseId);
    }

    /// <summary>
    /// Our leader announced they used something to go somewhere. Record it as the authoritative
    /// portal hint and reset the attempt counter — this is a NEW episode, not a continuation of
    /// whatever we failed to click before.
    ///
    /// Ignored unless it came from the toon we are actually following: the relay is a LAN
    /// broadcast, so every box hears every transition in the fleet.
    /// </summary>
    private void OnLeaderTransitionAnnounced(Ipc.FollowMessage message)
    {
        if (!_followManager.Following
            || !message.Target.Equals(_followManager.LeaderName, StringComparison.OrdinalIgnoreCase))
            return;

        _announcedPortalPos = new System.Numerics.Vector3(message.X, message.Y, message.Z);
        _announcedPortalDataId = message.DataId;
        _announcedPortalUtc = DateTime.UtcNow;
        _portalAttempts = 0;
        _log.Info("{0} announced a transition (object {1}) — taking it", message.Target, message.DataId);
    }

    /// <summary>Is the leader's announced transition still worth acting on?</summary>
    private bool HasFreshAnnouncedPortal(DateTime now) =>
        _announcedPortalPos != null && now - _announcedPortalUtc < AnnouncedPortalLife;

    private void ClearAnnouncedPortal()
    {
        _announcedPortalPos = null;
        _announcedPortalDataId = 0;
    }

    /// <summary>
    /// Take the portal/lift the leader just used. The hint is where they STOOD before jumping —
    /// they walked to the thing and clicked it — so we look for an interactable right there
    /// rather than guessing at whatever object happens to be near us. Walks over if needed,
    /// then interacts. Returns true while it is driving this (caller skips normal follow).
    /// </summary>
    /// <param name="preferDataId">
    /// The object the leader named, when they announced the transition. Matched first so we click
    /// the SAME thing rather than merely something nearby; falls back to nearest if it is gone.
    /// </param>
    private bool TryTakeLeaderPortal(System.Numerics.Vector3 selfPos, System.Numerics.Vector3 portalHint,
        DateTime now, uint preferDataId = 0)
    {
        if (_portalAttempts >= MaxPortalAttempts)
        {
            _followFleetStatus = $"waiting — {_followManager.LeaderName} ported; couldn't use the portal";
            return false;
        }

        var portal = FindInteractableNear(portalHint, PortalSearchRadius, preferDataId);
        if (portal == null)
        {
            _followFleetStatus = $"waiting — {_followManager.LeaderName} ported (no portal found here)";
            return false;
        }

        var distance = System.Numerics.Vector3.Distance(selfPos, portal.Position);
        if (distance > PortalInteractRange)
        {
            // Walk to it first — the portal itself is reachable even though the leader isn't.
            FollowNavTo(portal.Position, now);
            _followFleetStatus = $"taking {_followManager.LeaderName}'s portal ({distance:F1}y)";
            return true;
        }

        StopFollowNavIfOurs();

        if (now - _lastPortalAttemptUtc < TimeSpan.FromSeconds(2.5))
            return true; // let the previous click resolve

        _lastPortalAttemptUtc = now;
        _portalAttempts++;
        var clicked = _interact.TryInteract(portal);
        _followFleetStatus = clicked
            ? $"clicked {portal.Name.TextValue} (attempt {_portalAttempts})"
            : $"portal click FAILED (attempt {_portalAttempts})";
        _log.Info("Follow portal: {0}", _followFleetStatus);

        // Retire the announcement on a successful click: from here the transition either works or
        // the inference path picks it up. Leaving it live would keep re-taking the same portal.
        if (clicked)
            ClearAnnouncedPortal();

        return true;
    }

    /// <summary>
    /// Nearest targetable EventObj to a point — raid portals, rifts and lifts are all EventObjs.
    /// When the leader named one, an exact <paramref name="preferDataId"/> match wins over a
    /// closer object of some other kind.
    /// </summary>
    private Dalamud.Game.ClientState.Objects.Types.IGameObject? FindInteractableNear(
        System.Numerics.Vector3 point, float radius, uint preferDataId = 0)
    {
        Dalamud.Game.ClientState.Objects.Types.IGameObject? best = null;
        Dalamud.Game.ClientState.Objects.Types.IGameObject? named = null;
        var namedDistance = radius;
        var bestDistance = radius;

        foreach (var obj in _objectTable)
        {
            if (obj.ObjectKind != Dalamud.Game.ClientState.Objects.Enums.ObjectKind.EventObj || !obj.IsTargetable)
                continue;

            var distance = System.Numerics.Vector3.Distance(point, obj.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = obj;
            }

            if (preferDataId != 0 && obj.BaseId == preferDataId && distance < namedDistance)
            {
                namedDistance = distance;
                named = obj;
            }
        }

        return named ?? best;
    }

    /// <summary>
    /// Refresh the cached "can we actually walk to the leader" answer — throttled because the
    /// navmesh query flood-fills, but forced the moment the leader teleports. Disabled by
    /// config or with vnavmesh absent, we assume reachable (fail-open).
    /// </summary>
    private void UpdateLeaderReachability(System.Numerics.Vector3? leaderPos, bool forceNow, DateTime now)
    {
        if (!_config.FollowReachabilityCheck || leaderPos == null || !_nav.IsAvailable)
        {
            _leaderReachable = true;
            return;
        }

        if (!forceNow && now - _lastReachabilityCheckUtc < ReachabilityCheckInterval)
            return;

        _lastReachabilityCheckUtc = now;
        var reachable = _nav.IsReachable(leaderPos.Value);
        if (reachable != _leaderReachable)
            _log.Debug("Follow: {0} is now {1}", _followManager.LeaderName, reachable ? "reachable" : "UNREACHABLE");

        // Back together (we took the portal, or they came back) — retire the portal episode.
        if (reachable)
        {
            _followManager.ClearPortalHint();
            _portalAttempts = 0;
        }

        _leaderReachable = reachable;
    }

    private void FollowNavTo(System.Numerics.Vector3 target, DateTime now)
    {
        if (!_nav.IsAvailable)
        {
            _followFleetStatus += $" — {_nav.ProviderName} unavailable";
            return;
        }

        var running = _nav.IsPathRunning;

        // Re-aim on DRIFT, not only when the previous path ended. The old condition assumed every
        // path eventually finishes; one that never does — blocked, partial, or aimed at a spot the
        // leader left long ago — pinned the follower in place while the decision layer above kept
        // reporting a healthy follow. That is the "just stops following and the distance grows"
        // case, and no amount of leash or follow-distance tuning could reach it.
        var drifted = _lastFollowNavTarget == null
                      || System.Numerics.Vector3.Distance(_lastFollowNavTarget.Value, target) > NavRetargetYalms;

        if ((!_followNavIssued || !running || drifted) && now - _lastFollowNavUtc > TimeSpan.FromSeconds(0.5))
        {
            // In a deep dungeon with traps revealed, the route is planned and checked first — kept off
            // the traps where there is a way round, said plainly where there is not (TrapAwareFollow).
            var me = _objectTable.LocalPlayer?.Position;
            var step = me is { } from && _trapFollow != null
                ? _trapFollow.Issue(from, target, _config.FollowDistance, now)
                : TrapFollowStep.NotNeeded;
            if (step == TrapFollowStep.Planning)
            {
                _followFleetStatus += $" — {_trapFollow!.Note}";
                return;
            }

            if (step == TrapFollowStep.Moving || _nav.MoveCloseTo(target, _config.FollowDistance))
            {
                _followNavIssued = true;
                _lastFollowNavTarget = target;
                _lastFollowNavUtc = now;
            }
            else
            {
                // vnav declined outright — worth saying, since the decision layer has no idea and
                // the line would otherwise read as a perfectly healthy follow.
                _followFleetStatus += " — vnav refused the path";
                return;
            }
        }

        // The nav half of the story. Without it a stalled follower and a walking one print the
        // same line, which is how this stayed invisible.
        _followFleetStatus += running ? " [path running]" : " [path idle]";
        if (_trapFollow is { Note.Length: > 0 } trapFollow)
            _followFleetStatus += $" — traps: {trapFollow.Note}";
    }

    private void StopFollowNavIfOurs()
    {
        if (!_followNavIssued)
            return;

        _followNavIssued = false;
        _lastFollowNavTarget = null;
        if (_nav.IsPathRunning)
            _nav.Stop();
    }

    private Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter? FindPlayerByName(string characterName)
    {
        if (string.IsNullOrEmpty(characterName))
            return null;

        foreach (var obj in _objectTable)
        {
            if (obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter pc
                && pc.Name.TextValue.Equals(characterName, StringComparison.OrdinalIgnoreCase))
                return pc;
        }

        return null;
    }

    // --- Fleet Follow: sender side (publish commands over the LAN relay) ---

    /// <summary>Tell a toon to follow the local character.</summary>
    private void CommandFollow(string targetName)
    {
        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (me.Length == 0 || targetName.Length == 0 || targetName.Equals(me, StringComparison.OrdinalIgnoreCase))
            return;
        _relay.Publish(RelayClient.FollowChannel, FollowRelay.Serialize(me, targetName, FollowRelay.ActStart));
        _log.Debug("Follow command → {0} follow me", targetName);
    }

    /// <summary>Tell every online LAN toon (except us) to follow the local character.</summary>
    private void CommandFollowAll()
    {
        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (me.Length == 0)
            return;
        foreach (var toon in _daedalusIpc.GetLanPartyMembers())
        {
            if (toon.IsOnline && !toon.CharacterName.Equals(me, StringComparison.OrdinalIgnoreCase))
                _relay.Publish(RelayClient.FollowChannel, FollowRelay.Serialize(me, toon.CharacterName, FollowRelay.ActStart));
        }
    }

    /// <summary>
    /// Stop a toon following. Targeting OURSELVES must be handled locally: the relay never
    /// delivers a frame back to its publisher, so a stop addressed to this box would simply
    /// vanish and the follow would carry on (that is exactly what the per-toon Stop button did).
    /// It also has to work with Daedalus absent, where Publish is a silent no-op.
    /// </summary>
    private void CommandStopFollow(string targetName)
    {
        if (targetName.Length == 0)
            return;

        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (me.Length > 0 && targetName.Equals(me, StringComparison.OrdinalIgnoreCase))
        {
            StopLocalFollow();
            return;
        }

        _relay.Publish(RelayClient.FollowChannel, FollowRelay.Serialize(string.Empty, targetName, FollowRelay.ActStop));
    }

    /// <summary>Stop every online LAN toon, and stop the local follower too.</summary>
    private void CommandStopFollowAll()
    {
        foreach (var toon in _daedalusIpc.GetLanPartyMembers())
        {
            if (toon.IsOnline)
                _relay.Publish(RelayClient.FollowChannel, FollowRelay.Serialize(string.Empty, toon.CharacterName, FollowRelay.ActStop));
        }
        StopLocalFollow();
    }

    /// <summary>Start/stop the LOCAL follower directly (relay receive + /charon follow command).</summary>
    private void StartLocalFollow(string leaderName)
    {
        ClearAnnouncedPortal(); // a new leader's session must not inherit the old one's portal
        _portalAttempts = 0;
        _followManager.StartFollowing(leaderName);
        _config.FollowLeaderName = _followManager.LeaderName;
        SaveConfig();
        PublishFollowState();
    }

    private void StopLocalFollow()
    {
        ClearAnnouncedPortal();
        _followManager.Stop();
        _config.FollowLeaderName = string.Empty;
        SaveConfig();
        StopFollowNavIfOurs();
        PublishFollowState();
    }

    /// <summary>
    /// Tell the fleet who this toon is following. Sent on every change and on a slow refresh, so a
    /// box that loaded later still fills in — and so the display can expire anything it stops
    /// hearing about rather than showing a stale leader forever.
    /// </summary>
    private void PublishFollowState()
    {
        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (me.Length == 0)
            return;

        _lastFollowStateBroadcastUtc = DateTime.UtcNow;
        _relay.Publish(RelayClient.FollowChannel,
            FollowRelay.Serialize(_followManager.LeaderName, me, FollowRelay.ActState));
    }

    private void UpdateFollowStateBroadcast(DateTime now)
    {
        if (now - _lastFollowStateBroadcastUtc >= FollowStateInterval)
            PublishFollowState();
    }

    /// <summary>
    /// Who a fleet toon is following, for the LAN party table. Empty when it follows nobody; null
    /// when that box has not reported recently enough to trust.
    /// </summary>
    private string? GetReportedFollowLeader(string characterName)
    {
        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (characterName.Equals(me, StringComparison.OrdinalIgnoreCase))
            return _followManager.LeaderName; // our own state is authoritative and immediate

        if (!_followStates.TryGetValue(characterName, out var state))
            return null;

        return DateTime.UtcNow - state.SeenUtc > FollowStateStale ? null : state.Leader;
    }

    private void UpdatePillionSession(DateTime now)
    {
        var snapshot = _cachedLocalMount;

        if (snapshot == null || snapshot.PassengerSeats < 1)
        {
            if (_pillionManager.SessionActive)
            {
                _pillionManager.OnDismounted();
                _previousOccupants = Array.Empty<uint>();
                _notifiedMountFull = false;
            }
            return;
        }

        if (!_pillionManager.SessionActive)
        {
            _pillionManager.SetCandidates(BuildCandidates());
            _pillionManager.OnMounted(snapshot.MountId, snapshot.PassengerSeats, now);
            _notifiedMountFull = false;
            _previousOccupants = new uint[snapshot.SeatOccupantEntityIds.Length];
            _lastCandidateRefreshUtc = now;
        }
        else if (now - _lastCandidateRefreshUtc > TimeSpan.FromSeconds(2))
        {
            // Roster/whitelist can change mid-session (toon logs in, entry added).
            _pillionManager.SetCandidates(BuildCandidates());
            _lastCandidateRefreshUtc = now;
        }

        DiffSeatOccupancy(snapshot.SeatOccupantEntityIds);
        NotifyIfMountFull();
    }

    /// <summary>
    /// Tell the driver when the mount is full. Fires ONCE per mount-up on the owner's box only —
    /// they are the one who needs to know the fleet is aboard, and a repeating toast would be worse
    /// than none. Reset on dismount and on the next mount-up.
    /// </summary>
    private void NotifyIfMountFull()
    {
        if (_notifiedMountFull || !_config.PillionFullNotify)
            return;

        var seats = _pillionManager.PassengerSeats;
        if (seats < 1 || _pillionManager.SeatsFilled < seats)
            return;

        _notifiedMountFull = true;
        try
        {
            _notifications.AddNotification(new Dalamud.Interface.ImGuiNotification.Notification
            {
                Title = "Mount full",
                Content = $"All {seats} passenger seats are taken — ready to ride.",
                Type = Dalamud.Interface.ImGuiNotification.NotificationType.Success,
            });
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Mount-full notification failed");
        }

        _log.Info("Pillion: all {0} seats filled", seats);
    }

    /// <summary>Turn occupancy changes into seat events for the manager (index 0 = passenger seat 1).</summary>
    private void DiffSeatOccupancy(uint[] current)
    {
        if (_previousOccupants.Length != current.Length)
            _previousOccupants = new uint[current.Length];

        for (var i = 0; i < current.Length; i++)
        {
            var seatIndex = i + 1;
            var previous = _previousOccupants[i];
            var occupant = current[i];
            if (occupant == previous)
                continue;

            if (occupant != 0)
                _pillionManager.OnSeatOccupied(seatIndex, ResolveCharacterName(occupant));
            else
                _pillionManager.OnSeatVacated(seatIndex);
        }

        _previousOccupants = current;

        // Name-resolution retry: the object table sometimes can't resolve the rider on the exact
        // frame they board. A filled seat with no name means the manager doesn't know WHO is
        // seated (so it can't release their pending invite elsewhere) — keep retrying until the
        // lookup succeeds. OnSeatOccupied is idempotent for the same seat.
        foreach (var seat in _pillionManager.Seats)
        {
            if (seat.Status != SeatStatus.Filled || seat.AssignedName.Length > 0)
                continue;

            var index = seat.Index - 1;
            if (index < 0 || index >= current.Length || current[index] == 0)
                continue;

            var name = ResolveCharacterName(current[index]);
            if (name.Length > 0)
                _pillionManager.OnSeatOccupied(seat.Index, name);
        }
    }

    /// <summary>Live raw seat view for the debug section — reads the tick-cached snapshot, never rescans.</summary>
    private IReadOnlyList<(int Seat, uint EntityId, string Name)> ReadRawSeatOccupancy()
    {
        var snapshot = _cachedLocalMount;
        if (snapshot == null)
            return Array.Empty<(int, uint, string)>();

        var rows = new (int, uint, string)[snapshot.SeatOccupantEntityIds.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            var id = snapshot.SeatOccupantEntityIds[i];
            rows[i] = (i + 1, id, id == 0 ? string.Empty : ResolveCharacterName(id));
        }

        return rows;
    }

    /// <summary>
    /// Passenger side: when a trusted owner nearby is on a multi-seat mount and we are unmounted,
    /// deterministically pick our seat (same computation on every client — see
    /// <see cref="PassengerSeatPicker"/>) and board via /ridepillion. No cross-client messaging:
    /// every passenger box observes the same owner, roster, and occupancy, so assignments don't
    /// collide. Boarding is staggered by seat number to keep occupancy views consistent.
    /// </summary>
    private void UpdatePassengerBoarding(DateTime now)
    {
        if (!_config.AutoPillionEnabled || _pillionManager.SessionActive)
        {
            ResetBoarding(_config.AutoPillionEnabled ? "owner session active" : "disabled");
            return;
        }

        var local = _objectTable.LocalPlayer;
        if (local == null)
        {
            ResetBoarding("no local player");
            return;
        }

        // Already mounted (as owner) or already riding — nothing to do.
        if (_mountReader.IsLocalRidingPillion())
        {
            ResetBoarding("riding pillion");
            return;
        }

        if (_cachedLocalMount != null)
        {
            ResetBoarding("mounted (own mount)");
            return;
        }

        var localName = local.Name.TextValue;
        var trusted = BuildTrustedNames(localName);
        if (trusted.Count == 0)
        {
            ResetBoarding("no trusted characters (LAN roster empty?)");
            return;
        }

        // Find the nearest trusted owner on a multi-seat mount.
        Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter? owner = null;
        MountSnapshot? mount = null;
        foreach (var obj in _objectTable)
        {
            if (obj is not Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter pc
                || pc.EntityId == local.EntityId
                || System.Numerics.Vector3.Distance(local.Position, pc.Position) > 30f
                || !trusted.Contains(pc.Name.TextValue))
                continue;

            // Riders carry the mount id too — only the actual owner (mounted, NOT riding
            // pillion) can be boarded. Without this, once several riders are aboard the scan
            // could return a rider and RidePillion on a rider is a silent no-op.
            if (_mountReader.IsRidingPillion(pc))
                continue;

            var snapshot = _mountReader.ReadMountOf(pc);
            if (snapshot == null || snapshot.PassengerSeats < 1)
                continue;

            owner = pc;
            mount = snapshot;
            break;
        }

        if (owner == null || mount == null)
        {
            ResetBoarding("no trusted multi-seat owner nearby");
            return;
        }

        // Pillion riding only works within a party — hold until the owner is in ours.
        // The session stays alive so boarding starts as soon as the party invite lands.
        if (!IsInMyParty(owner.Name.TextValue))
        {
            _boardingStatus = $"owner {owner.Name.TextValue} not in our party — waiting for group";
            return;
        }

        // New boarding session per owner mount-up.
        if (_boardingOwnerEntityId != owner.EntityId)
        {
            _boardingOwnerEntityId = owner.EntityId;
            _boardingDetectedUtc = now;
            _boardingAttempts = 0;
            _lastBoardingAttemptUtc = DateTime.MinValue;
            _log.Debug("Trusted owner {0} mounted a {1}-seat mount — planning to board",
                owner.Name.TextValue, mount.PassengerSeats + 1);
        }

        // Candidates = trusted toons ACTUALLY PRESENT at the mount and able to board right now.
        // Roster members who are absent, mounted elsewhere, or already riding must not consume
        // seat ranks — every passenger client sees the same nearby set, so this stays deterministic.
        var ownerName = owner.Name.TextValue;
        var presentCandidates = CollectBoardableCandidates(trusted, ownerName, owner.Position);

        var occupied = new bool[mount.SeatOccupantEntityIds.Length];
        for (var i = 0; i < occupied.Length; i++)
            occupied[i] = mount.SeatOccupantEntityIds[i] != 0;

        // Observation-based pick, then an owner command (LAN relay) overrides it while fresh.
        var pickerSeat = PassengerSeatPicker.PickSeat(localName, presentCandidates, occupied);
        var seat = SeatCommandResolver.Resolve(_seatCommand, ownerName, now, occupied, pickerSeat);
        if (seat == null)
        {
            // Not a candidate / no free seat left — stay put but keep the session.
            _boardingStatus = $"owner {ownerName} — no seat for us";
            return;
        }

        // The computed seat legitimately shifts as other riders board — a fresh target
        // deserves a fresh attempt budget, otherwise late boarders give up on stale failures.
        if (seat.Value != _lastAttemptedSeat)
        {
            _lastAttemptedSeat = seat.Value;
            _boardingAttempts = 0;
        }

        if (_boardingAttempts >= MaxBoardingAttempts)
        {
            _boardingStatus = $"owner {ownerName} — gave up after {MaxBoardingAttempts} attempts (seat {seat.Value})";
            return;
        }

        // Stagger by seat number so earlier seats board first and later clients see fresh occupancy.
        var boardAt = _boardingDetectedUtc
                      + TimeSpan.FromSeconds(_config.PillionDelay)
                      + TimeSpan.FromSeconds((seat.Value - 1) * 0.5);
        if (now < boardAt)
        {
            _boardingStatus = $"owner {ownerName} — boarding seat {seat.Value} in {(boardAt - now).TotalSeconds:F1}s";
            return;
        }

        // Too far to board — walk to the mount first (vnavmesh; skipped when unavailable).
        var distance = HorizontalDistance(local.Position, owner.Position);
        if (distance > BoardingRangeYalms)
        {
            NavToOwner(owner.Position, distance, ownerName, now);
            return;
        }

        StopNavIfOurs();

        if (now - _lastBoardingAttemptUtc < BoardingRetryInterval)
            return;

        _boardingAttempts++;
        _lastBoardingAttemptUtc = now;
        var sent = PillionRideHelper.TryRidePillion(owner, seat.Value);
        _boardingStatus = sent
            ? $"called RidePillion({ownerName}, seat {seat.Value}) (attempt {_boardingAttempts})"
            : $"RidePillion call FAILED (attempt {_boardingAttempts})";
        _log.Info("Passenger boarding: {0}", _boardingStatus);
    }

    /// <summary>
    /// Trusted toons standing near the mount who can board right now (not the owner, not riding,
    /// not on their own mount). This is the seat-ranking population for <see cref="PassengerSeatPicker"/>.
    /// </summary>
    private List<string> CollectBoardableCandidates(HashSet<string> trusted, string ownerName, System.Numerics.Vector3 ownerPosition)
    {
        var present = new List<string>();
        foreach (var obj in _objectTable)
        {
            if (obj is not Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter pc)
                continue;

            // Cheap geometric/state filters first — name resolution (SeString parse) last.
            if (System.Numerics.Vector3.Distance(ownerPosition, pc.Position) > 30f
                || !_mountReader.CanBoard(pc))
                continue;

            var name = pc.Name.TextValue;
            if (name.Length == 0
                || name.Equals(ownerName, StringComparison.OrdinalIgnoreCase)
                || !trusted.Contains(name)
                || !IsInMyParty(name)) // only party members can ride pillion
                continue;

            present.Add(name);
        }

        return present;
    }

    /// <summary>
    /// Duty-pop gate: commence only when we're in a real party and every other member is a
    /// trusted LAN toon (our fleet queueing together). A matched/roulette pop arrives while
    /// solo, and any stranger in the party vetoes it — both are left for the player.
    /// </summary>
    private bool ShouldAutoCommenceDuty()
    {
        try
        {
            var localName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
            var trusted = BuildTrustedNames(localName);

            var members = new List<string>();
            foreach (var member in _partyList)
                members.Add(member.Name.TextValue);

            return DutyAcceptPolicy.ShouldAutoCommence(
                _config.AutoCommenceDutyEnabled, members, localName, trusted.Contains);
        }
        catch
        {
            return false; // unreadable party — never auto-commence on a guess
        }
    }

    /// <summary>
    /// Local toon is dead with a raise incoming — status 148, the same raise-pending marker Heal
    /// Watch uses to avoid double-raising. This is the gate for accepting the revival prompt.
    /// </summary>
    private bool IsRaisePendingOnLocal()
    {
        try
        {
            var local = _objectTable.LocalPlayer;
            if (local == null || !local.IsDead)
                return false;

            foreach (var status in local.StatusList)
            {
                if (status.StatusId == RaisePendingStatusId)
                    return true;
            }
        }
        catch
        {
            // status list unreadable mid-transition — never guess
        }

        return false;
    }

    /// <summary>"Raise" pending status — a raise has landed and the prompt is (or is about to be) up.</summary>
    private const uint RaisePendingStatusId = 148;

    /// <summary>
    /// Account type, for the Debug line. Free trial can't trade, use the market board, or join a
    /// Free Company — which changes what loot is worth rolling on (an already-learned tradeable
    /// collectible is gil to a paid toon and dead weight to a trial one) and means the FC chest and
    /// trade mirror can never work on those boxes.
    ///
    /// Read live from ConditionFlag.OnFreeTrial rather than configured per box: game state can't
    /// drift out of sync, and there is nothing to set on eight clients.
    /// </summary>
    private string DescribeAccount()
    {
        try
        {
            return _condition[ConditionFlag.OnFreeTrial]
                ? "FREE TRIAL — no trading, market board, or FC"
                : "full account";
        }
        catch
        {
            return "unknown (condition flag unreadable)";
        }
    }

    /// <summary>
    /// True when anyone in the party is NOT a fleet toon. Loot rolling downgrades Need to Greed in
    /// that case — eight bots hitting Need on a stranger's drop is how you get reported.
    /// </summary>
    private bool HasNonFleetPartyMembers()
    {
        try
        {
            var localName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
            var trusted = BuildTrustedNames(localName);

            foreach (var member in _partyList)
            {
                var name = member.Name.TextValue;
                if (name.Length > 0
                    && !name.Equals(localName, StringComparison.OrdinalIgnoreCase)
                    && !trusted.Contains(name))
                    return true;
            }
        }
        catch
        {
            return true; // unreadable party — assume strangers and stay polite
        }

        return false;
    }

    /// <summary>Before party invites go out: Auto Busy lifts Busy where it would refuse them (see AutoBusyService).</summary>
    /// <summary>Which stat weights the gear equipper is using for this job (Debug line).</summary>
    private static string GearScoringText(JobFamily? family) => family switch
    {
        JobFamily.Crafter => "crafter (CP > Craftsmanship > Control)",
        JobFamily.Gatherer => "gatherer (Gathering, GP > Perception)",
        JobFamily.Combat => "combat",
        _ => "not read yet",
    };

    private TimeSpan PrepareInvites(IReadOnlyList<string> names) => _autoBusy.PrepareInvites(names);

    /// <summary>Trust gate shared by the trade mirror: LAN roster (+ manual whitelist per config).</summary>
    private bool IsTrustedToon(string characterName)
    {
        if (characterName.Length == 0)
            return false;

        var localName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        return BuildTrustedNames(localName).Contains(characterName)
               && !characterName.Equals(localName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the named character is in our current party (pillion requires a group).</summary>
    /// <summary>Party member names, empty when unreadable mid-transition.</summary>
    private IReadOnlyList<string> PartyMemberNames()
    {
        var names = new List<string>();
        try
        {
            foreach (var member in _partyList)
            {
                var name = member.Name.TextValue;
                if (name.Length > 0)
                    names.Add(name);
            }
        }
        catch
        {
            names.Clear();
        }

        return names;
    }

    private bool IsInMyParty(string characterName)
    {
        try
        {
            foreach (var member in _partyList)
            {
                if (member.Name.TextValue.Equals(characterName, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch
        {
            // party list unreadable mid-transition — treat as not in party
        }

        return false;
    }

    /// <summary>Trusted toon names for pillion: LAN roster, plus manual whitelist unless LanMembersOnly.</summary>
    private HashSet<string> BuildTrustedNames(string localName)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var toon in _daedalusIpc.GetLanPartyMembers())
        {
            if (toon.CharacterName.Length > 0)
                names.Add(toon.CharacterName);
        }

        if (!_config.LanMembersOnly)
        {
            foreach (var entry in _whitelist.Entries)
            {
                if (entry.Enabled && entry.CharacterName.Length > 0)
                    names.Add(entry.CharacterName);
            }
        }

        // The local toon must rank itself among the candidates.
        if (localName.Length > 0 && names.Count > 0)
            names.Add(localName);

        return names;
    }

    /// <summary>Walk toward the owner via vnavmesh, re-issuing if the path stopped or the mount moved.</summary>
    private void NavToOwner(System.Numerics.Vector3 ownerPosition, float distance, string ownerName, DateTime now)
    {
        if (!_nav.IsAvailable)
        {
            _boardingStatus = $"owner {ownerName} — too far to board ({distance:F1}y) and {_nav.ProviderName} unavailable";
            return;
        }

        // Re-issue only when nothing is running (path finished/failed or mount moved) — throttled.
        if ((!_navIssuedByUs || !_nav.IsPathRunning) && now - _lastNavIssueUtc > TimeSpan.FromSeconds(1.5))
        {
            if (_nav.MoveCloseTo(ownerPosition, BoardingRangeYalms - 1.5f))
            {
                _navIssuedByUs = true;
                _lastNavIssueUtc = now;
            }
        }

        _boardingStatus = $"owner {ownerName} — walking to mount ({distance:F1}y)";
    }

    /// <summary>XZ-plane distance — the owner sits meters above ground on tall mounts.</summary>
    private static float HorizontalDistance(System.Numerics.Vector3 a, System.Numerics.Vector3 b)
    {
        var dx = a.X - b.X;
        var dz = a.Z - b.Z;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private void StopNavIfOurs()
    {
        if (!_navIssuedByUs)
            return;

        _navIssuedByUs = false;
        if (_nav.IsPathRunning)
            _nav.Stop();
    }

    private void ResetBoarding(string status)
    {
        _boardingOwnerEntityId = 0;
        _boardingAttempts = 0;
        _lastAttemptedSeat = 0;
        _seatCommand = null;
        _boardingStatus = status;
        StopNavIfOurs();
    }

    private string ResolveCharacterName(uint entityId)
    {
        try
        {
            return _objectTable.SearchByEntityId(entityId)?.Name.TextValue ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// LAN roster toons (in LAN-window order) first, then enabled manual whitelist entries —
    /// restricted to toons actually standing near us and able to board right now. Inviting
    /// absent or mounted toons just burns seats into Declined.
    /// </summary>
    private IEnumerable<PillionCandidate> BuildCandidates()
    {
        var local = _objectTable.LocalPlayer;
        if (local == null)
            return Array.Empty<PillionCandidate>();

        var localName = local.Name.TextValue;
        var trusted = BuildTrustedNames(localName);
        var present = new HashSet<string>(
            CollectBoardableCandidates(trusted, localName, local.Position),
            StringComparer.OrdinalIgnoreCase);

        var lan = _daedalusIpc.GetLanPartyMembers()
            .Where(t => t.IsOnline && present.Contains(t.CharacterName))
            .Select((t, i) => new PillionCandidate(t.CharacterName, t.World, IsLanMember: true, LanOrder: i));

        var manual = _whitelist.Entries
            .Where(e => e.Enabled && present.Contains(e.CharacterName))
            .Select(e => new PillionCandidate(e.CharacterName, e.World, IsLanMember: false, LanOrder: 0));

        return lan.Concat(manual);
    }

    /// <summary>
    /// Invite transport: publish the assignment on the LAN relay so the passenger's Charon
    /// enters commanded mode, and mirror it onto the roster view for the UI. No-op transport
    /// when Daedalus/LAN is absent — passengers then self-board by observation as before.
    /// </summary>
    private void SendPillionInvite(PillionInvite invite)
    {
        var ownerName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (ownerName.Length == 0)
            return;

        _relay.Publish(RelayClient.PillionChannel,
            PillionRelay.Serialize(ownerName, invite.CharacterName, invite.SeatIndex));

        var toon = _daedalusIpc.GetLanPartyMembers()
            .FirstOrDefault(t => t.CharacterName.Equals(invite.CharacterName, StringComparison.OrdinalIgnoreCase));
        if (toon != null)
            toon.SeatAssignment = invite.SeatIndex;
    }

    /// <summary>Relay dispatch — framework thread (PluginRelayIpc guarantees it).</summary>
    private void OnRelayMessage(string channel, string json)
    {
        if (channel == RelayClient.PillionChannel)
            OnPillionAssignmentReceived(json);
        else if (channel == RelayClient.FollowChannel)
            OnFollowCommandReceived(json);
        else if (channel == RelayClient.FleetChannel)
            OnFleetCommandReceived(json);
        else if (channel == RelayClient.ItemsChannel)
            _fleetItems.OnRelayMessage(channel, json);
        else if (channel == RelayClient.SpotsChannel)
            _palaceSpots.OnRelayMessage(json);
        else if (channel == RelayClient.VariantChannel)
            _variant.OnRelayMessage(json, DateTime.UtcNow);
        else if (channel == RelayClient.AetherpoolChannel)
            _aetherpool.OnRelayMessage(json, DateTime.UtcNow);
        else if (channel == RelayClient.BusyChannel)
            _autoBusy.OnRelayMessage(json, DateTime.UtcNow);
        else if (channel == RelayClient.CampChannel)
            _camp.OnRelayMessage(json, DateTime.UtcNow);
    }

    /// <summary>Fleet channel dispatch: leader designation, or a fleet-wide command.</summary>
    private void OnFleetCommandReceived(string json)
    {
        var message = FleetRelay.Parse(json);
        if (message == null)
            return;

        switch (message.Act)
        {
            case FleetRelay.ActSetLeader:
                OnFleetLeaderDesignated(message);
                break;
            case FleetRelay.ActLeaveDuty:
                OnFleetLeaveDuty(message);
                break;
        }
    }

    /// <summary>
    /// Another box designated the fleet leader. Adopting it here is what saves setting the same
    /// name by hand on every client — trust-gated so an unknown frame can't repoint the fleet.
    /// </summary>
    private void OnFleetLeaderDesignated(FleetMessage message)
    {
        var localName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        var decision = FleetLeaderPolicy.Evaluate(
            message.From, message.Leader, localName, _config.FleetLeaderName, IsTrustedToon);

        _dutyExitStatus = decision.Reason;
        if (!decision.Accept)
        {
            _log.Debug("Fleet leader designation: {0}", decision.Reason);
            return;
        }

        _config.FleetLeaderName = message.Leader;
        SaveConfig();
        _log.Info("Fleet leader set to {0} (broadcast by {1})", message.Leader, message.From);
    }

    /// <summary>
    /// The fleet leader told everyone to leave the duty. Gated by <see cref="DutyExitPolicy"/>:
    /// the issuer must be OUR configured fleet leader and the party must be all-fleet, so a stray
    /// broadcast cannot empty a duty and a matched party is never walked out on.
    /// </summary>
    private void OnFleetLeaveDuty(FleetMessage message)
    {
        var localName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        var members = new List<string>();
        try
        {
            foreach (var member in _partyList)
                members.Add(member.Name.TextValue);
        }
        catch
        {
            // party list unreadable mid-transition — the policy sees an empty party and allows it
        }

        var decision = DutyExitPolicy.Evaluate(
            _config.FleetLeaveDutyEnabled,
            _condition[ConditionFlag.BoundByDuty],
            message.Leader,
            _config.FleetLeaderName,
            localName,
            members,
            IsTrustedToon);

        _dutyExitStatus = decision.Reason;
        if (!decision.Leave)
        {
            _log.Debug("Fleet leave-duty ignored: {0}", decision.Reason);
            return;
        }

        // Stagger so eight clients don't all call it on the same server tick.
        _pendingDutyLeaveUtc = DateTime.UtcNow + TimeSpan.FromSeconds(0.3 + _followJitter.NextDouble() * 1.2);
        _log.Info("Fleet leave-duty from {0} — leaving shortly", message.Leader);
    }

    /// <summary>
    /// Designate the fleet leader here AND push it to every other box, so the name only has to be
    /// chosen once. Applied locally first — the relay never delivers our own frame back to us.
    /// </summary>
    private void CommandSetFleetLeader(string leaderName)
    {
        _config.FleetLeaderName = leaderName;
        SaveConfig();

        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (me.Length == 0 || leaderName.Length == 0)
            return; // clearing is local-only: nothing to broadcast

        _relay.Publish(RelayClient.FleetChannel,
            FleetRelay.Serialize(me, FleetRelay.ActSetLeader, leaderName));
        _dutyExitStatus = $"fleet leader set to {leaderName} (broadcast)";
        _log.Info("Fleet leader broadcast: {0}", leaderName);
    }

    /// <summary>Fleet leader side: broadcast the command, and leave locally (the relay never self-delivers).</summary>
    private void CommandFleetLeaveDuty()
    {
        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (me.Length == 0)
            return;

        _relay.Publish(RelayClient.FleetChannel,
            FleetRelay.Serialize(me, FleetRelay.ActLeaveDuty, me));

        // Our own frame never comes back to us — leave here, exactly like the per-toon Stop fix.
        if (_condition[ConditionFlag.BoundByDuty])
        {
            var ok = DutyLeaveHelper.TryLeaveDuty(_log);
            _dutyExitStatus = ok ? "leaving duty (issued by us)" : "leave-duty call FAILED";
        }
        else
        {
            _dutyExitStatus = "broadcast sent (we are not in a duty)";
        }

        _log.Info("Fleet leave-duty broadcast: {0}", _dutyExitStatus);
    }

    /// <summary>
    /// Hand party leadership back to the fleet leader. Runs on whichever box currently HOLDS
    /// leadership, because only the leader can promote — a disconnect parks it on a bot and it never
    /// comes back on its own.
    /// </summary>
    private void UpdateLeaderPromotion(DateTime now)
    {
        if (now - _lastPromoteCheckUtc < PromoteCheckInterval)
            return;
        _lastPromoteCheckUtc = now;

        var localName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        var decision = PartyLeaderPolicy.Evaluate(
            _config.FleetAutoPromoteLeader,
            IsLocalPartyLeader(localName),
            _config.FleetLeaderName,
            localName,
            ReadPartyMembers(),
            IsFleetToonOnline);

        if (!decision.Promote)
        {
            _promoteStatus = decision.Reason;
            _promoteAttempts = 0; // conditions changed — a later attempt starts fresh
            return;
        }

        // Re-picking the fleet leader is an explicit "try again" — otherwise the cap below would
        // stick and nothing, including the diagnostics, would ever run again.
        if (!_config.FleetLeaderName.Equals(_promoteLeaderSeen, StringComparison.OrdinalIgnoreCase))
        {
            _promoteLeaderSeen = _config.FleetLeaderName;
            _promoteAttempts = 0;
        }

        // A promote that keeps failing writes a red error line to chat every time, so it is capped
        // rather than retried forever. Success is self-limiting: we stop being party leader, and the
        // policy then reports "not party leader" instead.
        if (_promoteAttempts >= MaxPromoteAttempts)
        {
            // Capped, but NOT permanently — a give-up that never expires is a dead end: no further
            // attempts, no further logging, and no way to diagnose without reloading the plugin.
            if (now - _lastPromoteAttemptUtc >= PromoteGiveUpCooldown)
            {
                _promoteAttempts = 0;
                _log.Info("Fleet leadership: cooldown elapsed — trying to promote {0} again",
                    _config.FleetLeaderName);
            }
            else
            {
                var wait = PromoteGiveUpCooldown - (now - _lastPromoteAttemptUtc);
                _promoteStatus = $"paused after {MaxPromoteAttempts} attempts — retrying in {wait.TotalMinutes:F0}m "
                                 + $"({_config.FleetLeaderName} would not promote)";
                return;
            }
        }

        if (now - _lastPromoteAttemptUtc < PromoteRetryInterval)
        {
            _promoteStatus = $"{decision.Reason} (waiting on attempt {_promoteAttempts})";
            return;
        }

        _lastPromoteAttemptUtc = now;
        _promoteAttempts++;
        AttemptPromote(now, $"attempt {_promoteAttempts}");
    }

    /// <summary>
    /// Target the fleet leader and fire /leader. Shared by the automatic pass and the Test button;
    /// logs every step, because the target IS the command's argument and a silent failure there is
    /// indistinguishable from a bad command.
    /// </summary>
    private void AttemptPromote(DateTime now, string label)
    {
        // Address by TARGET, not party slot: Dalamud's party index does not match the game's
        // <1>-<8> numbering (the leader at in-game slot 2 came back as index 0).
        var leaderObject = FindPlayerByName(_config.FleetLeaderName);
        if (leaderObject == null)
        {
            _promoteStatus = $"waiting — {_config.FleetLeaderName} not loaded nearby (cannot target)";
            _log.Debug("Fleet leadership: {0} — object table has {1} player(s)",
                _promoteStatus, CountLoadedPlayers());
            return;
        }

        LogPartyTable();

        var sent = PartyLeaderHelper.TryPromote(leaderObject, _targetManager, _log, out var previous);
        if (sent)
        {
            // /leader resolves against the target AT EXECUTION, so restoring too early would promote
            // whatever we put back instead. The command runs within a frame or two; wait well past
            // that rather than racing it.
            _targetToRestore = previous;
            _restoreTargetAtUtc = now + TimeSpan.FromSeconds(3);
        }

        _promoteStatus = sent
            ? $"targeted {_config.FleetLeaderName} and sent /leader ({label})"
            : $"promote FAILED for {_config.FleetLeaderName} — target would not stick ({label})";
        _log.Info("Fleet leadership: {0}", _promoteStatus);
    }

    /// <summary>
    /// Dump the party as Dalamud sees it, so its index order can be compared against the game's own
    /// party-list numbering. That mismatch is what broke the slot-based promote.
    /// </summary>
    private void LogPartyTable()
    {
        try
        {
            var here = _clientState.TerritoryType;
            var leaderIndex = (int)_partyList.PartyLeaderIndex;
            for (var i = 0; i < _partyList.Length; i++)
            {
                var member = _partyList[i];
                if (member == null)
                    continue;

                // Mark the leader from PartyLeaderIndex rather than leaving it to be read off the
                // party list UI — that is the only unambiguous before/after signal for a promote.
                _log.Debug("  party index {0} = {1} · territory {2}{3}{4}",
                    i, member.Name.TextValue, member.Territory.RowId,
                    member.Territory.RowId == here ? " (here)" : "",
                    i == leaderIndex ? "  <<< PARTY LEADER" : "");
            }
        }
        catch (Exception ex)
        {
            _log.Debug(ex, "Party table dump failed");
        }
    }

    /// <summary>Loaded player objects — tells us whether "not found" means out of range or a name mismatch.</summary>
    private int CountLoadedPlayers()
    {
        var count = 0;
        try
        {
            foreach (var obj in _objectTable)
            {
                if (obj is Dalamud.Game.ClientState.Objects.SubKinds.IPlayerCharacter)
                    count++;
            }
        }
        catch
        {
            return -1;
        }

        return count;
    }

    /// <summary>Put the target back after a promote, so we don't leave a bot staring at the leader.</summary>
    private void RestoreTargetIfDue(DateTime now)
    {
        if (_restoreTargetAtUtc == null || now < _restoreTargetAtUtc)
            return;

        _restoreTargetAtUtc = null;
        try
        {
            _targetManager.Target = _targetToRestore;
        }
        catch
        {
            // target gone (died, despawned) — leaving it be is harmless
        }

        _targetToRestore = null;
    }

    /// <summary>True when the named character currently holds party leadership.</summary>
    private bool IsLocalPartyLeader(string localName)
    {
        try
        {
            if (localName.Length == 0 || _partyList.Length == 0)
                return false;

            var leader = _partyList[(int)_partyList.PartyLeaderIndex];
            return leader != null && leader.Name.TextValue.Equals(localName, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false; // party list unreadable — never act on a guess
        }
    }

    /// <summary>
    /// Party members with their 1-based slot (what /leader's &lt;1&gt;…&lt;8&gt; placeholders
    /// address) and whether they are in OUR zone — leadership can't be handed to someone elsewhere,
    /// and the party list shows those members with unknown level and HP.
    /// </summary>
    private List<FleetPartyMember> ReadPartyMembers()
    {
        var members = new List<FleetPartyMember>();
        try
        {
            var here = _clientState.TerritoryType;
            for (var i = 0; i < _partyList.Length; i++)
            {
                var member = _partyList[i];
                if (member == null)
                    continue;

                members.Add(new FleetPartyMember(
                    member.Name.TextValue,
                    i + 1,
                    member.Territory.RowId == here));
            }
        }
        catch
        {
            // unreadable mid-transition — the policy then finds no leader and holds
        }

        return members;
    }

    /// <summary>
    /// LAN-roster liveness. A disconnected toon STAYS in the party, so party membership alone can't
    /// tell us they're back — the roster heartbeat can. Unknown toons count as online (fail-open),
    /// so this still works with Daedalus absent.
    /// </summary>
    private bool IsFleetToonOnline(string characterName)
    {
        try
        {
            var toon = _daedalusIpc.GetLanPartyMembers()
                .FirstOrDefault(t => t.CharacterName.Equals(characterName, StringComparison.OrdinalIgnoreCase));
            return toon?.IsOnline ?? true;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// Sprint whenever out of combat and moving. Availability is left to the game (GetActionStatus),
    /// so cooldown, zone rules and instanced-duty sprint behaviour are all handled without Charon
    /// modelling any of it.
    /// </summary>
    private void UpdateAutoSprint(DateTime now)
    {
        if (now - _lastSprintCheckUtc < SprintCheckInterval)
            return;
        _lastSprintCheckUtc = now;

        var local = _objectTable.LocalPlayer;
        if (local == null)
        {
            _sprintStatus = "no player";
            _lastSprintSamplePos = null;
            return;
        }

        // "Moving" = position changed since the last sample. Simpler and more honest than guessing
        // at movement state flags, and it naturally covers nav-driven and player-driven movement.
        var previous = _lastSprintSamplePos;
        _lastSprintSamplePos = local.Position;
        var moving = previous != null
                     && System.Numerics.Vector3.Distance(previous.Value, local.Position) > SprintMovementEpsilon;

        var decision = SprintPolicy.Evaluate(
            _config.AutoSprintEnabled,
            _condition[ConditionFlag.InCombat],
            _condition[ConditionFlag.Mounted],
            moving,
            SprintHelper.IsReady(),
            local.StatusList.Any(s => s.StatusId == SprintHelper.StellarSprintStatus));

        _sprintStatus = decision.Reason;
        if (decision.Sprint)
            SprintHelper.TrySprint(_log);
    }

    /// <summary>Whether the LOCAL character already spent its Doman weekly budget.</summary>
    private bool HasDonatedThisWeek()
    {
        var id = _jobLevels.LocalContentId;
        return id != 0
               && _config.DomanLastDonationUtc.TryGetValue(id, out var last)
               && Features.Leveling.DonationWeek.HasDonatedThisWeek(last, DateTime.UtcNow);
    }

    /// <summary>Record the local character's weekly budget as spent. Idempotent — the passive
    /// budget-zero observation calls this every snapshot while the window is open.</summary>
    private void RecordDonatedThisWeek()
    {
        var id = _jobLevels.LocalContentId;
        if (id == 0 || HasDonatedThisWeek())
            return;

        _config.DomanLastDonationUtc[id] = DateTime.UtcNow;
        SaveConfig();
        _log.Info("Doman: weekly budget recorded as spent for this character (resets Tuesday 08:00 UTC)");
    }

    /// <summary>The LOCAL character's persisted last-seen enclave numbers (null = never seen).</summary>
    private DomanDonator.EnclaveCache? ReadDomanEnclaveCache()
    {
        var id = _jobLevels.LocalContentId;
        if (id == 0)
            return null;

        if (_config.DomanEnclaveCache.TryGetValue(id, out var c))
            return new DomanDonator.EnclaveCache(c.Allowance, c.Donated, c.RatePercent, c.CapturedUtc);

        // The probe touches the filesystem and this runs per frame — one attempt per character.
        if (_dailyDutyImportTried == id)
            return null;
        _dailyDutyImportTried = id;
        return TryImportDailyDutyDomanCache(id);
    }

    private ulong _dailyDutyImportTried;

    /// <summary>
    /// One-time seed from DailyDuty's per-character cache file, when ours is empty. DailyDuty has
    /// the same visit-once limitation — its chat line comes from this exact file — so a box that
    /// ran DailyDuty already holds the numbers; borrowing them saves an enclave trip per toon.
    /// Imported into our own config (so this never runs twice) and corrected by the first live
    /// read. Best-effort: any parse problem just means "no cache", never an error.
    /// </summary>
    private DomanDonator.EnclaveCache? TryImportDailyDutyDomanCache(ulong id)
    {
        try
        {
            var configRoot = _pluginInterface.ConfigDirectory.Parent;
            if (configRoot == null)
                return null;

            var path = System.IO.Path.Combine(configRoot.FullName, "DailyDuty", id.ToString(), "DomanEnclave.data.json");
            if (!System.IO.File.Exists(path))
                return null;

            var json = Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(path));
            var allowance = json.Value<int?>("WeeklyAllowance") ?? 0;
            if (allowance <= 0)
                return null;

            // Their Reset() zeroes DonatedThisWeek weekly, so the count is current only while
            // their recorded NextReset is still ahead of us; a stale file keeps the allowance
            // (it rarely changes) but drops the donated count.
            var nextReset = json.Value<DateTime?>("NextReset");
            var donated = nextReset != null && nextReset.Value.ToUniversalTime() > DateTime.UtcNow
                ? json.Value<int?>("DonatedThisWeek") ?? 0
                : 0;

            var cache = new DomanDonator.EnclaveCache(allowance, donated, 0, DateTime.UtcNow);
            WriteDomanEnclaveCache(cache);
            _log.Info("Doman: seeded enclave cache from DailyDuty ({0:N0} allowance, {1:N0} donated)",
                allowance, donated);
            return cache;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Persist a live enclave read — the donator only calls this on change.</summary>
    private void WriteDomanEnclaveCache(DomanDonator.EnclaveCache cache)
    {
        var id = _jobLevels.LocalContentId;
        if (id == 0)
            return;

        _config.DomanEnclaveCache[id] = new CharonConfig.DomanEnclaveSnapshot
        {
            Allowance = cache.Allowance,
            Donated = cache.Donated,
            RatePercent = cache.RatePercent,
            CapturedUtc = cache.CapturedUtc,
        };
        SaveConfig();
    }

    /// <summary>Run a scheduled duty exit (checked every frame — cheap).</summary>
    private void UpdateDutyExit(DateTime now)
    {
        if (_pendingDutyLeaveUtc == null || now < _pendingDutyLeaveUtc)
            return;

        _pendingDutyLeaveUtc = null;

        // Re-check the gate: the duty may have ended on its own during the stagger.
        if (!_condition[ConditionFlag.BoundByDuty])
        {
            _dutyExitStatus = "duty already ended";
            return;
        }

        var ok = DutyLeaveHelper.TryLeaveDuty(_log);
        _dutyExitStatus = ok ? "left duty (fleet leader command)" : "leave-duty call FAILED";
        _log.Info("Fleet leave-duty: {0}", _dutyExitStatus);
    }

    /// <summary>Receiver side: a follow command addressed to our character starts/stops following.</summary>
    private void OnFollowCommandReceived(string json)
    {
        var message = FollowRelay.Parse(json);
        if (message == null)
            return;

        // Recorded before the addressed-to-us check below: state frames are ABOUT their sender.
        if (message.Act == FollowRelay.ActState)
        {
            _followStates[message.Target] = (message.Leader, DateTime.UtcNow);
            return;
        }

        // Also about its sender rather than addressed to anyone — only whoever follows them cares.
        if (message.Act == FollowRelay.ActPortal)
        {
            OnLeaderTransitionAnnounced(message);
            return;
        }

        var me = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (me.Length == 0 || !message.Target.Equals(me, StringComparison.OrdinalIgnoreCase))
            return;

        // A state report is not a command — record it and stop. It describes the SENDER.
        if (message.Act == FollowRelay.ActState)
        {
            _followStates[message.Target] = (message.Leader, DateTime.UtcNow);
            return;
        }

        if (message.Act == FollowRelay.ActStop)
        {
            StopLocalFollow();
        }
        else if (!message.Leader.Equals(me, StringComparison.OrdinalIgnoreCase))
        {
            StartLocalFollow(message.Leader);
            _log.Debug("Now following {0} (relay command)", message.Leader);
        }
    }

    /// <summary>
    /// Passenger side: an owner assigned OUR character a seat. Stored as a fresh command —
    /// the boarding pipeline (delay, walk-in, live occupancy re-check) still runs; the
    /// command only overrides WHICH seat is taken (see SeatCommandResolver).
    /// </summary>
    private void OnPillionAssignmentReceived(string json)
    {
        var message = PillionRelay.Parse(json);
        var localName = _objectTable.LocalPlayer?.Name.TextValue ?? string.Empty;
        if (message == null
            || localName.Length == 0
            || !message.MemberName.Equals(localName, StringComparison.OrdinalIgnoreCase)
            || message.OwnerName.Equals(localName, StringComparison.OrdinalIgnoreCase))
            return;

        _seatCommand = new SeatCommand(message.OwnerName, message.SeatIndex,
            DateTime.UtcNow + SeatCommandLifetime);
        _log.Debug("Seat command received: {0}'s mount, seat {1}", message.OwnerName, message.SeatIndex);
    }

    private void AcceptPendingInvite() => _inviteInterop.AcceptCurrent();
}
