using System;
using System.Collections.Generic;
using Charon.Features.GrandCompany;
using Dalamud.Configuration;

namespace Charon;

/// <summary>
/// Root persistent configuration for Charon. Feature code never reads this directly —
/// it consumes immutable snapshots (<see cref="Features.AutoPillion.PillionConfig"/>,
/// <see cref="Features.AutoAccept.AutoAcceptConfig"/>) taken from it each update.
/// </summary>
public sealed class CharonConfig : IPluginConfiguration
{
    /// <summary>
    /// Config schema version, bumped when a load-time migration is needed.
    /// 2 = the never-evict list is seeded with EXP-bonus gear (<see cref="Features.Gear.ExpBonusItems"/>).
    /// 3 = gear IPC execution is switched on (it shipped off for one release, pending validation).
    /// </summary>
    public int Version { get; set; } = 1;

    /// <summary>Newest schema version — a config below this runs <see cref="Migrate"/> on load.</summary>
    public const int CurrentVersion = 3;

    /// <summary>
    /// Bring a loaded config up to <see cref="CurrentVersion"/>. Returns true when something
    /// changed (the caller then saves).
    ///
    /// Migrations exist because a saved config OVERRIDES a property's C# default: once a version has
    /// written a value, changing the default in code does nothing for anyone who already ran it.
    /// Each step runs exactly once, so a user who later reverses one of these keeps their decision.
    /// Fresh installs start at version 1 and run every step, which is what makes new and existing
    /// boxes end up in the same state.
    /// </summary>
    public bool Migrate()
    {
        if (Version >= CurrentVersion)
            return false;

        if (Version < 2)
        {
            foreach (var itemId in Features.Gear.ExpBonusItems.ItemIds)
            {
                if (!GearNeverEvictItemIds.Contains(itemId))
                    GearNeverEvictItemIds.Add(itemId);
            }
        }

        // Shipped OFF in 0.1.9 so the equip pass could be verified in-game before plugins could
        // trigger it. It has been, so switch the fleet on rather than making every box tick a box.
        if (Version < 3)
            GearIpcExecuteEnabled = true;

        Version = CurrentVersion;
        return true;
    }

    // Pillion
    public bool AutoPillionEnabled { get; set; } = false;

    /// <summary>Seconds to wait after mounting before sending invites (lets the mount animation finish).</summary>
    public float PillionDelay { get; set; } = 1.5f;

    /// <summary>Seconds before an unanswered seat invite is marked declined.</summary>
    public float SeatTimeout { get; set; } = 5.0f;

    /// <summary>
    /// Pop a notification on the mount owner's screen when every passenger seat is taken, so the
    /// driver knows the fleet is aboard without counting riders.
    /// </summary>
    public bool PillionFullNotify { get; set; } = true;

    /// <summary>Only invite Daedalus LAN party members (skip the manual whitelist for pillion).</summary>
    public bool LanMembersOnly { get; set; } = true;

    /// <summary>
    /// Pop a small riders window while driving a multi-seat mount, showing who is in which seat.
    /// Closes itself on dismount.
    /// </summary>
    public bool PillionRidersWindowEnabled { get; set; } = true;

    /// <summary>
    /// The edge dock: context tabs on a screen edge (Retainers at a bell, Floor in a deep dungeon, Chest
    /// at the company chest, Riders on a multi-seat mount), each popping its panel out beside it. OFF by
    /// default — while it is on, those four windows stop opening by themselves and live behind their tabs,
    /// which is a change of habit nobody should get from an update.
    /// </summary>
    public bool EdgeDockEnabled { get; set; }

    /// <summary>
    /// Where a tab goes until it is dragged somewhere: the middle of the right edge instead of the left. A tab
    /// that has been dragged keeps its own spot (<see cref="EdgeDockTabs"/>).
    /// </summary>
    public bool EdgeDockRightSide { get; set; }

    /// <summary>Where each tab has been dragged to, by tab name. A tab not in here sits at the default spot.</summary>
    public Dictionary<string, Charon.Features.Dock.DockPlacement> EdgeDockTabs { get; set; } = new();

    /// <summary>Where a tab sits: where it was dragged, or the middle of the default edge.</summary>
    /// <summary>An always-there edge tab that opens Dalamud's plugin installer. Independent of
    /// <see cref="EdgeDockEnabled"/>.</summary>
    public bool PluginsTabEnabled { get; set; }

    /// <summary>The frame rate in the server info bar (beside the game's clock).</summary>
    public bool FpsDtrEnabled { get; set; } = true;

    /// <summary>The ping to the game server in the server info bar.</summary>
    public bool PingDtrEnabled { get; set; } = true;

    /// <summary>Which instance of Eureka / Bozja / the Occult Crescent this client is in: server info bar + a chat line.</summary>
    public bool FieldInstanceEnabled { get; set; } = true;

    /// <summary>A search bar on the bag windows that dims the slots that do not match.</summary>
    public bool BagSearchEnabled { get; set; } = true;

    /// <summary>Main scenario quests left and the share done, after the next quest in the scenario guide.</summary>
    public bool MsqProgressEnabled { get; set; } = true;

    /// <summary>The slidecast marker on the game's cast bar.</summary>
    public bool CastBarSlidecastEnabled { get; set; } = true;

    /// <summary>How long before the end of a cast moving no longer cancels it.</summary>
    public int CastBarSlidecastMs { get; set; } = 500;

    /// <summary>Clear dalamud.log at 90 MiB, before Serilog's 100 MiB limit stops it.</summary>
    public bool LogCleanerEnabled { get; set; } = true;

    /// <summary>Raise chosen plugins' Dalamud log level so their lower lines stay out of /xllog and dalamud.log.</summary>
    public bool LogQuietEnabled { get; set; }

    /// <summary>The lowest level the chosen plugins still log (a Serilog level; 6 = nothing).</summary>
    public int LogQuietKeepLevel { get; set; } = 3;

