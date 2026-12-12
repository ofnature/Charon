using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Charon.Features.AutoAccept;
using Charon.Features.AutoPillion;
using Charon.Features.Eureka;
using Charon.Features.Follow;
using Charon.Features.Gear;
using Charon.Features.GroupManagement;
using Charon.Features.HealWatch;
using Charon.Features.Leveling;
using Charon.Features.Consumables;
using Charon.Features.Loot;
using Charon.Features.GrandCompany;
using Charon.Features.Retainers;
using Charon.Features.Tweaks;
using Charon.Features.Weeklies;
using Charon.Services;
using Charon.Services.Game;
using Charon.Services.Game.CharacterPanel;
using Charon.Windows.Components;

namespace Charon.Windows;

/// <summary>
/// Charon's window in the Argus idiom (see sketches/004-board-teal-selected): a compact identity strip
/// across the top (obol mark, wordmark, status pill, cog), an icon sidebar with category labels and
/// badges, and a content page per section. The landing page is the fleet board — every background
/// feature's status line with a state dot and its reason for being idle, the LAN fleet as a table, and
/// this character's switches next to it. Section pages keep their existing controls.
/// </summary>
public sealed class MainWindow : Window
{
    private enum Section
    {
        Board,
        General,
        AutoPillion,
        HealWatch,
        QuickKill,
        Spawns,
        GroupMgmt,
        FleetLeader,
        Follow,
        FcChest,
        Gear,
        Collect,
        Loot,
        TrustedList,
        GilCapping,
        Consumables,
        Retainers,
        GcDailies,
        Weeklies,
        DomanDonate,
        Tweaks,
        Upkeep,
        DeepDungeon,
        Variant,
        Eureka,
        Debug,
    }

    /// <summary>Sender-side follow command callbacks, wired from the plugin.</summary>
    public sealed record FollowCommands(
        Action<string> Follow,
        Action<string> Stop,
        Action FollowAll,
        Action StopAll);

    /// <summary>
    /// Fleet-leader callbacks. <paramref name="SetLeader"/> designates the leader here AND pushes it
    /// to every other box, so the name is only ever chosen once.
    /// </summary>
    public sealed record FleetCommands(
        Action<string> SetLeader,
        Action LeaveDuty);

    private readonly CharonConfig _config;
    private readonly Action _save;

    /// <summary>The retainer plans and the item catalog, shared with the board and the bell overlay.</summary>
    private readonly RetainerPlanner _retainerPlanner;

    /// <summary>Opens the standalone board — the working surface, from where the decisions are made.</summary>
    private readonly Action _openRetainerBoard;

    /// <summary>The retainer contents store: what each retainer holds, and the two passes that use it.</summary>
    private readonly RetainerContentsReader _retainerContents;

    /// <summary>The Grand Company delivery board (Supply / Provisioning / Expert Delivery).</summary>
    private readonly GcDailiesReader _gcDailies;

    /// <summary>Live state for the TWEAKS toggle: the timer it saw and whether a nudge landed.</summary>
    private readonly AfkGuard _afkGuard;
    private readonly PalaceSpotService _palaceSpots;
    private readonly VariantService _variant;
    private readonly Action _openVariantGuide;

    /// <summary>Minimise to the edge tab (true) or back to the window (false).</summary>
    private readonly Action<bool> _setMinimized;

    /// <summary>Drawing inside the edge tab's pop-out right now, not as the window.</summary>
    private bool _inDock;

    private string _retainerFarmInput = string.Empty;
    private readonly WhitelistService _whitelist;
    private readonly IDaedalusRosterProvider _roster;
    private readonly PillionManager _pillion;
    private readonly GroupInviteManager _inviteManager;
    private readonly HealWatchManager _healWatch;
    private readonly InviteManager _groupInvites;
    private readonly FcChestManager _fcChest;
    private readonly GearManager _gear;
    private readonly FollowManager _followManager;
    private readonly Func<IReadOnlyList<(int Seat, uint EntityId, string Name)>> _rawSeatOccupancy;
    private readonly Func<string> _boardingStatus;
    private readonly Func<string> _followStatus;
    private readonly Func<string> _revivalStatus;
    private readonly Func<string> _healStatus;
    private readonly Func<string> _followFleetStatus;
    private readonly Func<string> _dutyPopStatus;
    private readonly Func<string> _tradeStatus;
    private readonly Func<string> _gearStatus;
    private readonly Func<string> _dutyExitStatus;
    private readonly Func<string> _accountStatus;
    private readonly Func<string> _collectStatus;
    private readonly Func<string> _sprintStatus;
    private readonly Func<string> _navStatus;
    private readonly Func<string> _qolStatus;
    private readonly Func<string> _frameStatus;
    private readonly FrameLimiter _frameLimiter;
    private string _frameImportNote = string.Empty;
    private bool _saveFrameLimit;
    private readonly BotRenderProfile _botRender;
    private readonly PerfRecorder _perf;
    private readonly WindowDockService _windowDock;
    private readonly MoreClients _moreClients;
    private readonly WindowTitleService _windowTitle;
    private readonly PingDtr _pingDtr;
    private readonly FieldInstanceService _fieldInstance;
    private readonly UnattendedHelper _unattended;
    private readonly TeleportLockFixer _teleportLock;
    private readonly AutoBusyService _autoBusy;
    private readonly PluginLogQuieter _logQuiet;
    private readonly UiFadeSuppressor _uiFade;
    private readonly ChatCleaner _chatCleaner;
    private string _logQuietFilter = string.Empty;
    private readonly Action _openDalamudLog;
    private readonly Func<string> _bagSearchStatus;
    private readonly DalamudLogCleaner _logCleaner;
    private readonly TitleMovieGuard _titleMovie;
    private readonly BagTidyService _bagTidy;
    private readonly StrangerTradeRefuser _tradeRefuser;
    private readonly MsqProgressService _msqProgress;
    private readonly CastBarSlidecast _castBar;
    private readonly AutoLoginService _autoLogin;
    private readonly CharacterPanelService _characterPanel;
    private readonly PlayerDrawLimiter _playerRange;
    private readonly Func<string> _eurekaStatus;
    private readonly Func<(uint Territory, IReadOnlySet<ushort>? Live)> _eurekaNow;
    private readonly Func<string> _suiteStatus;
    private int _eurekaZonePick; // 0 = the zone you are in, else 1-4 = Anemos..Hydatos
    private readonly Func<string> _lootStatus;
    private readonly Func<string> _levelingStatus;
    private readonly QuickKillExecutor _quickKill;
    private readonly Func<ulong> _localContentId;
    private readonly Func<bool, string> _handOffToHephaestus;
    private string _handoffResult = string.Empty;
    private readonly SpawnScanner _spawnScanner;
    private readonly GilCapSeller _gilSeller;
    private readonly DomanDonator _doman;
    private readonly WeekliesReader _weeklies;
    private readonly RetainerReader _retainers;
    private readonly VentureRunner _ventureRunner;
    private readonly ConsumableUser _consumables;
    private readonly FleetItemService _fleetItems;
    private readonly RetainerSelector _retainerSelector;
    private readonly Func<bool> _isFreeTrial;
    private readonly LootWatcher _lootWatcher;
    private readonly CollectionScanner _collection;
    private readonly Func<int> _partySize;
    private readonly Func<string, bool> _isInParty;
    private readonly Func<string> _localName;
    private readonly FollowCommands _followCommands;
    private readonly Func<string, string?> _reportedFollowLeader;
    private readonly FleetCommands _fleetCommands;

    private Section _section = Section.General;
    private string _spawnName = string.Empty;
    private string _addName = string.Empty;
    private string _addWorld = string.Empty;
    private bool _addOpen;

    // Underworld-themed aliases for the scramble toggle — assigned first-seen, stable per session.
    // Cosmetic and DRAW-TIME ONLY: logic, logs, and game commands always use real names.
    private static readonly string[] AliasPool =
    [
        "Styx", "Acheron", "Lethe", "Cocytus", "Phlegethon", "Erebus", "Nyx", "Thanatos",
        "Hypnos", "Orpheus", "Eurydice", "Persephone", "Minos", "Aeacus", "Rhadamanthus", "Moros",
    ];

    private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Mock rider rows shown in the Auto Pillion section while no session is live.</summary>
    private static readonly (int Seat, SeatStatus Status, string Name)[] MockRiders =
    [
        (1, SeatStatus.Filled, "Styx"),
        (2, SeatStatus.InvitePending, "Lethe"),
        (3, SeatStatus.Available, ""),
    ];