    /// <summary>Internal names of the plugins to quiet.</summary>
    public List<string> LogQuietPlugins { get; set; } = new();

    /// <summary>Keep the game's full-screen black / white / event fades from being drawn.</summary>
    public bool NoUiFadeEnabled { get; set; }

    /// <summary>Hide the server's login announcements (welcome, events, phishing reminder) from chat.</summary>
    public bool HideLoginNoticesEnabled { get; set; }

    /// <summary>Hide strangers' gold-seller adverts from Say / Shout / Yell / Tell.</summary>
    public bool HideGoldSellerAdsEnabled { get; set; }

    /// <summary>Hold the title screen's idle timer at zero so the intro movie never covers the menu.</summary>
    public bool TitleMovieOff { get; set; } = true;

    /// <summary>Merge part-stacks and sort, per character (keyed by content id). No entry = nothing automatic.</summary>
    public Dictionary<ulong, BagTidySetting> BagTidyByCharacter { get; set; } = new();

    /// <summary>This character's entry, created on first use. Content id 0 gets a throwaway entry that is never stored.</summary>
    public BagTidySetting BagTidyFor(ulong contentId)
    {
        if (contentId == 0)
            return new BagTidySetting();
        if (!BagTidyByCharacter.TryGetValue(contentId, out var setting))
        {
            setting = new BagTidySetting();
            BagTidyByCharacter[contentId] = setting;
        }

        return setting;
    }

    /// <summary>One character's merge-and-sort. A new entry merges and sorts on the button only.</summary>
    public sealed class BagTidySetting
    {
        public bool Auto { get; set; }
        public bool Merge { get; set; } = true;
        public bool SortInventory { get; set; } = true;
        public string InventoryBy { get; set; } = "category";
        public bool InventoryDescending { get; set; }
        public bool SortArmoury { get; set; } = true;
        public string ArmouryBy { get; set; } = "ilv";
        public bool ArmouryDescending { get; set; } = true;
    }

    /// <summary>Cancel trades from anyone who is not a trusted fleet toon, per character. No entry = off.</summary>
    public Dictionary<ulong, bool> RefuseStrangerTradesByCharacter { get; set; } = new();

    public bool RefuseStrangerTradesFor(ulong contentId) =>
        contentId != 0 && RefuseStrangerTradesByCharacter.TryGetValue(contentId, out var on) && on;

    /// <summary>Keep the online status on Busy, per character (content id). No entry = off.</summary>
    public Dictionary<ulong, bool> AutoBusyByCharacter { get; set; } = new();

    public bool AutoBusyFor(ulong contentId) =>
        contentId != 0 && AutoBusyByCharacter.TryGetValue(contentId, out var on) && on;

    /// <summary>Characters whose Busy Charon put on and has not taken off, so it is known as Charon's after a reload.</summary>
    public List<ulong> AutoBusyApplied { get; set; } = new();

    /// <summary>Repeat a teleport the game refused with "another teleport is already underway" while none is.</summary>
    public bool TeleportLockRetryEnabled { get; set; } = true;

    /// <summary>Per character (content id): help popups, the Esc menu and the ticket prompt. No entry = all off.</summary>
    public Dictionary<ulong, UnattendedSetting> UnattendedByCharacter { get; set; } = new();

    /// <summary>This character's entry, created on first use. Content id 0 gets a throwaway entry that is never stored.</summary>
    public UnattendedSetting UnattendedFor(ulong contentId)
    {
        if (contentId == 0)
            return new UnattendedSetting();
        if (!UnattendedByCharacter.TryGetValue(contentId, out var setting))
        {
            setting = new UnattendedSetting();
            UnattendedByCharacter[contentId] = setting;
        }

        return setting;
    }

    public sealed class UnattendedSetting
    {
        public bool ClosePopups { get; set; }
        public bool CloseHowToNotice { get; set; }
        public bool CloseEscMenu { get; set; }
        public int EscMenuSeconds { get; set; } = 60;

        /// <summary>A <see cref="Charon.Features.Tweaks.TicketAnswer"/>: 0 leave, 1 pay gil, 2 use a ticket.</summary>
        public int TicketAnswer { get; set; }
    }

    /// <summary>The Tweaks page's groups that are expanded (by label); the rest are collapsed.</summary>
    public List<string> TweaksOpenGroups { get; set; } = new();

    /// <summary>
    /// The refined Character window (Character Panel Refined, built in). Off until asked for: it
    /// rebuilds one of the game's own windows. The rest are its options, with the original's defaults.
    /// </summary>
    public bool CharacterPanelEnabled { get; set; }
    public bool CharacterPanelTooltips { get; set; } = true;
    public bool CharacterPanelAvgDamage { get; set; } = true;
    public bool CharacterPanelAvgHealing { get; set; } = true;
    public bool CharacterPanelGearProperties { get; set; } = true;
    public bool CharacterPanelSyncedTooltips { get; set; } = true;
    public bool CharacterPanelCritDamageIncrease { get; set; }
    public bool CharacterPanelDhDamageIncrease { get; set; }
    public bool CharacterPanelFoodlessStats { get; set; } = true;

    public Charon.Features.Dock.DockPlacement DockPlacementFor(Charon.Features.Dock.DockTab tab)
        => EdgeDockTabs.TryGetValue(tab.ToString(), out var placed)
            ? placed
            : new Charon.Features.Dock.DockPlacement
            {
                Edge = EdgeDockRightSide ? Charon.Features.Dock.DockEdge.Right : Charon.Features.Dock.DockEdge.Left,
            };

    // Movement
    /// <summary>
    /// Which navigation plugin drives all Charon movement (follow, boarding walks, vendor trips):
    /// 0 = vnavmesh, 1 = Ariadne. Everything routes through <see cref="Services.Game.NavClient"/>,
    /// so this one switch covers every consumer.
    /// </summary>
    public int NavProvider { get; set; } = 0;

    // Follow Teleport
    /// <summary>When a trusted party member teleports to another zone, follow them there.</summary>
    public bool FollowTeleportEnabled { get; set; } = false;

    /// <summary>
    /// Addon name of the party teleport-offer dialog ("Accept Teleport to X?"), learned at
    /// runtime the first time an offer appears (not documented in ClientStructs).
    /// </summary>
    public string TeleportOfferAddonName { get; set; } = string.Empty;

    // Fleet Follow
    /// <summary>How close (yalms) a follower trails its leader before it stops moving.</summary>
    public float FollowDistance { get; set; } = 2.5f;

    /// <summary>Stop following while IN COMBAT during a boss module (both true) — hands movement to BMR.</summary>
    public bool FollowStopInBossFight { get; set; } = true;

    /// <summary>
    /// Slack radius (yalms) while in ordinary combat: the follower holds position until the leader
    /// gets this far away, so a melee toon can stay on its target instead of being heeled out of
    /// range. Set to the follow distance or below to disable the slack and follow tightly.
    /// </summary>
    public float FollowCombatLeash { get; set; } = 15f;

    /// <summary>Show the Camp tab on the screen edge (set and break a camp, pick who stays).</summary>
    public bool CampTabEnabled { get; set; }

    /// <summary>How far from the camp's anchor each toon's own spot may be (yalms).</summary>
    public float CampSpread { get; set; } = 3f;

    /// <summary>How far from the anchor a camping toon may go in combat (yalms).</summary>
    public float CampLeash { get; set; } = 8f;

    /// <summary>The toons asked to stay at this driver's camp (character names).</summary>
    public List<string> CampMembers { get; set; } = new();

    /// <summary>Active follow leader ("" = not following). Persisted so a reload mid-follow resumes.</summary>
    public string FollowLeaderName { get; set; } = string.Empty;

    /// <summary>Verify the leader is actually walkable-to before pathing (catches portals/teleport stones).</summary>
    public bool FollowReachabilityCheck { get; set; } = true;

    /// <summary>When the leader ports out of reach, walk to the object they used and click it too.</summary>
    public bool FollowTakePortals { get; set; } = true;

    /// <summary>
    /// Sprint whenever out of combat and actually moving. Never in combat (the rotation owns the
    /// action queue there) and never mounted (a mount is already faster).
    /// </summary>
    public bool AutoSprintEnabled { get; set; } = true;

    // Heal Watch
    /// <summary>Healer toon tops up fleet toons from LAN vitals (out-of-party healing).</summary>
    public bool HealWatchEnabled { get; set; } = false;

    /// <summary>Heal anyone at or below this HP fraction.</summary>
    public float HealThreshold { get; set; } = 0.8f;

    /// <summary>At or below this HP fraction a toon jumps the queue.</summary>
    public float EmergencyThreshold { get; set; } = 0.4f;

    /// <summary>Only heal toons OUTSIDE our party (in-party healing is the rotation's job).</summary>
    public bool HealOutOfPartyOnly { get; set; } = true;

    /// <summary>Keep the job's HoT/shield (Regen / Galvanize / Aspected Benefic) on damaged toons.</summary>
    public bool HealMaintainHot { get; set; } = true;

    /// <summary>Hardcast raise dead toons (no swiftcast — fine for parked leveling bots).</summary>
    public bool HealRaiseDead { get; set; } = true;

    /// <summary>
    /// Accept the revival prompt when a raise lands. Without this an unattended toon stays dead —
    /// the raise resolves and the prompt sits unanswered.
    /// </summary>
    public bool AutoAcceptRevival { get; set; } = true;

    /// <summary>
    /// Addon name of the revival prompt, learned at runtime the first time one appears while dead
    /// with a raise pending (not documented in ClientStructs).
    /// </summary>
    public string RevivalPromptAddonName { get; set; } = string.Empty;

    // Loot rolling
    /// <summary>
    /// Watch the loot window and work out what to roll. READ-ONLY for now — decisions are shown and
    /// logged, nothing is clicked, until item resolution has been checked against real drops.
    /// </summary>
    public bool LootRollEnabled { get; set; } = true;

    /// <summary>Pass on gear more than this many item levels below what this job wears.</summary>
    public int LootPassBelowIlvlGap { get; set; } = 30;

    /// <summary>Walk within reach of a treasure chest and open it (never in high-end duties).</summary>
    public bool AutoOpenChestsEnabled { get; set; } = true;

    /// <summary>
    /// How close (yalms) a chest must be before the auto-open fires. The game enforces its own
    /// interact limit — a value past it just means the open fires as soon as you're close enough.
    /// </summary>
    public float ChestOpenRange { get; set; } = 4.0f;

    /// <summary>Mash the Active Time Maneuver (QTE) automatically so unattended toons never fail one.</summary>
    public bool AutoQteEnabled { get; set; } = true;

    /// <summary>Commend a party member when the end-of-duty banner appears (never premades — the game refuses them).</summary>
    public bool AutoCommendEnabled { get; set; } = true;

    /// <summary>Commendation priority: 0 tank, 1 healer, 2 dps, 3 none.</summary>
    public int CommendPriority { get; set; } = 0;

    /// <summary>Skip the "[Charon] Commendation given to X" chat line.</summary>
    public bool CommendHideChat { get; set; } = false;

    /// <summary>Never commend a party member who died this duty.</summary>
    public bool CommendExcludeDeaths { get; set; } = false;

    /// <summary>Fill the item turn-in ("Request") window automatically.</summary>
    public bool AutoTurnInEnabled { get; set; } = true;

    /// <summary>Also press Hand Over once filled. Off by default — handing items over is a decision.</summary>
    public bool AutoTurnInConfirm { get; set; } = false;

    /// <summary>Show the deep-dungeon floor map window while inside one (full layout, incl. unrevealed rooms).</summary>
    public bool DeepDungeonMapEnabled { get; set; } = true;