    public MainWindow(
        CharonConfig config,
        Action save,
        WhitelistService whitelist,
        IDaedalusRosterProvider roster,
        PillionManager pillion,
        GroupInviteManager inviteManager,
        HealWatchManager healWatch,
        InviteManager groupInvites,
        FcChestManager fcChest,
        GearManager gear,
        FollowManager followManager,
        Func<IReadOnlyList<(int Seat, uint EntityId, string Name)>> rawSeatOccupancy,
        Func<string> boardingStatus,
        Func<string> followStatus,
        Func<string> revivalStatus,
        Func<string> healStatus,
        Func<string> followFleetStatus,
        Func<string> dutyPopStatus,
        Func<string> tradeStatus,
        Func<string> gearStatus,
        Func<string> dutyExitStatus,
        Func<string> accountStatus,
        Func<string> collectStatus,
        Func<string> sprintStatus,
        Func<string> navStatus,
        Func<string> qolStatus,
        Func<string> lootStatus,
        Func<string> levelingStatus,
        QuickKillExecutor quickKill,
        Func<ulong> localContentId,
        SpawnScanner spawnScanner,
        GilCapSeller gilSeller,
        DomanDonator domanDonator,
        WeekliesReader weeklies,
        RetainerReader retainers,
        VentureRunner ventureRunner,
        ConsumableUser consumables,
        FleetItemService fleetItems,
        RetainerSelector retainerSelector,
        RetainerPlanner retainerPlanner,
        Action openRetainerBoard,
        RetainerContentsReader retainerContents,
        GcDailiesReader gcDailies,
        AfkGuard afkGuard,
        Func<bool> isFreeTrial,
        LootWatcher lootWatcher,
        CollectionScanner collection,
        Func<int> partySize,
        Func<string, bool> isInParty,
        Func<string> localName,
        FollowCommands followCommands,
        Func<string, string?> reportedFollowLeader,
        FleetCommands fleetCommands,
        Func<bool, string> handOffToHephaestus,
        PalaceSpotService palaceSpots,
        VariantService variant,
        Action openVariantGuide,
        Action<bool> setMinimized,
        Func<string> frameStatus,
        FrameLimiter frameLimiter,
        BotRenderProfile botRender,
        PerfRecorder perf,
        WindowDockService windowDock,
        MoreClients moreClients,
        WindowTitleService windowTitle,
        PingDtr pingDtr,
        MsqProgressService msqProgress,
        CastBarSlidecast castBar,
        DalamudLogCleaner logCleaner,
        TitleMovieGuard titleMovie,
        BagTidyService bagTidy,
        StrangerTradeRefuser tradeRefuser,
        FieldInstanceService fieldInstance,
        Func<string> bagSearchStatus,
        UnattendedHelper unattended,
        TeleportLockFixer teleportLock,
        AutoLoginService autoLogin,
        CharacterPanelService characterPanel,
        PlayerDrawLimiter playerRange,
        Func<string> eurekaStatus,
        Func<(uint Territory, IReadOnlySet<ushort>? Live)> eurekaNow,
        Func<string> suiteStatus,
        AutoBusyService autoBusy,
        PluginLogQuieter logQuiet,
        UiFadeSuppressor uiFade,
        ChatCleaner chatCleaner,
        Action openDalamudLog)
        : base("Charon##CharonMain")
    {
        BgAlpha = CharonTheme.PanelAlpha;
        _config = config;
        _save = save;
        _handOffToHephaestus = handOffToHephaestus;
        _whitelist = whitelist;
        _roster = roster;
        _pillion = pillion;
        _inviteManager = inviteManager;
        _healWatch = healWatch;
        _groupInvites = groupInvites;
        _fcChest = fcChest;
        _gear = gear;
        _followManager = followManager;
        _rawSeatOccupancy = rawSeatOccupancy;
        _boardingStatus = boardingStatus;
        _followStatus = followStatus;
        _revivalStatus = revivalStatus;
        _healStatus = healStatus;
        _followFleetStatus = followFleetStatus;
        _dutyPopStatus = dutyPopStatus;
        _tradeStatus = tradeStatus;
        _gearStatus = gearStatus;
        _dutyExitStatus = dutyExitStatus;
        _accountStatus = accountStatus;
        _collectStatus = collectStatus;
        _sprintStatus = sprintStatus;
        _navStatus = navStatus;
        _qolStatus = qolStatus;
        _lootStatus = lootStatus;
        _levelingStatus = levelingStatus;
        _quickKill = quickKill;
        _localContentId = localContentId;
        _spawnScanner = spawnScanner;
        _gilSeller = gilSeller;
        _doman = domanDonator;
        _weeklies = weeklies;
        _retainers = retainers;
        _ventureRunner = ventureRunner;
        _consumables = consumables;
        _fleetItems = fleetItems;
        _retainerSelector = retainerSelector;
        _retainerPlanner = retainerPlanner;
        _openRetainerBoard = openRetainerBoard;
        _retainerContents = retainerContents;
        _gcDailies = gcDailies;
        _afkGuard = afkGuard;
        _palaceSpots = palaceSpots;
        _variant = variant;
        _openVariantGuide = openVariantGuide;
        _setMinimized = setMinimized;
        _frameStatus = frameStatus;
        _frameLimiter = frameLimiter;
        _botRender = botRender;
        _perf = perf;
        _windowDock = windowDock;
        _moreClients = moreClients;
        _windowTitle = windowTitle;
        _pingDtr = pingDtr;
        _msqProgress = msqProgress;
        _castBar = castBar;
        _logCleaner = logCleaner;
        _titleMovie = titleMovie;
        _bagTidy = bagTidy;
        _tradeRefuser = tradeRefuser;
        _fieldInstance = fieldInstance;
        _bagSearchStatus = bagSearchStatus;
        _unattended = unattended;
        _teleportLock = teleportLock;
        _autoBusy = autoBusy;
        _logQuiet = logQuiet;
        _uiFade = uiFade;
        _chatCleaner = chatCleaner;
        _openDalamudLog = openDalamudLog;
        _autoLogin = autoLogin;
        _characterPanel = characterPanel;
        _playerRange = playerRange;
        _eurekaStatus = eurekaStatus;
        _eurekaNow = eurekaNow;
        _suiteStatus = suiteStatus;
        _isFreeTrial = isFreeTrial;
        _lootWatcher = lootWatcher;
        _collection = collection;
        _partySize = partySize;
        _isInParty = isInParty;
        _localName = localName;
        _followCommands = followCommands;
        _reportedFollowLeader = reportedFollowLeader;
        _fleetCommands = fleetCommands;

        Size = new Vector2(1080, 700);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(940, 560),
            MaximumSize = new Vector2(1600, 1200),
        };
    }

    public override void Draw()
    {
        using var style = Styling.PushWindowStyle();

        DrawHeader();
        Styling.VSpace(5f);

        var sidebarWidth = Layout.SidebarWidth * ImGuiHelpers.GlobalScale;
        using (ImRaii.Child("##CharonSidebar", new Vector2(sidebarWidth, -1), false))
            DrawSidebar();

        ImGui.SameLine();

        using (ImRaii.Child("##CharonContent", new Vector2(-1, -1), false))
            DrawContent();
    }

    /// <summary>The whole window, drawn inside the edge tab's pop-out while minimised.</summary>
    public void DrawDocked()
    {
        _inDock = true;
        try
        {
            Draw();
        }
        finally
        {
            _inDock = false;
        }
    }

    // --- Identity strip ---

    /// <summary>
    /// The header bar: gradient wash, the obol mark, the wordmark, the live status pill, the account
    /// line and a shortcut to the status log. Mirrors Argus's identity strip.
    /// </summary>
    private void DrawHeader()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var size = new Vector2(ImGui.GetContentRegionAvail().X, Layout.HeaderHeight * scale);
        var origin = ImGui.GetCursorScreenPos();
        var end = origin + size;
        var dl = ImGui.GetWindowDrawList();

        var left = Vector4.Lerp(CharonTheme.CardBg, CharonTheme.Accent, 0.16f);
        var right = Vector4.Lerp(CharonTheme.CardBg, CharonTheme.AccentBlue, 0.06f);
        dl.AddRectFilledMultiColor(origin, end,
            ImGui.GetColorU32(left), ImGui.GetColorU32(right), ImGui.GetColorU32(right), ImGui.GetColorU32(left));
        dl.AddRect(origin, end, ImGui.GetColorU32(CharonTheme.WithAlpha(CharonTheme.AccentSoft, 0.30f)),
            CharonTheme.CardRounding * scale, ImDrawFlags.None, 1.2f * scale);

        DrawObol(origin + new Vector2(28f, 30f) * scale, scale, dl);

        var textX = origin.X + 56f * scale;
        ImGui.SetWindowFontScale(1.35f);
        dl.AddText(new Vector2(textX, origin.Y + 9f * scale), ImGui.GetColorU32(CharonTheme.TextStrong), "CHARON");
        var wordmarkWidth = ImGui.CalcTextSize("CHARON").X;
        ImGui.SetWindowFontScale(0.70f);
        dl.AddText(new Vector2(textX + wordmarkWidth + 10f * scale, origin.Y + 16f * scale),
            ImGui.GetColorU32(CharonTheme.AccentSoft), "FERRYMAN OF THE FLEET");
        dl.AddText(new Vector2(textX, origin.Y + 34f * scale),
            ImGui.GetColorU32(CharonTheme.TextDim), _accountStatus());
        ImGui.SetWindowFontScale(1f);

        var (pill, detail, color) = HeaderStatus();
        var pillSize = Pill.Measure(pill);
        Pill.DrawAt(new Vector2(end.X - 15f * scale - pillSize.X, origin.Y + 8f * scale), pill, color);

        var button = 22f * scale;
        var buttonX = end.X - 15f * scale - button;
        var dockX = buttonX - button - 6f * scale;
        ImGui.SetWindowFontScale(0.78f);
        var detailSize = ImGui.CalcTextSize(detail);
        dl.AddText(new Vector2(dockX - 8f * scale - detailSize.X, origin.Y + 36f * scale),
            ImGui.GetColorU32(CharonTheme.TextDim), detail);
        ImGui.SetWindowFontScale(1f);

        ImGui.SetCursorScreenPos(new Vector2(dockX, origin.Y + 35f * scale));
        if (_inDock
                ? Buttons.Icon(FontAwesomeIcon.WindowMaximize, "##charon_dock", button, "Restore the window")
                : Buttons.Icon(FontAwesomeIcon.WindowMinimize, "##charon_dock", button,
                    $"Minimise to a tab on the {_config.DockPlacementFor(Charon.Features.Dock.DockTab.Main).Edge.ToString().ToLowerInvariant()} edge - point at it to pop this out, click it to restore"))
            _setMinimized(!_inDock);

        ImGui.SetCursorScreenPos(new Vector2(buttonX, origin.Y + 35f * scale));
        if (Buttons.Icon(FontAwesomeIcon.Scroll, "##charon_statuslog", button, "Status log (System → Debug)"))
            _section = Section.Debug;

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(size);
    }

    /// <summary>The mark: a minted obol — the coin Charon is paid — ringed by slow-orbiting eyes.</summary>
    private static void DrawObol(Vector2 center, float scale, ImDrawListPtr dl)
    {
        var phase = CharonTheme.Phase(3400.0) * MathF.PI * 2f;
        var orbit = 15f * scale;
        const int marks = 8;
        for (var i = 0; i < marks; i++)
        {
            var angle = phase + i * MathF.PI * 2f / marks;
            var p = center + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * orbit;
            var alpha = 0.35f + 0.65f * (0.5f + 0.5f * MathF.Sin(angle * 2f + phase));
            dl.AddCircleFilled(p, 1.6f * scale, ImGui.GetColorU32(CharonTheme.WithAlpha(CharonTheme.AccentSoft, alpha)));
        }

        var breath = 0.85f + 0.15f * CharonTheme.Pulse(2600.0);
        dl.AddCircleFilled(center, 9f * scale, ImGui.GetColorU32(Vector4.Lerp(CharonTheme.CardBg, CharonTheme.Accent, 0.55f)));
        dl.AddCircle(center, 9f * scale, ImGui.GetColorU32(CharonTheme.AccentSoft), 28, 1.4f * scale);
        dl.AddCircleFilled(center, 3.6f * scale * breath, ImGui.GetColorU32(CharonTheme.AccentBlue));
        dl.AddCircleFilled(center + new Vector2(-1.3f, -1.3f) * scale, 1f * scale, ImGui.GetColorU32(CharonTheme.TextStrong));
    }

    /// <summary>
    /// What the pill says. Amber = chores waiting for this character, cyan = a long-running job is in
    /// flight, mint = nothing to do. Every number comes from a reader Charon already trusts.
    /// </summary>
    private (string Label, string Detail, Vector4 Color) HeaderStatus()
    {
        var busy = _gilSeller.Busy ? "gil trip" : _doman.Busy ? "doman" : null;
        var toons = _roster.GetLanPartyMembers().Count;
        var detail = _roster.IsAvailable
            ? $"relay up · {toons} toon{(toons == 1 ? string.Empty : "s")}"
            : "no Daedalus relay";

        if (busy != null)
            return ($"BUSY · {busy.ToUpperInvariant()}", detail, CharonTheme.AccentCyan);

        var pending = WeeklyChoresLeft();
        return pending > 0
            ? ($"{pending} WAITING", detail, CharonTheme.AccentAmber)
            : ("ALL QUIET", detail, CharonTheme.AccentMint);
    }

    /// <summary>
    /// Weekly chores left before the reset: custom deliveries not yet spent plus an unspent Doman
    /// budget. Allied society allowances are dailies, so they stay out of the pill and live on the
    /// board's "needs you" card.
    /// </summary>
    private int WeeklyChoresLeft()
    {
        var snapshot = _weeklies.Read(DateTime.UtcNow);
        var count = snapshot.DeliveriesLoaded ? Math.Max(0, 6 - snapshot.DeliveriesUsed) : 0;
        if (_doman.DonationAvailable)
            count++;
        return count;
    }

    /// <summary>"(watching 3 toons)" out of the Quick Kill status — 0 when the line carries no count.</summary>
    private int QuickKillWatchCount()
    {
        var status = _quickKill.Status;
        var marker = status.IndexOf("watching ", StringComparison.Ordinal);
        if (marker < 0)
            return 0;

        var digits = status[(marker + "watching ".Length)..];
        var space = digits.IndexOf(' ');
        if (space > 0)
            digits = digits[..space];
        return int.TryParse(digits, out var count) ? count : 0;
    }

    // --- Sidebar ---

    private void DrawSidebar()
    {
        Styling.VSpace(2f);

        if (SidebarTab.Draw("Board", FontAwesomeIcon.ThLarge, _section == Section.Board))
            _section = Section.Board;

        DrawCategoryHeader("Features");
        if (SidebarTab.Draw("General", FontAwesomeIcon.SlidersH, _section == Section.General))
            _section = Section.General;
        if (SidebarTab.Draw("Auto Pillion", FontAwesomeIcon.Users, _section == Section.AutoPillion))
            _section = Section.AutoPillion;
        var watchNames = _config.SpawnWatchNames.Count;
        if (SidebarTab.Draw("Spawns", FontAwesomeIcon.Search, _section == Section.Spawns,
                watchNames > 0 ? watchNames.ToString() : null))
            _section = Section.Spawns;

        DrawCategoryHeader("Power level");
        if (SidebarTab.Draw("Heal Watch", FontAwesomeIcon.Heart, _section == Section.HealWatch,
                _healStatus().StartsWith("idle", StringComparison.OrdinalIgnoreCase) ? null : "on",
                CharonTheme.AccentMint))
            _section = Section.HealWatch;
        var watching = QuickKillWatchCount();
        if (SidebarTab.Draw("Quick Kill", FontAwesomeIcon.Crosshairs, _section == Section.QuickKill,
                watching > 0 ? watching.ToString() : null))
            _section = Section.QuickKill;

        DrawCategoryHeader("Fleet");
        if (SidebarTab.Draw("Group Mgmt", FontAwesomeIcon.UserPlus, _section == Section.GroupMgmt))
            _section = Section.GroupMgmt;
        if (SidebarTab.Draw("Fleet Leader", FontAwesomeIcon.Crown, _section == Section.FleetLeader))
            _section = Section.FleetLeader;
        if (SidebarTab.Draw("Follow", FontAwesomeIcon.Route, _section == Section.Follow,
                _followManager.Following ? "live" : null, CharonTheme.AccentCyan))
            _section = Section.Follow;
        if (SidebarTab.Draw("FC Chest", FontAwesomeIcon.BoxOpen, _section == Section.FcChest))
            _section = Section.FcChest;
        if (SidebarTab.Draw("Gear", FontAwesomeIcon.Tshirt, _section == Section.Gear))
            _section = Section.Gear;
        if (SidebarTab.Draw("Collect", FontAwesomeIcon.Gem, _section == Section.Collect))
            _section = Section.Collect;
        if (SidebarTab.Draw("Loot", FontAwesomeIcon.Dice, _section == Section.Loot))
            _section = Section.Loot;
        if (SidebarTab.Draw("Trusted List", FontAwesomeIcon.UserShield, _section == Section.TrustedList))
            _section = Section.TrustedList;

        DrawCategoryHeader("Gil");
        if (SidebarTab.Draw("FT Gil Capping", FontAwesomeIcon.Coins, _section == Section.GilCapping,
                _gilSeller.Busy ? "busy" : null))
            _section = Section.GilCapping;
        // Badge = stacks sitting in the bags doing nothing, which is the whole point of the page.
        var usableItems = _consumables.GetUsable().Sum(i => i.Quantity);
        if (SidebarTab.Draw("Consumables", FontAwesomeIcon.Ticket, _section == Section.Consumables,
                usableItems > 0 ? usableItems.ToString() : null, CharonTheme.AccentMint))
            _section = Section.Consumables;
        // The badge is retainers sitting READY at the bell: the one number worth seeing from here.
        var readyRetainers = ReadyRetainerCount();
        if (SidebarTab.Draw("Retainers", FontAwesomeIcon.Bell, _section == Section.Retainers,
                readyRetainers > 0 ? readyRetainers.ToString() : null, CharonTheme.AccentMint))
            _section = Section.Retainers;

        DrawCategoryHeader("Grand Company");
        var gcReady = _gcDailies.Plans(_gcDailies.Read()).Count(p => p.Ready);
        if (SidebarTab.Draw("Dailies", FontAwesomeIcon.ClipboardCheck, _section == Section.GcDailies,
                gcReady > 0 ? gcReady.ToString() : null, CharonTheme.AccentMint))
            _section = Section.GcDailies;

        DrawCategoryHeader("Weeklies");
        // A count badge = something is still left to do before a reset — a glance says "go spend it".
        var chores = WeeklyChoresLeft();
        if (SidebarTab.Draw("Weeklies", FontAwesomeIcon.CalendarCheck, _section == Section.Weeklies,
                chores > 0 ? chores.ToString() : null, CharonTheme.AccentMint))
            _section = Section.Weeklies;
        if (SidebarTab.Draw("Doman Donate", FontAwesomeIcon.Landmark, _section == Section.DomanDonate,
                _doman.Busy ? "busy" : null))
            _section = Section.DomanDonate;

        DrawCategoryHeader("Tweaks");
        if (SidebarTab.Draw("Tweaks", FontAwesomeIcon.Magic, _section == Section.Tweaks))
            _section = Section.Tweaks;
        if (SidebarTab.Draw("Upkeep", FontAwesomeIcon.Broom, _section == Section.Upkeep,
                _bagTidy.Busy ? "busy" : null))
            _section = Section.Upkeep;

        DrawCategoryHeader("Dungeon");
        if (SidebarTab.Draw("Deep Dungeon", FontAwesomeIcon.Map, _section == Section.DeepDungeon))
            _section = Section.DeepDungeon;
        if (SidebarTab.Draw("Variant", FontAwesomeIcon.Route, _section == Section.Variant))
            _section = Section.Variant;
        if (SidebarTab.Draw("Eureka", FontAwesomeIcon.Wind, _section == Section.Eureka))
            _section = Section.Eureka;

        DrawCategoryHeader("System");
        if (SidebarTab.Draw("Debug", FontAwesomeIcon.Bug, _section == Section.Debug))
            _section = Section.Debug;
    }

    private static void DrawCategoryHeader(string label)
        => Styling.SectionLabel(label);

    // --- Content ---

    private void DrawContent()
    {
        switch (_section)
        {
            case Section.Board: DrawBoardSection(); break;
            case Section.General: DrawGeneralSection(); break;
            case Section.AutoPillion: DrawAutoPillionSection(); break;
            case Section.HealWatch: DrawHealWatchSection(); break;
            case Section.QuickKill: DrawQuickKillSection(); break;
            case Section.Spawns: DrawSpawnsSection(); break;
            case Section.GroupMgmt: DrawGroupSection(); break;
            case Section.FleetLeader: DrawFleetLeaderSection(); break;
            case Section.Follow: DrawFollowSection(); break;
            case Section.FcChest: DrawFcChestSection(); break;
            case Section.Gear: DrawGearSection(); break;
            case Section.Collect: DrawCollectSection(); break;
            case Section.Loot: DrawLootSection(); break;
            case Section.TrustedList: DrawTrustedSection(); break;
            case Section.GilCapping: DrawGilCappingSection(); break;
            case Section.Consumables: DrawConsumablesSection(); break;
            case Section.Retainers: DrawRetainersSection(); break;
            case Section.GcDailies: DrawGcDailiesSection(); break;
            case Section.Weeklies: DrawWeekliesSection(); break;
            case Section.DomanDonate: DrawDomanSection(); break;
            case Section.Tweaks: DrawTweaksSection(); break;
            case Section.Upkeep: DrawUpkeepSection(); break;
            case Section.DeepDungeon: DrawDeepDungeonSection(); break;
            case Section.Variant: DrawVariantSection(); break;
            case Section.Eureka: DrawEurekaSection(); break;
            case Section.Debug: DrawDebugSection(); break;
        }
    }

    /// <summary>
    /// Page header: title, optional muted subtitle, hairline. Every section keeps calling this with a
    /// title alone until it gets a subtitle of its own (the Argus convention).
    /// </summary>
    private static void DrawPageHeader(string title, string? subtitle = null)
    {
        Styling.TextScaled(title, CharonTheme.TextStrong, 1.30f);
        if (!string.IsNullOrEmpty(subtitle))
            Styling.TextWrapped(subtitle, CharonTheme.TextMuted);
        ImGui.Spacing();
        var width = ImGui.GetContentRegionAvail().X;
        var y = ImGui.GetCursorScreenPos().Y;
        ImGui.GetWindowDrawList().AddLine(ImGui.GetCursorScreenPos(), new Vector2(ImGui.GetCursorScreenPos().X + width, y),
            ImGui.GetColorU32(CharonTheme.Hairline), 1f);
        ImGui.Spacing();
    }

    // --- Fleet board (landing page) ---

    /// <summary>
    /// The landing page. Stat tiles across the top, then every background feature's status line with a
    /// state dot and its own reason for being idle, next to this character's switches, the LAN fleet as
    /// a table and a "needs you" card. The live rows are the same strings the Debug page shows — they
    /// are promoted to the front page because a feature whose state is invisible costs a test cycle to
    /// diagnose.
    /// </summary>
    private void DrawBoardSection()
    {
        var scale = ImGuiHelpers.GlobalScale;
        DrawPageHeader("Fleet board",
            "Dot green = enabled, amber = working right now, grey = off. Each line carries its own reason for being idle.");

        DrawBoardTiles();
        Styling.VSpace(3f);

        var gap = 5f * scale;
        var available = ImGui.GetContentRegionAvail().X;
        var rightWidth = MathF.Min(340f * scale, available * 0.42f);
        var leftWidth = MathF.Max(240f * scale, available - rightWidth - gap);

        using (ImRaii.Child("##charon_board_left", new Vector2(leftWidth, -1), false))
        {
            DrawFleetCard();
            Styling.VSpace(4f);
            DrawLiveCard();
        }

        ImGui.SameLine(0, gap);

        using (ImRaii.Child("##charon_board_right", new Vector2(rightWidth, -1), false))
        {
            DrawSwitchesCard();
            Styling.VSpace(6f);
            DrawActionsCard();
            Styling.VSpace(6f);
            DrawNeedsYouCard();
        }
    }

    private void DrawBoardTiles()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var gap = 5f * scale;
        var width = (ImGui.GetContentRegionAvail().X - gap * 5f) / 6f;

        var leader = _followManager.LeaderName.Length > 0 ? _followManager.LeaderName : "Idle";
        StatTile.Draw("Follow", FitText(leader, width - 18f * scale), Shorten(_followStatus()),
            CharonTheme.AccentCyan, width,
            "Fleet follow: who this box follows, and what the nav layer is doing about it.");
        ImGui.SameLine(0, gap);

        var setting = _config.QuickKillFor(_localContentId());
        var role = !setting.Enabled ? "Off" : setting.Mode == 1 ? "Tag" : "Kill";
        var watching = QuickKillWatchCount();
        StatTile.Draw("Quick kill", role, watching > 0 ? $"watching {watching}" : Shorten(_quickKill.Status),
            CharonTheme.Accent, width,
            "Per character. Kill aims your rotation for the carry; Tag gives each engaged mob one ranged hit.");
        ImGui.SameLine(0, gap);

        StatTile.Draw("Heal watch", _config.HealWatchEnabled ? "On" : "Off", Shorten(_healStatus()),
            CharonTheme.AccentMint, width,
            "Tops up fleet toons from the LAN roster's vitals, out-of-party ones included.");
        ImGui.SameLine(0, gap);

        var provider = _config.NavProvider == 1 ? "Ariadne" : "vnavmesh";
        StatTile.Draw("Movement", provider,
            _navStatus().Contains(": ready", StringComparison.Ordinal) ? "ready" : "not ready",
            CharonTheme.AccentBlue, width, "Which navigation plugin drives every Charon movement.");
        ImGui.SameLine(0, gap);

        var chores = WeeklyChoresLeft();
        StatTile.Draw("Weeklies", chores > 0 ? $"{chores} left" : "done", Shorten(_weeklies.Status),
            CharonTheme.AccentAmber, width,
            "Custom deliveries and the Doman donation left before the Tuesday reset.");
        ImGui.SameLine(0, gap);

        StatTile.Draw("Retainers", Shorten(_retainers.Status), Shorten(_ventureRunner.Status),
            CharonTheme.AccentViolet, width,
            "Read-only until the venture assist is armed at a bell.");
    }

    private void DrawLiveCard()
    {
        var contentId = _localContentId();
        Styling.SectionLabel("Live");
        using var card = Panel.Begin();

        LiveRow("Follow", _followStatus(), _followManager.Following);
        LiveRow("Fleet follow", _followFleetStatus(), _followManager.Following);
        LiveRow("Boarding", _boardingStatus(), _config.AutoPillionEnabled);
        LiveRow("Heal watch", _healStatus(), _config.HealWatchEnabled);
        LiveRow("Quick kill", _quickKill.Status, _config.QuickKillFor(contentId).Enabled);
        LiveRow("Sprint", _sprintStatus(), _config.AutoSprintEnabled);
        LiveRow("Gear", _gearStatus(), _config.GearIpcExecuteEnabled);
        LiveRow("Loot", _lootStatus(), _config.LootRollEnabled);
        LiveRow("Collect", _collectStatus(), _config.AutoCollectEnabled);
        LiveRow("Nav", _navStatus(), true);
        LiveRow("Gil capping", _gilSeller.Status, _gilSeller.Busy, _gilSeller.Busy);
        LiveRow("Doman", _doman.Status, _doman.DonationAvailable);
        LiveRow("Weeklies", _weeklies.Status, WeeklyChoresLeft() > 0);
        LiveRow("Retainers", $"{_retainers.Status} · {_ventureRunner.Status}",
            _retainers.Loaded && VentureBoard.AnythingToDo(VentureBoard.Compose(DateTime.UtcNow, _retainers.Read(DateTime.UtcNow))));
        LiveRow("Spawns", _spawnScanner.Status, _config.SpawnTrackerEnabled && _config.SpawnWatchNames.Count > 0);
        LiveRow("Duty pop", _dutyPopStatus(), _config.AutoCommenceDutyEnabled);
        LiveRow("Trade", _tradeStatus(), _config.AutoTradeEnabled);
        LiveRow("Duty exit", _dutyExitStatus(), _config.FleetLeaderName.Length > 0);
        LiveRow("Revival", _revivalStatus(), _config.AutoAcceptRevival);
        LiveRow("Tweaks", _qolStatus(), _config.AutoOpenChestsEnabled || _config.AutoQteEnabled
            || _config.AutoCommendEnabled || _config.AutoTurnInEnabled);
        LiveRow("Leveling", _levelingStatus(), _config.LevelingIpcEnabled);
    }

    /// <summary>
    /// One feature line: state dot, name, then the status string fitted to the remaining width with the
    /// full text on hover. Same content as the Debug page, laid out to be scanned rather than read.
    /// </summary>
    private void LiveRow(string name, string status, bool on, bool busy = false)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var color = busy ? CharonTheme.AccentAmber : on ? CharonTheme.AccentMint : CharonTheme.TextMuted;

        ImGui.TextColored(color, "●");
        ImGui.SameLine(0, 6f * scale);
        ImGui.TextColored(CharonTheme.TextStrong, name);

        var cursorX = ImGui.GetCursorPosX();
        var columnX = 118f * scale;
        var room = ImGui.GetContentRegionAvail().X - (columnX - cursorX);
        var fitted = FitText(status, MathF.Max(40f, room));

        ImGui.SameLine(columnX);
        ImGui.TextColored(CharonTheme.TextDim, fitted);
        if (fitted.Length != status.Length && ImGui.IsItemHovered())
            ImGui.SetTooltip(status);
    }

    private void DrawFleetCard()
    {
        Styling.SectionLabel("Fleet");
        using var card = Panel.Begin();

        if (!_roster.IsAvailable)
        {
            Styling.TextWrapped("Daedalus is not answering, so the LAN roster — and with it every other "
                                + "box — is unknown. Manual whitelist entries still work.", CharonTheme.TextMuted);
            return;
        }

        var members = _roster.GetLanPartyMembers();
        if (members.Count == 0)
        {
            Styling.TextWrapped("The LAN roster is empty: no other toon is reporting in.", CharonTheme.TextMuted);
            return;
        }

        using var table = ImRaii.Table("##charon_fleet_table", 4,
            ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp);
        if (!table.Success)
            return;

        ImGui.TableSetupColumn("Toon", ImGuiTableColumnFlags.WidthStretch, 1.5f);
        ImGui.TableSetupColumn("Follow", ImGuiTableColumnFlags.WidthStretch, 1.4f);
        ImGui.TableSetupColumn("Vitals", ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableSetupColumn("Relay", ImGuiTableColumnFlags.WidthStretch, 0.7f);
        ImGui.TableHeadersRow();

        foreach (var toon in members)
        {
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            Styling.Text(Display(toon.CharacterName), CharonTheme.TextStrong);

            // Follow state is local to each box and broadcast on charon.follow; "—" means that box has
            // not reported a leader (it may not be running Charon at all).
            ImGui.TableNextColumn();
            var reported = _reportedFollowLeader(toon.CharacterName);
            Styling.Text(reported != null ? $"follows {Display(reported)}" : "—", CharonTheme.TextDim);

            ImGui.TableNextColumn();
            Styling.Text(toon.Hp > 0f ? $"{toon.Hp * 100f:0}%" : "—",
                toon.Hp is > 0f and < 0.35f ? CharonTheme.AccentRose : CharonTheme.TextDim);

            ImGui.TableNextColumn();
            Styling.Text(toon.IsOnline ? "online" : "offline",
                toon.IsOnline ? CharonTheme.AccentMint : CharonTheme.TextMuted);
        }
    }

    private void DrawSwitchesCard()
    {
        Styling.SectionLabel("This character");
        using var group = SettingsGroup.Begin(string.Empty);

        // Quick Kill is per character (the config file is shared by every client on a machine), so its
        // role is a three-way picker rather than a checkbox.
        var setting = _config.QuickKillFor(_localContentId());
        group.Row("Quick kill", "Kill: this toon is the carry — aim its rotation at whatever is fighting "
                                + "the fleet, plus one ranged opener while out of combat. Tag: this toon is being "
                                + "carried — one ranged hit per engaged mob. Stored per character.",
            126f, () =>
            {
                var current = !setting.Enabled ? 0 : setting.Mode == 1 ? 2 : 1;
                var picked = Segmented.Draw(new[] { "Off", "Kill", "Tag" }, current);
                if (picked == current)
                    return;

                setting.Enabled = picked != 0;
                setting.Mode = picked == 2 ? 1 : 0;
                _save();
            }, 20f);

        var heal = _config.HealWatchEnabled;
        if (group.Toggle("Heal watch", "Emergency heal, raise and HoT upkeep for fleet toons, from the LAN "
                                       + "roster's vitals. Stands down while Daedalus is rotating.", ref heal))
        {
            _config.HealWatchEnabled = heal;
            _save();
        }

        var sprint = _config.AutoSprintEnabled;
        if (group.Toggle("Sprint out of combat", "Sprint when moving and not in combat. Never in combat: "
                                                 + "the rotation owns the action queue there.", ref sprint))
        {
            _config.AutoSprintEnabled = sprint;
            _save();
        }

        var collect = _config.AutoCollectEnabled;
        if (group.Toggle("Auto-collect", "Consume bag collectibles the game says are unlearned — never "
                                         + "fashion accessories or barding, which are worth gil unlearned.", ref collect))
        {
            _config.AutoCollectEnabled = collect;
            _save();
        }

        var advance = _config.TextAdvanceEnabled;
        if (group.Toggle("Advance dialogue", "Click the talk box for you. On a hand-played box this eats the "
                                             + "story; Odysseus can borrow it with a timed lease instead.", ref advance))
        {
            _config.TextAdvanceEnabled = advance;
            _save();
        }

        var teleport = _config.FollowTeleportEnabled;
        if (group.Toggle("Follow teleport", "Accept a trusted leader's teleport offer, or follow them to a new "
                                            + "zone through an attuned aetheryte.", ref teleport))
        {
            _config.FollowTeleportEnabled = teleport;
            _save();
        }
    }

    private void DrawActionsCard()
    {
        Styling.SectionLabel("Actions");
        using var card = Panel.Begin();

        var scale = ImGuiHelpers.GlobalScale;
        var gap = 5f * scale;
        var half = (ImGui.GetContentRegionAvail().X - gap) * 0.5f;

        // The leader to command: whatever we are following now, else the persisted one.
        var leader = _followManager.LeaderName.Length > 0 ? _followManager.LeaderName : _config.FollowLeaderName;
        if (Buttons.Action(leader.Length > 0 ? $"Follow {Display(leader)}" : "Follow (no leader)", leader.Length > 0, half))
            _followCommands.Follow(leader);
        ImGui.SameLine(0, gap);
        if (Buttons.Action("Stop", _followManager.Following, half))
            _followCommands.Stop(leader);
        Styling.VSpace(3f);

        if (Buttons.Action("Follow all", true, half))
            _followCommands.FollowAll();
        ImGui.SameLine(0, gap);
        if (Buttons.Action("Stop all", true, half))
            _followCommands.StopAll();
        Styling.VSpace(3f);

        if (Buttons.Action("Leave duty (fleet)", _config.FleetLeaderName.Length > 0, half,
                CharonTheme.AccentAmber))
            _fleetCommands.LeaveDuty();
        ImGui.SameLine(0, gap);
        if (Buttons.Action("Status log", true, half, CharonTheme.AccentBlue))
            _section = Section.Debug;
    }

    private void DrawNeedsYouCard()
    {
        Styling.SectionLabel("Needs you");
        using var card = Panel.Begin();

        var weekly = _weeklies.Read(DateTime.UtcNow);
        var enclave = _doman.ReadEnclaveStateOrCache(DateTime.UtcNow);

        var deliveriesLeft = weekly.DeliveriesLoaded ? Math.Max(0, 6 - weekly.DeliveriesUsed) : -1;
        NeedsYouRow(card, "Custom deliveries",
            deliveriesLeft < 0 ? "not loaded" : deliveriesLeft == 0 ? "done" : $"{deliveriesLeft} left",
            deliveriesLeft > 0);

        var tribesLeft = weekly.TribesLoaded ? weekly.TribeAllowanceLeft : -1;
        NeedsYouRow(card, "Allied societies",
            tribesLeft < 0 ? "not loaded" : tribesLeft == 0 ? "done today" : $"{tribesLeft} left today",
            tribesLeft > 0);

        var domanAvailable = _doman.DonationAvailable;
        NeedsYouRow(card, "Doman donation",
            !domanAvailable ? "done this week"
                : enclave.Loaded && enclave.BudgetRemaining > 0 ? $"{enclave.BudgetRemaining:N0} gil of budget"
                : "available",
            domanAvailable);

        NeedsYouRow(card, "Spawns watched", _config.SpawnWatchNames.Count.ToString(), false);
    }

    /// <summary>
    /// One "needs you" line: label on the left, value hard right-aligned to the card's own right edge.
    /// The value is fitted (with a hover tooltip for the full text) so a long figure can never push
    /// itself under the card border.
    /// </summary>
    private static void NeedsYouRow(Panel panel, string label, string value, bool waiting)
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.TextColored(waiting ? CharonTheme.TextStrong : CharonTheme.TextDim, label);
        var rowY = ImGui.GetItemRectMin().Y;
        var labelEnd = ImGui.GetItemRectMax().X;

        var fitted = FitText(value, panel.RightEdge - labelEnd - 8f * scale);
        ImGui.SetCursorScreenPos(new Vector2(panel.RightEdge - ImGui.CalcTextSize(fitted).X, rowY));
        ImGui.TextColored(waiting ? CharonTheme.AccentAmber : CharonTheme.TextDim, fitted);
        if (fitted.Length != value.Length && ImGui.IsItemHovered())
            ImGui.SetTooltip(value);
    }

    /// <summary>First clause of a status line, for a tile subtitle: everything before " · " or " — ".</summary>
    private static string Shorten(string status)
    {
        var cut = status.Length;
        foreach (var separator in new[] { " · ", " — " })
        {
            var at = status.IndexOf(separator, StringComparison.Ordinal);
            if (at >= 0 && at < cut)
                cut = at;
        }

        return status[..cut];
    }

    /// <summary>Trim to fit a width, with an ellipsis when anything was dropped (full text goes in a tooltip).</summary>
    private static string FitText(string text, float maxWidth) => Styling.FitText(text, maxWidth);

    // --- General: Auto Accept + Follow Teleport ---

    private void DrawGeneralSection()
    {
        DrawPageHeader("General");

        ImGui.TextColored(CharonTheme.TextSecondary, "Auto Accept Invites");
        var acceptEnabled = _config.AutoAcceptEnabled;
        if (ImGui.Checkbox("Enabled##accept", ref acceptEnabled))
        {
            _config.AutoAcceptEnabled = acceptEnabled;
            _save();
        }
        CharonTheme.HelpMarker("Auto-accept group invites from trusted characters only.\n"
                               + "Unknown inviters are ignored (never declined) — the dialog\n"
                               + "stays up for you to decide.");

        var lanTrust = _config.LanAutoWhitelist;
        if (ImGui.Checkbox("Auto-trust LAN Party Members##accept", ref lanTrust))
        {
            _config.LanAutoWhitelist = lanTrust;
            _save();
        }
        CharonTheme.HelpMarker("Trust every toon currently in the Daedalus LAN party roster.");

        var autoCommence = _config.AutoCommenceDutyEnabled;
        if (ImGui.Checkbox("Auto-commence duty pops##accept", ref autoCommence))
        {
            _config.AutoCommenceDutyEnabled = autoCommence;
            _save();
        }
        CharonTheme.HelpMarker("Click Commence on the Duty Ready popup — but ONLY when every other\n"
                               + "party member is a trusted LAN toon (your fleet queueing together).\n"
                               + "A solo/roulette pop, or any stranger in the party, is left for you.");

        var autoTrade = _config.AutoTradeEnabled;
        if (ImGui.Checkbox("Mirror LAN toon trades##accept", ref autoTrade))
        {
            _config.AutoTradeEnabled = autoTrade;
            _save();
        }
        CharonTheme.HelpMarker("When a trusted LAN toon clicks Trade, this toon clicks Trade too and\n"
                               + "answers the \"Complete trade?\" prompt. Only mirrors — it never commits\n"
                               + "before the partner does, and never cancels. A trade with anyone who is\n"
                               + "NOT a LAN toon is left entirely alone.");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        ImGui.TextColored(CharonTheme.TextSecondary, "Follow Teleport");
        var followEnabled = _config.FollowTeleportEnabled;
        if (ImGui.Checkbox("Enabled##follow", ref followEnabled))
        {
            _config.FollowTeleportEnabled = followEnabled;
            _save();
        }
        CharonTheme.HelpMarker("When a trusted party member teleports to another zone, follow them\n"
                               + "(accepts the native teleport offer; falls back to teleporting to an\n"
                               + "unlocked aetheryte in their new zone). Same group only.");

        ImGui.Spacing();

        ImGui.TextColored(CharonTheme.TextSecondary, "Auto Login");
        var autoLogin = _config.AutoLoginEnabled;
        if (ImGui.Checkbox("Log back in after a disconnect##autologin", ref autoLogin))
        {
            _config.AutoLoginEnabled = autoLogin;
            _save();
        }
        CharonTheme.HelpMarker("When this client loses its connection, dismiss the error, press Start,\n"
                               + "pick the same character from the list and confirm. A logout you asked\n"
                               + "for never triggers it.\n\n"
                               + "It never looks a data centre up: Start reconnects to the one this client\n"
                               + "was on, and the character is matched by its unique id. If the character\n"
                               + "is not on the list it stops and says so, rather than logging in somewhere\n"
                               + "else. Keeps trying through an outage for up to 6 hours, waiting longer\n"
                               + "between attempts each time.\n\n"
                               + "Turn VIWI's AutoLogin off if you use this one; while both are on, Charon\n"
                               + "stands down.");

        if (autoLogin)
        {
            ImGui.Indent();
            var keepOpen = _config.AutoLoginKeepClientOpen;
            if (ImGui.Checkbox("Keep the client open on lobby errors##autologin", ref keepOpen))
            {
                _config.AutoLoginKeepClientOpen = keepOpen;
                _save();
            }
            CharonTheme.HelpMarker("The game normally closes itself on a lobby error (2002 and friends),\n"
                                   + "which ends any attempt to get back in while servers are struggling.\n"
                                   + "This makes it show the error and return to the title screen instead.\n"
                                   + "Two errors close the client either way: 5006 (the lobby server\n"
                                   + "connection failed), because only a fresh client gets past it, and\n"
                                   + "1015 (all Worlds under maintenance), because that takes hours. It is\n"
                                   + "never started again after 1015.");

            var relaunchId = _autoLogin.RelaunchContentId;
            var relaunch = _config.AutoRelaunchFor(relaunchId);
            ImGui.BeginDisabled(relaunchId == 0);
            if (ImGui.Checkbox("Start the client again after error 5006 (this character)##autologin", ref relaunch))
            {
                _config.AutoRelaunchByCharacter[relaunchId] = relaunch;
                _save();
            }
            ImGui.EndDisabled();
            CharonTheme.HelpMarker("If error 5006 closes the client while Charon is logging this character\n"
                                   + "in, start XIVLauncher again with this client's own folder, then log the\n"
                                   + "same character back in.\n\n"
                                   + "XIVLauncher does the account login, so turn on 'Log in automatically'\n"
                                   + "there, with the right account selected and its password saved. Charon\n"
                                   + "never sees the password. If the launcher shows an error or needs a\n"
                                   + "one-time code, it waits for you.\n\n"
                                   + "Waits 1, 3, 5, 10, then 15 minutes (plus up to 45 seconds, so clients\n"
                                   + "do not all log in together), then stays closed. While it waits there is\n"
                                   + "a minimised 'Charon relaunch' window: close it to cancel. Starting the\n"
                                   + "client yourself cancels it too.\n\n"
                                   + "Does nothing if two clients have run from the same launcher folder this\n"
                                   + "session, because the launcher could log the wrong account in.");
            if (relaunch)
                DrawStatusLine(ScrambleIn(_autoLogin.RelaunchStatus), CharonTheme.TextDim);
            ImGui.Unindent();
        }

        var loginWindow = _config.AutoLoginWindowEnabled;
        if (ImGui.Checkbox("Login window on the title screen##autologin", ref loginWindow))
        {
            _config.AutoLoginWindowEnabled = loginWindow;
            _save();
        }
        CharonTheme.HelpMarker("On the title screen, a small window with a button for every character that\n"
                               + "has logged in on this PC. A click presses Start, finds that character in\n"
                               + "the list by its unique id and logs it in. While a login is running it\n"
                               + "shows the step and a Stop button.\n\n"
                               + "Works with the switch above off. Start connects to the data centre the\n"
                               + "client was last on; a character that is not on that list stops the login\n"
                               + "with the reason.");

        var known = _autoLogin.Characters.Read(DateTime.UtcNow);
        if (known.Count > 0 && ImGui.TreeNode($"Characters on the login window ({known.Count})##autologin"))
        {
            foreach (var character in known)
            {
                if (ImGui.SmallButton($"Forget##autologin{character.ContentId}"))
                    _autoLogin.Characters.Forget(character.ContentId);
                ImGui.SameLine();
                ImGui.TextUnformatted(Charon.Features.AutoLogin.KnownCharacters.Label(Display(character.Name), character.World));
            }

            ImGui.TreePop();
        }

        if (_autoLogin.Running)
        {
            if (ImGui.SmallButton("Stop logging in##autologin"))
                _autoLogin.Stop();
        }

        DrawStatusLine(ScrambleIn(_autoLogin.Status), CharonTheme.TextDim);

        DrawStyxBlock();

        ImGui.Spacing();

        ImGui.TextColored(CharonTheme.TextSecondary, "Movement");
        var provider = _config.NavProvider == 1 ? 1 : 0;
        ImGui.SetNextItemWidth(160f);
        if (ImGui.Combo("Provider##nav", ref provider, "vnavmesh\0Ariadne\0"))
        {
            _config.NavProvider = provider;
            _save();
        }
        CharonTheme.HelpMarker("Which navigation plugin drives all Charon movement — fleet follow,\n"
                               + "boarding walks, vendor trips. Everything routes through one client,\n"
                               + "so the switch covers every feature at once. Takes effect instantly.");
        ImGui.TextColored(CharonTheme.TextDisabled, _navStatus());

        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextDisabled,
            $"Daedalus IPC: {(_roster.IsAvailable ? "connected" : "unavailable — manual whitelist only")}");
    }

    /// <summary>This character's settings in Styx, the companion app. The same file Styx edits, so a
    /// change here shows there and the other way round.</summary>
    private void DrawStyxBlock()
    {
        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextSecondary, "Styx (companion app)");
        CharonTheme.HelpMarker("Styx is a separate Windows program that runs in the tray, outside the\n"
                               + "game. Charon tells it about every disconnect and lobby error; when a\n"
                               + "client closes, Styx says why in a Windows notification and, if it is\n"
                               + "switched on for that reason below, starts the client again and Charon\n"
                               + "logs the character back in.\n\n"
                               + "How the client is started (XIVLauncher, or a script of your own) is set\n"
                               + "in Styx. While Styx runs with its 5006 switch on for this character,\n"
                               + "Charon's own 5006 relaunch above stands aside so the client is never\n"
                               + "started twice.");

        var styx = _autoLogin.Styx;
        ImGui.TextColored(styx.StyxRunning ? CharonTheme.StatusGreen : CharonTheme.TextDisabled,
            styx.StyxRunning ? "Styx is running on this PC" : "Styx is not running on this PC");

        var id = _autoLogin.RelaunchContentId;
        if (id == 0)
        {
            ImGui.TextColored(CharonTheme.TextDisabled, "Log a character in to set what Styx does for it.");
            return;
        }

        var settings = styx.SettingsFor(id);
        var changed = settings;
        ImGui.TextColored(CharonTheme.TextDim, "Start this character's client again when it closes because of:");
        ImGui.Indent();
        changed = StyxToggle("error 5006 (lobby connection failed)", changed, s => s.On5006, (s, v) => s with { On5006 = v });
        changed = StyxToggle("maintenance (error 1015) — tries again until it ends", changed, s => s.OnMaintenance, (s, v) => s with { OnMaintenance = v });
        changed = StyxToggle("a crash", changed, s => s.OnCrash, (s, v) => s with { OnCrash = v });
        changed = StyxToggle("a disconnect the game closed on", changed, s => s.OnDisconnect, (s, v) => s with { OnDisconnect = v });
        changed = StyxToggle("an expired login session", changed, s => s.OnSessionExpired, (s, v) => s with { OnSessionExpired = v });
        ImGui.Unindent();
        if (changed != settings)
            styx.Save(changed);

        if (styx.Problem.Length > 0)
            DrawStatusLine(styx.Problem, CharonTheme.StatusYellow);
    }

    private static Charon.Features.Styx.StyxSettings StyxToggle(string label, Charon.Features.Styx.StyxSettings settings,
        Func<Charon.Features.Styx.StyxSettings, bool> get,
        Func<Charon.Features.Styx.StyxSettings, bool, Charon.Features.Styx.StyxSettings> set)
    {
        var value = get(settings);
        return ImGui.Checkbox($"{label}##styx", ref value) ? set(settings, value) : settings;
    }

    // --- Auto Pillion ---

    private void DrawAutoPillionSection()
    {
        DrawPageHeader("Auto Pillion");

        var enabled = _config.AutoPillionEnabled;
        if (ImGui.Checkbox("Enabled##pillion", ref enabled))
        {
            _config.AutoPillionEnabled = enabled;
            _save();
        }
        CharonTheme.HelpMarker("Scan seats when a trusted party member mounts a multi-passenger mount\n"
                               + "and board automatically — no seat-2 spam.");

        var lanOnly = _config.LanMembersOnly;
        if (ImGui.Checkbox("LAN Members Only##pillion", ref lanOnly))
        {
            _config.LanMembersOnly = lanOnly;
            _save();
        }
        CharonTheme.HelpMarker("Only ride with / invite Daedalus LAN party members;\nskip the manual whitelist for pillion.");

        var delay = _config.PillionDelay;
        ImGui.SetNextItemWidth(160f);
        if (ImGui.SliderFloat("Invite Delay##pillion", ref delay, 0.0f, 5.0f, "%.1f s"))
        {
            _config.PillionDelay = delay;
            _save();
        }
        CharonTheme.HelpMarker("Wait after mounting before boarding starts,\nso the mount animation can finish.");

        var timeout = _config.SeatTimeout;
        ImGui.SetNextItemWidth(160f);
        if (ImGui.SliderFloat("Seat Timeout##pillion", ref timeout, 1.0f, 15.0f, "%.1f s"))
        {
            _config.SeatTimeout = timeout;
            _save();
        }
        CharonTheme.HelpMarker("Unanswered seat assignments are marked declined after this long.\nDeclined seats are never re-invited.");

        var notifyFull = _config.PillionFullNotify;
        if (ImGui.Checkbox("Notify when the mount is full##pillion", ref notifyFull))
        {
            _config.PillionFullNotify = notifyFull;
            _save();
        }
        CharonTheme.HelpMarker("Pop a notification once every passenger seat is taken, so you know "
                               + "the fleet is aboard without counting riders. Shows on the mount "
                               + "owner's screen only, once per mount-up.");

        var ridersWindow = _config.PillionRidersWindowEnabled;
        if (ImGui.Checkbox("Riders window while driving##pillion", ref ridersWindow))
        {
            _config.PillionRidersWindowEnabled = ridersWindow;
            _save();
        }
        CharonTheme.HelpMarker("A small window listing every seat and who is in it, shown while\n"
                               + "you drive a multi-seat mount. Closes itself on dismount.");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        DrawRiderList();
    }

    /// <summary>
    /// Mount rider list: live session seats when mounted, mock preview rows otherwise —
    /// the section stays designable/inspectable without a mount. Debug internals live in
    /// the collapsible Details tree below it.
    /// </summary>
    private void DrawRiderList()
    {
        var live = _pillion.SessionActive;
        ImGui.TextColored(CharonTheme.TextSecondary, "Mount Riders");
        if (live)
        {
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextDisabled,
                $"{_pillion.PassengerSeats + 1}-person mount · {_pillion.SeatsFilled}/{_pillion.PassengerSeats} filled");
        }
        else
        {
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextDisabled, "(mock preview — mount a multi-seat mount for live data)");
        }

        if (ImGui.BeginTable("riders", 3,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Seat", ImGuiTableColumnFlags.WidthFixed, 50f);
            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 110f);
            ImGui.TableSetupColumn("Rider", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();

            if (live)
            {
                foreach (var seat in _pillion.Seats)
                    DrawRiderRow(seat.Index, seat.Status, seat.AssignedName);
            }
            else
            {
                foreach (var (seatIndex, status, name) in MockRiders)
                    DrawRiderRow(seatIndex, status, name);
            }

            ImGui.EndTable();
        }

        // Collapsible debug internals for this feature.
        if (ImGui.TreeNode("Details##pillionDebug"))
        {
            ImGui.TextColored(CharonTheme.TextDisabled, $"Boarding: {ScrambleIn(_boardingStatus())}");
            if (live)
                ImGui.TextColored(CharonTheme.TextDisabled, $"Mount id: {_pillion.MountId}");

            ImGui.TextColored(CharonTheme.TextDisabled, "Raw seat data (game)");
            var raw = _rawSeatOccupancy();
            if (raw.Count == 0)
            {
                ImGui.TextColored(CharonTheme.TextDisabled, "  (not mounted)");
            }
            else
            {
                foreach (var (seatIndex, entityId, name) in raw)
                {
                    var id = _config.ScrambleNames ? "0x········" : $"0x{entityId:X8}";
                    ImGui.TextColored(CharonTheme.TextDisabled,
                        entityId == 0
                            ? $"  #{seatIndex}: empty"
                            : $"  #{seatIndex}: {id} {(name.Length > 0 ? Display(name) : "(unresolved)")}");
                }
            }

            ImGui.TreePop();
        }
    }

    private void DrawRiderRow(int seatIndex, SeatStatus status, string name)
    {
        var color = status switch
        {
            SeatStatus.Filled => CharonTheme.StatusGreen,
            SeatStatus.InvitePending => CharonTheme.StatusYellow,
            SeatStatus.Declined => CharonTheme.StatusRed,
            _ => CharonTheme.StatusGrey,
        };

        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextColored(CharonTheme.TextSecondary, $"#{seatIndex}");
        ImGui.TableNextColumn();
        ImGui.TextColored(color, status.ToString());
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(name.Length > 0 ? Display(name) : "—");
    }

    // --- Heal Watch ---

    private void DrawHealWatchSection()
    {
        DrawPageHeader("Heal Watch");

        var enabled = _config.HealWatchEnabled;
        if (ImGui.Checkbox("Enabled##healwatch", ref enabled))
        {
            _config.HealWatchEnabled = enabled;
            _save();
        }
        CharonTheme.HelpMarker("On a healer job, top up fleet toons from the Daedalus LAN vitals —\n"
                               + "including toons OUTSIDE your party. Stands down automatically while\n"
                               + "the Daedalus rotation is enabled.");

        var thresholdPct = _config.HealThreshold * 100f;
        ImGui.SetNextItemWidth(160f);
        if (ImGui.SliderFloat("Heal Below##healwatch", ref thresholdPct, 30f, 95f, "%.0f%%"))
        {
            _config.HealThreshold = thresholdPct / 100f;
            _save();
        }
        CharonTheme.HelpMarker("Heal anyone at or below this HP fraction (live HP is re-checked\nbefore every cast).");

        var emergencyPct = _config.EmergencyThreshold * 100f;
        ImGui.SetNextItemWidth(160f);
        if (ImGui.SliderFloat("Emergency##healwatch", ref emergencyPct, 10f, 60f, "%.0f%%"))
        {
            _config.EmergencyThreshold = emergencyPct / 100f;
            _save();
        }
        CharonTheme.HelpMarker("At or below this, a toon jumps the queue.");

        var outOfParty = _config.HealOutOfPartyOnly;
        if (ImGui.Checkbox("Out-of-party only##healwatch", ref outOfParty))
        {
            _config.HealOutOfPartyOnly = outOfParty;
            _save();
        }
        CharonTheme.HelpMarker("Skip toons in our own party — healing them is the rotation's job.");

        var maintainHot = _config.HealMaintainHot;
        if (ImGui.Checkbox("Maintain HoT / Shield##healwatch", ref maintainHot))
        {
            _config.HealMaintainHot = maintainHot;
            _save();
        }
        CharonTheme.HelpMarker("Keep the job's HoT/shield on damaged toons (WHM Regen, SCH Galvanize,\n"
                               + "AST Aspected Benefic). Recasts only when the status is about to expire —\n"
                               + "never clips a running one.");

        var raiseDead = _config.HealRaiseDead;
        if (ImGui.Checkbox("Raise dead toons##healwatch", ref raiseDead))
        {
            _config.HealRaiseDead = raiseDead;
            _save();
        }
        CharonTheme.HelpMarker("Hardcast raise on dead fleet toons (no swiftcast).\nSkips anyone who already has a raise pending.");

        // The receiving half of a raise: without this an unattended toon never answers the prompt,
        // so the raise is spent and the bot stays down. Belongs beside Raise even though it acts on
        // THIS toon rather than others.
        var acceptRevival = _config.AutoAcceptRevival;
        if (ImGui.Checkbox("Accept revival when raised##healwatch", ref acceptRevival))
        {
            _config.AutoAcceptRevival = acceptRevival;
            _save();
        }
        CharonTheme.HelpMarker("Answer the revival prompt on THIS toon when a raise lands.\n"
                               + "Unattended toons have nobody to click it, so the raise is wasted\n"
                               + "and they stay on the floor. Only ever fires while dead with a\n"
                               + "raise incoming — never guesses at other dialogs.");

        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextSecondary, ScrambleIn(_healStatus()));

        DrawHealLog();
    }

    private void DrawHealLog()
    {
        if (_healWatch.HealLog.Count == 0)
            return;

        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextSecondary, "Recent casts");
        foreach (var heal in _healWatch.HealLog)
        {
            var kind = heal.Kind switch
            {
                HealKind.Hot => "[HoT]",
                HealKind.Raise => "[RAISE]",
                _ => heal.Emergency ? "[EMERGENCY]" : "[heal]",
            };
            var color = heal.Kind == HealKind.Raise || heal.Emergency
                ? CharonTheme.StatusRed
                : CharonTheme.TextDisabled;
            ImGui.TextColored(color, $"{heal.TimeUtc:HH:mm:ss}  {Display(heal.Name)}  {kind}");
        }
    }

    // --- Group Management ---

    private void DrawGroupSection()
    {
        DrawPageHeader("Group Management");

        var partySize = Math.Max(_partySize(), 1); // solo counts as a party of one
        var full = partySize >= InviteManager.MaxPartySize;
        var roster = _roster.GetLanPartyMembers();
        var localName = _localName();
        var onlineCount = roster.Count(t => t.IsOnline);

        ImGui.TextColored(CharonTheme.TextSecondary, $"Group: {partySize}/{InviteManager.MaxPartySize}");
        if (_groupInvites.PendingCount > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.StatusYellow, $"· {_groupInvites.PendingCount} invites in flight");
        }

        ImGui.Spacing();

        // Mass invite — gold accent, full width; disabled at 8/8 or with nothing to invite.
        var canMass = !full && onlineCount > 0 && _roster.IsAvailable;
        if (!canMass) ImGui.BeginDisabled();
        ImGui.PushStyleColor(ImGuiCol.Button, CharonTheme.Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, CharonTheme.Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, CharonTheme.AccentSoft);
        ImGui.PushStyleColor(ImGuiCol.Text, CharonTheme.BgDeep);
        if (ImGui.Button("Mass Invite All", new Vector2(-1f, 0f)) && canMass)
            _groupInvites.InviteAll(roster, localName, _partySize(), _isInParty, DateTime.UtcNow);
        ImGui.PopStyleColor(4);
        if (!canMass) ImGui.EndDisabled();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(full
                ? "Party is full (8/8)"
                : _roster.IsAvailable
                    ? "Invite every online LAN toon not already grouped (staggered).\nTheir Charon auto-accept does the rest."
                    : "Daedalus LAN roster unavailable");

        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextSecondary, $"LAN Party ({onlineCount} online)");

        if (roster.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextDisabled, "No LAN roster — is Daedalus running with the LAN coordinator on?");
        }
        else if (ImGui.BeginTable("lanparty", 4,
                     ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("##dot", ImGuiTableColumnFlags.WidthFixed, 16f);
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthFixed, 150f);
            ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.WidthFixed, 90f);
            ImGui.TableSetupColumn("##action", ImGuiTableColumnFlags.WidthStretch);

            foreach (var toon in roster)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(toon.IsOnline ? CharonTheme.StatusGreen : CharonTheme.StatusGrey,
                    toon.IsOnline ? "●" : "○");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Display(toon.CharacterName));
                ImGui.TableNextColumn();
                ImGui.TextColored(CharonTheme.TextSecondary, toon.World.Length > 0 ? toon.World : "—");
                ImGui.TableNextColumn();

                var isSelf = toon.CharacterName.Equals(localName, StringComparison.OrdinalIgnoreCase);
                if (isSelf)
                    ImGui.TextColored(CharonTheme.TextDisabled, "You");
                else if (_isInParty(toon.CharacterName))
                    ImGui.TextColored(CharonTheme.StatusGreen, "In Group");
                else if (!toon.IsOnline)
                    ImGui.TextColored(CharonTheme.TextDisabled, "Offline");
                else if (full)
                    ImGui.TextColored(CharonTheme.TextDisabled, "Party full");
                else if (ImGui.SmallButton($"Invite##inv{toon.CharacterName}"))
                    _groupInvites.InviteSingle(toon, DateTime.UtcNow);
            }

            ImGui.EndTable();
        }

        if (_groupInvites.InviteLog.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(CharonTheme.TextSecondary, "Invites sent");
            foreach (var entry in _groupInvites.InviteLog)
            {
                ImGui.TextColored(entry.Success ? CharonTheme.TextDisabled : CharonTheme.StatusRed,
                    $"{entry.TimeUtc.ToLocalTime():HH:mm:ss}  {ScrambleIn(entry.Detail)}");
            }
        }
    }

    // --- Fleet Follow ---

    private void DrawFollowSection()
    {
        DrawPageHeader("Fleet Follow");

        // This box's own follow state (it may have been commanded to follow someone).
        if (_followManager.Following)
        {
            ImGui.TextColored(CharonTheme.StatusGreen, $"● This toon: {ScrambleIn(_followFleetStatus())}");
            ImGui.SameLine();
            if (ImGui.SmallButton("Stop##followself"))
                _followCommands.Stop(_localName());
        }
        else
        {
            ImGui.TextColored(CharonTheme.TextDisabled, "This toon: not following anyone");
        }

        // Follow settings.
        var distance = _config.FollowDistance;
        ImGui.SetNextItemWidth(160f);
        if (ImGui.SliderFloat("Follow Distance##follow", ref distance, 1.0f, 8.0f, "%.1f y"))
        {
            _config.FollowDistance = distance;
            _save();
        }
        CharonTheme.HelpMarker("How close a follower trails its leader before it stops moving.");

        var leash = _config.FollowCombatLeash;
        ImGui.SetNextItemWidth(160f);
        if (ImGui.SliderFloat("Combat Leash##follow", ref leash, 2.0f, 30.0f, "%.0f y"))
        {
            _config.FollowCombatLeash = leash;
            _save();
        }
        CharonTheme.HelpMarker("Slack while in ordinary combat: the follower holds position until you get\n"
                               + "this far away, so a melee toon can stay on its target instead of being\n"
                               + "dragged out of range. Once you pass it, the toon closes all the way back\n"
                               + "to Follow Distance. Set at or below Follow Distance to follow tightly.\n"
                               + "Boss fights are unaffected — those hand movement to BMR entirely.");

        var stopInBoss = _config.FollowStopInBossFight;
        if (ImGui.Checkbox("Stop in boss fights##follow", ref stopInBoss))
        {
            _config.FollowStopInBossFight = stopInBoss;
            _save();
        }
        CharonTheme.HelpMarker("Pause following only while IN COMBAT during a BMR boss module (both true) —\n"
                               + "pre-pull and normal (non-boss) combat keep following. When it pauses,\n"
                               + "movement is handed to BossMod for the fight, then resumes automatically.");

        var reachCheck = _config.FollowReachabilityCheck;
        if (ImGui.Checkbox("Skip unreachable leaders##follow", ref reachCheck))
        {
            _config.FollowReachabilityCheck = reachCheck;
            _save();
        }
        CharonTheme.HelpMarker("Check the navmesh before pathing. If the leader took a portal or teleport\n"
                               + "stone and landed somewhere you can't walk to, hold instead of running at\n"
                               + "a wall — and resume the moment they're reachable again.");

        var autoSprint = _config.AutoSprintEnabled;
        if (ImGui.Checkbox("Sprint out of combat##follow", ref autoSprint))
        {
            _config.AutoSprintEnabled = autoSprint;
            _save();
        }
        CharonTheme.HelpMarker("Sprint whenever this toon is moving and out of combat, so followers "
                               + "keep up instead of walking. Never in combat (the rotation owns the "
                               + "action queue there) and never while mounted.");

        var takePortals = _config.FollowTakePortals;
        if (ImGui.Checkbox("Take the leader's portal##follow", ref takePortals))
        {
            _config.FollowTakePortals = takePortals;
            _save();
        }
        CharonTheme.HelpMarker("When the leader ports out of reach (raid arena transitions), walk to the\n"
                               + "spot they ported FROM and click the same portal. Only fires while the\n"
                               + "leader is unreachable — never clicks anything during normal following.");

        ImGui.Spacing();

        // Sender controls — command the fleet to follow this toon.
        var roster = _roster.GetLanPartyMembers();
        var localName = _localName();
        var onlineCount = roster.Count(t => t.IsOnline && !t.CharacterName.Equals(localName, StringComparison.OrdinalIgnoreCase));
        var canCommand = onlineCount > 0 && _roster.IsAvailable;

        if (!canCommand) ImGui.BeginDisabled();
        ImGui.PushStyleColor(ImGuiCol.Button, CharonTheme.Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, CharonTheme.Accent);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, CharonTheme.AccentSoft);
        ImGui.PushStyleColor(ImGuiCol.Text, CharonTheme.BgDeep);
        if (ImGui.Button("Follow Me (All)", new Vector2(-1f, 0f)) && canCommand)
            _followCommands.FollowAll();
        ImGui.PopStyleColor(4);
        if (!canCommand) ImGui.EndDisabled();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(_roster.IsAvailable
                ? "Tell every online LAN toon to follow this character (over the LAN relay)."
                : "Daedalus LAN roster/relay unavailable");

        ImGui.SameLine();
        if (ImGui.Button("Stop All##follow"))
            _followCommands.StopAll();

        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextSecondary, $"LAN Party ({onlineCount} online)");

        if (roster.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextDisabled, "No LAN roster — is Daedalus running with the LAN coordinator on?");
        }
        else if (ImGui.BeginTable("followparty", 4,
                     ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("##dot", ImGuiTableColumnFlags.WidthFixed, 16f);
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthFixed, 160f);
            ImGui.TableSetupColumn("##action", ImGuiTableColumnFlags.WidthFixed, 120f);
            ImGui.TableSetupColumn("Following", ImGuiTableColumnFlags.WidthStretch);

            foreach (var toon in roster)
            {
                var isSelf = toon.CharacterName.Equals(localName, StringComparison.OrdinalIgnoreCase);

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextColored(toon.IsOnline ? CharonTheme.StatusGreen : CharonTheme.StatusGrey,
                    toon.IsOnline ? "●" : "○");
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(Display(toon.CharacterName));
                ImGui.TableNextColumn();

                if (isSelf)
                {
                    ImGui.TextColored(CharonTheme.TextDisabled, "You");
                }
                else if (!toon.IsOnline)
                {
                    ImGui.TextColored(CharonTheme.TextDisabled, "Offline");
                }
                else
                {
                    if (ImGui.SmallButton($"Follow##f{toon.CharacterName}"))
                        _followCommands.Follow(toon.CharacterName);
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"Stop##s{toon.CharacterName}"))
                        _followCommands.Stop(toon.CharacterName);
                }

                // Who that toon is following, as reported by its own box. Null means it hasn't
                // reported recently — shown as unknown rather than guessed at, since a stale leader
                // is worse than admitting we don't know.
                ImGui.TableNextColumn();
                var following = _reportedFollowLeader(toon.CharacterName);
                if (following == null)
                    ImGui.TextColored(CharonTheme.TextDisabled, toon.IsOnline ? "?" : "");
                else if (following.Length == 0)
                    ImGui.TextColored(CharonTheme.TextDisabled, "—");
                else
                    ImGui.TextColored(CharonTheme.StatusGreen, $"→ {Display(following)}");
            }

            ImGui.EndTable();
        }

        if (!_roster.IsAvailable)
            ImGui.TextColored(CharonTheme.TextDisabled,
                "Cross-box follow needs the Daedalus LAN relay. /charon follow <name> drives this box locally.");
    }

    // --- Fleet Leader ---

    /// <summary>
    /// Designate one toon as fleet leader and give it fleet-wide commands. The designation is what
    /// makes the commands safe: every box only obeys the leader it has configured, so a stray
    /// broadcast from an alt can't drag the fleet out of a duty.
    /// </summary>
    private void DrawFleetLeaderSection()
    {
        DrawPageHeader("Fleet Leader");

        var localName = _localName();
        var leader = _config.FleetLeaderName;
        var isLeader = leader.Length > 0 && leader.Equals(localName, StringComparison.OrdinalIgnoreCase);

        if (leader.Length == 0)
        {
            ImGui.TextColored(CharonTheme.StatusYellow, "No fleet leader set.");
            ImGui.TextColored(CharonTheme.TextDisabled,
                "Set the SAME toon on every box — that's the only toon whose commands are obeyed.");
        }
        else
        {
            ImGui.TextColored(isLeader ? CharonTheme.StatusGreen : CharonTheme.TextSecondary,
                isLeader ? $"● Fleet leader: {Display(leader)} (this toon)" : $"Fleet leader: {Display(leader)}");
        }

        ImGui.Spacing();

        // Pick from the LAN roster. Choosing here BROADCASTS to every box, so the leader only has
        // to be chosen once instead of set by hand on eight clients.
        var roster = _roster.GetLanPartyMembers();
        ImGui.SetNextItemWidth(200f);
        if (ImGui.BeginCombo("Fleet leader##pickleader", leader.Length > 0 ? Display(leader) : "(none)"))
        {
            if (ImGui.Selectable("(none)", leader.Length == 0))
                SetFleetLeader(string.Empty);

            // This toon first, even when the LAN roster is unavailable.
            if (localName.Length > 0 && !roster.Any(t => t.CharacterName.Equals(localName, StringComparison.OrdinalIgnoreCase)))
            {
                if (ImGui.Selectable($"{Display(localName)} (this toon)", isLeader))
                    SetFleetLeader(localName);
            }

            foreach (var toon in roster)
            {
                if (toon.CharacterName.Length == 0)
                    continue;

                var isThisToon = toon.CharacterName.Equals(localName, StringComparison.OrdinalIgnoreCase);
                var label = isThisToon
                    ? $"{Display(toon.CharacterName)} (this toon)"
                    : Display(toon.CharacterName);

                if (ImGui.Selectable($"{label}##leaderopt{toon.CharacterName}",
                        toon.CharacterName.Equals(leader, StringComparison.OrdinalIgnoreCase)))
                    SetFleetLeader(toon.CharacterName);

                if (!toon.IsOnline)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(CharonTheme.TextDisabled, "(offline)");
                }
            }

            ImGui.EndCombo();
        }
        CharonTheme.HelpMarker("Picking here sets the fleet leader on THIS box and broadcasts it to\n"
                               + "every other Charon on the LAN, so you only choose once.\n"
                               + "Clearing it is local only.");

        if (roster.Count == 0)
            ImGui.TextColored(CharonTheme.TextDisabled,
                "No LAN roster — only this toon is listed. Is Daedalus running with the LAN coordinator on?");

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        // --- Fleet commands (leader only) ---
        ImGui.TextColored(CharonTheme.TextSecondary, "Fleet commands");

        if (!isLeader)
        {
            ImGui.TextColored(CharonTheme.TextDisabled, leader.Length == 0
                ? "Set a fleet leader to use these."
                : $"Only {Display(leader)} can issue these. This toon obeys them.");
        }
        else
        {
            ImGui.PushStyleColor(ImGuiCol.Button, CharonTheme.Accent);
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, CharonTheme.Accent);
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, CharonTheme.AccentSoft);
            ImGui.PushStyleColor(ImGuiCol.Text, CharonTheme.BgDeep);
            if (ImGui.Button("Leave Duty (My Party)", new Vector2(-1f, 0f)))
                ImGui.OpenPopup("fleetLeaveDutyConfirm");
            ImGui.PopStyleColor(4);
            CharonTheme.HelpMarker("Leave the current duty on this toon and everyone in YOUR PARTY.\n"
                                   + "Toons in a different group — off running their own dungeon —\n"
                                   + "are not affected, and a party holding anyone outside the fleet\n"
                                   + "stays put.");

            if (ImGui.BeginPopupModal("fleetLeaveDutyConfirm", ImGuiWindowFlags.AlwaysAutoResize))
            {
                ImGui.TextUnformatted("Leave the current duty on everyone in your party?");
                ImGui.TextColored(CharonTheme.TextSecondary,
                    "Fleet toons in a DIFFERENT group are not affected.");
                ImGui.TextColored(CharonTheme.TextSecondary,
                    "A party holding anyone outside the fleet stays put.");
                ImGui.Spacing();

                if (ImGui.Button("Leave Duty", new Vector2(120f, 0)))
                {
                    _fleetCommands.LeaveDuty();
                    ImGui.CloseCurrentPopup();
                }
                ImGui.SameLine();
                if (ImGui.Button("Cancel", new Vector2(120f, 0)))
                    ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
        }

        ImGui.Spacing();
        var obey = _config.FleetLeaveDutyEnabled;
        if (ImGui.Checkbox("Obey the fleet leader's Leave Duty", ref obey))
        {
            _config.FleetLeaveDutyEnabled = obey;
            _save();
        }
        CharonTheme.HelpMarker("Untick on a toon that should never be pulled out of a duty automatically.");

        var promote = _config.FleetAutoPromoteLeader;
        if (ImGui.Checkbox("Give party lead back to the fleet leader", ref promote))
        {
            _config.FleetAutoPromoteLeader = promote;
            _save();
        }
        CharonTheme.HelpMarker("A disconnect moves party leadership to another member — usually a bot —\n"
                               + "and it never comes back on its own. When this toon is holding lead and\n"
                               + "the fleet leader is back online in the party, it hands it over.\n"
                               + "Only the current party leader can promote, so this acts on whichever\n"
                               + "box inherited it.");

        ImGui.Spacing();
        DrawStatusLine($"Last: {ScrambleIn(_dutyExitStatus())}", CharonTheme.TextDisabled);

        if (!_roster.IsAvailable)
            ImGui.TextColored(CharonTheme.TextDisabled,
                "Fleet commands need the Daedalus LAN relay — without it only this toon responds.");
    }

    /// <summary>Designate the leader — the plugin applies it here and broadcasts it to the fleet.</summary>
    private void SetFleetLeader(string characterName) => _fleetCommands.SetLeader(characterName);

    // --- FC Chest Management ---

    private void DrawFcChestSection()
    {
        DrawPageHeader("FC Chest Management");

        var autoOpen = _config.FcChestWindowAutoOpen;
        if (ImGui.Checkbox("Pop a window when the FC chest opens", ref autoOpen))
        {
            _config.FcChestWindowAutoOpen = autoOpen;
            _save();
        }
        CharonTheme.HelpMarker("Automatically open a small FC Chest window next to the game's chest,\n"
                               + "so the entrust/withdraw tools are right there.");

        var chestIpc = _config.ChestIpcExecuteEnabled;
        if (ImGui.Checkbox("Let other plugins take from and put into the FC chest", ref chestIpc))
        {
            _config.ChestIpcExecuteEnabled = chestIpc;
            _save();
        }
        CharonTheme.HelpMarker("Lets another plugin ask Charon to withdraw items from the free company\n"
                               + "chest, or deposit them back, while the chest is open (Hephaestus takes\n"
                               + "materials; Argus takes repair kits and returns the unused ones). Reading what\n"
                               + "the chest holds is always allowed; this is only the moving. Separate from the\n"
                               + "retainer switch on purpose: the chest belongs to the whole free company. Off by default.");

        ImGui.Spacing();
        FcChestView.DrawBody(_config, _save, _fcChest);
    }

    // --- Gear Equipper ---

    private void DrawGearSection()
    {
        DrawPageHeader("Gear Equipper");

        var upgrades = _gear.GetUpgradePreview();
        var busy = _gear.Busy; // snapshot: a button press flips this mid-draw and unbalances BeginDisabled

        ImGui.TextColored(CharonTheme.TextSecondary,
            upgrades.Count == 0
                ? "No upgrades available — wearing the best gear in the bags and armoury."
                : $"{upgrades.Count} {(upgrades.Count == 1 ? "upgrade" : "upgrades")} available:");

        if (upgrades.Count > 0)
            DrawUpgradeTable(upgrades);

        ImGui.Spacing();

        if (busy) ImGui.BeginDisabled();
        if (ImGui.Button("Equip upgrades") && !busy)
            _gear.StartEquipPass();
        if (busy) ImGui.EndDisabled();
        CharonTheme.HelpMarker("Equips the list above, one piece at a time, re-checking after each.\n"
                               + "Upgrades sitting in your bags move into the armoury first, so the\n"
                               + "gear they replace lands in the armoury instead of your bags.");

        ImGui.Spacing();
        DrawArmouryCleanup(busy);
        DrawKeepList();

        if (_gear.Status.Length > 0 && _gear.Status != "idle")
            ImGui.TextColored(CharonTheme.StatusYellow, _gear.Status);
        if (_gear.LastOperation.Length > 0)
            ImGui.TextColored(CharonTheme.TextDisabled, _gear.LastOperation);

        ImGui.Spacing();
        ImGui.Separator();
        ImGui.Spacing();

        var armouryOnly = _config.GearArmouryOnly;
        if (ImGui.Checkbox("Armoury only (skip the main bags)", ref armouryOnly))
        {
            _config.GearArmouryOnly = armouryOnly;
            _save();
        }
        CharonTheme.HelpMarker("Off by default: dungeon and SealBreaker loot lands in your main bags,\n"
                               + "so those need scanning too. Tick this to consider armoury gear only.");

        var updateGearset = _config.GearUpdateGearsetAfterPass;
        if (ImGui.Checkbox("Update the active gearset after equipping", ref updateGearset))
        {
            _config.GearUpdateGearsetAfterPass = updateGearset;
            _save();
        }
        CharonTheme.HelpMarker("Saves the newly worn pieces onto your current gearset, so swapping\n"
                               + "jobs and back keeps the upgrades.");

        var ipcEnabled = _config.GearIpcEnabled;
        if (ImGui.Checkbox("Allow other plugins to ask (IPC)", ref ipcEnabled))
        {
            _config.GearIpcEnabled = ipcEnabled;
            _save();
        }
        CharonTheme.HelpMarker("Exposes the upgrade count and equip request to SealBreaker, which uses\n"
                               + "them after a duty and before Expert Delivery so drops get worn, not\n"
                               + "turned in.");

        var executeEnabled = _config.GearIpcExecuteEnabled;
        if (ImGui.Checkbox("Let other plugins actually equip", ref executeEnabled))
        {
            _config.GearIpcExecuteEnabled = executeEnabled;
            _save();
        }
        CharonTheme.HelpMarker("Off = preview only: requests are logged and declined, and the caller\n"
                               + "falls back to the game's Equip Recommended. Turn this on once the\n"
                               + "preview list above matches what you'd equip by hand.");

        if (!_config.GearIpcExecuteEnabled)
            ImGui.TextColored(CharonTheme.StatusYellow,
                "Preview mode — the button above still works; only plugin requests are declined.");
    }

    /// <summary>
    /// Armoury cleanup: the full list of what would leave, each row vetoable. A vetoed item stays
    /// listed (greyed, ticked) so the veto can be undone — it must never just vanish.
    /// </summary>
    private void DrawArmouryCleanup(bool busy)
    {
        var rows = _gear.GetCleanupPreview();
        var evicting = rows.Count(r => !r.Kept);

        if (!ImGui.CollapsingHeader($"Armoury cleanup — {evicting} to remove###gearCleanup"))
            return;

        if (rows.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextDisabled,
                "Nothing to clean: every armoury item belongs to a gearset.");
            ImGui.TextColored(CharonTheme.TextDisabled,
                "(If you've just logged in, open your gearset list once so the game loads it.)");
            return;
        }

        ImGui.TextColored(CharonTheme.TextSecondary,
            "These armoury items aren't in any saved gearset. Tick Keep to protect one.");

        if (ImGui.BeginTable("gearCleanupRows", 3,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit
                | ImGuiTableFlags.ScrollY, new Vector2(0, 160)))
        {
            ImGui.TableSetupColumn("Keep", ImGuiTableColumnFlags.WidthFixed, 42f);
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Stacks", ImGuiTableColumnFlags.WidthFixed, 50f);
            ImGui.TableHeadersRow();

            foreach (var row in rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var kept = row.Kept;
                if (ImGui.Checkbox($"##keep{row.ItemId}", ref kept))
                    SetItemKept(row.ItemId, kept);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(kept
                        ? "Protected — cleanup will leave this in the armoury"
                        : "Protect this item from cleanup (every stack of it)");

                ImGui.TableNextColumn();
                ImGui.TextColored(row.Kept ? CharonTheme.TextDisabled : CharonTheme.TextSecondary, row.Name);
                if (row.ExpBonus.Length > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(CharonTheme.Accent, "[EXP]");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{row.ExpBonus}\nProtected by default — untick Keep to let it go.");
                }

                ImGui.TableNextColumn();
                ImGui.TextColored(CharonTheme.TextDisabled, row.StackCount.ToString());
            }

            ImGui.EndTable();
        }

        if (busy || evicting == 0) ImGui.BeginDisabled();
        if (ImGui.Button($"Move {evicting} to bags") && !busy && evicting > 0)
            ImGui.OpenPopup("gearCleanupConfirm");
        if (busy || evicting == 0) ImGui.EndDisabled();
        CharonTheme.HelpMarker("Moves the unticked items above back into your bags.\n"
                               + "Gearset gear is never touched, and soul crystals always stay put.");

        // Confirm modal — on a main's armoury this is one click from moving hundreds of items,
        // and the only things standing between them and your bags are your saved gearsets.
        if (ImGui.BeginPopupModal("gearCleanupConfirm", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted($"Move {evicting} armoury item(s) to your bags?");
            ImGui.TextColored(CharonTheme.TextSecondary,
                "Everything not referenced by a saved gearset goes, including glamour");
            ImGui.TextColored(CharonTheme.TextSecondary,
                "pieces and gear for jobs you have no gearset for.");

            // Bag space is the practical limit — 283 items do not fit in four bags, and the run
            // would stop partway with full bags. Say so BEFORE the click, not after.
            var bagSpace = _gear.CountFreeBagSlots();
            if (evicting > bagSpace)
                ImGui.TextColored(CharonTheme.StatusYellow,
                    $"Only {bagSpace} free bag slot(s) — it will move what fits and stop.");

            ImGui.Spacing();
            if (ImGui.Button("Confirm", new Vector2(120f, 0)))
            {
                _gear.StartArmouryCleanup();
                ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel", new Vector2(120f, 0)))
                ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }

        var keptCount = rows.Count - evicting;
        if (keptCount > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextDisabled,
                $"{keptCount} kept");
        }
    }

    /// <summary>
    /// The keep list in full — including items NOT currently in the armoury, which never appear in
    /// the cleanup preview. Without this a stray Keep click is invisible and permanent: the item
    /// leaves the armoury, its row disappears, and the protection silently persists forever.
    /// </summary>
    private void DrawKeepList()
    {
        var kept = _gear.GetKeptItems();

        if (!ImGui.CollapsingHeader($"Protected from cleanup — {kept.Count} item(s)###gearKeepList"))
            return;

        if (kept.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextDisabled, "Nothing protected. Tick Keep on a cleanup row to add one.");
            return;
        }

        ImGui.TextColored(CharonTheme.TextSecondary,
            "Armoury cleanup will never move these. Ticked one by mistake? Remove it here.");

        if (ImGui.BeginTable("gearKeepRows", 3,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit
                | ImGuiTableFlags.ScrollY, new Vector2(0, 140)))
        {
            ImGui.TableSetupColumn("##remove", ImGuiTableColumnFlags.WidthFixed, 28f);
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Where", ImGuiTableColumnFlags.WidthFixed, 80f);
            ImGui.TableHeadersRow();

            foreach (var row in kept)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                if (ImGui.SmallButton($"x##unkeep{row.ItemId}"))
                    SetItemKept(row.ItemId, false);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Stop protecting this item");

                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Name);
                if (row.ExpBonus.Length > 0)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(CharonTheme.Accent, "[EXP]");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip($"{row.ExpBonus}\nProtected by default.");
                }

                ImGui.TableNextColumn();
                ImGui.TextColored(row.InArmoury ? CharonTheme.TextSecondary : CharonTheme.TextDisabled,
                    row.InArmoury ? "armoury" : "elsewhere");
            }

            ImGui.EndTable();
        }

        var missingDefaults = ExpBonusItems.ItemIds
            .Where(id => !_config.GearNeverEvictItemIds.Contains(id))
            .ToList();
        if (missingDefaults.Count == 0)
            return;

        if (ImGui.Button($"Restore EXP gear protection ({missingDefaults.Count})"))
        {
            foreach (var id in missingDefaults)
                _config.GearNeverEvictItemIds.Add(id);
            _save();
            _gear.InvalidatePreview();
        }
        CharonTheme.HelpMarker("Re-protects the EXP-bonus gear (Brand-new Ring, the pre-order\n"
                               + "earrings, and friends) that ships protected by default.");
    }

    /// <summary>Add/remove an item from the never-evict list and refresh the preview at once.</summary>
    private void SetItemKept(uint itemId, bool kept)
    {
        if (kept)
        {
            if (!_config.GearNeverEvictItemIds.Contains(itemId))
                _config.GearNeverEvictItemIds.Add(itemId);
        }
        else
        {
            _config.GearNeverEvictItemIds.Remove(itemId);
        }

        _save();
        _gear.InvalidatePreview(); // otherwise the tick doesn't show for up to half a second
    }

    private static void DrawUpgradeTable(IReadOnlyList<GearUpgrade> upgrades)
    {
        if (!ImGui.BeginTable("gearUpgrades", 4,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            return;

        ImGui.TableSetupColumn("Slot", ImGuiTableColumnFlags.WidthFixed, 75f);
        ImGui.TableSetupColumn("Wearing", ImGuiTableColumnFlags.WidthFixed, 150f);
        ImGui.TableSetupColumn("Upgrade", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("ilvl", ImGuiTableColumnFlags.WidthFixed, 50f);
        ImGui.TableHeadersRow();

        foreach (var upgrade in upgrades)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(CharonTheme.TextSecondary, upgrade.Slot.ToString());
            ImGui.TableNextColumn();
            if (upgrade.Replacing == null)
                ImGui.TextColored(CharonTheme.TextDisabled, "(empty)");
            else
                ImGui.TextUnformatted(upgrade.Replacing.Name);
            ImGui.TableNextColumn();
            ImGui.TextColored(CharonTheme.Accent, upgrade.Item.Name);
            ImGui.TableNextColumn();
            if (upgrade.IlvlGain > 0)
            {
                ImGui.TextColored(CharonTheme.StatusGreen, $"+{upgrade.IlvlGain}");
            }
            else
            {
                // Same item level, better stats for this job — the usual case at max level.
                ImGui.TextColored(CharonTheme.Accent, "stats");
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Same item level, but a better stat spread for this job.");
            }
        }

        ImGui.EndTable();
    }

    // --- Loot (read-only preview) ---

    /// <summary>
    /// What Charon WOULD roll on the current loot window. Nothing is clicked — this exists to check
    /// item resolution and the rules against real drops before rolling is ever enabled.
    /// </summary>
    private void DrawLootSection()
    {
        DrawPageHeader("Loot");

        ImGui.TextColored(CharonTheme.StatusYellow, "Read-only: decisions are shown, nothing is rolled.");
        ImGui.Spacing();

        var watching = _config.LootRollEnabled;
        if (ImGui.Checkbox("Work out rolls for loot", ref watching))
        {
            _config.LootRollEnabled = watching;
            _save();
        }
        CharonTheme.HelpMarker("Evaluate the loot window and show what each item would get. "
                               + "Turning this off stops it thinking about loot entirely.");

        var gap = _config.LootPassBelowIlvlGap;
        ImGui.SetNextItemWidth(160f);
        if (ImGui.SliderInt("Pass below (item levels)##loot", ref gap, 0, 100))
        {
            _config.LootPassBelowIlvlGap = gap;
            _save();
        }
        CharonTheme.HelpMarker("Gear more than this many item levels below what this job wears is passed on.");

        ImGui.Spacing();
        var pending = _lootWatcher.Pending;
        if (pending.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextDisabled, "No loot pending.");
        }
        else if (ImGui.BeginTable("lootRows", 3,
                     ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Would", ImGuiTableColumnFlags.WidthFixed, 70f);
            ImGui.TableSetupColumn("Why", ImGuiTableColumnFlags.WidthFixed, 220f);
            ImGui.TableHeadersRow();

            foreach (var row in pending)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Name);
                ImGui.TableNextColumn();
                ImGui.TextColored(RollColour(row.Action), row.Action.ToString());
                ImGui.TableNextColumn();
                ImGui.TextColored(CharonTheme.TextSecondary, row.Reason);
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        DrawStatusLine(_lootStatus(), CharonTheme.TextDisabled);
    }

    private static Vector4 RollColour(Charon.Features.Loot.RollAction action) => action switch
    {
        Charon.Features.Loot.RollAction.Need => CharonTheme.StatusGreen,
        Charon.Features.Loot.RollAction.Greed => CharonTheme.Accent,
        Charon.Features.Loot.RollAction.Pass => CharonTheme.TextDisabled,
        _ => CharonTheme.TextSecondary,
    };

    // --- Collect (unlearned collectibles) ---

    /// <summary>
    /// Collectibles sitting unlearned in the bags, each with its own Collect button. These arrive
    /// with no looting involved — MSQ rewards, trust runs, AutoDuty runs — so an unattended toon
    /// accumulates them for weeks. Nothing is consumed without a click.
    /// </summary>
    private void DrawCollectSection()
    {
        DrawPageHeader("Collect");

        var rows = _collection.GetUnlearned();

        ImGui.TextColored(CharonTheme.TextSecondary, rows.Count == 0
            ? "Nothing unlearned in the bags."
            : $"{rows.Count} collectible(s) in the bags you haven't learned:");
        CharonTheme.HelpMarker("Mounts, minions, Triple Triad cards, orchestrion rolls, emotes and "
                               + "hairstyles you don't own yet. Duplicates never appear — the game "
                               + "won't relearn one, so anything worth selling stays untouched.\n\n"
                               + "The exception is Bozjan field records: the game offers no way "
                               + "to check whether one is already registered, so they are always "
                               + "listed, marked, and never auto-collected.");

        var auto = _config.AutoCollectEnabled;
        if (ImGui.Checkbox("Auto-collect", ref auto))
        {
            _config.AutoCollectEnabled = auto;
            _save();
        }
        CharonTheme.HelpMarker("Learns these on its own — out of combat, one every 1.5s.\n"
                               + "NEVER fashion accessories or chocobo barding: an unlearned one can\n"
                               + "be worth millions and collecting consumes it, so those two kinds\n"
                               + "always keep the manual button. Bozjan field records are skipped\n"
                               + "too — nothing can tell whether one is already registered.\n"
                               + "Anything the game refuses is skipped for the session (Refresh retries).");
        if (auto)
        {
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextDisabled, _collection.AutoStatus);
        }

        if (rows.Count > 0 && ImGui.BeginTable("collectRows", 3,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit
                | ImGuiTableFlags.ScrollY, new Vector2(0, 220)))
        {
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 120f);
            ImGui.TableSetupColumn("##action", ImGuiTableColumnFlags.WidthFixed, 74f);
            ImGui.TableHeadersRow();

            foreach (var row in rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Name);
                // No unlock check exists for this kind, so "unlearned" is an assumption, not a
                // fact. Saying so beats hiding the item AND beats implying a certainty we lack.
                var unverified = Charon.Features.Loot.CollectibleKinds.UnverifiedUnlock.Contains(row.ActionKind);
                if (unverified)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(CharonTheme.TextDisabled, "(registration unknown)");
                    if (ImGui.IsItemHovered())
                        ImGui.SetTooltip("The game exposes no way to ask whether this record is already\n"
                                         + "registered, so Charon can't tell a new one from a duplicate.\n"
                                         + "Check the Field Records menu before using it.");
                }
                ImGui.TableNextColumn();
                ImGui.TextColored(CharonTheme.TextSecondary, row.Category);
                ImGui.TableNextColumn();
                var here = _collection.CanCollectHere(row);
                var manualOnly = Charon.Features.Loot.CollectibleKinds.ManualOnly.Contains(row.ActionKind);
                if (!here) ImGui.BeginDisabled();
                if (ImGui.SmallButton($"Collect##collect{row.Container}_{row.Slot}") && here)
                    _collection.TryCollect(row.ItemId, row.ActionKind, highQuality: false);
                if (!here) ImGui.EndDisabled();
                if (!here && ImGui.IsItemHovered())
                    ImGui.SetTooltip("Only usable in the Occult Crescent (South Horn or North Horn)");
                else if (manualOnly && ImGui.IsItemHovered())
                    ImGui.SetTooltip("Manual only — this kind can be worth real gil unlearned,\nand collecting consumes it. Auto-collect never touches it.");
                else if (unverified && ImGui.IsItemHovered())
                    ImGui.SetTooltip("Manual only — Charon can't verify whether this one is already\nregistered, so auto-collect never touches it.");
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        if (ImGui.Button("Refresh"))
        {
            _collection.Invalidate();
            _collection.ResetAutoRefusals();
        }
        CharonTheme.HelpMarker("The list refreshes on its own every second — this is only for impatience.");

        ImGui.Spacing();
        DrawStatusLine(_collection.Status, CharonTheme.TextDisabled);
    }

    // --- Power level: Quick Kill ---

    /// <summary>
    /// Two roles on one per-box toggle: KILL for the carry (aim its rotation at whatever is fighting
    /// the fleet) and TAG for a toon being carried (one ranged hit per mob).
    /// </summary>
    private void DrawQuickKillSection()
    {
        DrawPageHeader("Quick Kill");

        // Per CHARACTER: every client on a PC shares one Charon.json, so a plain field would make
        // the Machinist carry and a hand-played toon on the same PC share one role.
        var contentId = _localContentId();
        var setting = _config.QuickKillFor(contentId);
        ImGui.TextColored(CharonTheme.TextSecondary, contentId == 0
            ? "Log in to set this character's role."
            : $"For {Display(_localName())} only — every character keeps its own setting.");

        var enabled = setting.Enabled;
        if (ImGui.Checkbox("Enabled##quickkill", ref enabled) && contentId != 0)
        {
            setting.Enabled = enabled;
            _save();
        }
        CharonTheme.HelpMarker("Only ever acts on mobs ALREADY fighting your party or a fleet toon,\n"
                               + "so it never pulls anything. Set per character: pick the role this toon\n"
                               + "plays below.");

        ImGui.Spacing();
        var mode = setting.Mode;
        if (ImGui.RadioButton("Kill — this toon is the carry##qkmode", mode == 0) && contentId != 0)
        {
            setting.Mode = 0;
            _save();
        }
        CharonTheme.HelpMarker("Targets whatever is fighting the fleet — nearest first, and it sticks\n"
                               + "with a mob until it dies — so this toon's own rotation (Daedalus,\n"
                               + "RSR...) kills it. Rotations only fire once their toon is in combat,\n"
                               + "so if this one isn't yet, Quick Kill opens with ONE ranged shot and\n"
                               + "the rotation does everything after that.\n\n"
                               + "It never goes after a mob nothing has engaged: hitting one first\n"
                               + "would take the claim, and the EXP, away from the toons you carry.\n"
                               + "Works across parties, so the carry can stay OUT of their group.\n"
                               + "Pair it with Follow so this toon stays in range of them.");

        if (ImGui.RadioButton("Tag — this toon is being carried##qkmode", mode == 1) && contentId != 0)
        {
            setting.Mode = 1;
            _save();
        }
        CharonTheme.HelpMarker("Every mob fighting the party or the fleet gets ONE ranged hit from\n"
                               + "this toon so it joins the kill, and is then left alone. The toon\n"
                               + "never walks toward a mob and never keeps attacking.\n\n"
                               + "Beastmasters tag with Capture (10y): the beast is also marked, and\n"
                               + "if it dies while marked the Beastmaster forges a pact with it.\n\n"
                               + "A mob counts as tagged once it is on this toon's enmity list. Stands\n"
                               + "down while the Daedalus rotation is enabled (it is already attacking).");

        ImGui.Spacing();
        if (mode == 1)
            DrawStatusLine($"Tag action: {_quickKill.TagDescription}", CharonTheme.TextSecondary);
        DrawStatusLine(_quickKill.Status, CharonTheme.TextDisabled);
    }

    // --- Spawns ---

    /// <summary>The watchlist editor; the sightings themselves live in the spawn log window.</summary>
    private void DrawSpawnsSection()
    {
        DrawPageHeader("Spawns");

        var enabled = _config.SpawnTrackerEnabled;
        if (ImGui.Checkbox("Watch for mobs by name##spawn", ref enabled))
        {
            _config.SpawnTrackerEnabled = enabled;
            _save();
        }
        CharonTheme.HelpMarker("Logs a watched mob the first time it turns up near you, with the\n"
                               + "time and how far away it was. Read-only — nothing is targeted or\n"
                               + "attacked.\n\n"
                               + "A client cannot tell a fresh spawn from a mob that simply came\n"
                               + "into render range: both arrive the same way. Each mob is logged\n"
                               + "once per zone visit, so walking past one twice logs it once.");

        var autoOpen = _config.SpawnWindowAutoOpen;
        if (ImGui.Checkbox("Pop the log open on a sighting##spawn", ref autoOpen))
        {
            _config.SpawnWindowAutoOpen = autoOpen;
            _save();
        }

        if (ImGui.Button("Open spawn log"))
        {
            _config.SpawnWindowVisible = true;
            _save();
        }
        ImGui.SameLine();
        ImGui.TextColored(CharonTheme.TextDisabled, $"{_spawnScanner.Watcher.History.Count} logged");

        ImGui.Spacing();
        ImGui.TextColored(CharonTheme.TextSecondary, "Watchlist");
        ImGui.TextColored(CharonTheme.TextDisabled, "Matched anywhere in the name, ignoring case.");

        ImGui.SetNextItemWidth(190f);
        var submitted = ImGui.InputTextWithHint("##spawnname", "Mob name (or part of one)", ref _spawnName, 48,
            ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        if ((ImGui.Button("Add##spawn") || submitted) && _spawnName.Trim().Length > 0)
        {
            AddWatchName(_spawnName);
            _spawnName = string.Empty;
        }

        if (_config.SpawnWatchNames.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextDisabled, "Nothing watched yet.");
        }
        else
        {
            var remove = -1;
            for (var i = 0; i < _config.SpawnWatchNames.Count; i++)
            {
                if (ImGui.SmallButton($"Remove##spawnrm{i}"))
                    remove = i;
                ImGui.SameLine();
                ImGui.TextUnformatted(_config.SpawnWatchNames[i]);
            }

            if (remove >= 0)
            {
                _config.SpawnWatchNames.RemoveAt(remove);
                _save();
            }
        }

        ImGui.Spacing();
        if (ImGui.TreeNode("Add from nearby"))
        {
            var nearby = _spawnScanner.NearbyNames();
            if (nearby.Count == 0)
            {
                ImGui.TextColored(CharonTheme.TextDisabled, "No mobs in range.");
            }
            else
            {
                foreach (var name in nearby)
                {
                    var watched = Charon.Features.Spawns.SpawnWatcher.IsWatched(name, _config.SpawnWatchNames);
                    if (watched)
                    {
                        ImGui.TextColored(CharonTheme.StatusGreen, "watched");
                    }
                    else if (ImGui.SmallButton($"Watch##add{name}"))
                    {
                        AddWatchName(name);
                    }

                    ImGui.SameLine();
                    ImGui.TextUnformatted(Display(name));
                }
            }

            ImGui.TreePop();
        }

        ImGui.Spacing();
        DrawStatusLine(_spawnScanner.Status, CharonTheme.TextDisabled);
    }

    private void AddWatchName(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0
            || _config.SpawnWatchNames.Exists(n => string.Equals(n, trimmed, StringComparison.OrdinalIgnoreCase)))
            return;

        _config.SpawnWatchNames.Add(trimmed);
        _save();
    }

    // --- WEEKLIES ---

    /// <summary>
    /// The board's raw inputs, gathered from live game state. The Doman "loaded" flag is widened
    /// by Charon's own donation record: even when the enclave manager can't be read, a donation
    /// this box performed itself is a definite answer, not an unknown.
    /// </summary>
    private IReadOnlyList<WeekliesBoard.Item> ComposeWeekliesBoard()
    {
        var now = DateTime.UtcNow;
        var snap = _weeklies.Read(now);
        var enclave = _doman.ReadEnclaveStateOrCache(now);
        var domanDone = _doman.DonatedThisWeek;
        return WeekliesBoard.Compose(now,
            enclave.Loaded || domanDone, domanDone, enclave.BudgetRemaining, enclave.FromCache,
            snap.DeliveriesLoaded, snap.DeliveriesUsed,
            snap.TribesLoaded, snap.TribeAllowanceLeft);
    }

    private bool AnyWeeklyPending()
    {
        foreach (var item in ComposeWeekliesBoard())
        {
            if (item.State == WeekliesBoard.ItemState.Pending)
                return true;
        }

        return false;
    }

    /// <summary>What this character can still spend before the next reset, at a glance.</summary>
    private void DrawWeekliesSection()
    {
        DrawPageHeader("Weeklies");

        DrawStatusLine("Weekly and daily allowances this character has not used yet. Read from the\n"
                       + "game's own state — the same sources as the Timers window.");
        ImGui.Spacing();

        if (ImGui.BeginTable("##weeklies", 3, ImGuiTableFlags.RowBg))
        {
            ImGui.TableSetupColumn("Task", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("State", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Resets", ImGuiTableColumnFlags.WidthFixed, 130f);

            foreach (var item in ComposeWeekliesBoard())
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                var (dot, color) = item.State switch
                {
                    WeekliesBoard.ItemState.Done => ("done", CharonTheme.StatusGreen),
                    WeekliesBoard.ItemState.Pending => ("to do", CharonTheme.StatusYellow),
                    _ => ("?", CharonTheme.StatusGrey),
                };
                ImGui.TextColored(color, dot);
                ImGui.SameLine();
                ImGui.TextUnformatted(item.Name);
                ImGui.TableNextColumn();
                ImGui.TextColored(CharonTheme.TextSecondary, item.Detail);
                ImGui.TableNextColumn();
                ImGui.TextColored(CharonTheme.TextDisabled, item.Reset);
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        DrawStatusLine("Doman donations run from the Doman Donate section below; Custom Deliveries\n"
                       + "and Allied Society dailies run through Odysseus.", CharonTheme.TextDisabled);
    }

    // --- GIL: Consumables ---

    /// <summary>
    /// The use-it-and-it-is-gone items sitting in the bags. Only VERIFIED kinds appear, and only
    /// untradable copies: an item with no market value costs nothing to use, which is the whole
    /// argument for the page. Using is still a click by default.
    /// </summary>
    private void DrawConsumablesSection()
    {
        DrawPageHeader("Consumables", "untradable items that exist only to be used");

        var rows = _consumables.GetUsable();
        var total = _consumables.TotalValue();

        ImGui.TextColored(CharonTheme.TextSecondary, ConsumablePolicy.Summarize(rows, total));
        var headroom = _consumables.Headroom();
        CharonTheme.HelpMarker("Items whose only purpose is to be consumed, and which cannot be sold\n"
                               + "or traded — so using one loses nothing. Today that is the MGP\n"
                               + "card family (voucher, bronze, gold, platinum), which credit the\n"
                               + "Gold Saucer directly.\n\n"
                               + "The list is an allowlist of verified item actions, not \"anything\n"
                               + "untradable\" - that is what stops it drinking your potions.");

        if (rows.Any(r => r.ActionKind == ConsumableKinds.InstantMgp))
        {
            var (mgp, cap) = _consumables.Currency(ConsumableKinds.MgpItemId);
            DrawStatusLine(cap > 1
                ? $"MGP: {mgp:N0} / {cap:N0} — room for {Math.Max(0, cap - mgp):N0} more"
                : $"MGP: {mgp:N0} — the cap could not be read, so nothing will be claimed");
        }

        if (_consumables.Claiming)
        {
            if (ImGui.Button("Stop claiming", new Vector2(150, 26)))
                _consumables.StopClaiming();
        }
        else
        {
            var claimable = rows.Any(r => ConsumablePolicy.Fits(r, headroom));
            if (!claimable)
                ImGui.BeginDisabled();
            if (ImGui.Button("Claim all", new Vector2(150, 26)))
                _consumables.ClaimAll();
            if (!claimable)
                ImGui.EndDisabled();
        }
        CharonTheme.HelpMarker("Uses every item on the list, one every 1.5s, biggest first, and stops\n"
                               + "before the balance would pass its cap (MGP: 9,999,999). A card worth\n"
                               + "more than the room left is skipped, so smaller ones can still top it\n"
                               + "up. Waits while you are in combat or busy, and stops when nothing\n"
                               + "left fits.");

        var auto = _config.UseConsumablesEnabled;
        if (ImGui.Checkbox("Use them automatically", ref auto))
        {
            _config.UseConsumablesEnabled = auto;
            _save();
        }
        CharonTheme.HelpMarker("Off by default — consuming something unprompted is opt-in, even\n"
                               + "when the item has nothing to lose. Out of combat and not busy,\n"
                               + "one every 1.5s, and anything the game refuses is skipped for\n"
                               + "the session.");

        if (rows.Count > 0 && ImGui.BeginTable("consumableRows", 3,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit
                | ImGuiTableFlags.ScrollY, new Vector2(0, 200)))
        {
            ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Held", ImGuiTableColumnFlags.WidthFixed, 60f);
            ImGui.TableSetupColumn("##action", ImGuiTableColumnFlags.WidthFixed, 90f);
            ImGui.TableHeadersRow();

            foreach (var row in rows)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(row.Name);
                if (row.Value > 0 && ImGui.IsItemHovered())
                    ImGui.SetTooltip($"{row.Value:N0} each — {(long)row.Value * row.Quantity:N0} in this stack");
                ImGui.TableNextColumn();
                ImGui.TextColored(CharonTheme.TextSecondary, row.Quantity.ToString());
                ImGui.TableNextColumn();
                if (ConsumablePolicy.Fits(row, headroom))
                {
                    if (ImGui.SmallButton($"Use##use{row.Container}_{row.Slot}"))
                        _consumables.TryUse(row);
                }
                else
                {
                    ImGui.TextColored(CharonTheme.TextDisabled, "over cap");
                }
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();
        if (ImGui.Button("Refresh"))
            _consumables.ResetRefusals();
        CharonTheme.HelpMarker("Rescans the bags and retries anything the game refused earlier.");

        ImGui.Spacing();
        DrawStatusLine(_consumables.Status, CharonTheme.TextDisabled);
    }

    // --- GIL: FT Gil Capping ---

    /// <summary>
    /// One button for the whole errand: split the exact stack, walk to the nearest gil vendor
    /// via vnavmesh, open the shop and sell to meet-or-exceed the 300k free-trial cap.
    /// </summary>
    private void DrawGilCappingSection()
    {
        DrawPageHeader("FT Gil Capping");

        var freeTrial = _isFreeTrial();
        if (!freeTrial)
        {
            ImGui.TextColored(CharonTheme.StatusYellow,
                "This account is not a free trial — no 300k cap applies here.");
            ImGui.Spacing();
        }

        var gil = GilCapSeller.CurrentGil();
        var headroom = GilCapSeller.FreeTrialGilCap - gil;
        var (itemName, price) = _gilSeller.ItemInfo(_config.GilItemId);
        var held = GilCapSeller.CountInBags(_config.GilItemId);
        var wanted = StackSplitCalculator.QuantityToReach(headroom, price, held);

        DrawStatusLine($"Gil: {gil:N0} / {GilCapSeller.FreeTrialGilCap:N0}"
                       + (headroom > 0 ? $" — {headroom:N0} short" : " — at the cap"));
        DrawStatusLine($"{itemName}: {held:N0} in bags · sells for {price:N0} each"
                       + (wanted > 0 ? $" · would sell {wanted}" : ""));
        ImGui.Spacing();

        if (_gilSeller.Busy)
        {
            if (ImGui.Button("Stop", new Vector2(120, 26)))
                _gilSeller.Cancel();
        }
        else
        {
            var canRun = freeTrial && headroom > 0 && held > 0;
            if (!canRun) ImGui.BeginDisabled();
            if (ImGui.Button($"Sell {itemName} to cap##gilsell", new Vector2(220, 26)))
                _gilSeller.RequestTrip(_config.GilItemId);
            if (!canRun) ImGui.EndDisabled();
            CharonTheme.HelpMarker("Splits the exact quantity, walks to the nearest gil vendor\n"
                                   + "(vnavmesh), opens the shop and sells — one duckbone over the\n"
                                   + "cap rather than one short. The game just prints a chat line\n"
                                   + "when you pass the cap; nothing needs dismissing.");
        }

        ImGui.Spacing();
        DrawStatusLine(_gilSeller.Status, CharonTheme.TextDisabled);
    }

    // --- GIL: Doman Donate ---

    /// <summary>
    /// The Doman donation page. The content is <see cref="DomanView"/>, shared with the pop-up window that
    /// rides the donation basket, so the section and the window can never disagree about the flow.
    /// </summary>
    private void DrawDomanSection()
    {
        DrawPageHeader("Doman Donate");

        var popUp = _config.DomanWindowEnabled;
        if (ImGui.Checkbox("Pop up with the donation basket##doman", ref popUp))
        {
            _config.DomanWindowEnabled = popUp;
            _save();
        }
        CharonTheme.HelpMarker("A window with these two steps, opening when you stand at the Doman\n"
                               + "Enclave donation basket. It also stays up while a step is running or\n"
                               + "a split stack is waiting, since Prepare has to close the basket.\n"
                               + "Closing it by hand keeps it closed for that basket.");

        ImGui.Spacing();
        DomanView.DrawBody(_config, _save, _doman, _gilSeller);
    }

    // --- Trusted Characters ---

    private void DrawTrustedSection()
    {
        DrawPageHeader("Trusted Characters");
        DrawWhitelistTable();
        DrawWhitelistButtons();
    }

    private void DrawWhitelistTable()
    {
        var lanMembers = _roster.GetLanPartyMembers();

        if (_whitelist.Entries.Count == 0 && lanMembers.Count == 0)
        {
            ImGui.TextColored(CharonTheme.TextDisabled, "No trusted characters yet.");
            return;
        }

        if (!ImGui.BeginTable("whitelist", 5,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            return;

        ImGui.TableSetupColumn("##dot", ImGuiTableColumnFlags.WidthFixed, 16f);
        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthFixed, 140f);
        ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.WidthFixed, 90f);
        ImGui.TableSetupColumn("Source", ImGuiTableColumnFlags.WidthFixed, 60f);
        ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthStretch);

        // LAN roster first — trusted live via the LAN toggle, shown for visibility.
        foreach (var toon in lanMembers)
        {
            var inManualList = _whitelist.Find(toon.CharacterName, toon.World) != null;
            if (inManualList)
                continue; // the manual row below covers it

            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(toon.IsOnline ? CharonTheme.StatusGreen : CharonTheme.StatusGrey, "●");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Display(toon.CharacterName));
            ImGui.TableNextColumn();
            ImGui.TextColored(CharonTheme.TextSecondary, toon.World.Length > 0 ? toon.World : "—");
            ImGui.TableNextColumn();
            ImGui.TextColored(CharonTheme.Accent, "[LAN]");
            ImGui.TableNextColumn();
            ImGui.TextColored(CharonTheme.TextDisabled, _config.LanAutoWhitelist ? "auto" : "off");
        }

        foreach (var entry in _whitelist.Entries.ToArray())
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextColored(entry.Enabled ? CharonTheme.StatusGreen : CharonTheme.StatusGrey,
                entry.Enabled ? "●" : "○");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(Display(entry.CharacterName));
            ImGui.TableNextColumn();
            ImGui.TextColored(CharonTheme.TextSecondary, entry.World);
            ImGui.TableNextColumn();
            ImGui.TextColored(CharonTheme.TextSecondary, "[Manual]");
            ImGui.TableNextColumn();

            var id = $"{entry.CharacterName}@{entry.World}";
            var enabled = entry.Enabled;
            if (ImGui.SmallButton($"{(enabled ? "off" : "on")}##tgl{id}"))
                _whitelist.SetEnabled(entry.CharacterName, entry.World, !enabled);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip(enabled ? "Disable without removing" : "Re-enable");
            ImGui.SameLine();
            if (ImGui.SmallButton($"x##rm{id}"))
                _whitelist.Remove(entry.CharacterName, entry.World);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Remove from whitelist");
        }

        ImGui.EndTable();
    }

    private void DrawWhitelistButtons()
    {
        if (ImGui.Button(_addOpen ? "Cancel" : "+ Add Character"))
        {
            _addOpen = !_addOpen;
            _addName = string.Empty;
            _addWorld = string.Empty;
        }

        ImGui.SameLine();
        var lanMembers = _roster.GetLanPartyMembers();
        var canImport = lanMembers.Count > 0;
        if (!canImport) ImGui.BeginDisabled();
        if (ImGui.Button("Import from LAN") && canImport)
            _whitelist.ImportFromLan(lanMembers);
        if (!canImport) ImGui.EndDisabled();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(canImport
                ? "Add every current LAN party toon to the manual whitelist"
                : "Daedalus LAN roster unavailable");

        ImGui.SameLine();
        var scramble = _config.ScrambleNames;
        if (ImGui.Checkbox("Scramble", ref scramble))
        {
            _config.ScrambleNames = scramble;
            _save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Replace character names with aliases everywhere in this window.\nCosmetic only — for screenshots.");

        if (!_addOpen)
            return;

        ImGui.SetNextItemWidth(140f);
        ImGui.InputTextWithHint("##addname", "Forename Surname", ref _addName, 32);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(90f);
        ImGui.InputTextWithHint("##addworld", "World", ref _addWorld, 32);
        ImGui.SameLine();
        if (ImGui.Button("Add##confirm"))
        {
            if (_whitelist.Add(_addName, _addWorld))
            {
                _addOpen = false;
                _addName = string.Empty;
                _addWorld = string.Empty;
            }
        }
    }

    // --- Debug ---

    /// <summary>
    /// A Debug status line that WRAPS. These lines are the primary in-game diagnostic and they grow
    /// long (a status plus a reason plus a name), so clipping at the window edge hides exactly the
    /// part that explains why something isn't acting.
    /// </summary>
    private static void DrawStatusLine(string text, Vector4? color = null)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, color ?? CharonTheme.TextSecondary);
        ImGui.PushTextWrapPos(0f); // wrap at the content region edge
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.PopStyleColor();
    }

    /// <summary>Game-wide augmentations — the Pandora-port QoL toggles.</summary>

    /// <summary>
    /// The retainer settings manager: every plan in one place, so a retainer can be set up without being at
    /// a bell. The board is the working surface (actions, the ranked venture list); this is where the
    /// decisions behind those actions are made — and where a retainer can be set up long before it is out.
    /// </summary>
    private void DrawRetainersSection()
    {
        DrawPageHeader("Retainers", "who runs what — modes, the farm list, and the two surfaces");

        var rows = _retainers.Read(DateTime.UtcNow);
        var ventures = _retainerPlanner.Ventures;
        var targets = _retainerPlanner.FarmTargets();
        var prices = _retainerPlanner.Prices();

        DrawStatusLine($"{rows.Count} retainers · {rows.Count(RetainerReady)} ready · {ventures.Count} ventures known"
                       + $" · {prices.Count(p => p.Value > 0)} item prices known");
        DrawStatusLine($"reader: {_retainers.Status} · catalog: {_retainerPlanner.Status}", CharonTheme.TextDisabled);
        DrawStatusLine($"at the bell: {_retainerSelector.Status}", CharonTheme.TextDisabled);
        ImGui.Spacing();

        using (var bell = SettingsGroup.Begin("At the bell"))
        {
            var autoSelect = _config.RetainerAutoSelectEnabled;
            if (bell.Toggle("Open the retainer a pass is waiting for",
                    "While you are standing at a bell, Charon opens whichever retainer a refresh or "
                    + "fetch is waiting on, and leaves the one it has finished with — every retainer is "
                    + "reachable from the same bell, so it never walks you anywhere. With no bell open it "
                    + "does nothing at all. Off by default.",
                    ref autoSelect))
            {
                _config.RetainerAutoSelectEnabled = autoSelect;
                _retainerSelector.Reset();
                _save();
            }

            var ipcExecute = _config.RetainerIpcExecuteEnabled;
            if (bell.Toggle("Let other plugins move retainer items",
                    "Lets another plugin (Hephaestus) ask Charon to fetch items out of a retainer or run a "
                    + "refresh. Reading what your retainers hold is always allowed; this is only the moving. "
                    + "Charon still never walks you to a bell — the fetch waits until you are at one. "
                    + "Stop always works. Off by default.",
                    ref ipcExecute))
            {
                _config.RetainerIpcExecuteEnabled = ipcExecute;
                _save();
            }
        }

        // Debug builds only: TracePanel is [Conditional("DEBUG")], so a Release build drops this call
        // entirely. The list's raw values ride along in the copy — they are how its row layout was read.
        TracePanel.Draw("Last steps at the bell", _retainerSelector.Trace,
            [("RetainerList values", _retainerSelector.ListLayout)]);

        ImGui.Spacing();

        using (var group = SettingsGroup.Begin("Surfaces"))
        {
            var board = _config.RetainerWindowVisible;
            if (group.Toggle("Retainer board", "The standalone window: a row per retainer with its actions, and the "
                                               + "full venture list ranked by what each venture pays per hour.",
                    ref board))
            {
                _config.RetainerWindowVisible = board;
                _save();
            }

            var overlay = _config.RetainerOverlayEnabled;
            if (group.Toggle("At the bell", "A panel beside the game's retainer list: what each retainer is doing, "
                                            + "what it will be sent on, and Send/Collect on the spot. It exists only "
                                            + "while the list is open, so it cannot appear uninvited.",
                    ref overlay))
            {
                _config.RetainerOverlayEnabled = overlay;
                _save();
            }

            group.Row("Open the board", "Same window, opened from here instead of the bell.", 92f, () =>
            {
                if (Buttons.Action("Open", true, 92f))
                    _openRetainerBoard();
            });
        }

        using (var group = SettingsGroup.Begin("Auto assign"))
        {
            group.Row("Default mode", "What a retainer with no mode of its own does. Off by default: nothing is sent "
                                      + "anywhere until you say so — per retainer, or here.", 268f, () =>
            {
                var current = DefaultModeIndex(_retainerPlanner.DefaultMode);
                var picked = Segmented.Draw(["best it can do", "farm list only", "off"], current,
                    "best it can do: the highest gil/hour this retainer qualifies for today.\n"
                    + "farm list only: whatever the farm list asks for, and nothing else.");
                if (picked != current)
                {
                    _retainerPlanner.SetDefaultMode(picked switch
                    {
                        0 => VentureAssignment.BestValue,
                        1 => VentureAssignment.FromFarm,
                        _ => VentureAssignment.Off,
                    });
                }
            });

            group.Note("A mode decides WHAT gets chosen when a send happens — it never sends anyone out. "
                       + "Every send is a button: one retainer at a time, one click per tick, Stop always reachable.");
        }

        Styling.SectionLabel("Per retainer");
        Styling.VSpace(2f);

        if (rows.Count == 0)
        {
            Styling.Text(_retainers.Loaded ? "No retainers on this character." : _retainers.Status,
                CharonTheme.TextDisabled);
            ImGui.Spacing();
            return;
        }

        if (ImGui.BeginTable("retainerSettings", 5,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("Retainer", ImGuiTableColumnFlags.WidthFixed, 112f);
            ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthFixed, 64f);
            ImGui.TableSetupColumn("Mode", ImGuiTableColumnFlags.WidthFixed, 196f);
            ImGui.TableSetupColumn("Runs next", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("##best", ImGuiTableColumnFlags.WidthFixed, 62f);
            ImGui.TableHeadersRow();

            foreach (var row in rows)
            {
                var key = _retainerPlanner.Key(_localContentId(), row.Name);
                var mode = _retainerPlanner.Mode(key);
                var option = _retainerPlanner.Resolve(row, key);
                var profile = _retainerPlanner.Profile(row);

                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                Styling.Text(row.Name, CharonTheme.TextSecondary);

                ImGui.TableNextColumn();
                Styling.Text(profile.Job.Length > 0 ? $"{profile.Job} {row.Level}" : row.Level.ToString(),
                    CharonTheme.TextDim);

                ImGui.TableNextColumn();
                var index = ModeIndex(mode);
                var picked = Segmented.Draw(["best", "pick", "farm", "off"], index,
                    "best — the highest gil/hour this retainer qualifies for.\n"
                    + "pick — one venture, chosen in the card below.\n"
                    + "farm — only what the farm list asks for.\n"
                    + "off — nothing is ever chosen for it.");
                if (picked != index)
                {
                    _retainerPlanner.SetMode(key, picked switch
                    {
                        0 => VentureAssignment.BestValue,
                        1 => VentureAssignment.Picked,
                        2 => VentureAssignment.FromFarm,
                        _ => VentureAssignment.Off,
                    });
                }

                ImGui.TableNextColumn();
                Styling.Text(
                    option != null
                        ? $"{option.Venture.Name} · x{option.QuantityPerRun}{(option.TierKnown ? string.Empty : "?")}"
                        : mode == VentureAssignment.Off ? "— off" : "nothing qualifies",
                    option != null ? CharonTheme.TextDim : CharonTheme.TextMuted);

                ImGui.TableNextColumn();
                if (Buttons.Action("Best", true, 56f))
                    _retainerPlanner.SetMode(key, VentureAssignment.BestValue);

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Send this one on the best it can do");
            }

            ImGui.EndTable();
        }

        ImGui.Spacing();

        var picking = rows
            .Where(r => _retainerPlanner.Mode(_retainerPlanner.Key(_localContentId(), r.Name)) == VentureAssignment.Picked)
            .ToList();

        if (picking.Count > 0)
        {
            using var group = SettingsGroup.Begin("Picked ventures");
            foreach (var row in picking)
            {
                var key = _retainerPlanner.Key(_localContentId(), row.Name);
                var currentId = _retainerPlanner.Picked(key);
                var options = VentureCatalog.Rank(_retainerPlanner.Profile(row), ventures, prices)
                    .Where(o => o.Runnable)
                    .Take(24)
                    .ToList();

                group.Row(row.Name, "Only ventures this retainer can actually run, best value first.", 250f, () =>
                {
                    var preview = options.FirstOrDefault(o => o.Venture.TaskId == currentId)?.Venture.Name
                                  ?? (currentId == 0 ? "choose a venture…" : $"venture {currentId}");

                    ImGui.SetNextItemWidth(250f * ImGuiHelpers.GlobalScale);
                    if (ImGui.BeginCombo($"##pick{key}", preview))
                    {
                        foreach (var option in options)
                        {
                            if (ImGui.Selectable(
                                    $"{option.Venture.Name} · x{option.QuantityPerRun}##{option.Venture.TaskId}",
                                    option.Venture.TaskId == currentId))
                            {
                                _retainerPlanner.SetPicked(key, option.Venture.TaskId);
                            }
                        }

                        ImGui.EndCombo();
                    }
                });
            }

            group.Note("A blocked venture never appears here: a pick that cannot run is a plan that quietly does nothing.");
        }

        using (var group = SettingsGroup.Begin("Retainer contents"))
        {
            group.Note("What each retainer holds, as last SEEN. The client only has a retainer's bags once its "
                       + "window has been opened at a bell, so this store fills as you visit them — and an "
                       + "unopened retainer is unknown, never empty. Other plugins read it over IPC.");
            group.Row("Refresh every retainer", "A pass that captures each retainer as you open it at a bell: "
                                                + "the status line names the next one. Nothing is selected for "
                                                + "you — Charon does not click retainers.", 200f, () =>
            {
                if (_retainerContents.Busy)
                {
                    if (Buttons.Action("Stop", true, 92f, CharonTheme.AccentRose))
                        _retainerContents.Stop("stopped");
                }
                else if (Buttons.Action("Refresh all", true, 200f))
                {
                    _retainerContents.ArmRefresh(force: true);
                }
            });
        }

        using (var group = SettingsGroup.Begin("Farm list"))
        {
            group.Row("Add an item", "A name or an item id, with an optional wanted count — \"Manganese Ore x500\". "
                                     + "The board's Farm tab shows who brings what back and how many runs it takes.",
                250f, () =>
                {
                    ImGui.SetNextItemWidth(186f * ImGuiHelpers.GlobalScale);
                    ImGui.InputTextWithHint("##farmAddMain", "item or id…", ref _retainerFarmInput, 96);
                    ImGui.SameLine();
                    if (Buttons.Action("Add", _retainerFarmInput.Trim().Length > 0, 56f))
                    {
                        _retainerPlanner.AddFarmTarget(_retainerFarmInput);
                        _retainerFarmInput = string.Empty;
                    }
                });

            foreach (var target in targets)
            {
                var label = target.Name.Length > 0 ? target.Name : $"item {target.ItemId}";
                group.Row(label, target.Wanted is { } wanted ? $"{wanted:N0} wanted" : null, 28f, () =>
                {
                    if (ImGui.SmallButton($"✕##rmMain{target.ItemId}"))
                        _retainerPlanner.RemoveFarmTarget(target);
                });
            }

            group.Note(targets.Count == 0
                ? "Nothing on the farm list — that is the whole item-location database question answered by the "
                  + "game's own sheets, which is why an item only has to be named here."
                : $"{targets.Count} item(s). Nobody is sent anywhere by this list: it decides what a send chooses.");
        }

        ImGui.Spacing();
        DrawStatusLine($"Retainers: {_retainerPlanner.Status} · {_ventureRunner.Status}", CharonTheme.TextDisabled);
    }

    /// <summary>The side-of-the-sidebar index for a mode, in the order the segmented control shows them.</summary>
    private static int ModeIndex(VentureAssignment mode) => mode switch
    {
        VentureAssignment.BestValue => 0,
        VentureAssignment.Picked => 1,
        VentureAssignment.FromFarm => 2,
        _ => 3,
    };

    /// <summary>Picked has nothing to pick as a global default, so it reads as off here.</summary>
    private static int DefaultModeIndex(VentureAssignment mode) => mode switch
    {
        VentureAssignment.BestValue => 0,
        VentureAssignment.FromFarm => 1,
        _ => 2,
    };

    private static bool RetainerReady(RetainerVenture row) =>
        row.CompleteUtc is { } done && done <= DateTime.UtcNow;

    private int ReadyRetainerCount() => _retainers.Read(DateTime.UtcNow).Count(RetainerReady);

    private void DrawUpkeepSection()
    {
        DrawPageHeader("Upkeep");
        var cid = _localContentId();

        CharonTheme.SectionHeader("Merge and sort");
        if (cid == 0)
        {
            ImGui.TextColored(CharonTheme.TextDim, "Log in: these settings are kept per character.");
        }
        else
        {
            var tidy = _config.BagTidyFor(cid);
            var auto = tidy.Auto;
            if (ImGui.Checkbox("Automatically (this character)##bagtidy", ref auto))
            {
                tidy.Auto = auto;
                _save();
            }
            CharonTheme.HelpMarker("Merges part-stacks of the same item in your bags, then sorts the bags and\n"
                                   + "the armoury chest with the game's own /itemsort. Runs 20 seconds after\n"
                                   + "logging in and every 30 minutes, never in combat, in a duty, in a window\n"
                                   + "or while another Charon run (FC chest, retainers, gear...) is moving items.\n\n"
                                   + "Stands down while XASlave's Auto Merge or Auto Sort Items is on in this client.");
            ImGui.SameLine();
            using (ImRaii.Disabled(_bagTidy.Busy))
            {
                if (ImGui.SmallButton("Merge and sort now##bagtidy"))
                    _bagTidy.Start();
            }
            if (_bagTidy.Busy)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("Stop##bagtidy"))
                    _bagTidy.Stop();
            }

            ImGui.Indent();
            var merge = tidy.Merge;
            if (ImGui.Checkbox("Merge part-stacks##bagtidy", ref merge))
            {
                tidy.Merge = merge;
                _save();
            }
            var free = _bagTidy.SlotsToFree();
            ImGui.SameLine();
            ImGui.TextColored(CharonTheme.TextDim, free > 0 ? $"(would free {free} slot(s) now)" : "(nothing to merge now)");

            DrawSortRow("Sort the bags", "inv", tidy.SortInventory, tidy.InventoryBy, tidy.InventoryDescending,
                (on, by, des) => { tidy.SortInventory = on; tidy.InventoryBy = by; tidy.InventoryDescending = des; });
            DrawSortRow("Sort the armoury chest", "arm", tidy.SortArmoury, tidy.ArmouryBy, tidy.ArmouryDescending,
                (on, by, des) => { tidy.SortArmoury = on; tidy.ArmouryBy = by; tidy.ArmouryDescending = des; });
            ImGui.Unindent();
        }
        DrawStatusLine(_bagTidy.Status, CharonTheme.TextDim);

        ImGui.Spacing();
        CharonTheme.SectionHeader("Trades");
        if (cid == 0)
        {
            ImGui.TextColored(CharonTheme.TextDim, "Log in: this setting is kept per character.");
        }
        else
        {
            var refuse = _config.RefuseStrangerTradesFor(cid);
            if (ImGui.Checkbox("Refuse trades from strangers (this character)##refusetrade", ref refuse))
            {
                _config.RefuseStrangerTradesByCharacter[cid] = refuse;
                _save();
            }
            CharonTheme.HelpMarker("Cancels a trade window opened with anyone who is not a trusted fleet toon\n"
                                   + "(the LAN roster and the Trusted List - the same toons the trade mirror\n"
                                   + "answers). Meant for unattended characters; leave it off on one you play\n"
                                   + "if you trade with other people.\n\n"
                                   + "Kept per character.");
        }
        DrawStatusLine(ScrambleIn(_tradeRefuser.Status), CharonTheme.TextDim);

        ImGui.Spacing();
        CharonTheme.SectionHeader("Title screen");
        var movie = _config.TitleMovieOff;
        if (ImGui.Checkbox("Never play the title screen's intro movie##titlemovie", ref movie))
        {
            _config.TitleMovieOff = movie;
            _save();
        }
        CharonTheme.HelpMarker("The game plays its intro movie once the title screen has sat idle for a\n"
                               + "while. This keeps the title menu up instead, so a client waiting there\n"
                               + "(after a relaunch, or for auto login) always shows its menu.\n\n"
                               + "Stands down while XASlave's Disable Title Screen Movie is on in this client.");
        DrawStatusLine(_titleMovie.Status, CharonTheme.TextDim);

        ImGui.Spacing();
        CharonTheme.SectionHeader("Unattended characters");
        if (cid == 0)
        {
            ImGui.TextColored(CharonTheme.TextDim, "Log in: these settings are kept per character.");
        }
        else
        {
            var u = _config.UnattendedFor(cid);
            var popups = u.ClosePopups;
            if (ImGui.Checkbox("Close the game's help popups (this character)##unpopups", ref popups))
            {
                u.ClosePopups = popups;
                _save();
            }
            CharonTheme.HelpMarker("Closes the Play Guide, the recommendations list, the Active Help window and\n"
                                   + "'Achievements approaching completion' as they appear, so they never sit over a character nobody is watching.\n"
                                   + "It closes them whoever opened them, so leave it off on a character you\n"
                                   + "play. The game can also be told not to show them at login (Character\n"
                                   + "Configuration).\n\nKept per character.");
            if (popups)
            {
                ImGui.Indent();
                var notice = u.CloseHowToNotice;
                if (ImGui.Checkbox("Also close the new Active Help notice##unnotice", ref notice))
                {
                    u.CloseHowToNotice = notice;
                    _save();
                }
                ImGui.Unindent();
            }

            var esc = u.CloseEscMenu;
            if (ImGui.Checkbox("Close the System (Esc) menu when left open (this character)##unesc", ref esc))
            {
                u.CloseEscMenu = esc;
                _save();
            }
            CharonTheme.HelpMarker("Closes the System menu once it has been open longer than the time below,\n"
                                   + "so a stray Esc cannot leave a character stuck behind it.\n\nKept per character.");
            if (esc)
            {
                ImGui.Indent();
                ImGui.SetNextItemWidth(220);
                var seconds = u.EscMenuSeconds;
                if (ImGui.SliderInt("After (seconds)##unescsec", ref seconds, EscMenu.MinSeconds, EscMenu.MaxSeconds))
                {
                    u.EscMenuSeconds = seconds;
                    _save();
                }
                ImGui.Unindent();
            }

            ImGui.SetNextItemWidth(220);
            var ticket = Math.Clamp(u.TicketAnswer, 0, 2);
            string[] answers = ["Leave it to me", "Pay gil (keep the tickets)", "Use a ticket"];
            if (ImGui.Combo("Aetheryte ticket prompt (this character)##unticket", ref ticket, answers, answers.Length))
            {
                u.TicketAnswer = ticket;
                _save();
            }
            CharonTheme.HelpMarker("Answers the game's 'Use Aetheryte Ticket to teleport free of charge?'\n"
                                   + "prompt, which otherwise holds a teleport until somebody clicks it.\n"
                                   + "It only comes up when the game's own ticket setting is set to ask.\n\n"
                                   + "Kept per character.");

            var busy = _config.AutoBusyFor(cid);
            if (ImGui.Checkbox("Keep the online status on Busy (this character)##autobusy", ref busy))
            {
                _config.AutoBusyByCharacter[cid] = busy;
                _save();
            }
            CharonTheme.HelpMarker("Sets Busy (the game's /busy) and keeps it on, so the game itself turns away\n"
                                   + "strangers' trade requests, party invites, friend requests and tells.\n\n"
                                   + "Busy turns the fleet away too, so Charon lifts it for 2 minutes on every\n"
                                   + "character with this switch on when:\n"
                                   + "  - Charon's party invites (Group Management) go to one of them - the\n"
                                   + "    invites then wait a moment for it;\n"
                                   + "  - a trade or invite to one of them is refused for Busy - try again and\n"
                                   + "    it goes through (a chat line says so);\n"
                                   + "  - this character tries to invite while Charon's Busy is on.\n"
                                   + "That needs the Daedalus LAN relay between the boxes.\n\n"
                                   + "Busy you set yourself is never touched, and Busy turned off by hand is\n"
                                   + "left off for 10 minutes. Charon's Busy stays on when Charon unloads.\n\n"
                                   + "Kept per character. Stands down while XASlave's Auto Busy Status is on.");
        }
        DrawStatusLine(ScrambleIn(_unattended.Status), CharonTheme.TextDim);
        DrawStatusLine("Busy: " + ScrambleIn(_autoBusy.Status), CharonTheme.TextDim);

        var teleLock = _config.TeleportLockRetryEnabled;
        if (ImGui.Checkbox("Repeat a teleport refused by a stuck teleport lock##telelock", ref teleLock))
        {
            _config.TeleportLockRetryEnabled = teleLock;
            _save();
        }
        CharonTheme.HelpMarker("When the game refuses a teleport with 'Another teleport is already\n"
                               + "underway' while none is, Charon asks for the same teleport again, up to\n"
                               + "twice. A teleport that really is under way is never repeated.\n\n"
                               + "Applies to every character on this client.");
        DrawStatusLine(_teleportLock.Status, CharonTheme.TextDim);
    }

    private void DrawSortRow(string label, string id, bool on, string by, bool descending, Action<bool, string, bool> set)
    {
        if (ImGui.Checkbox($"{label}##sort{id}", ref on))
        {
            set(on, by, descending);
            _save();
        }

        if (!on)
            return;
        ImGui.SameLine();
        ImGui.TextColored(CharonTheme.TextDim, "by");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110);
        if (ImGui.BeginCombo($"##sortby{id}", by))
        {
            foreach (var condition in ItemSort.Conditions)
            {
                if (ImGui.Selectable(condition, condition == by))
                {
                    set(on, condition, descending);
                    _save();
                }
            }
            ImGui.EndCombo();
        }

        ImGui.SameLine();
        if (ImGui.Checkbox($"highest first##sortdes{id}", ref descending))
        {
            set(on, by, descending);
            _save();
        }
    }

    private void DrawTweaksSection()
    {
        DrawPageHeader("Tweaks");

        if (TweakGroup("Interface")) DrawTweaksInterface();
        if (TweakGroup("In duties")) DrawTweaksDuties();
        if (TweakGroup("Dialogue and hand-ins")) DrawTweaksDialogue();
        if (TweakGroup("Mouse cursor")) DrawTweaksCursor();
        if (TweakGroup("Frame rate")) DrawFrameLimitBlock();
        if (TweakGroup("Background clients")) DrawTweaksBackground();
    }

    /// <summary>A collapsible group on the Tweaks page. Which groups are open is remembered.</summary>
    private bool TweakGroup(string label)
    {
        var wasOpen = _config.TweaksOpenGroups.Contains(label);
        ImGui.SetNextItemOpen(wasOpen);
        var open = ImGui.CollapsingHeader($"{label}##tweakgroup");
        if (open != wasOpen)
        {
            if (open)
                _config.TweaksOpenGroups.Add(label);
            else
                _config.TweaksOpenGroups.Remove(label);
            _save();
        }

        if (open)
            ImGui.Spacing();
        return open;
    }

    private void DrawTweaksInterface()
    {
        var pluginsTab = _config.PluginsTabEnabled;
        if (ImGui.Checkbox("Plugins tab on the screen edge##dock", ref pluginsTab))
        {
            _config.PluginsTabEnabled = pluginsTab;
            _save();
        }
        CharonTheme.HelpMarker("A tab that is always there, the title screen included. Click it to open\n"
                               + "the plugin installer (the same as typing /xlplugins). Point at it for\n"
                               + "buttons that go straight to your installed plugins, the ones with\n"
                               + "updates, Dalamud's settings or the Dalamud log. Drag it to any edge.\n\n"
                               + "It works on its own: the context tabs below do not have to be on.");

        var fpsDtr = _config.FpsDtrEnabled;
        if (ImGui.Checkbox("Frame rate in the server info bar##fpsdtr", ref fpsDtr))
        {
            _config.FpsDtrEnabled = fpsDtr;
            _save();
        }
        CharonTheme.HelpMarker("Shows this client's frame rate beside the game's clock, refreshed once a\n"
                               + "second. It counts every frame, so a client in the background shows the\n"
                               + "rate it is really running at.\n\n"
                               + "It is green while the frame limiter is holding a limit. Click it to switch\n"
                               + "the foreground limit on or off.\n\n"
                               + "Dalamud's own settings (Server Info Bar) can also hide or reorder it.");

        var ping = _config.PingDtrEnabled;
        if (ImGui.Checkbox("Ping in the server info bar##pingdtr", ref ping))
        {
            _config.PingDtrEnabled = ping;
            _save();
        }
        CharonTheme.HelpMarker("Shows the round trip to the game server you are on, as 'Ping: 83 ms'.\n"
                               + "The server is taken from the client's own connections and pinged every\n"
                               + "2 seconds; the figure is the average of the last three answers. It is the\n"
                               + "network's delay, not the game's own processing on top of it.\n\n"
                               + "Stands down while XASlave's network latency display is on in this client.");

        var msq = _config.MsqProgressEnabled;
        if (ImGui.Checkbox("Main scenario progress in the scenario guide##msqprogress", ref msq))
        {
            _config.MsqProgressEnabled = msq;
            _save();
        }
        CharonTheme.HelpMarker("Adds how many main scenario quests are left, and how much of the story is\n"
                               + "done, after the next quest in the game's scenario guide:\n"
                               + "  A Rush of Cold Wind (3 / 99.7%)\n\n"
                               + "The count includes the quest you are on. Story branches you did not take\n"
                               + "(starting city, Grand Company) are not counted.\n\n"
                               + "Stands down while XASlave's MSQ progress is on in this client.");

        var slide = _config.CastBarSlidecastEnabled;
        if (ImGui.Checkbox("Slidecast marker on the cast bar##slidecast", ref slide))
        {
            _config.CastBarSlidecastEnabled = slide;
            _save();
        }
        CharonTheme.HelpMarker("Marks the point on your cast bar after which moving no longer cancels the\n"
                               + "cast. The line is amber until the cast passes it, then green.\n\n"
                               + "The first cast after Charon loads is used to find the bar, so the marker\n"
                               + "appears from the second one.\n\n"
                               + "Stands down while XASlave's Better cast bar is on in this client.");
        if (slide)
        {
            ImGui.Indent();
            ImGui.SetNextItemWidth(220);
            var window = _config.CastBarSlidecastMs;
            if (ImGui.SliderInt("Window (ms)##slidecast", ref window, Slidecast.MinMs, Slidecast.MaxMs))
            {
                _config.CastBarSlidecastMs = window;
                _save();
            }
            ImGui.Unindent();
        }

        var bagSearch = _config.BagSearchEnabled;
        if (ImGui.Checkbox("Search bar on the bags##bagsearch", ref bagSearch))
        {
            _config.BagSearchEnabled = bagSearch;
            _save();
        }
        CharonTheme.HelpMarker("A search field on the title bar of your bags (any of the three layouts).\n"
                               + "Slots whose item name does not contain what you type are dimmed.\n\n"
                               + "Charon works out which bag page each grid is showing by comparing the icons\n"
                               + "on screen with your bags; a grid it cannot match is left undimmed rather\n"
                               + "than guessed at.\n\n"
                               + "Stands down while XASlave's inventory search bar is on in this client.");

        var fieldInstance = _config.FieldInstanceEnabled;
        if (ImGui.Checkbox("Instance id in Eureka, Bozja and the Occult Crescent##fieldinstance", ref fieldInstance))
        {
            _config.FieldInstanceEnabled = fieldInstance;
            _save();
        }
        CharonTheme.HelpMarker("Shows which instance of the zone you are in, as 'Instance 1234', in the\n"
                               + "server info bar, and says it once in chat on arrival. Two characters with\n"
                               + "the same number are in the same instance.\n\n"
                               + "The number comes with the zone's loading, so after Charon is reloaded\n"
                               + "inside the zone it is unknown until the next zone change.\n\n"
                               + "Stands down while XASlave's field operations instance display is on in\n"
                               + "this client.");

        var noFade = _config.NoUiFadeEnabled;
        if (ImGui.Checkbox("No screen fades##nouifade", ref noFade))
        {
            _config.NoUiFadeEnabled = noFade;
            _save();
        }
        CharonTheme.HelpMarker("Keeps the game's full-screen black, white and event fades (teleports,\n"
                               + "cutscenes, talking to NPCs) from being drawn. The fade still takes its\n"
                               + "usual time, so nothing waits less - you just see the world instead of a\n"
                               + "black or white screen.\n\n"
                               + "Not yet seen working in game: the Debug page says how often each fade\n"
                               + "window was hidden.\n\n"
                               + "Stands down while XASlave's No UI Fade is on in this client.");
        if (noFade)
            DrawStatusLine(_uiFade.Status, CharonTheme.TextDim);

        var hideNotices = _config.HideLoginNoticesEnabled;
        if (ImGui.Checkbox("Hide the login announcements in chat##hidenotices", ref hideNotices))
        {
            _config.HideLoginNoticesEnabled = hideNotices;
            _save();
        }
        CharonTheme.HelpMarker("Keeps the server's login announcements out of chat: 'Welcome to FINAL\n"
                               + "FANTASY XIV!', 'Welcome to <your world>!', the seasonal and Moogle Treasure\n"
                               + "Trove event notices, and the phishing reminder.\n\n"
                               + "They are recognised by their exact wording (English client), and a message\n"
                               + "is only hidden when every line of it is one of them.");

        var hideAds = _config.HideGoldSellerAdsEnabled;
        if (ImGui.Checkbox("Hide gold-seller adverts in chat##hideads", ref hideAds))
        {
            _config.HideGoldSellerAdsEnabled = hideAds;
            _save();
        }
        CharonTheme.HelpMarker("Keeps gil-selling (RMT) adverts out of Say, Shout, Yell and Tells. Only\n"
                               + "strangers' messages are looked at - never yours, your party's, your\n"
                               + "alliance's or a fleet toon's.\n\n"
                               + "An advert is a known seller's site name (also when disguised as\n"
                               + "'0KAYG0LD,C0M' or in wide letters), or gil, real money (usd, $, % off) and a\n"
                               + "website all in one message. A crafter's 'cheap, pay in gil, DM on Discord'\n"
                               + "and a Eureka tracker link are left alone.\n\n"
                               + "Everything hidden is listed below, so a wrongly hidden message can be seen.\n\n"
                               + "Both stand down while XASlave's Clean Chat is on in this client.");
        if (hideNotices || hideAds)
        {
            DrawStatusLine(_chatCleaner.Status, CharonTheme.TextDim);
            var recent = _chatCleaner.Recent;
            if (recent.Count > 0 && ImGui.TreeNode($"Recently hidden ({recent.Count})##chathidden"))
            {
                foreach (var (at, kind, sender, text) in recent)
                {
                    var who = kind == ChatFilterKind.GoldSellerAd ? $"advert from {Display(sender)}" : "login announcement";
                    ImGui.TextWrapped($"{at:HH:mm} {who}: {text}");
                }

                ImGui.TreePop();
            }
        }

        var dock = _config.EdgeDockEnabled;
        if (ImGui.Checkbox("Edge tabs##dock", ref dock))
        {
            _config.EdgeDockEnabled = dock;
            _save();
        }
        CharonTheme.HelpMarker("Tabs on the edge of the screen that only appear when they apply:\n"
                               + "Retainers at a summoning bell, Floor in a deep dungeon, Chest at the company\n"
                               + "chest, Riders while you drive a multi-seat mount.\n\n"
                               + "Point at a tab and its panel pops out beside it; click a tab to pin the panel open.\n"
                               + "Drag a tab to put it anywhere on any edge, top and bottom included.\n\n"
                               + "While this is on, those four windows stop opening by themselves — their tabs\n"
                               + "are how you reach them. A window you have switched off has no tab.");
        if (dock)
        {
            ImGui.Indent();
            var rightSide = _config.EdgeDockRightSide;
            if (ImGui.Checkbox("New tabs on the right edge##dock", ref rightSide))
            {
                _config.EdgeDockRightSide = rightSide;
                _save();
            }
            CharonTheme.HelpMarker("Where a tab sits until you drag it somewhere: the middle of the right edge\n"
                                   + "instead of the left. A tab you have dragged keeps its own spot.");

            if (ImGui.Button("Reset tab positions##dock"))
            {
                _config.EdgeDockTabs.Clear();
                _save();
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Put every tab back in the middle of the edge above.");
            ImGui.Unindent();
        }

        DrawCharacterPanelBlock();
    }

    private void DrawTweaksDuties()
    {
        var openChests = _config.AutoOpenChestsEnabled;
        if (ImGui.Checkbox("Auto-open treasure chests##qol", ref openChests))
        {
            _config.AutoOpenChestsEnabled = openChests;
            _save();
        }
        CharonTheme.HelpMarker("Walk within reach of a chest and open it. Out of combat only, never\n"
                               + "in high-end duties, and never a chest someone already opened.\n"
                               + "Ported from Pandora's Box (BSD-3-Clause).");
        if (openChests)
        {
            ImGui.Indent();
            var chestRange = _config.ChestOpenRange;
            ImGui.SetNextItemWidth(160f);
            if (ImGui.SliderFloat("Open range (yalms)##qol", ref chestRange, 2f, 8f, "%.1f"))
            {
                _config.ChestOpenRange = chestRange;
                _save();
            }
            CharonTheme.HelpMarker("How close before the open fires. The game enforces its own\n"
                                   + "interact limit — past it, the chest simply opens as soon as\n"
                                   + "you get near enough.");
            ImGui.Unindent();
        }

        var autoQte = _config.AutoQteEnabled;
        if (ImGui.Checkbox("Auto Active Time Maneuver##qol", ref autoQte))
        {
            _config.AutoQteEnabled = autoQte;
            _save();
        }
        CharonTheme.HelpMarker("Mash the button when an ATM appears, so an unattended toon never\n"
                               + "fails one. Direct Chat is parked off during the mash and restored\n"
                               + "after. Ported from Pandora's Box (BSD-3-Clause).");

        var autoCommend = _config.AutoCommendEnabled;
        if (ImGui.Checkbox("Auto-commendation after duty##qol", ref autoCommend))
        {
            _config.AutoCommendEnabled = autoCommend;
            _save();
        }
        CharonTheme.HelpMarker("Commend a party member when the end-of-duty banner appears.\n"
                               + "Never people you queued WITH (the game refuses premades), never\n"
                               + "in PvP. Ported from Pandora's Box (BSD-3-Clause).");
        if (autoCommend)
        {
            ImGui.Indent();
            var prio = _config.CommendPriority;
            ImGui.SetNextItemWidth(160f);
            if (ImGui.Combo("Priority##commend", ref prio, "Tank first Healer first DPS first No priority "))
            {
                _config.CommendPriority = prio;
                _save();
            }

            var hideChat = _config.CommendHideChat;
            if (ImGui.Checkbox("Hide chat message##commend", ref hideChat))
            {
                _config.CommendHideChat = hideChat;
                _save();
            }

            var exclDeaths = _config.CommendExcludeDeaths;
            if (ImGui.Checkbox("Exclude members that died##commend", ref exclDeaths))
            {
                _config.CommendExcludeDeaths = exclDeaths;
                _save();
            }
            ImGui.Unindent();
        }
    }

    private void DrawTweaksDialogue()
    {
        var autoTurnIn = _config.AutoTurnInEnabled;
        if (ImGui.Checkbox("Auto-select turn-ins##qol", ref autoTurnIn))
        {
            _config.AutoTurnInEnabled = autoTurnIn;
            _save();
        }
        CharonTheme.HelpMarker("When an item turn-in window opens (quest hand-ins, supply missions),\n"
                               + "fill every slot automatically. Ported from Pandora's Box\n"
                               + "(BSD-3-Clause).");
        if (autoTurnIn)
        {
            ImGui.Indent();
            var confirm = _config.AutoTurnInConfirm;
            if (ImGui.Checkbox("Automatically confirm##turnin", ref confirm))
            {
                _config.AutoTurnInConfirm = confirm;
                _save();
            }
            CharonTheme.HelpMarker("Also press Hand Over once filled. Off by default — handing\n"
                                   + "items over is a decision, filling the window is not.");
            ImGui.Unindent();
        }

        var textAdvance = _config.TextAdvanceEnabled;
        if (ImGui.Checkbox("Auto-advance dialogue##qol", ref textAdvance))
        {
            _config.TextAdvanceEnabled = textAdvance;
            _save();
        }
        CharonTheme.HelpMarker("Click through quest dialogue (Talk boxes) automatically. Off by\n"
                               + "default — on a box a human is playing this eats the story. Odysseus\n"
                               + "can also switch it on over IPC with a self-expiring lease while it\n"
                               + "runs quests, regardless of this toggle.");

        var skipCutscenes = _config.CutsceneSkipEnabled;
        if (ImGui.Checkbox("Skip cutscenes##qol", ref skipCutscenes))
        {
            _config.CutsceneSkipEnabled = skipCutscenes;
            _save();
        }
        CharonTheme.HelpMarker("During a cutscene the game lets you skip, raises the game's own\n"
                               + "\"Skip cutscene?\" prompt and answers Yes — for unattended toons. No key\n"
                               + "is pressed, so it works whatever your Esc is bound to. Never over\n"
                               + "another choice. Off by default: on a box someone is playing, it skips\n"
                               + "their story. Odysseus can switch it either way while it runs.");
    }

    private void DrawTweaksCursor()
    {
        var cursorFinder = _config.CursorFinderEnabled;
        if (ImGui.Checkbox("Shake the mouse to find it##qol", ref cursorFinder))
        {
            _config.CursorFinderEnabled = cursorFinder;
            _save();
        }
        CharonTheme.HelpMarker("Lost the cursor? Shake the mouse: a circle and lines across the whole\n"
                               + "screen point at it, fading as you stop. Ordinary movement never sets it\n"
                               + "off. From Where's Mouse? by Paissa Heavy Industries (MIT).");

        var cursorDot = _config.CursorDotEnabled;
        if (ImGui.Checkbox("Dot on the cursor##qol", ref cursorDot))
        {
            _config.CursorDotEnabled = cursorDot;
            _save();
        }
        CharonTheme.HelpMarker("A dot that always sits on the mouse cursor, so it is easy to track\n"
                               + "over busy scenery.");
        if (cursorDot)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(140f);
            var dotSize = _config.CursorDotSize;
            if (ImGui.SliderFloat("Size##cursordot", ref dotSize, 1f, 40f, "%.0f px"))
            {
                _config.CursorDotSize = dotSize;
                _save();
            }

            ImGui.SameLine();
            ImGui.SetNextItemWidth(140f);
            var dotOpacity = _config.CursorDotOpacity * 100f;
            if (ImGui.SliderFloat("Opacity##cursordot", ref dotOpacity, 5f, 100f, "%.0f%%"))
            {
                _config.CursorDotOpacity = dotOpacity / 100f;
                _save();
            }
        }

        if (cursorFinder || cursorDot)
        {
            ImGui.Indent();
            var tint = _config.CursorFinderColor;
            if (ImGui.ColorEdit4("Colour##cursorfinder", ref tint, ImGuiColorEditFlags.NoInputs | ImGuiColorEditFlags.AlphaBar))
            {
                _config.CursorFinderColor = tint;
                _save();
            }

            ImGui.SameLine();
            var combatOnly = _config.CursorFinderCombatOnly;
            if (ImGui.Checkbox("Only in combat##cursorfinder", ref combatOnly))
            {
                _config.CursorFinderCombatOnly = combatOnly;
                _save();
            }

            ImGui.Unindent();
        }
    }

    private void DrawTweaksBackground()
    {
        var more = _config.MoreClientsEnabled;
        if (ImGui.Checkbox("Allow more than two clients on this PC##moreclients", ref more))
        {
            _config.MoreClientsEnabled = more;
            _save();
        }
        CharonTheme.HelpMarker("The game allows two clients: each one takes one of two Windows locks as it\n"
                               + "starts, and a third finds none free. This gives up this client's lock once\n"
                               + "Charon has loaded, so the next client can start. Nothing else changes.\n\n"
                               + "Turn it on in every launcher folder you use. Let each client reach the\n"
                               + "title screen, where its plugins have loaded, before you start the next.\n\n"
                               + "Switching it off counts from the next start: a released lock cannot be\n"
                               + "taken back. Having another plugin do the same is fine.");
        DrawStatusLine(_moreClients.Status, CharonTheme.TextDim);

        ImGui.Spacing();
        DrawWindowTitleBlock();

        ImGui.Spacing();
        DrawLogCleanerBlock();

        ImGui.Spacing();
        DrawLogQuietBlock();

        ImGui.Spacing();
        DrawAfkGuardBlock();

        ImGui.Spacing();
        DrawPlayerRangeBlock();

        ImGui.Spacing();
        DrawBotRenderBlock();
    }

    private void DrawLogCleanerBlock()
    {
        var on = _config.LogCleanerEnabled;
        if (ImGui.Checkbox("Clear the Dalamud log before it fills##logcleaner", ref on))
        {
            _config.LogCleanerEnabled = on;
            _save();
        }
        CharonTheme.HelpMarker("Dalamud stops writing dalamud.log once it reaches 100 MiB, and nothing more\n"
                               + "is logged until the game restarts. This checks the size once a minute and\n"
                               + "clears the log at 90 MiB, keeping the most recent 10 MiB in dalamud.old.log\n"
                               + "(what Dalamud itself keeps when the game starts). New entries carry on in the\n"
                               + "same file. The /xllog window is not touched.\n\n"
                               + "Stands down while XASlave's automatic log cleanup is on in this client.");
        ImGui.SameLine();
        using (ImRaii.Disabled(_logCleaner.Busy))
        {
            if (ImGui.SmallButton("Clear now##logcleaner"))
                _logCleaner.CleanNow();
        }
        ImGui.SameLine();
        if (ImGui.SmallButton("Open the log##logcleaneropen"))
            _openDalamudLog();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            var size = _logCleaner.CurrentSize();
            ImGui.SetTooltip(size < 0
                ? "Archive and clear dalamud.log now."
                : $"Archive and clear dalamud.log now (it is {LogCleanup.Size(size)}).");
        }
        DrawStatusLine(_logCleaner.Status, CharonTheme.TextDim);
    }

    private void DrawLogQuietBlock()
    {
        var on = _config.LogQuietEnabled;
        if (ImGui.Checkbox("Quiet chosen plugins in the Dalamud log##logquiet", ref on))
        {
            _config.LogQuietEnabled = on;
            _save();
            _logQuiet.Nudge();
        }
        CharonTheme.HelpMarker("Raises the Dalamud log level of the plugins ticked below, so their lower\n"
                               + "lines never reach /xllog or dalamud.log. The plugins themselves run exactly\n"
                               + "as before; only their logging is filtered. A plugin that logs some other\n"
                               + "way than Dalamud's own plugin log cannot be quieted.\n\n"
                               + "Unticking a plugin or switching this off puts its level back. Dalamud does\n"
                               + "not save these levels, so a reloaded plugin is quieted again by itself.\n"
                               + "Charon's own lines are not offered: they are how its features are checked.\n\n"
                               + "Stands down while XASlave's Dalamud Log Disabler is on in this client.");
        if (!on)
            return;

        ImGui.Indent();
        ImGui.SetNextItemWidth(260);
        var keep = LogQuiet.Clamp(_config.LogQuietKeepLevel);
        var index = 0;
        for (var i = 0; i < LogQuiet.Choices.Count; i++)
        {
            if (LogQuiet.Choices[i].Level == keep)
                index = i;
        }
        var labels = LogQuiet.Choices.Select(c => c.Label).ToArray();
        if (ImGui.Combo("Lines kept##logquietkeep", ref index, labels, labels.Length))
        {
            _config.LogQuietKeepLevel = LogQuiet.Choices[index].Level;
            _save();
            _logQuiet.Nudge();
        }

        ImGui.SetNextItemWidth(260);
        ImGui.InputTextWithHint("##logquietfilter", "filter plugins…", ref _logQuietFilter, 64);
        if (ImGui.BeginChild("##logquietlist", new Vector2(0, 160), true))
        {
            var chosen = new HashSet<string>(_config.LogQuietPlugins, StringComparer.OrdinalIgnoreCase);
            foreach (var (internalName, name, reachable) in _logQuiet.Plugins)
            {
                if (_logQuietFilter.Length > 0
                    && !name.Contains(_logQuietFilter, StringComparison.OrdinalIgnoreCase)
                    && !internalName.Contains(_logQuietFilter, StringComparison.OrdinalIgnoreCase))
                    continue;

                var ticked = chosen.Contains(internalName);
                using (ImRaii.Disabled(!reachable && !ticked))
                {
                    if (ImGui.Checkbox($"{name}##logquiet{internalName}", ref ticked))
                    {
                        _config.LogQuietPlugins.RemoveAll(n => n.Equals(internalName, StringComparison.OrdinalIgnoreCase));
                        if (ticked)
                            _config.LogQuietPlugins.Add(internalName);
                        _save();
                        _logQuiet.Nudge();
                    }
                }
                if (!reachable)
                {
                    ImGui.SameLine();
                    ImGui.TextColored(CharonTheme.TextDim, "(no Dalamud plugin log found)");
                }
            }
        }
        ImGui.EndChild();
        ImGui.Unindent();
        DrawStatusLine(_logQuiet.Status, CharonTheme.TextDim);
    }

    private void DrawWindowTitleBlock()
    {
        var on = _config.WindowTitleEnabled;
        if (ImGui.Checkbox("Name the game window##windowtitle", ref on))
        {
            _config.WindowTitleEnabled = on;
            _save();
        }
        CharonTheme.HelpMarker("Adds the client's process id and the logged-in character to the game\n"
                               + "window's title, so the taskbar and alt-tab tell your clients apart:\n"
                               + "  25508 - FINAL FANTASY XIV - Korha Ishere\n\n"
                               + "It stands down while XASlave's Window Renamer is on in this client, so\n"
                               + "the two never fight; turn that one off and Charon takes over. The\n"
                               + "game's own title comes back when this is off or Charon unloads.\n\n"
                               + "Set it in every launcher folder you use.");
        if (on)
        {
            ImGui.Indent();
            var pid = _config.WindowTitleShowProcessId;
            if (ImGui.Checkbox("Process id##windowtitle", ref pid))
            {
                _config.WindowTitleShowProcessId = pid;
                _save();
            }

            ImGui.SameLine();
            var character = _config.WindowTitleShowCharacter;
            if (ImGui.Checkbox("Character##windowtitle", ref character))
            {
                _config.WindowTitleShowCharacter = character;
                _save();
            }
            ImGui.Unindent();
        }
        DrawStatusLine(ScrambleIn(_windowTitle.Status), CharonTheme.TextDim);
    }

    /// <summary>Deep-dungeon specific tools: the floor map and the ESP overlay.</summary>
    private void DrawDeepDungeonSection()
    {
        DrawPageHeader("Deep Dungeon");

        DeepDungeonSettingsView.Draw(_config, _save, _palaceSpots, _localContentId());
    }

    /// <summary>
    /// The variant dungeons: this character's record (the game's own), every route's steps, and the route
    /// being guided — which the in-dungeon window and the world markers follow.
    /// </summary>
    /// <summary>Eureka: the ESP overlay's switches, its legend, and where its facts come from.</summary>
    private void DrawEurekaSection()
    {
        DrawPageHeader("Eureka");

        DrawStatusLine($"Instance: {_fieldInstance.Status}", CharonTheme.TextDim);
        ImGui.Spacing();

        var esp = _config.EurekaEspEnabled;
        if (ImGui.Checkbox("Eureka ESP overlay##eureka", ref esp))
        {
            _config.EurekaEspEnabled = esp;
            _save();
        }
        CharonTheme.HelpMarker("Draws over the world in Anemos, Pagos, Pyros and Hydatos: each mob's aggro\n"
                               + "by how it notices you, the friendly elementals and where they spawn, and\n"
                               + "bunny coffers with their spots while the coffer hunt is on.");

        if (esp)
        {
            ImGui.Indent();
            var mobs = _config.EurekaEspMobs;
            if (ImGui.Checkbox("Mob aggro##eureka", ref mobs))
            {
                _config.EurekaEspMobs = mobs;
                _save();
            }

            var names = _config.EurekaEspMobNames;
            if (ImGui.Checkbox("Mob names and levels##eureka", ref names))
            {
                _config.EurekaEspMobNames = names;
                _save();
            }
            CharonTheme.HelpMarker("Mobs 2 or more elemental levels BELOW you do not attack unless you hit\n"
                                   + "them (Console Games Wiki). Those are drawn faded and say \"ignores you\".");

            var elementalSpots = _config.EurekaEspElementalSpots;
            if (ImGui.Checkbox("Elemental spawn spots##eureka", ref elementalSpots))
            {
                _config.EurekaEspElementalSpots = elementalSpots;
                _save();
            }
            CharonTheme.HelpMarker("The friendly elemental (one kind per zone) buffs damage and elemental\n"
                                   + "EXP. It spawns on a fixed set of spots; the live one is drawn filled.");

            var cofferSpots = _config.EurekaEspCofferSpots;
            if (ImGui.Checkbox("Bunny coffer spots##eureka", ref cofferSpots))
            {
                _config.EurekaEspCofferSpots = cofferSpots;
                _save();
            }
            CharonTheme.HelpMarker("Shown only while you have the coffer hunt buff (Cache Me if You Can), with\n"
                                   + "a line to the nearest spot. Pagos, Pyros and Hydatos; Anemos has no bunnies.");

            var fates = _config.EurekaEspFates;
            if (ImGui.Checkbox("Lines to live NMs and bunny FATEs##eureka", ref fates))
            {
                _config.EurekaEspFates = fates;
                _save();
            }
            CharonTheme.HelpMarker("A line from you to every notorious monster, bunny FATE and Ovni that is up,\n"
                                   + "wherever it is in the zone, labelled with the boss, its level, progress and\n"
                                   + "distance. NM list from EurekaHelper (Apache-2.0).");

            var exp = _config.EurekaEspExp;
            if (ImGui.Checkbox("Colour mobs by EXP##eureka", ref exp))
            {
                _config.EurekaEspExp = exp;
                _save();
            }
            CharonTheme.HelpMarker("Mob labels say what a kill is worth at your elemental level (Console Games\n"
                                   + "Wiki): bright green = peak EXP (6-8 levels above you), green = EXP that\n"
                                   + "chains (your level to 5 above), white = low EXP (below you, no chain),\n"
                                   + "grey = no EXP (more than 8 levels apart).");

            var triggers = _config.EurekaEspNmTriggers;
            if (ImGui.Checkbox("NM trigger mobs##eureka", ref triggers))
            {
                _config.EurekaEspNmTriggers = triggers;
                _save();
            }
            CharonTheme.HelpMarker("Over every mob whose kills spawn a notorious monster: which NM, and whether the\n"
                                   + "weather and time of day allow it now (amber) or how long until they do.");
            ImGui.Unindent();
        }

        DrawEurekaSpawnTable();

        ImGui.Spacing();
        Styling.Text("Legend", CharonTheme.TextMuted);
        DrawStatusLine("Cone = sight (true sight in pink) · ring with a filled core = sound · violet ring = magic "
                       + "(sprites: don't cast near them) · dark red ring = low HP (Ashkin, night) · grey ring = "
                       + "no aggro on record. A \"?\" means the type comes from a family rule or one weak source.",
            CharonTheme.TextDim);
        DrawStatusLine("Aggro ranges are drawn as hitbox + 10 yalms — Eureka's real radii are not published. "
                       + "Pyros is covered almost mob by mob, Hydatos partly; most of Anemos and Pagos is unknown.",
            CharonTheme.TextDim);
        DrawStatusLine("Sources: community Eureka Bestiary sheet, Console Games Wiki and guides (facts only); "
                       + "elemental spots from EurekaHelper (Apache-2.0), coffer spots from Eureka Linker (MIT).",
            CharonTheme.TextDisabled);

        ImGui.Spacing();
        DrawStatusLine(_eurekaStatus(), CharonTheme.TextDim);
    }

    /// <summary>Every NM in one Eureka zone: its trigger mob, what it needs and when that next happens.</summary>
    private void DrawEurekaSpawnTable()
    {
        var (here, live) = _eurekaNow();
        var zones = new[] { EurekaZones.Anemos, EurekaZones.Pagos, EurekaZones.Pyros, EurekaZones.Hydatos };
        var inEureka = EurekaZones.IsEureka(here);
        var labels = new[] { inEureka ? $"Where I am ({EurekaZones.Name(here)})" : "Where I am (not in Eureka)" }
            .Concat(zones.Select(EurekaZones.Name)).ToArray();
        var zone = _eurekaZonePick > 0 ? zones[_eurekaZonePick - 1] : inEureka ? here : EurekaZones.Anemos;

        ImGui.Spacing();
        Styling.Text("Notorious monsters", CharonTheme.TextMuted);
        ImGui.SetNextItemWidth(220f);
        ImGui.Combo("##eurekaZone", ref _eurekaZonePick, labels, labels.Length);

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var weather = EorzeaClock.WeatherAt(zone, now);
        var nextWeather = (now / EorzeaClock.WeatherPeriodSeconds + 1) * EorzeaClock.WeatherPeriodSeconds;
        var hour = EorzeaClock.Hour(now);
        DrawStatusLine($"{EurekaZones.Name(zone)} now: {EurekaWeather.Name(weather)} · {(EorzeaClock.IsNight(now) ? "night" : "day")} "
                       + $"(Eorzea {hour:00}:00) · weather changes in {EurekaSpawns.Span(nextWeather - now)}"
                       + (zone == here && live == null ? " · live NMs not read (ESP off)" : ""),
            CharonTheme.TextDim);

        if (!ImGui.BeginTable("eurekaNms", 4,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            return;
        ImGui.TableSetupColumn("NM", ImGuiTableColumnFlags.WidthFixed, 190f);
        ImGui.TableSetupColumn("Kill", ImGuiTableColumnFlags.WidthFixed, 170f);
        ImGui.TableSetupColumn("Needs", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("When", ImGuiTableColumnFlags.WidthFixed, 130f);
        ImGui.TableHeadersRow();

        foreach (var trigger in EurekaSpawns.InZone(zone)
                     .OrderBy(t => EurekaFates.Find(t.FateId)?.Level ?? 0))
        {
            var nm = EurekaFates.Find(trigger.FateId);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(nm is { } n ? $"{n.Boss} (Lv{n.Level})" : $"FATE {trigger.FateId}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(trigger.TriggerName);
            ImGui.TableNextColumn();
            var needs = trigger.Needs();
            ImGui.TextColored(needs.Length == 0 ? CharonTheme.TextDisabled : CharonTheme.TextDim,
                needs.Length == 0 ? "anytime" : needs);
            ImGui.TableNextColumn();
            if (zone == here && live != null && live.Contains(trigger.FateId))
            {
                ImGui.TextColored(CharonTheme.AccentAmber, "UP NOW");
                continue;
            }

            var window = EurekaSpawns.NextWindow(trigger, now);
            var open = window is { } w && w.Start <= now;
            ImGui.TextColored(open ? CharonTheme.StatusGreen : CharonTheme.TextDim, EurekaSpawns.Describe(window, now));
        }

        ImGui.EndTable();
        DrawStatusLine("\"When\" is the weather and time of day only: an NM also needs its trigger mobs killed, and "
                       + "respawns about 2 hours after it was last defeated, which Charon cannot see. Spawn data "
                       + "from EurekaHelper (Apache-2.0); Mercury tracks the respawn timers.", CharonTheme.TextDisabled);
    }

    private void DrawVariantSection()
    {
        DrawPageHeader("Variant", $"Every route through the four variant dungeons · {VariantView.Summary(_variant)}");

        var guide = _config.VariantGuideEnabled;
        if (ImGui.Checkbox("Route guide window in variant dungeons##variant", ref guide))
        {
            _config.VariantGuideEnabled = guide;
            _save();
        }
        CharonTheme.HelpMarker("Opens once when you enter a variant dungeon, showing the guided route step by\n"
                               + "step. Close it and it stays closed for that run.");
        ImGui.SameLine();
        if (ImGui.SmallButton("Open now##variant"))
            _openVariantGuide();

        var markers = _config.VariantMarkersEnabled;
        if (ImGui.Checkbox("Label the route in the world##variant", ref markers))
        {
            _config.VariantMarkersEnabled = markers;
            _save();
        }
        CharonTheme.HelpMarker("Only the guided route's things are labelled, so a lever says which one to pull.");
        Styling.TextWrapped(VariantView.MarkersNote, CharonTheme.TextMuted);
        ImGui.Spacing();

        // Who needs what: the party when in one, or every toon whose record the relay has delivered.
        var inParty = _variant.Group(forceFleet: false).IsParty;
        var fleet = _variant.ShowWholeFleet || !inParty;
        Styling.Text("Who needs what:", CharonTheme.TextSecondary);
        ImGui.SameLine();
        if (!inParty)
            ImGui.BeginDisabled();
        if (ImGui.RadioButton("Party##variantgroup", !fleet))
            _variant.ShowWholeFleet = false;
        if (!inParty)
            ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.RadioButton("Whole fleet##variantgroup", fleet))
            _variant.ShowWholeFleet = true;
        ImGui.SameLine();
        Styling.Text($"{_variant.FleetRecordCount} other toon(s) reported", CharonTheme.TextMuted);
        CharonTheme.HelpMarker("Each box running Charon reports its own route record over the LAN relay\n"
                               + "(only a toon's own client can read it). In a party, the suggested route\n"
                               + "becomes the one that earns a record for the most of you.");
        ImGui.Spacing();

        foreach (var dungeon in Charon.Features.Variant.VariantRoutes.All)
        {
            var progress = _variant.Progress(dungeon);
            var count = progress == null ? "" : $"  {progress.Done.Count}/{dungeon.Routes.Count}";
            var flags = _variant.Current == dungeon ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;
            if (ImGui.CollapsingHeader($"{dungeon.Name}{count}##variant{dungeon.Series}", flags))
            {
                ImGui.Indent();
                VariantView.DrawDungeon(_variant, dungeon, compact: false, Display);
                ImGui.Unindent();
                ImGui.Spacing();
            }
        }
    }

    /// <summary>
    /// Stay-logged-in: the toggle, the threshold, and — the part worth having on screen — the client's
    /// own idle timer, so "am I safe" is a number rather than a feeling.
    /// </summary>
    /// <summary>
    /// The daily Grand Company board: the game's three delivery tabs, what each one asks for today, and where
    /// that item actually is — bags or a retainer.
    ///
    /// Read-only by design. The board's rows are read from the agent that owns them, so this works while the
    /// window is open or shut; handing in happens at the officer, where the game wants a mission SELECTED
    /// first and Charon does not click rows in a list whose selection mechanism it has never verified. The
    /// turn-in fill (TWEAKS → auto-select turn-ins) fills the delivery window once the game opens it.
    /// </summary>
    /// <summary>
    /// The day's request list, kept as a snapshot — the list a crafter works from.
    ///
    /// It is a snapshot because the board is only readable while it is open, and it is per character because the
    /// company asks each of them for different things. Nothing downstream is wired to it yet: the hand-off (a
    /// crafting list Hephaestus can pull over IPC) is the next step, and the list is captured now so that step has
    /// something real to work from.
    /// </summary>
    private void DrawRequestSnapshotCard()
    {
        var character = _localContentId().ToString();
        var snapshot = _config.GcRequests.TryGetValue(character, out var known) ? known : null;

        ImGui.Spacing();
        DrawStatusLine($"Request list snapshot: {GcRequests.Describe(snapshot, DateTime.UtcNow)}",
            CharonTheme.TextSecondary);

        if (ImGui.Button("Take snapshot"))
        {
            var taken = _gcDailies.CaptureRequests(DateTime.Now);
            if (taken != null)
            {
                _config.GcRequests[taken.Character] = taken;
                _save();
            }
        }

        CharonTheme.HelpMarker("Captured from the delivery board while it is open, because the rows are only\n"
                               + "readable then. This is the list the crafter hand-off will read\n"
                               + "(Charon.GrandCompany.GetRequestsJson) — adding items to a crafting list comes\n"
                               + "next.");

        if (snapshot == null)
            return;

        foreach (var (entry, shortfall) in GcRequests.Demand(snapshot,
                     id => _gcDailies.InBags(id) + _gcDailies.InRetainers(id)))
        {
            var kind = entry.Kind == GcMissionKind.Supply ? "craft" : "gather";
            DrawStatusLine($"  {entry.Name} — {kind} ({entry.Job}) · asked {entry.Requested:N0} · need {shortfall:N0}",
                shortfall == 0 ? CharonTheme.TextDisabled : CharonTheme.TextSecondary);
        }

        // The hand-off itself. Queue is the default because it is reversible and starts nothing; running the list
        // drives the character, so it is a separate, clearly-labelled button.
        var handoff = CraftHandoff.Build(snapshot,
            id => _gcDailies.InBags(id) + _gcDailies.InRetainers(id));

        ImGui.Spacing();
        DrawStatusLine($"Hephaestus hand-off: {CraftHandoff.Describe(handoff)}", CharonTheme.TextSecondary);

        if (handoff.Any)
        {
            if (ImGui.Button("Send to Hephaestus queue"))
                _handoffResult = _handOffToHephaestus(false);

            ImGui.SameLine();

            if (ImGui.Button("Craft now (starts Hephaestus)"))
                _handoffResult = _handOffToHephaestus(true);
        }

        if (_handoffResult.Length > 0)
            DrawStatusLine(_handoffResult, CharonTheme.TextMuted);
    }

    private void DrawGcDailiesSection()
    {
        DrawPageHeader("Grand Company Dailies", "supply, provisioning and expert delivery — what the day asks for");

        var board = _gcDailies.Read();
        var plans = _gcDailies.Plans(board);

        DrawStatusLine($"{GcDailies.GrandCompanyName(board.Company)} · rank {board.Rank} · "
                       + $"{board.Seals:N0} / {board.MaxSeals:N0} seals");

        // The Timers window's mission-allowance line says when the request list ROLLS OVER. It is the number the
        // player reads off their own window, and it is not a statement about what has been handed in — a
        // countdown here does not mean today is done, which is exactly the claim this line used to make.
        if (board.AllowanceSeenUtc is { } seen)
        {
            var age = DateTime.UtcNow - seen;
            var verdict = board.DailiesOpen switch
            {
                true => "the request list is current",
                false => "the request list rolls over when it expires",
                _ => "state not recognised",
            };

            DrawStatusLine($"Next mission allowance: {board.AllowanceText} ({verdict})"
                           + $", read {(age.TotalMinutes < 1 ? "just now" : $"{age.TotalMinutes:0} min ago")}",
                CharonTheme.TextSecondary);
        }
        else
        {
            DrawStatusLine($"Next mission allowance: {board.AllowanceStatus}", CharonTheme.TextMuted);
        }

        // The ROWS decide, and nothing else. A sentence being present in the window's value array is not proof
        // that it is on screen — the client fills values for every tab when the window opens, so
        // "No more deliveries are being accepted today." sits in there while the Supply tab is showing eight
        // rows with nothing handed in. Trusting that string is what made this page claim the day was done.
        DrawStatusLine(GcDailies.RequestSummary(plans, board.Open), CharonTheme.TextSecondary);

        // The window's own sentence is shown only when the tab being LOOKED AT is empty, which is when the game
        // is actually showing it — "You possess no applicable items." is the Expert Delivery tab saying it.
        if (board.Notice.Length > 0 && board.SelectedTabEmpty)
            DrawStatusLine($"the window says: \"{board.Notice}\"", CharonTheme.TextMuted);

        DrawRequestSnapshotCard();

        DrawStatusLine(GcDailies.Summarise(plans), CharonTheme.TextSecondary);
        DrawStatusLine(board.Status, CharonTheme.TextDisabled);
        ImGui.Spacing();

        if (board.Missions.Count == 0)
        {
            CharonTheme.HelpMarker("The board's rows are read from the game while you are at a Grand Company\n"
                                   + "officer: ask to submit supplies, provisioning or gear, and they fill in here.\n"
                                   + "Nothing about this page is a click on your behalf.");
            return;
        }

        // The tab counts, by the client's own three-way split.
        var supply = plans.Where(p => p.Mission.Kind == GcMissionKind.Supply).ToList();
        var provisioning = plans.Where(p => p.Mission.Kind == GcMissionKind.Provisioning).ToList();
        var expert = plans.Where(p => p.Mission.Kind == GcMissionKind.ExpertDelivery).ToList();

        var scale = ImGuiHelpers.GlobalScale;
        var tileWidth = Math.Max(150f, (ImGui.GetContentRegionAvail().X / 3f) - (12f * scale));
        StatTile.Draw("Supply (DoH)", $"{supply.Count(p => p.Ready)}/{supply.Count}",
            supply.Count == 0 ? "nothing requested today" : $"{supply.Count} mission(s) requested",
            CharonTheme.AccentCyan, tileWidth);
        ImGui.SameLine();
        StatTile.Draw("Provisioning (DoL)", $"{provisioning.Count(p => p.Ready)}/{provisioning.Count}",
            provisioning.Count == 0 ? "nothing requested today" : $"{provisioning.Count} mission(s) requested",
            CharonTheme.AccentMint, tileWidth);
        ImGui.SameLine();
        StatTile.Draw("Expert Delivery", expert.Count.ToString(),
            "gear hand-ins — unlimited, SealBreaker's loop", CharonTheme.AccentAmber, tileWidth);

        ImGui.Spacing();

        if (!ImGui.BeginTable("gcRows", 8,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            return;

        ImGui.TableSetupColumn("For", ImGuiTableColumnFlags.WidthFixed, 52f);
        ImGui.TableSetupColumn("Item", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Req", ImGuiTableColumnFlags.WidthFixed, 36f);
        ImGui.TableSetupColumn("Exp", ImGuiTableColumnFlags.WidthFixed, 84f);
        ImGui.TableSetupColumn("Seals", ImGuiTableColumnFlags.WidthFixed, 54f);
        ImGui.TableSetupColumn("Bags", ImGuiTableColumnFlags.WidthFixed, 44f);
        ImGui.TableSetupColumn("Retainers", ImGuiTableColumnFlags.WidthFixed, 66f);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 250f);
        ImGui.TableHeadersRow();

        foreach (var plan in plans)
        {
            var mission = plan.Mission;

            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            Styling.Text(mission.Job.Length > 0
                ? mission.Job
                : mission.Kind == GcMissionKind.ExpertDelivery ? "gear" : "—", CharonTheme.TextDim);

            ImGui.TableNextColumn();
            Styling.Text(mission.ItemName + (mission.BonusReward ? "  ★" : string.Empty),
                plan.Ready ? CharonTheme.TextStrong : CharonTheme.TextSecondary);

            ImGui.TableNextColumn();
            Styling.Text(mission.Requested.ToString(), CharonTheme.TextDim);

            ImGui.TableNextColumn();
            Styling.Text(mission.ExpReward > 0 ? mission.ExpReward.ToString("N0") : "—", CharonTheme.TextDim);

            ImGui.TableNextColumn();
            Styling.Text(mission.SealReward > 0 ? mission.SealReward.ToString("N0") : "—", CharonTheme.TextDim);

            ImGui.TableNextColumn();
            Styling.Text(plan.InBags.ToString(), plan.InBags >= mission.Requested && mission.Requested > 0
                ? CharonTheme.AccentMint
                : CharonTheme.TextDim);

            // The column the game's own board cannot show: its possessed count only ever sees the bags.
            ImGui.TableNextColumn();
            Styling.Text(plan.InRetainers > 0 ? plan.InRetainers.ToString() : "—",
                plan.NeedsFetch ? CharonTheme.AccentAmber : CharonTheme.TextDim);

            ImGui.TableNextColumn();
            Styling.Text(plan.Status, plan.Ready
                ? CharonTheme.AccentMint
                : plan.NeedsFetch ? CharonTheme.AccentAmber : CharonTheme.TextMuted);
        }

        ImGui.EndTable();

        ImGui.Spacing();
        DrawStatusLine("Hand in at the officer: pick the mission there and the delivery window's fill "
                       + "(TWEAKS → auto-select turn-ins) puts the item in for you. Selecting the mission is "
                       + "yours — Charon does not click rows in a list it has not verified.",
            CharonTheme.TextMuted);
        DrawStatusLine(_gcDailies.Status, CharonTheme.TextDisabled);
    }

    private void DrawPlayerRangeBlock()
    {
        var contentId = _localContentId();
        var setting = _config.PlayerRangeFor(contentId);

        using (ImRaii.Disabled(contentId == 0))
        {
            var on = setting.Enabled;
            if (ImGui.Checkbox("Hide other players beyond a distance (this character)##playerrange", ref on))
            {
                setting.Enabled = on;
                _save();
            }
        }

        CharonTheme.HelpMarker("The game can limit how many characters it shows, but not how far away.\n"
                               + "This stops it drawing other players beyond the distance you set, for\n"
                               + "this character only. They are still there as far as the game and\n"
                               + "Charon are concerned, so follow and Heal Watch work as before.\n\n"
                               + "Always shown: your party and alliance, friends, the fleet, and whoever\n"
                               + "you have targeted. Off in PvP, and paused in cutscenes and group pose.\n\n"
                               + "Their minions and pets are not hidden.");

        if (!setting.Enabled)
            return;

        ImGui.Indent();
        var range = Charon.Features.Tweaks.PlayerDrawRange.Clamp(setting.Range);
        ImGui.SetNextItemWidth(200f);
        if (ImGui.SliderFloat("Distance (yalms)##playerrange", ref range,
                Charon.Features.Tweaks.PlayerDrawRange.MinRange, Charon.Features.Tweaks.PlayerDrawRange.MaxRange, "%.0f"))
        {
            setting.Range = range;
            _save();
        }

        var plates = setting.HideNameplates;
        if (ImGui.Checkbox("Hide their nameplates too##playerrange", ref plates))
        {
            setting.HideNameplates = plates;
            _save();
        }

        DrawStatusLine(_playerRange.Status, CharonTheme.TextDisabled);
        ImGui.Unindent();
    }

    private void DrawCharacterPanelBlock()
    {
        var on = _config.CharacterPanelEnabled;
        if (ImGui.Checkbox("Refined Character window##cpr", ref on))
        {
            _config.CharacterPanelEnabled = on;
            _save();
        }

        CharonTheme.HelpMarker("Rebuilds the game's Character window to show what your stats do: crit and\n"
                               + "direct hit chance, determination and tenacity as percentages, recast times,\n"
                               + "mitigation, and average damage and healing per 100 potency. Hovering a stat\n"
                               + "shows how many points the next tier needs and how many are wasted.\n\n"
                               + "Hold Ctrl to see recast times without your job's speed buff, and an item's\n"
                               + "stats without the item level sync.\n\n"
                               + "This is Character Panel Refined by Kouzukii (MIT), built into Charon. While\n"
                               + "that plugin is loaded, Charon leaves the window to it.");

        if (!on)
            return;

        void Option(string label, bool value, Action<bool> set)
        {
            if (!ImGui.Checkbox(label, ref value))
                return;

            set(value);
            _save();
        }

        ImGui.Indent();
        Option("Detailed stat tooltips##cpr", _config.CharacterPanelTooltips, v => _config.CharacterPanelTooltips = v);
        Option("Average damage##cpr", _config.CharacterPanelAvgDamage, v => _config.CharacterPanelAvgDamage = v);
        Option("Average healing##cpr", _config.CharacterPanelAvgHealing, v => _config.CharacterPanelAvgHealing = v);
        Option("Crit damage increase##cpr", _config.CharacterPanelCritDamageIncrease,
            v => _config.CharacterPanelCritDamageIncrease = v);
        Option("Direct hit damage increase##cpr", _config.CharacterPanelDhDamageIncrease,
            v => _config.CharacterPanelDhDamageIncrease = v);
        Option("Crafter and gatherer stats without food##cpr", _config.CharacterPanelFoodlessStats,
            v => _config.CharacterPanelFoodlessStats = v);
        Option("Item level and item level sync##cpr", _config.CharacterPanelGearProperties,
            v => _config.CharacterPanelGearProperties = v);
        Option("Synced stats in item tooltips##cpr", _config.CharacterPanelSyncedTooltips,
            v => _config.CharacterPanelSyncedTooltips = v);
        ImGui.TextColored(CharonTheme.TextMuted, "Reopen the Character window to apply a change.");
        DrawStatusLine(_characterPanel.Status, CharonTheme.TextDisabled);
        ImGui.Unindent();
    }

    private void DrawAfkGuardBlock()
    {
        var guard = _config.AfkGuardEnabled;
        if (ImGui.Checkbox("Stay logged in when idle##afk", ref guard))
        {
            _config.AfkGuardEnabled = guard;
            _save();
            _afkGuard.Reset();
        }

        CharonTheme.HelpMarker("Watch the client's own idle timer and send it a keystroke before it\n"
                               + "logs us out. Only ever acts when the CLIENT says it is idle, and only\n"
                               + "ever in the background — a bare left Ctrl, which has no action of its own.\n"
                               + "A toon kept moving by a plugin is still idle to the client: movement is\n"
                               + "not input, which is what makes this worth having on a box that follows.");

        if (guard)
        {
            ImGui.Indent();
            var threshold = _config.AfkGuardThresholdSeconds;
            ImGui.SetNextItemWidth(200f);
            if (ImGui.SliderInt("Nudge after (seconds idle)##afk", ref threshold, 60, 1800))
            {
                _config.AfkGuardThresholdSeconds = threshold;
                _save();
            }

            CharonTheme.HelpMarker("The client logs out around the 30-minute mark; 10 minutes is early\n"
                                   + "enough to be safe and late enough that the nudge is rare.\n\n"
                                   + "Inside a duty the game is stricter — it warns at 5 minutes idle and\n"
                                   + "expels you at 10 — so there the nudge comes at 4 minutes at the latest,\n"
                                   + "whatever this is set to.");
            ImGui.Unindent();
        }

        DrawStatusLine(_afkGuard.Status
                       + (_afkGuard.Nudges > 0 ? $" · {_afkGuard.Nudges} nudges this session" : string.Empty),
            _afkGuard.StuckNudges > 0 ? CharonTheme.StatusYellow : CharonTheme.TextDim);
    }

    private void DrawFrameLimitBlock()
    {
        var contentId = _localContentId();
        var setting = _config.FrameLimitFor(contentId);
        using var disabled = ImRaii.Disabled(contentId == 0);

        var background = setting.BackgroundEnabled;
        if (ImGui.Checkbox("Background limit (this character)##framelimit", ref background))
        {
            setting.BackgroundEnabled = background;
            _save();
        }

        CharonTheme.HelpMarker("Holds this client to the rate below once its window has been in the\n"
                               + "background (or minimised) for 3 seconds. Clicking into the window ends it\n"
                               + "at once, and it never applies to loading screens.\n\n"
                               + "Every plugin, the rotation and the boss AI included, decides once per\n"
                               + "frame, so a low number also slows how fast a bot reacts.\n\n"
                               + "The game's own \"limit frame rate when inactive\" still applies if it is on\n"
                               + "in System Configuration: turn it off there to get the full rate.");

        if (background)
        {
            ImGui.Indent();
            var fps = FrameLimitPolicy.ClampBackground(setting.BackgroundFps);
            if (FpsSlider("Background", ref fps, FrameLimitPolicy.MinBackground, FrameLimitPolicy.MaxBackground))
                setting.BackgroundFps = fps;

            var full = setting.BackgroundFullInCombat;
            if (ImGui.Checkbox("Full speed in combat##framelimit", ref full))
            {
                setting.BackgroundFullInCombat = full;
                _save();
            }

            CharonTheme.HelpMarker("No background limit while this toon is in combat, or for 10 seconds\n"
                                   + "after, so a gap between pulls changes nothing.");
            ImGui.Unindent();
        }

        var foreground = setting.ForegroundEnabled;
        if (ImGui.Checkbox("Foreground limit (this character)##framelimit", ref foreground))
        {
            setting.ForegroundEnabled = foreground;
            _save();
        }

        CharonTheme.HelpMarker("Holds this client to one of three rates while you are playing it. The\n"
                               + "table says which one each activity uses. If several are going on, the\n"
                               + "highest choice wins; if none are, the base limit is used.\n\n"
                               + "A high-end duty uses its own row, not the Duties row.\n\n"
                               + "It can only lower the rate: the game's or your graphics driver's own\n"
                               + "limit still applies if it is lower.");

        if (foreground)
        {
            ImGui.Indent();
            var lower = FrameLimitPolicy.ClampForeground(setting.Lower);
            if (FpsSlider("Lower limit", ref lower, FrameLimitPolicy.MinForeground, FrameLimitPolicy.MaxForeground))
                setting.Lower = lower;
            var middle = FrameLimitPolicy.ClampForeground(setting.Base);
            if (FpsSlider("Base limit", ref middle, FrameLimitPolicy.MinForeground, FrameLimitPolicy.MaxForeground))
                setting.Base = middle;
            var upper = FrameLimitPolicy.ClampForeground(setting.Upper);
            if (FpsSlider("Upper limit", ref upper, FrameLimitPolicy.MinForeground, FrameLimitPolicy.MaxForeground))
                setting.Upper = upper;

            DrawFrameConditions(setting);
            ImGui.Unindent();
        }

        if (_frameLimiter.HasChillFrames)
        {
            if (ImGui.SmallButton("Copy my Chill Frames settings##framelimit"))
                ImportChillFrames(setting);
            CharonTheme.HelpMarker("Copies the three limits, the choice for each activity and the idle rate\n"
                                   + "(as the background limit) to this character. Neither limit is switched\n"
                                   + "on or off.\n\n"
                                   + "Turn Chill Frames off afterwards. While both are running, the lower of\n"
                                   + "the two limits applies.");
            if (_frameImportNote.Length > 0)
                DrawStatusLine(_frameImportNote, CharonTheme.TextDim);
        }

        if (_saveFrameLimit)
        {
            _saveFrameLimit = false;
            _save();
        }

        DrawStatusLine(_frameLimiter.Status, CharonTheme.TextDim);
    }

    private bool FpsSlider(string label, ref int fps, int min, int max)
    {
        ImGui.SetNextItemWidth(200f);
        var changed = ImGui.SliderInt($"{label}##framelimit", ref fps, min, max, "%d fps", ImGuiSliderFlags.AlwaysClamp);
        _saveFrameLimit |= ImGui.IsItemDeactivatedAfterEdit();
        return changed;
    }

    private void DrawFrameConditions(CharonConfig.FrameLimitSetting setting)
    {
        var choice = setting.ToChoice();
        if (!ImGui.BeginTable("##framelimitconditions", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            return;

        ImGui.TableSetupColumn("Activity");
        ImGui.TableSetupColumn("Now");
        ImGui.TableSetupColumn("Limit");
        ImGui.TableHeadersRow();
        foreach (var condition in Enum.GetValues<FrameCondition>())
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(FrameLimitPolicy.Label(condition));
            ImGui.TableNextColumn();
            var active = _frameLimiter.IsActive(condition);
            ImGui.TextColored(active ? CharonTheme.AccentMint : CharonTheme.TextDim, active ? "active" : "-");
            ImGui.TableNextColumn();
            ImGui.SetNextItemWidth(170f);
            var current = FrameLimitPolicy.TargetFor(choice, condition);
            if (ImGui.BeginCombo($"##framelimit{condition}", TargetLabel(setting, current)))
            {
                foreach (var target in Enum.GetValues<FrameLimitTarget>())
                {
                    if (!ImGui.Selectable(TargetLabel(setting, target), target == current))
                        continue;
                    setting.Targets[condition] = target;
                    _save();
                }

                ImGui.EndCombo();
            }
        }

        ImGui.EndTable();
    }

    private static string TargetLabel(CharonConfig.FrameLimitSetting setting, FrameLimitTarget target) => target switch
    {
        FrameLimitTarget.Lower => $"Lower ({FrameLimitPolicy.ClampForeground(setting.Lower)} fps)",
        FrameLimitTarget.Base => $"Base ({FrameLimitPolicy.ClampForeground(setting.Base)} fps)",
        FrameLimitTarget.Upper => $"Upper ({FrameLimitPolicy.ClampForeground(setting.Upper)} fps)",
        _ => "No limit",
    };

    private void ImportChillFrames(CharonConfig.FrameLimitSetting setting)
    {
        if (_frameLimiter.ReadChillFrames() is not { } theirs)
        {
            _frameImportNote = "Chill Frames' settings could not be read; nothing was changed";
            return;
        }

        setting.Lower = FrameLimitPolicy.ClampForeground(theirs.Lower ?? setting.Lower);
        setting.Base = FrameLimitPolicy.ClampForeground(theirs.Base ?? setting.Base);
        setting.Upper = FrameLimitPolicy.ClampForeground(theirs.Upper ?? setting.Upper);
        setting.BackgroundFps = FrameLimitPolicy.ClampBackground(theirs.Background ?? setting.BackgroundFps);
        foreach (var (condition, target) in theirs.Targets)
            setting.Targets[condition] = target;
        _save();
        _frameImportNote = $"copied: lower {setting.Lower}, base {setting.Base}, upper {setting.Upper}, "
                           + $"background {setting.BackgroundFps}, {theirs.Targets.Count} activities";
    }

    private void DrawBotRenderBlock()
    {
        var contentId = _localContentId();
        var setting = _config.RenderProfileFor(contentId);

        var on = setting.Enabled;
        using (ImRaii.Disabled(contentId == 0))
        {
            if (ImGui.Checkbox("Turn rendering down in the background (this character)##botrender", ref on))
            {
                setting.Enabled = on;
                _save();
            }
        }

        CharonTheme.HelpMarker("For a bot nobody is watching: while this client's window is in the\n"
                               + "background, Charon turns the game's own graphics settings down, and\n"
                               + "puts them back the moment you click into the window.\n\n"
                               + "Set per character, so it never touches the toon you are playing.\n\n"
                               + "These are the game's System settings, which every client on this PC\n"
                               + "shares through one settings file. Charon only changes them inside this\n"
                               + "client and puts them back when the window is focused, you log out or the\n"
                               + "plugin unloads. If the client crashes while they are down, Charon puts\n"
                               + "them back the next time this character logs in.");

        if (on)
        {
            ImGui.Indent();

            var normal = setting.NormalInCombat;
            if (ImGui.Checkbox("Normal rendering in combat##botrender", ref normal))
            {
                setting.NormalInCombat = normal;
                _save();
            }

            CharonTheme.HelpMarker("While this toon is in combat nothing is turned down: full frame rate,\n"
                                   + "your own resolution and character limit. It is turned down again\n"
                                   + "10 seconds after the fight, so a gap between pulls changes nothing.");

            var cap = setting.CapFrameRate;
            if (ImGui.Checkbox("Cap the frame rate##botrender", ref cap))
            {
                setting.CapFrameRate = cap;
                _save();
            }

            CharonTheme.HelpMarker("Turns on the game's own \"limit frame rate when inactive\" for this client.\n"
                                   + "Every plugin, the rotation and the boss AI included, decides once per\n"
                                   + "frame, so this also slows how fast the bot reacts. The Frames line on the\n"
                                   + "Debug page shows the rate it actually gives.\n\n"
                                   + "Not used while the background limit under Frame rate is on: together\n"
                                   + "they would run slower than that slider says.");

            var fewer = setting.FewerCharacters;
            if (ImGui.Checkbox("Fewest characters on screen##botrender", ref fewer))
            {
                setting.FewerCharacters = fewer;
                _save();
            }

            CharonTheme.HelpMarker("Sets the character display limit to Minimum. Drawing fewer players\n"
                                   + "is the usual fix for frame drops in busy places.");

            var low = setting.LowResolution;
            if (ImGui.Checkbox("Lower 3D resolution##botrender", ref low))
            {
                setting.LowResolution = low;
                _save();
            }

            CharonTheme.HelpMarker("Turns 3D resolution scaling down to the value below. Under 50% goes past\n"
                                   + "the lowest System Configuration offers. With DLSS, upscaling is switched\n"
                                   + "to AMD FSR while it is down, because DLSS ignores the scale.");

            if (low)
            {
                ImGui.Indent();
                var percent = BotRenderPolicy.ClampPercent(setting.ResolutionPercent);
                ImGui.SetNextItemWidth(200f);
                if (ImGui.SliderInt("Resolution##botrender", ref percent, BotRenderPolicy.MinResolutionPercent, 100, "%d%%"))
                {
                    setting.ResolutionPercent = percent;
                    _save();
                }

                ImGui.Unindent();
            }

            ImGui.Unindent();
        }

        DrawStatusLine(_botRender.Status, CharonTheme.TextDim);
        DrawWindowDock(contentId, setting);
        DrawPerfCapture();
    }

    private static readonly string[] WindowModeLabels =
        ["Off", "Always docked (stays small)", "Swap (small until clicked)"];

    /// <summary>This character's place in the window dock, and how many slots the dock has.</summary>
    private void DrawWindowDock(ulong contentId, CharonConfig.RenderProfileSetting setting)
    {
        ImGui.Spacing();
        Styling.Text("Window dock (this character)", CharonTheme.TextMuted);
        CharonTheme.HelpMarker("For running several clients on one PC: one main region and a set of small\n"
                               + "dock slots. With the dock on another screen the main region is its whole\n"
                               + "screen and the slots tile the other; on the same screen the dock is a\n"
                               + "strip down the right-hand side.\n\n"
                               + "Always docked: this toon's window stays in a small slot. For a bot.\n"
                               + "Swap: small until you click it, then it takes the main region and the\n"
                               + "window that was there drops into the free slot.\n\n"
                               + "A small window really is rendered small, which is what frees video memory\n"
                               + "(about 215 MB less at 960x540 than at 1920x1009, measured). The price is a\n"
                               + "short hitch when two windows swap. Turning it off, logging out or unloading\n"
                               + "the plugin puts the window back as it was.");

        var mode = Math.Clamp(setting.WindowMode, 0, WindowModeLabels.Length - 1);
        using (ImRaii.Disabled(contentId == 0))
        {
            ImGui.SetNextItemWidth(260f);
            if (ImGui.Combo("##windowdockmode", ref mode, WindowModeLabels, WindowModeLabels.Length))
            {
                setting.WindowMode = mode;
                _save();
            }
        }

        var slots = WindowDock.ClampSlots(_config.WindowDockSlots);
        ImGui.SetNextItemWidth(260f);
        if (ImGui.SliderInt("Dock slots (this PC)##windowdock", ref slots, WindowDock.MinSlots, WindowDock.MaxSlots))
        {
            _config.WindowDockSlots = slots;
            _save();
        }

        CharonTheme.HelpMarker("How many small windows the dock holds. Three slots plus the main region\n"
                               + "is the four-client layout. A window already placed keeps its size until\n"
                               + "its next move.");

        // The screens are re-read every couple of seconds: one may be unplugged while this is open.
        if (DateTime.UtcNow >= _dockScreensUtc)
        {
            _dockScreensUtc = DateTime.UtcNow + TimeSpan.FromSeconds(2);
            var screens = GameWindow.Screens();
            _dockScreenLabels = new[] { "Automatic" }
                .Concat(Enumerable.Range(0, screens.Count).Select(i => WindowDock.ScreenLabel(screens, i)))
                .ToArray();
        }

        _config.WindowDockMainScreen = ScreenCombo("Main region on (this PC)##windowdock", _config.WindowDockMainScreen);
        _config.WindowDockDockScreen = ScreenCombo("Dock on (this PC)##windowdock", _config.WindowDockDockScreen);
        CharonTheme.HelpMarker("Screens are numbered left to right. Automatic puts the main region on the\n"
                               + "primary screen and the dock on the screen to its right. Choose the same\n"
                               + "screen for both to get the strip layout.");

        DrawStatusLine(_windowDock.Status, CharonTheme.TextDim);
    }

    private DateTime _dockScreensUtc;
    private string[] _dockScreenLabels = ["Automatic"];

    /// <summary>A screen choice: index 0 is Automatic (stored as -1), then the screens left to right.
    /// A stored screen that is no longer plugged in shows as Automatic, which is how it behaves.</summary>
    private int ScreenCombo(string label, int stored)
    {
        var index = stored >= 0 && stored + 1 < _dockScreenLabels.Length ? stored + 1 : 0;
        ImGui.SetNextItemWidth(260f);
        if (!ImGui.Combo(label, ref index, _dockScreenLabels, _dockScreenLabels.Length))
            return stored;
        _save();
        return index - 1;
    }

    /// <summary>Record / sweep buttons and the per-step summary of the performance capture.</summary>
    private void DrawPerfCapture()
    {
        ImGui.Spacing();
        Styling.Text("Performance capture (this client)", CharonTheme.TextMuted);
        CharonTheme.HelpMarker("Writes one row a second to a file: frame rate, worst frame, this client's CPU,\n"
                               + "memory, GPU load and video memory, and what was turned down at the time.\n\n"
                               + "Record just logs what happens. Sweep steps this client through the render\n"
                               + "settings one at a time and a few fixed frame rates, about 20 seconds each,\n"
                               + "to show what each one saves against your own settings. Start it, then click\n"
                               + "away from this window: it only counts seconds spent in the background and\n"
                               + "out of combat, and waits otherwise.\n\n"
                               + "Memory probe is for fitting more clients on one video card. It tries the\n"
                               + "settings that could lower this client's video memory, one value at a time\n"
                               + "(texture detail, UI assets, shadow maps, map resolution, level of detail),\n"
                               + "then shrinks the window to 1280x720 and 960x540. Each change is made in this\n"
                               + "client only and put back when its step ends. Stay in one zone for it.");

        if (_perf.Recording)
        {
            if (ImGui.SmallButton("Stop##perf"))
                _perf.Stop();
        }
        else
        {
            if (ImGui.SmallButton("Record##perf"))
                _perf.StartRecording();
            ImGui.SameLine();
            if (ImGui.SmallButton($"Run sweep (about {Features.Perf.PerfSweepPlan.Length.TotalMinutes:0} min)##perf"))
                _perf.StartSweep();
            ImGui.SameLine();
            if (ImGui.SmallButton("Run memory probe (about 6 min)##perf"))
                _perf.StartMemoryProbe();
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Open folder##perf"))
        {
            try
            {
                System.IO.Directory.CreateDirectory(_perf.Folder);
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo(_perf.Folder) { UseShellExecute = true });
            }
            catch
            {
                // Nothing to open; the status line below still names the file.
            }
        }

        var rows = _perf.Summary;
        if (rows.Count > 0)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("Copy summary##perf"))
                ImGui.SetClipboardText(Features.Perf.PerfSummary.Table(rows));
        }

        DrawStatusLine(_perf.Status, CharonTheme.TextDim);

        if (rows.Count == 0 || !ImGui.BeginTable("perfSummary", 7,
                ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingFixedFit))
            return;

        ImGui.TableSetupColumn("Step", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Secs", ImGuiTableColumnFlags.WidthFixed, 40f);
        ImGui.TableSetupColumn("FPS", ImGuiTableColumnFlags.WidthFixed, 50f);
        ImGui.TableSetupColumn("Worst ms", ImGuiTableColumnFlags.WidthFixed, 65f);
        ImGui.TableSetupColumn("CPU cores", ImGuiTableColumnFlags.WidthFixed, 105f);
        ImGui.TableSetupColumn("GPU %", ImGuiTableColumnFlags.WidthFixed, 95f);
        ImGui.TableSetupColumn("Video MB", ImGuiTableColumnFlags.WidthFixed, 105f);
        ImGui.TableHeadersRow();

        var first = rows[0];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var baseline = i == 0;
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(row.Step);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(row.Seconds.ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{row.Fps:0.0}");
            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"{row.WorstMs:0}");
            ImGui.TableNextColumn();
            PerfCell($"{row.CpuCores:0.00}", Features.Perf.PerfSummary.Change(row.CpuCores, first.CpuCores, baseline));
            ImGui.TableNextColumn();
            PerfCell(row.Gpu3dPercent is { } gpu ? $"{gpu:0.0}" : "?",
                Features.Perf.PerfSummary.Change(row.Gpu3dPercent, first.Gpu3dPercent, baseline));
            ImGui.TableNextColumn();
            PerfCell(row.VideoMemoryMb is { } video ? $"{video:0}" : "?",
                Features.Perf.PerfSummary.Change(row.VideoMemoryMb, first.VideoMemoryMb, baseline));
        }

        ImGui.EndTable();
    }

    /// <summary>A value with its change against the first row: green for a saving, amber for a cost.</summary>
    private static void PerfCell(string value, string change)
    {
        ImGui.TextUnformatted(value);
        if (change.Length == 0)
            return;
        ImGui.SameLine();
        ImGui.TextColored(change.StartsWith('-') ? CharonTheme.StatusGreen : CharonTheme.StatusYellow, change);
    }

    private void DrawDebugSection()
    {
        DrawPageHeader("Debug");
        if (ImGui.Button("Open the Dalamud log##debuglog"))
            _openDalamudLog();
        CharonTheme.HelpMarker("Dalamud's log window, the same as typing /xllog (or /charon log).\n"
                               + "Type Charon in its filter to see only Charon's lines.");
        ImGui.Spacing();

        DrawStatusLine($"Account: {_accountStatus()}");
        DrawStatusLine($"Daedalus IPC: {(_roster.IsAvailable ? "connected" : "unavailable — manual whitelist only")}");
        DrawStatusLine($"Boarding: {ScrambleIn(_boardingStatus())}");
        DrawStatusLine($"Follow: {ScrambleIn(_followStatus())}");
        DrawStatusLine($"Fleet Follow: {ScrambleIn(_followFleetStatus())}");
        DrawStatusLine($"Heal Watch: {ScrambleIn(_healStatus())}");
        DrawStatusLine($"Revival prompt: {_revivalStatus()}");
        DrawStatusLine($"Duty pop: {_dutyPopStatus()}");
        DrawStatusLine($"Trade: {ScrambleIn(_tradeStatus())}");
        DrawStatusLine($"Gear: {_gearStatus()}");
        DrawStatusLine($"Collect: {_collectStatus()}");
        DrawStatusLine($"Consumables: {_consumables.Status}");
        DrawStatusLine($"Fleet items: {_fleetItems.Status}");
        DrawStatusLine($"Retainer select: {_retainerSelector.Status}");
        DrawStatusLine($"Sprint: {_sprintStatus()}");
        DrawStatusLine($"Nav: {_navStatus()}");
        DrawStatusLine($"QoL: {_qolStatus()}");
        DrawStatusLine($"Frames: {_frameStatus()}");
        DrawStatusLine($"Frame limiter: {_frameLimiter.Status}");
        DrawStatusLine($"Bot render: {_botRender.Status}");
        DrawStatusLine($"Character panel: {_characterPanel.Status}");
        DrawStatusLine($"Player range: {_playerRange.Status}");
        DrawStatusLine($"Perf capture: {_perf.Status}");
        DrawStatusLine($"Window dock: {_windowDock.Status}");
        DrawStatusLine($"More clients: {_moreClients.Status}");
        DrawStatusLine($"Window title: {ScrambleIn(_windowTitle.Status)}");
        DrawStatusLine($"Ping: {_pingDtr.Status}");
        DrawStatusLine($"Field instance: {_fieldInstance.Status}");
        DrawStatusLine($"Bag search: {_bagSearchStatus()}");
        DrawStatusLine($"Unattended: {ScrambleIn(_unattended.Status)}");
        DrawStatusLine($"Teleport lock: {_teleportLock.Status}");
        DrawStatusLine($"MSQ progress: {_msqProgress.Status}");
        DrawStatusLine($"Cast bar: {_castBar.Status}");
        DrawStatusLine($"Log cleaner: {_logCleaner.Status}");
        DrawStatusLine($"Log quiet: {_logQuiet.Status}");
        DrawStatusLine($"Auto Busy: {ScrambleIn(_autoBusy.Status)} · fleet Busy: {(_autoBusy.FleetBusy.Count == 0 ? "none heard" : ScrambleIn(string.Join(", ", _autoBusy.FleetBusy)))}");
        DrawStatusLine($"No UI fade: {_uiFade.Status}");
        DrawStatusLine($"Chat filter: {_chatCleaner.Status}");
        DrawStatusLine($"Bag tidy: {_bagTidy.Status}");
        DrawStatusLine($"Refuse trades: {ScrambleIn(_tradeRefuser.Status)}");
        DrawStatusLine($"Title movie: {_titleMovie.Status}");
        DrawStatusLine($"Auto login: {ScrambleIn(_autoLogin.Status)}");
        DrawStatusLine($"Relaunch: {ScrambleIn(_autoLogin.RelaunchStatus)}");
        var styxBridge = _autoLogin.Styx;
        DrawStatusLine($"Styx: {(styxBridge.StyxRunning ? "running" : "not running")} · last event {styxBridge.LastEvent}"
                       + (styxBridge.Problem.Length > 0 ? $" · {styxBridge.Problem}" : string.Empty));
        DrawStatusLine($"Loot: {_lootStatus()}");
        DrawStatusLine($"Leveling: {_levelingStatus()}");
        // Reading the line IS the refresh — the reader is lazy and nothing else polls it here.
        _weeklies.Read(DateTime.UtcNow);
        DrawStatusLine($"Weeklies: {_weeklies.Status}");
        DrawStatusLine($"Variant: {_variant.Status}");
        DrawStatusLine($"Eureka: {_eurekaStatus()}");

        // Read-only: this never opens a bell, so it is safe on a hand-played box.
        _retainers.Read(DateTime.UtcNow);
        DrawStatusLine($"Retainers: {_retainers.Status} · ventures: {_ventureRunner.Status}");
        DrawStatusLine($"Doman: {_doman.Status}"
                       + (_doman.StackReady ? " · stack ready to stage" : string.Empty));
        DrawStatusLine($"Fleet duty exit: {ScrambleIn(_dutyExitStatus())}");
        DrawStatusLine($"Stop after run (IPC): {_suiteStatus()}");
        if (_inviteManager.AcceptPending)
            DrawStatusLine("Invite accept pending (delay running)", CharonTheme.StatusYellow);

        DrawHealLog();

        if (_inviteManager.AcceptLog.Count > 0)
        {
            ImGui.Spacing();
            ImGui.TextColored(CharonTheme.TextSecondary, "Accepted invites");
            foreach (var entry in _inviteManager.AcceptLog)
            {
                ImGui.TextColored(CharonTheme.TextDisabled,
                    $"{entry.TimeUtc:HH:mm:ss}  {Display(entry.CharacterName)}@{entry.World}  [{entry.Source}]");
            }
        }
    }

    // --- Scramble helpers ---

    /// <summary>Session-stable alias: the same character always maps to the same underworld name.</summary>
    private string AliasFor(string characterName)
    {
        if (_aliases.TryGetValue(characterName, out var alias))
            return alias;

        alias = AliasPool[_aliases.Count % AliasPool.Length];
        if (_aliases.Count >= AliasPool.Length)
            alias += $" {_aliases.Count / AliasPool.Length + 1}"; // pool exhausted — suffix

        _aliases[characterName] = alias;
        return alias;
    }

    /// <summary>Display name honoring the scramble toggle.</summary>
    internal string Display(string characterName) =>
        _config.ScrambleNames && characterName.Length > 0 ? AliasFor(characterName) : characterName;

    /// <summary>
    /// Replaces every known character name inside free text (e.g. the boarding status line).
    /// Known names: LAN roster, manual whitelist, and anyone already aliased this session.
    /// </summary>
    private string ScrambleIn(string text)
    {
        if (!_config.ScrambleNames || text.Length == 0)
            return text;

        foreach (var toon in _roster.GetLanPartyMembers())
        {
            if (toon.CharacterName.Length > 0 && text.Contains(toon.CharacterName, StringComparison.Ordinal))
                text = text.Replace(toon.CharacterName, AliasFor(toon.CharacterName), StringComparison.Ordinal);
        }

        foreach (var entry in _whitelist.Entries)
        {
            if (entry.CharacterName.Length > 0 && text.Contains(entry.CharacterName, StringComparison.Ordinal))
                text = text.Replace(entry.CharacterName, AliasFor(entry.CharacterName), StringComparison.Ordinal);
        }

        return text;
    }
}