    /// <summary>
    /// Auto-advance quest dialogue (click through Talk boxes). OFF by default — on a box a human
    /// is playing this eats dialogue; bots tick it, and Odysseus can force it over IPC with a
    /// self-expiring lease while it quests.
    /// </summary>
    public bool TextAdvanceEnabled { get; set; } = false;

    /// <summary>Draw the deep-dungeon ESP overlay (chests, passage, traps, mob aggro ranges).</summary>
    public bool DeepDungeonEspEnabled { get; set; } = true;

    /// <summary>ESP: mob aggro circles/cones and patrol arrows.</summary>
    public bool DeepDungeonEspMobs { get; set; } = true;

    /// <summary>ESP: mob name labels.</summary>
    public bool DeepDungeonEspMobNames { get; set; } = true;

    /// <summary>ESP: chest/passage/return/trap highlights.</summary>
    public bool DeepDungeonEspChests { get; set; } = true;

    /// <summary>Draw revealed deep-dungeon traps. Separate from chests (NecroLens keeps them
    /// apart too) and drawn at any distance, since a trap you can see far down a corridor is
    /// exactly the one worth routing around.</summary>
    public bool DeepDungeonEspTraps { get; set; } = true;

    /// <summary>Draw a line from you to an accursed hoard (or its coffer) once one is in the world —
    /// at any distance, since an Intuition-revealed hoard is usually rooms away.</summary>
    public bool DeepDungeonEspHoardLine { get; set; } = true;

    /// <summary>Draw likely TRAP spots: every place a trap has been seen on this floor set (imported
    /// from Palace Pal, plus this fleet's own sightings), until Sight or Safety settles the floor.</summary>
    public bool DeepDungeonEspLikelyTraps { get; set; } = true;

    /// <summary>Ask Ariadne to keep walking routes off likely trap spots where there is another way.</summary>
    public bool AvoidLikelyTrapSpots { get; set; } = true;

    /// <summary>Put a line in this client's chat when another fleet toon's aetherpool arm or armor goes up.</summary>
    public bool AnnounceAetherpoolIncreases { get; set; } = true;

    /// <summary>Draw likely HOARD spots, until Intuition says where (or whether) the hoard is.</summary>
    public bool DeepDungeonEspLikelyHoards { get; set; } = true;

    // Eureka
    /// <summary>The Eureka ESP overlay, shown only in the four Eureka zones. On by default like the
    /// deep-dungeon ESP: it only draws, and only there.</summary>
    public bool EurekaEspEnabled { get; set; } = true;

    /// <summary>Each mob's aggro shape by how it notices you.</summary>
    public bool EurekaEspMobs { get; set; } = true;

    /// <summary>Mob name and level beside the aggro type.</summary>
    public bool EurekaEspMobNames { get; set; } = true;

    /// <summary>Where the friendly elementals can spawn.</summary>
    public bool EurekaEspElementalSpots { get; set; } = true;

    /// <summary>Bunny coffer spots, and a line to the nearest, while the coffer hunt is on.</summary>
    public bool EurekaEspCofferSpots { get; set; } = true;

    /// <summary>A line to every live Eureka FATE (NMs, bunny FATEs, Ovni), at any distance.</summary>
    public bool EurekaEspFates { get; set; } = true;

    /// <summary>Colour mob labels by how much elemental EXP they are worth to you.</summary>
    public bool EurekaEspExp { get; set; } = true;

    /// <summary>Over each NM trigger mob: the NM it spawns, and whether the weather and time allow it now.</summary>
    public bool EurekaEspNmTriggers { get; set; } = true;

    /// <summary>Palace Pal's saved spots have been imported on this machine (Charon.json and the spot
    /// file are both per machine). The import button stays available — it is idempotent.</summary>
    public bool PalacePalImported { get; set; }

    /// <summary>Take the trap and hoard spots Palantir (the crowdsourced successor to Palace Pal) has
    /// synced on this client into Charon's own spots, and share them with the fleet. Reads its file only.</summary>
    public bool PalantirImportEnabled { get; set; } = true;

    /// <summary>Open the variant route guide once on entering a variant dungeon (closing it sticks for the run).</summary>
    public bool VariantGuideEnabled { get; set; } = true;

    /// <summary>Label the guided variant route's objects and spots in the world.</summary>
    public bool VariantMarkersEnabled { get; set; } = true;

    /// <summary>
    /// Learn unlearned collectibles in the bags automatically (out of combat, one per 1.5s).
    /// NEVER the sellable kinds — fashion accessories and chocobo barding stay a manual click,
    /// because an unlearned one can be worth millions and collecting consumes it. Off by default:
    /// consuming items unprompted is opt-in.
    /// </summary>
    public bool AutoCollectEnabled { get; set; } = false;

    /// <summary>
    /// Use untradable consumables (the MGP card family) without being asked. Default OFF for the
    /// same reason auto-collect is: consuming something unprompted is opt-in, even when the item
    /// has no market value to lose.
    /// </summary>
    public bool UseConsumablesEnabled { get; set; } = false;

    /// <summary>
    /// Let another plugin withdraw from the FC chest over IPC. Default OFF, its own switch rather
    /// than the retainer one: the chest is shared with the whole free company, so consenting to a
    /// caller moving YOUR retainer's items is not the same as consenting to it moving the FC's.
    /// </summary>
    public bool ChestIpcExecuteEnabled { get; set; } = false;

    // Fleet Leader
    /// <summary>
    /// Character designated as fleet leader — the only toon whose fleet commands (currently Leave
    /// Duty) this box obeys. Set the same name on every box; a box whose own name matches it shows
    /// the leader controls.
    /// </summary>
    public string FleetLeaderName { get; set; } = string.Empty;

    /// <summary>Obey the fleet leader's Leave Duty broadcast.</summary>
    public bool FleetLeaveDutyEnabled { get; set; } = true;

    /// <summary>
    /// Hand party leadership back to the fleet leader when this toon is holding it. A disconnect
    /// moves leadership to another member (usually a bot), and it does not return on its own.
    /// </summary>
    public bool FleetAutoPromoteLeader { get; set; } = true;

    // Auto Accept
    public bool AutoAcceptEnabled { get; set; } = false;

    /// <summary>Auto-commence the Duty Finder pop when the whole party is trusted LAN toons.</summary>
    public bool AutoCommenceDutyEnabled { get; set; } = true;

    /// <summary>Mirror a trusted LAN toon's trade: click Trade after they do, then confirm.</summary>
    public bool AutoTradeEnabled { get; set; } = true;

    /// <summary>Auto-trust every toon in the Daedalus LAN party roster.</summary>
    public bool LanAutoWhitelist { get; set; } = true;

    public List<WhitelistEntry> ManualWhitelist { get; set; } = new();

    // FC Chest
    /// <summary>Chest page (1–5) the entrust/withdraw operations target; remembered across sessions.</summary>
    public int LastSelectedChestPage { get; set; } = 1;

    /// <summary>Keep the FC chest operation log expanded.</summary>
    public bool ShowFCChestLog { get; set; } = false;

    /// <summary>Pop the standalone FC Chest window automatically when the game chest opens.</summary>
    public bool FcChestWindowAutoOpen { get; set; } = true;

    /// <summary>Text scale for the FC chest UI (1.0 = normal). Accessibility — the item list gets hard to read.</summary>
    public float FcChestFontScale { get; set; } = 1.0f;

    // Gear Equipper
    /// <summary>Expose the Charon.EquipUpgrades / …Busy / PendingUpgradeCount gates to other plugins.</summary>
    public bool GearIpcEnabled { get; set; } = true;

    /// <summary>
    /// Let the IPC actually EQUIP. Off = preview only: the count gate and the in-window preview stay
    /// live, EquipUpgrades just logs the plan and returns false so callers fall back to the game's
    /// Equip Recommended. On by default since 0.1.10 (verified in-game); existing installs are moved
    /// over by the version-3 migration, since their saved <c>false</c> would otherwise stick.
    /// </summary>
    public bool GearIpcExecuteEnabled { get; set; } = true;

    /// <summary>Save the newly worn gear onto the active gearset after a pass.</summary>
    public bool GearUpdateGearsetAfterPass { get; set; } = true;

    /// <summary>Scan the armoury ONLY — skips the main bags, where dungeon/SealBreaker loot lands.</summary>
    public bool GearArmouryOnly { get; set; } = false;

    /// <summary>Item ids the armoury cleanup must never evict (per-item veto from its preview list).</summary>
    public List<uint> GearNeverEvictItemIds { get; set; } = new();

    // Leveling support (docs/leveling-mode-plan.md)
    /// <summary>Expose the Charon.Leveling.* gates (job levels + blockers) to other plugins.</summary>
    public bool LevelingIpcEnabled { get; set; } = true;

    // GIL section
    /// <summary>The item the gil tools sell/donate — Duck Bones (10119, PriceLow 360, verified).</summary>
    public uint GilItemId { get; set; } = 10119;

    /// <summary>Pop the standalone Doman donation window up with the game's donation basket.</summary>
    public bool DomanWindowEnabled { get; set; } = true;

    /// <summary>
    /// Keep this client from being logged out for inactivity: read the client's own idle timer and send
    /// it a keystroke before it gives up on us. On by default — it is the one feature here whose entire
    /// purpose is to work while nobody is watching, and a false "you are idle" costs the session. It only
    /// ever acts when the CLIENT says it has been idle, and it reports the number it saw.
    /// </summary>
    public bool AfkGuardEnabled { get; set; } = true;

    /// <summary>How idle, in seconds, before the nudge. The client logs out around 30 minutes; 10 is early
    /// enough to be safe with a wide margin and late enough to be rare.</summary>
    public int AfkGuardThresholdSeconds { get; set; } = 600;

    /// <summary>
    /// The meld planner's stat goals for crafters and gatherers, as character totals (0 = no goal), and
    /// whether to plan overmeld sockets. Per launcher folder, like every plain field here: the goals are
    /// the player's, not a character's. Gatherer defaults = the 7.4-7.58 breakpoints.
    /// </summary>
    public sealed class MeldGoals
    {
        public int Craftsmanship { get; set; }
        public int Control { get; set; }
        public int Cp { get; set; }
        public int Gathering { get; set; } = 5886;
        public int Perception { get; set; } = 5090;
        public int Gp { get; set; } = 1000;
        public bool Overmelds { get; set; } = true;

        public Features.Gear.Meld.MeldTargets ToTargets() => new(Craftsmanship, Control, Cp, Gathering, Perception, Gp);
    }

    /// <summary>Meld planner goals (FLEET -> Melds). New field: no migration needed.</summary>
    public MeldGoals Melds { get; set; } = new();

    /// <summary>One character's bot render profile. A new entry is OFF with every part ticked, so
    /// switching it on gives the whole profile.</summary>
    public sealed class RenderProfileSetting
    {
        public bool Enabled { get; set; }
        public bool CapFrameRate { get; set; } = true;
        /// <summary>The whole profile comes off while this toon is in combat. Replaced the cap-only
        /// "LiftCapInCombat" (2026-11-15); the old key in a saved file is ignored.</summary>
        public bool NormalInCombat { get; set; } = true;
        public bool FewerCharacters { get; set; } = true;
        public bool LowResolution { get; set; } = true;

        /// <summary>3D resolution to turn down to, in percent; below 50 goes past the game's own floor.</summary>
        public int ResolutionPercent { get; set; } = Features.Tweaks.BotRenderPolicy.DefaultResolutionPercent;

        /// <summary>This character's part in the window dock (<see cref="Features.Tweaks.DockMode"/>:
        /// 0 off, 1 always docked, 2 swaps into the main region when clicked, 3 maximised on a screen at
        /// login). Independent of <see cref="Enabled"/>.</summary>
        public int WindowMode { get; set; }

        /// <summary>For window mode 3: the screen to fill, counted left to right; -1 = the screen the
        /// window is on when the character logs in.</summary>
        public int WindowFillScreen { get; set; } = Features.Tweaks.WindowDock.Auto;
    }

    /// <summary>How many small slots the window dock has down the right of the screen. One layout per
    /// PC, since every client on it shares the one screen.</summary>
    public int WindowDockSlots { get; set; } = 3;

    /// <summary>Where a character's window was before the dock first moved it (Windows'
    /// WINDOWPLACEMENT), per character. Kept on disk so a plugin reload can leave a docked window where
    /// it is and still put it back properly when the dock is turned off later.</summary>
    public sealed class DockOriginal
    {
        public int Flags { get; set; }
        public int ShowCmd { get; set; }
        public int MinX { get; set; }
        public int MinY { get; set; }
        public int MaxX { get; set; }
        public int MaxY { get; set; }
        public int Left { get; set; }
        public int Top { get; set; }
        public int Right { get; set; }
        public int Bottom { get; set; }
    }

    public Dictionary<ulong, DockOriginal> WindowDockOriginal { get; set; } = new();

    /// <summary>Give up this client's game lock so more than two clients can run. NOT per character:
    /// it has to happen before anyone logs in, when there is no character to ask about.</summary>
    public bool MoreClientsEnabled { get; set; }

    /// <summary>Add the process id and/or the character to the game window's title. On by default:
    /// it stands down by itself while XASlave's Window Renamer is on in the same client.</summary>
    public bool WindowTitleEnabled { get; set; } = true;

    public bool WindowTitleShowProcessId { get; set; } = true;

    public bool WindowTitleShowCharacter { get; set; } = true;

    /// <summary>Log the character back in after a disconnect. Off by default: it presses buttons on
    /// the title and character screens unprompted.</summary>
    public bool AutoLoginEnabled { get; set; }

    /// <summary>While auto login is on, stop a lobby error from closing the client.</summary>
    public bool AutoLoginKeepClientOpen { get; set; } = true;

    /// <summary>Start the client again after error 5006 closed it, per character (keyed by content
    /// id). No entry is OFF: it logs an account in with nobody there.</summary>
    public Dictionary<ulong, bool> AutoRelaunchByCharacter { get; set; } = new();

    public bool AutoRelaunchFor(ulong contentId) =>
        contentId != 0 && AutoRelaunchByCharacter.TryGetValue(contentId, out var on) && on;

    /// <summary>The login window on the title screen: a button per character seen on this PC.
    /// Independent of <see cref="AutoLoginEnabled"/> — a click is the player asking.</summary>
    public bool AutoLoginWindowEnabled { get; set; } = true;

    /// <summary>Which screen holds the main region and which the dock, counted left to right from 0;
    /// -1 picks (main on the primary, dock on the screen to its right). The same screen for both makes
    /// the dock a strip down that screen's right-hand side.</summary>
    public int WindowDockMainScreen { get; set; } = Features.Tweaks.WindowDock.Auto;

    public int WindowDockDockScreen { get; set; } = Features.Tweaks.WindowDock.Auto;

    /// <summary>
    /// Bot render profile, PER CHARACTER (keyed by content id) for the Quick Kill reason: this file is
    /// shared by every client on the PC, and the profile belongs on the bots, never on the toon a
    /// person is playing. A character with no entry is OFF.
    /// </summary>
    public Dictionary<ulong, RenderProfileSetting> RenderProfileByCharacter { get; set; } = new();

    /// <summary>Hide other players beyond a distance: one character's choice.</summary>
    public sealed class PlayerRangeSetting
    {
        public bool Enabled { get; set; }
        public float Range { get; set; } = Charon.Features.Tweaks.PlayerDrawRange.DefaultRange;
        public bool HideNameplates { get; set; } = true;
    }

    /// <summary>One character's frame limits. A new entry is off, both halves.</summary>
    public sealed class FrameLimitSetting
    {
        public bool ForegroundEnabled { get; set; }
        public int Lower { get; set; } = 30;
        public int Base { get; set; } = 60;
        public int Upper { get; set; } = 120;

        /// <summary>The limit per activity; one that is missing uses the upper limit.</summary>
        public Dictionary<Features.Tweaks.FrameCondition, Features.Tweaks.FrameLimitTarget> Targets { get; set; } = new();

        public bool BackgroundEnabled { get; set; }
        public int BackgroundFps { get; set; } = 20;
        public bool BackgroundFullInCombat { get; set; } = true;

        public Features.Tweaks.FrameLimitChoice ToChoice() =>
            new(ForegroundEnabled, Lower, Base, Upper, Targets, BackgroundEnabled, BackgroundFps, BackgroundFullInCombat);
    }

    /// <summary>Frame limits, per character (keyed by content id) like the render profile. No entry is OFF.</summary>
    public Dictionary<ulong, FrameLimitSetting> FrameLimitByCharacter { get; set; } = new();

    /// <summary>This character's frame limits, created on first use. Content id 0 gets a throwaway entry.</summary>
    public FrameLimitSetting FrameLimitFor(ulong contentId)
    {
        if (contentId == 0)
            return new FrameLimitSetting();

        if (!FrameLimitByCharacter.TryGetValue(contentId, out var setting))
        {
            setting = new FrameLimitSetting();
            FrameLimitByCharacter[contentId] = setting;
        }

        return setting;
    }

    /// <summary>Auto use of spare steel / strength pomanders, per character (keyed by content id). No entry is OFF.</summary>
    public Dictionary<ulong, bool> AutoPomanderByCharacter { get; set; } = new();

    public bool AutoPomanderFor(ulong contentId) =>
        contentId != 0 && AutoPomanderByCharacter.TryGetValue(contentId, out var on) && on;

    /// <summary>Pomanders (DeepDungeonItem rows) the auto use leaves alone. Empty = every kind may be used.</summary>
    public List<uint> AutoPomanderSkipItems { get; set; } = new();

    /// <summary>Per character (keyed by content id), like the render profile. No entry is OFF.</summary>
    public Dictionary<ulong, PlayerRangeSetting> PlayerRangeByCharacter { get; set; } = new();

    /// <summary>This character's entry, created on first use. Content id 0 gets a throwaway OFF
    /// entry that is never stored.</summary>
    public PlayerRangeSetting PlayerRangeFor(ulong contentId)
    {
        if (contentId == 0)
            return new PlayerRangeSetting();

        if (!PlayerRangeByCharacter.TryGetValue(contentId, out var setting))
        {
            setting = new PlayerRangeSetting();
            PlayerRangeByCharacter[contentId] = setting;
        }

        return setting;
    }

    /// <summary>This character's render profile entry, created on first use. Content id 0 gets a
    /// throwaway OFF entry that is never stored.</summary>
    public RenderProfileSetting RenderProfileFor(ulong contentId)
    {
        if (contentId == 0)
            return new RenderProfileSetting();

        if (!RenderProfileByCharacter.TryGetValue(contentId, out var setting))
        {
            setting = new RenderProfileSetting();
            RenderProfileByCharacter[contentId] = setting;
        }

        return setting;
    }

    /// <summary>A game setting the render profile changed: what it was, and what Charon set.</summary>
    public sealed class RenderOverride
    {
        public uint Original { get; set; }
        public uint Applied { get; set; }
    }

    /// <summary>
    /// Settings the render profile currently has changed, per character, by option name — written
    /// as they are applied so a client that crashes mid-profile can put them back the next time that
    /// character logs in. Best effort: another client saving this shared file can overwrite it.
    /// </summary>
    public Dictionary<ulong, Dictionary<string, RenderOverride>> RenderProfileRestore { get; set; } = new();

    // Retainers section
    /// <summary>The retainer board (standalone window), opened by its own button in the bell overlay.</summary>
    public bool RetainerWindowVisible { get; set; } = false;

    /// <summary>
    /// The at-the-bell overlay. Contextual and therefore on by default: it exists only while the game's
    /// retainer list is open, so it cannot appear uninvited.
    /// </summary>
    public bool RetainerOverlayEnabled { get; set; } = true;

    /// <summary>
    /// What a retainer with no mode of its own does. Off by default: nothing is sent anywhere until the
    /// player says so, per retainer or here.
    /// </summary>
    public int RetainerDefaultAssignment { get; set; } = 0;

    /// <summary>Items to farm, as typed ("Manganese Ore x500"). Decides WHAT a send chooses.</summary>
    public List<string> RetainerFarmList { get; set; } = new();

    /// <summary>Per-retainer assignment mode, keyed "contentId:retainerName" — names repeat across a fleet.</summary>
    public Dictionary<string, int> RetainerAssignment { get; set; } = new();

    /// <summary>Per-retainer chosen venture (RetainerTask row id), same key.</summary>
    public Dictionary<string, uint> RetainerPickedVenture { get; set; } = new();

    /// <summary>
    /// Each retainer's gear numbers (item level, Gathering, Perception) as last read at a bell, keyed
    /// <c>contentId:retainerName</c> like every other per-retainer setting. A retainer's gear is only in
    /// memory while she is summoned, so this is a snapshot — an absent entry means UNKNOWN, and the
    /// venture picker then says its quantity is assumed.
    /// </summary>
    public Dictionary<string, Charon.Features.Retainers.RetainerGearSnapshot> RetainerGear { get; set; } = new();

    /// <summary>One stack as last seen in a retainer's bags. High quality is its own stack, never folded in.</summary>
    public sealed class RetainerStack
    {
        public uint ItemId { get; set; }
        public int Qty { get; set; }
        public bool Hq { get; set; }
    }

    /// <summary>
    /// A retainer's bags as last SEEN, with the timestamp that makes the staleness visible. The client has
    /// no retainer inventory until that retainer's window has been opened at a bell, so this is a snapshot
    /// by nature: it fills as retainers are opened, and an absent entry means "never looked" —
    /// NOT "empty". Other plugins read it over IPC, so that distinction is part of the contract.
    /// </summary>
    public sealed class RetainerSnapshot
    {
        public DateTime CapturedUtc { get; set; }
        public int Gil { get; set; }
        public List<RetainerStack> Stacks { get; set; } = new();
    }

    /// <inheritdoc cref="RetainerSnapshot"/>
    public Dictionary<string, RetainerSnapshot> RetainerContents { get; set; } = new();

    /// <summary>
    /// The day's Grand Company request list per character, as captured from the delivery board. A snapshot, not a
    /// live view: the board is only readable while it is open, and the list rolls over daily.
    /// </summary>
    public Dictionary<string, GcRequestSnapshot> GcRequests { get; set; } = new();

    /// <summary>One page of the free company chest as last seen.</summary>
    public sealed class ChestPageState
    {
        public int Page { get; set; }
        public List<RetainerStack> Stacks { get; set; } = new();

        /// <summary>When this page was last read with stacks. Absent (default) in files saved before pages kept
        /// their own time: read as the chest's CapturedUtc.</summary>
        public DateTime SeenUtc { get; set; }
    }

    /// <summary>
    /// The free company chest as last SEEN, with the timestamp that makes the staleness visible. The client fills
    /// these pages only once the chest has been opened on this machine, so an absent entry means "never looked" —
    /// NOT "empty". Other plugins read it over IPC, so that distinction is part of the contract.
    /// </summary>
    public sealed class ChestState
    {
        public DateTime CapturedUtc { get; set; }
        public List<ChestPageState> Pages { get; set; } = new();
    }

    /// <inheritdoc cref="ChestState"/>
    public Dictionary<string, ChestState> ChestContents { get; set; } = new();

    /// <summary>
    /// Whether other plugins may ask Charon to MOVE items (fetch from a retainer, run a refresh). Off until
    /// switched on, like the gear IPC's execute gate: reading the store is free and always answers, but
    /// nothing moves an item on the fleet until it has been watched doing it once.
    /// </summary>
    public bool RetainerIpcExecuteEnabled { get; set; } = false;

    /// <summary>
    /// While you are AT a bell, let Charon open the retainer a running pass is waiting for, and
    /// leave the one it is finished with. Default OFF. This never takes the character anywhere:
    /// with no bell window open it does nothing at all.
    /// </summary>
    public bool RetainerAutoSelectEnabled { get; set; } = false;

    /// <summary>
    /// When each character (by content id) last donated at the Doman Enclave — or was OBSERVED
    /// with an empty weekly budget, which counts the same. Checked against the Tuesday 08:00 UTC
    /// reset so a used-up toon skips the trip entirely.
    /// </summary>
    public Dictionary<ulong, DateTime> DomanLastDonationUtc { get; set; } = new();

    /// <summary>
    /// Last enclave state seen live, per character (content id). The client only populates
    /// <c>DomanEnclaveManager</c> after the character has been near the enclave that session, so
    /// away from it the live read says nothing — this cache answers instead (DailyDuty's shipped
    /// approach). The donated count only carries inside the week it was captured; the allowance
    /// carries until the next real read corrects it (a milestone can change it).
    /// </summary>
    public sealed class DomanEnclaveSnapshot
    {
        public int Allowance { get; set; }
        public int Donated { get; set; }
        public int RatePercent { get; set; }
        public DateTime CapturedUtc { get; set; }
    }

    /// <inheritdoc cref="DomanEnclaveSnapshot"/>
    public Dictionary<ulong, DomanEnclaveSnapshot> DomanEnclaveCache { get; set; } = new();

    /// <summary>Search bar on the game's FC chest window that dims non-matching slots.</summary>
    public bool FcChestSearchEnabled { get; set; } = true;

    // Power level
    /// <summary>One character's Quick Kill role.</summary>
    public sealed class QuickKillSetting
    {
        public bool Enabled { get; set; }

        /// <summary>0 = Kill (this toon is the carry — aim its rotation at whatever is fighting the
        /// fleet), 1 = Tag (this toon is being carried — one ranged hit per mob).</summary>
        public int Mode { get; set; }
    }

    /// <summary>
    /// Quick Kill, PER CHARACTER (keyed by content id). It cannot be a plain field: every client
    /// launched from one XIVLauncher shares this single Charon.json, so a "per-box" field is really
    /// per-MACHINE and the last client to save decides for all of them. 0.1.37 shipped it as plain
    /// fields and on the Beastmaster PC the role picked on one client applied to every client there
    /// (Kill retargeted a hand-played Beastmaster, then everything flipped to Tag). A character with
    /// no entry is OFF.
    /// </summary>
    public Dictionary<ulong, QuickKillSetting> QuickKillByCharacter { get; set; } = new();

    /// <summary>This character's Quick Kill entry, created on first use. Content id 0 (not logged
    /// in yet) gets a throwaway OFF entry that is never stored.</summary>
    public QuickKillSetting QuickKillFor(ulong contentId)
    {
        if (contentId == 0)
            return new QuickKillSetting();

        if (!QuickKillByCharacter.TryGetValue(contentId, out var setting))
        {
            setting = new QuickKillSetting();
            QuickKillByCharacter[contentId] = setting;
        }

        return setting;
    }

    // Spawn tracker
    /// <summary>Watch for mobs by name and log each one when it appears nearby.</summary>
    public bool SpawnTrackerEnabled { get; set; } = true;

    /// <summary>Mob names to watch for, matched case-insensitively as substrings.</summary>
    public List<string> SpawnWatchNames { get; set; } = new();

    /// <summary>Spawn log window left open — restored on load.</summary>
    public bool SpawnWindowVisible { get; set; } = false;

    /// <summary>Pop the spawn log open the moment a watched mob appears.</summary>
    public bool SpawnWindowAutoOpen { get; set; } = true;

    // Window state
    public bool MainWindowVisible { get; set; } = true;

    /// <summary>Skip cutscenes (Escape, then Yes on the game's prompt). Off: on a played box it skips the story.</summary>
    public bool CutsceneSkipEnabled { get; set; }

    /// <summary>Shake the mouse to show where the cursor is (Where's Mouse?'s indicator). Off by default.</summary>
    public bool CursorFinderEnabled { get; set; }

    /// <summary>Only show the cursor finder in combat.</summary>
    public bool CursorFinderCombatOnly { get; set; }

    /// <summary>A dot that always sits on the cursor (Where's Mouse?'s persistent circle). Off by default.</summary>
    public bool CursorDotEnabled { get; set; }

    /// <summary>Radius of the cursor dot in pixels (the ring sits a little outside it).</summary>
    public float CursorDotSize { get; set; } = 6f;

    /// <summary>The dot's own opacity (0-1), on top of the colour's — so the dot can be see-through while the shake indicator stays bold.</summary>
    public float CursorDotOpacity { get; set; } = 0.5f;

    /// <summary>Colour of the cursor dot and the shake indicator (RGBA). White, the original's default.</summary>
    public System.Numerics.Vector4 CursorFinderColor { get; set; } = new(1f, 1f, 1f, 1f);

    /// <summary>The main window is minimised to a tab on the screen edge (it pops out while pointed at).</summary>
    public bool MainWindowMinimized { get; set; }
    public bool DebugSectionOpen { get; set; } = false;

    /// <summary>Cosmetic: replace character names with session-stable aliases in the window (for screenshots).</summary>
    public bool ScrambleNames { get; set; } = false;
}

/// <summary>One trusted character (name + world). Disabled entries stay listed but never match.</summary>
public sealed class WhitelistEntry
{
    public string CharacterName { get; set; } = string.Empty;
    public string World { get; set; } = string.Empty;
    public bool Enabled { get; set; } = true;
}
