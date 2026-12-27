<p align="center">
  <img src="images/icon.png" width="96" alt="Charon icon">
</p>

# Charon

**The ferryman for your fleet.** A Dalamud plugin for FFXIV, companion to [Daedalus](https://github.com/ofnature/Daedalus) — party assembly, auto pillion with smart seat scanning, whitelisted auto group invite, follow teleport, fleet follow, a camp that keeps the bots in one spot while you pull mobs to them, duty-pop and trade automation, a heal-watch babysitter for leveling alts, automatic gear upgrades, a materia meld planner, retainer gear lists priced on the market, fleet-leader commands, collectible sweeping, FC chest management, gil-cap selling, Doman Enclave donations, a weekly-chores board, a power-levelling carry, deep dungeon trap and hoard maps shared across the fleet, a variant dungeon route guide that knows who in the party still needs what, a Eureka ESP with aggro, EXP and notorious monster spawn conditions, a low-cost background render profile for bots, foreground and background frame rate limits, an option to run more than two clients on one PC, a window dock that keeps several clients on one PC small until you need them, auto login after a disconnect that can start the client again after error 5006, with a one-click login window on the title screen, a refined Character window that shows what your stats do, and a mob spawn watchlist.

Built for multibox setups: invite the fleet, group up, mount up, teleport out, follow you around, keep the bots alive, and manage the FC chest — without touching seven other keyboards.

<p align="center">
  <img src="images/ui-main.png" width="500" alt="Charon window — Auto Pillion (mockup)">
</p>

## Auto Pillion

Existing auto-pillion tools default everyone to seat 2 and spam it when taken. Charon scans real seat occupancy and assigns intelligently:

- **Passengers board themselves** — each client detects a trusted party member mounting a multi-seat mount nearby, deterministically computes its own seat (rank-by-name over the toons actually present, k-th toon takes the k-th free seat), and boards through the game's native Ride Pillion call. No seat collisions, works with zero messaging.
- **Owner-commanded seats over the LAN** — with the Daedalus LAN relay running, the mount owner broadcasts authoritative seat assignments (cross-machine included); observation-based self-boarding remains the always-working fallback.
- **Walks to the mount first** via [vnavmesh](https://github.com/awgil/ffxiv_navmesh) when out of range (optional — works without it if the toons already stand nearby).
- **Tells you when it's full** — a notification pops on the driver's screen once every passenger seat is taken, so you can ride off without counting riders.
- **Riders window** — a small window appears while you drive a multi-seat mount, drawing the vehicle itself from above: your seat and the wheel at the nose, passenger seats laid out on the floorpan — a four-person mount is drawn as a car, an eight-person one as a three-row van, a two-person one as a tandem. Every seat is named and colour-coded (mint riding, amber invited, rose timed out, a dashed outline for an open seat), and it closes itself on dismount.
- Party-gated (a game rule), configurable invite delay and seat timeout, live rider list in the window.

## Group Management

Assemble the whole fleet from the Daedalus LAN roster:

- **Mass Invite All** — one button invites every online LAN toon not already in your group, staggered to dodge rate limiting and capped at the 8-slot party. Your alts' auto-accept does the rest.
- Per-toon **Invite** buttons with live **In Group** / **Offline** / **Party full** states and a running group count.
- Uses the game's native invite call (content id + world), so multi-word and cross-world (same DC) names both work. Inside an instance such as Eureka or a duty, where that call does nothing, it uses the game's in-instance invite instead.

## Auto Accept Group Invites

Accepting invites on 7 toons manually gets old. Charon auto-accepts **from trusted characters only**:

- Manual whitelist (name + world, case-insensitive) with per-entry enable/disable, plus optional auto-trust for everyone in the Daedalus LAN party roster (one-click import too).
- Strangers are **ignored, never declined** — the dialog stays up for you to decide.
- Small randomized accept delay; invite detection is language-independent (no dialog text parsing).

## Follow Teleport

When a trusted party member teleports, the rest of the group follows:

- Auto-accepts the native party teleport offer ("Accept Teleport to X?") — the dialog is learned automatically the first time it appears.
- Fallback: when a trusted member zones away without an offer, teleport to an attuned aetheryte in their new zone.
- Same group only, small randomized delay per toon.

## Auto Login

A disconnected bot stays disconnected until someone notices. Charon logs it back in (General → Auto Login, off by default):

- **After a disconnect, never after a logout.** Only a lost connection starts it: it dismisses the error, presses Start, picks the same character and confirms. A logout you asked for never triggers it.
- **Always the same character.** The character is found in the list by its unique id — no world or data centre is ever looked up. If it isn't on the list the game opened, the run stops and says so rather than logging in somewhere else.
- **Built to sit through an outage.** A lobby error (2002 and friends) normally closes the game; Charon keeps the client open, waits longer after each error, and keeps trying for up to six hours.
- **Closes the notice it does know.** The game's "the character you last logged out with ... could not be found on the current data center" notice comes up on a PC that runs several accounts even when the character is on the list; Charon presses its OK and carries on. It is recognised by its exact text, because the same window is also the login queue.
- **Never clicks underneath a box it doesn't know.** If the lobby puts up a box Charon has no answer for, it presses nothing and names the box in the log. And if Start or the character is pressed four times with nothing changing, it stops and waits — 15 seconds, then 30, up to two minutes — before trying again.
- **Knows when trying is pointless.** "Login could not be verified" means the launcher's session has expired, and only starting the client again from the launcher fixes that — so Charon stops at once and shows the reason instead of retrying for hours.
- **Closes the client for maintenance** — error 1015 ("All Worlds are currently undergoing maintenance") lasts for hours, so Charon doesn't retry it. The client is closed instead and never started again automatically; start it yourself once the servers are back.
- **Starts the client again after error 5006** (per character, off by default) — only a fresh client gets past 5006, so the client closes. With this on, Charon starts XIVLauncher again with that client's own folder and logs the same character back in. It waits 1, 3, 5, 10, then 15 minutes between tries (plus up to 45 seconds, so clients that failed together do not all log in together), then leaves the client closed. While it waits there is a minimised "Charon relaunch" window: close it, or start the client yourself, to cancel. XIVLauncher does the account login, so its **Log in automatically** must be on, with the right account selected and its password saved; Charon never sees the password. It does nothing if two clients have shared a launcher folder that session, because the launcher could log the wrong account in. It also does nothing when another client on the same PC was told the Worlds are under maintenance within a minute of the 5006 (or any time before the launcher is due): during maintenance the lobby answers some clients with 5006 instead of 1015.
- **Works with Styx**, a separate tray app for Windows that watches every client on the PC from outside the game. Charon tells it about every disconnect and lobby error and which character runs from which folder. When a client closes, Styx says why in a Windows notification. If you switched it on for that reason (error 5006, maintenance, a crash, a disconnect the game closed on, an expired session), Styx starts the client again — through XIVLauncher or through a script of your own — and Charon logs the character back in. Each character's switches are on the **General** page here and in Styx's window; they are the same setting. While Styx is set to restart a character after 5006, Charon's own 5006 relaunch above stands aside for it, so the client is never started twice.
- **Reports to Discord through Styx** — Styx can post to a Discord channel webhook: clients that closed, were started again or are back in, with an @mention only when a person is needed (a client stays closed, a start failed). Plugins of the suite report their own finished runs through Charon: SealBreaker farms stopping ("farm stopped: Allagan Tomestone of Poetics capped"), Theseus dungeon clears and faults, Odysseus story runs, allied society dailies and custom deliveries. One post per whole run, never one per quest; stops you make by hand are not posted. Other plugins can report too, through the `Charon.Styx.Report(source, text)` IPC gate (one line, the character's name is added for them; repeats and floods are refused). To check the whole path, SYSTEM → Debug has two test buttons (a Charon line and a SealBreaker-style farm stop), and Theseus and Odysseus each have **Send a test report** on their Settings → Debug page while Debug mode is on.
- **Login window on the title screen** — a card for every character that has logged in on this PC: job, name, world and level, and when it last played. Click a card to log that character in; while a login runs it shows the step and a Stop button. Works with auto login itself switched off. The list is its own file, so several clients on one PC each add their character without overwriting the others.
- Stands down while VIWI's AutoLogin is switched on, so two plugins never press the same buttons. The lobby clicks are [ECommons](https://github.com/NightmareXIV/ECommons)' (MIT).

## Duty Pops & Trades

Two more clicks the fleet shouldn't need — both gated on trusted LAN toons only:

- **Auto-commence duty pops** — clicks Commence on the Duty Ready window, but *only* when every other party member is a trusted LAN toon (your fleet queueing together). A solo/roulette pop, or any stranger in the party, is always left to you. Withdraw is never clicked.
- **Mirror LAN toon trades** — when a fleet toon clicks Trade, the other toon clicks Trade and answers "Complete trade?". It only ever mirrors *after* the partner commits, never commits first, and never cancels. The partner is read from the trade window itself, so a trade with anyone outside the fleet is left completely alone.

## Fleet Follow

BossMod-Reborn-style follow, commanded across the fleet: from your main, tell every LAN toon to follow you around the overworld and through dungeons.

- **Follow Me (All)** or per-toon Follow/Stop — the commanded toons trail you via [vnavmesh](https://github.com/awgil/ffxiv_navmesh), pathing around walls and terrain.
- **Flex leash in combat:** a tight follow drags a melee toon off its target — it spends the fight running instead of attacking. In ordinary combat the follower holds position until you get past the leash (15y by default), then closes right back up. Adjustable, and boss fights are unaffected since those hand movement to your boss AI entirely.
- **Clean boss handoff:** follow keeps going into the arena and through pre-pull, then hard-stops the instant a boss fight engages (in combat **and** a boss module loaded) so the boss AI owns movement — and resumes automatically when the fight ends. Works with **Minerva** or **BossMod Reborn**, and with Minerva it also holds for a mechanic that punishes movement outright, not just for the fight in general. Normal trash combat never breaks the convoy.
- **Takes your portal:** step through a raid portal stone, a lift or a spatial rift and your followers take the same one. Your client *announces* the transition over the LAN — the spot you left and which object was there — so followers click the thing you actually used instead of inferring from where you went. That matters for rifts, which remove you from the other clients entirely, and for anything that drops you somewhere still walkable, where nothing looks wrong to infer from in the first place.
- **Holds instead of guessing:** if a leader ends up somewhere genuinely unwalkable and nothing was announced, followers hold with a clear status rather than running at a wall, and resume the moment you're reachable again. A leader vanishing from right beside you counts as a transition; one who simply walked out of range doesn't.
- **Waits for a cast:** a follower with a cast bar up stands still until it finishes — a step would cancel it — then catches up.
- **Walks round revealed traps** (deep dungeons): a follower checks its route first, and if it would cross a trap that Sight has revealed it takes a detour instead. If there is no way round it says so on the Follow debug line and keeps following.
- **Steps round likely trap spots** (deep dungeons, Ariadne only): the spots where a trap has stood before on this floor set are handed to Ariadne, and every route it plans steps round them where the corridor has room. A corridor too narrow to pass is still walked. Needs an Ariadne newer than 0.1.13; with an older one, or on vnavmesh, nothing changes and the Debug page says so.
- **See who's following whom** — the LAN party table shows each toon's current leader, reported by that toon's own client. A box that's gone quiet shows as unknown rather than a stale answer.
- **Sprints to keep up:** out of combat, a moving toon sprints automatically, so followers don't trail you at a walk. Never in combat, never while mounted, and never while standing still. In Cosmic Exploration, where Stellar Sprint lasts until you cancel it, it is left alone once it is on.
- Pairs with Follow Teleport (zone away and the alts teleport to you, then follow resumes) and yields cleanly to auto-pillion when you mount up. `/charon follow <name>` drives one box directly.

## Camp

In Eureka the party drops off the mount, the driver pulls mobs back to it, and the bots creep forward pull after pull — melee into melee range, healers and casters into casting range — until they are standing on the next spawn. A camp keeps them where you left them (FLEET → Camp, or the opt-in **Camp** edge tab):

- **Set camp here** — the driver marks its own position and ticks who stays. Each chosen toon gets its own spot within the spread (±3y by default), picked at random in its own slice of the circle, so the group is not a stack of bots on one pixel.
- **Room to fight, not to wander.** In combat a toon may move inside the combat leash (8y by default), so melee can still get behind a mob and Minerva can still dodge. Out of combat it walks back to the camp — to a NEW random spot each time, always measured from the camp itself, so nobody works their way further out.
- **Works with Minerva.** In combat the camp asks Minerva to stand near the camp instead of walking up to the target; Minerva's dodging still wins. Without Minerva, Charon walks the toon back itself.
- **Undone cleanly.** Break camp (or `/charon camp break`, leaving the zone, or the driver going quiet) and every toon goes back to exactly what it was doing: a toon that was following you follows again. Nothing in its settings is changed.
- `/charon camp` sets one where you stand. The driver's window shows where each camper is and what it is doing.

## Fleet Leader

Designate one toon as fleet leader and give it fleet-wide commands:

- **Set it once.** Picking the leader broadcasts the choice to every Charon on the LAN, so you don't set the same name on eight clients. Either driven toon can be the leader.
- **Leave Duty (My Party)** — the leader pulls its own party out of the duty in one click. Fleet toons in a *different* group, off running their own dungeon, are unaffected, and a party holding anyone outside the fleet stays put. Confirms first.
- **Leadership hand-back** — a disconnect moves party leadership to another member (usually a bot) and it never comes back on its own. Whichever toon inherited it hands it back once the leader is online again *and in the same zone* (the game refuses the transfer otherwise).
- Only the designated leader is obeyed, so a stray click on an alt can't drag the fleet anywhere. Per-toon opt-outs for both behaviours.

## Heal Watch

A healer toon babysits the whole fleet from Daedalus LAN vitals — **including toons outside its party**. Built for leveling low-HP alts (looking at you, 9k-HP Blue Mages):

<p align="center">
  <img src="images/ui-debug.png" width="500" alt="Charon window — Heal Watch (mockup)">
</p>

- Heals anyone dropping below the threshold; an emergency threshold jumps the queue.
- **Maintains the job's HoT/shield** (WHM Regen, SCH Galvanize, AST Aspected Benefic) on damaged toons — never clips a running status, recasts only inside the expiry window.
- **Hardcast raises** dead toons (no swiftcast needed), and never double-raises anyone with a raise already pending.
- **Accepts the revival** on the raised toon. Unattended characters have nobody to click the prompt, so without this the raise resolves and the bot stays on the floor. Only ever fires while dead with a raise incoming — it never guesses at other dialogs.
- Live HP is re-checked before every cast (LAN vitals are detection only), and Heal Watch stands down automatically whenever the Daedalus rotation is enabled.

## Quick Kill

Power-levelling support under the POWER LEVEL heading, alongside Heal Watch. One per-box toggle, two roles:

- **Kill — for the carry.** A high-level toon goes after whatever is fighting your fleet, nearest first, and stays on each mob until it dies. It works across parties through the LAN roster, so the carry can stay *outside* the group it's levelling. Charon aims, and if the carry isn't in combat yet it fires one opening shot — rotations only fire once their toon is in combat, and a carry outside the party never gets hit, so without it nothing would ever shoot. A level-100 carry's opener simply kills a low-level mob outright. Set the carry's Daedalus **Enemy Strategy to Current Target**, so that in combat it shoots only what Charon aims at.
- **Tag — for a toon being carried.** Each mob the party or fleet is fighting gets one ranged hit from this toon so it joins the kill, and is then left alone. Tags are each job's own ranged opener, verified per job; Beastmasters use **Capture**, which also marks the beast so a pact forms if it dies while marked.
- **Set per character.** Every client on a PC shares one settings file, so each character keeps its own role — a carry and a hand-played toon on the same machine never end up sharing one.
- **Never pulls.** Both roles only ever touch mobs already fighting a fleet toon. A carry hitting a fresh mob first would take the claim — and the EXP — away from the toons it's carrying, so it simply never does.

## FC Chest Management

Consolidate and reclaim the Free Company chest, per page:

- A dedicated window **pops up automatically next to the game's FC chest** with a per-page contents table (item / quantity / stacks) for pages 1–5.
- **Entrust Duplicates** — sends every inventory stack of items already on the page, merging into existing stacks instead of scattering into free slots.
- **Withdraw all but 1** per item — leaves exactly one unit behind as the seed and pulls the rest to your bags.
- **Withdraw an exact amount** — type a number and take precisely that many, merging into bag stacks you already carry. No stack splitting and no quantity prompt: the game's own inventory move takes a count, it just isn't exposed by the usual wrapper.
- **Deposit All** — every bag stack of items the chest *already holds*, across all five tabs at once, filling partial chest stacks before claiming empty slots. Duplicates-only by design, exactly like Entrust: the chest's contents are the shopping list, so nothing new is ever seeded. Tabs you haven't opened are loaded for you first; crystals, gil and untradeables stay put.
- **Search bar on the game's chest window** — type and every item that doesn't match dims out, along with any tab holding no match. Nothing is moved; it just makes a 250-slot chest findable.
- Manual trigger only, confirm before entrusting, gated on the chest being open with the page loaded; every move is verified against real chest state before the next one fires, and if the game refuses one the run stops and quotes the refusal rather than grinding through the queue.
- **The chest's contents, readable by other plugins** — what the chest held when it was last opened on this machine, over IPC (`Charon.Chest.GetContentsJson`), with HQ counted as its own stack and every answer carrying the time it was captured. `Charon.Containers.GetItemJson` answers **"where is this item"** across the chest *and* every retainer at once, which is the question a crafter actually asks. A chest nobody has opened is reported as *unknown*, never as empty — a caller that reads those the same way gives up on materials you are holding.
- **Withdraw and deposit for other plugins** — with the chest open, another plugin can ask Charon to take an exact amount out (`Charon.Chest.RequestFetch`) or put an exact amount of one item back (`Charon.Chest.RequestDeposit`), through the same verified move queue as the buttons above. A fetch finds the item's tab by itself — the one the last snapshot names first, then the others — so it works with nobody at the keyboard to click tabs. Off until switched on (FC Chest → *Let other plugins take from and put into the FC chest*).
- **Text Size** slider (100–250%) for the item list — scales the whole panel proportionally, persisted per install.

## Gear Equipper

Leveling alts wear whatever dropped three dungeons ago. Charon finds the upgrades and puts them on:

<p align="center">
  <img src="images/ui-gear.png" width="500" alt="Charon window — Gear Equipper">
</p>

- **Scans bags *and* armoury** — dungeon and [SealBreaker](https://github.com/ofnature/SealBreaker) loot lands in your main inventory, so that's where it looks first (armoury-only is an opt-in checkbox). Filters by job, equip level, and slot; handles the ring pair and unique-equip rings, and skips the offhand when you're wielding a two-hander. **Gathering and crafting gear is never equipped on a combat job** — much of it sits in the "All Classes" category, so the game will happily let a Paladin wear a ring statted for Perception, and its item level would otherwise win. **Race-locked gear is skipped too** — starting pieces like the Roegadyn Bodice read as "All Classes" at level 1 but only one race and sex can actually wear them.
- **Item level first, then stats, then melds — and it still works at cap.** A higher item level always wins. At the *same* item level it compares a job-weighted score of the piece's own stats (main stat, crit/determination/direct hit, tenacity for tanks, piety for healers), counting the HQ bonus, so an HQ copy replaces the NQ one. When two pieces are about even on their own stats, the one with the better materia wins, so a melded piece is never swapped for a bare one with a couple more points. A max-level toon whose gear is all one item level keeps improving instead of going dead. A **lower** item level never wins, however good the stats — item level gates duty entry.
- **Crafters and gatherers too.** Disciples of the Hand are scored on CP first (the guides' "CP is king"), then Craftsmanship, then Control; Disciples of the Land on Gathering and GP, then Perception. Combat gear and the other trade's gear are never put on them.
- **Works on Beastmaster too.** The game's job-category data has a column for every job except Beastmaster, so a naive lookup reads every piece as unwearable and shows no upgrades at all. Charon reads categories that list jobs by name ("PGL MNK SAM BST") and, for catch-alls like "All Classes", asks a job with the same main stat and role — so Beastmaster gets exactly the gear it can actually wear.
- **Bags → armoury → equip:** an upgrade sitting in a bag moves into the armoury *first*, then gets equipped from there — so the piece it replaces swaps into the armoury and your bags stay clear for loot.
- **Preview first.** The window always shows exactly what would change (slot, what you're wearing, what replaces it, ilvl gained) with a manual Equip button. Every step is re-planned against live inventory and verified before the next one fires — never a replayed batch. If one piece refuses to equip it's set aside and the rest still go on, with the skip reported.
- **Clean armoury** — lists every armoury item that no saved gearset uses, then moves them back to your bags on one button. Each row has a **Keep** tick to protect that item permanently (glamour pieces, spare weapons), and a separate **Protected from cleanup** list shows everything you've protected — including items not currently in the armoury — so a stray tick is always visible and undoable. Moving items asks for confirmation first, and warns when you don't have the bag space for the whole sweep. **EXP-bonus gear is protected out of the box** — Brand-new Ring, Friendship Circlet, the pre-order earrings (Ala Mhigan / Aetheryte / Menphina's / Azeyma's) and friends are tagged `[EXP]` and pre-ticked, since they belong to no gearset and several can never be re-obtained. Gearset gear is never touched, soul crystals always stay put, and if your gearsets haven't loaded yet nothing is evicted at all.
- **Fleet-wide over IPC:** SealBreaker asks Charon to gear up after a duty and *before* Expert Delivery, so drops get worn instead of turned in. Callers that can't reach Charon fall back to the game's Equip Recommended, so nothing breaks when it isn't installed. There's a switch to decline plugin requests (preview only) if you'd rather drive it by hand.
- Never runs in combat, in a duty, mid-cast, or while zoning.

## Meld Planner

Works out what to meld on the gear you are wearing (FLEET → Melds). Advice only — Charon never melds anything.

- **Combat jobs** — moved here from Daedalus: the job's stat priority, GCD breakpoints with a verdict on whether the next one is worth its skill or spell speed, and a search for the best materia in every socket.
- **Crafters and gatherers** — set the Craftsmanship / Control / CP or Gathering / Perception / GP you want to reach, and it fills the sockets to get there, overmelds included, without wasting stats past a piece's cap.
- **A shopping list with odds** — the materia to buy, on average and to be 90% sure, using the game's overmeld success rates.

## Loot Rolls (preview)

Charon works out Need / Greed / Pass for everything on the loot window and **shows you what it would do** — it doesn't roll yet. Rolling arrives once the decisions have been checked against real drops.

- **Ordered rules, first match wins.** Read down the list and the first matching row is the answer, rather than a pile of independent toggles whose combined effect nobody can predict.
- **Nothing to switch on and off.** The rules are written to be right in every situation: an unowned collectible is always worth Need, gear your job can't wear is always a Pass. There's no per-run state to forget.
- **Polite by default.** Need is downgraded to Greed whenever anyone outside your fleet is in the party.
- **Knows what a duplicate is worth.** An already-unlocked collectible is Greed on an account that can sell it and Pass on a free trial one, decided automatically.
- **Every decision says why**, down to which gate refused a piece of gear — wrong job, wrong stats, race-locked, or simply too low a level. Four very different reasons that a single "can't wear it" line would have hidden.
- Gear decisions share the Gear Equipper's rules, so loot and equipping can never disagree about what's wearable.

## Collect

Quest rewards, trust runs and AutoDuty runs hand you items directly — no loot roll involved — so an unattended toon quietly accumulates unlearned minions, mounts and orchestrion rolls for weeks.

- **Lists what you're holding but haven't learned**, with a Collect button on each row. Nothing is ever consumed without a click — unless you turn on **Auto-collect**, which learns the safe kinds on its own (out of combat, not while at a vendor or in a cutscene, one every 1.5s) and still never touches the two kinds below that can be worth real gil.
- **Only real one-time unlocks are offered.** The game reports an ordinary potion as "not unlocked" exactly like a genuinely unlearned collectible, so Charon works from a verified allowlist: minions, mounts, emotes and hairstyles, orchestrion rolls, fashion accessories, facewear, chocobo barding, master recipe books, gathering folklore tomes, Triple Triad cards, Occult Record notes, phantom job soul shards, Beastmaster pact vessels and Bozjan field records. Anything it doesn't recognise is logged rather than offered, which is how the list grows — from observed values, never guesses.
- **Booster packs are not cards.** The seven Triad Card packs open into random cards, so "already collected" isn't a question you can ask of one — they're excluded, while the individual cards they contain are listed.
- **Duplicates never appear.** The game won't relearn something you own, so a spare mount stays sellable by construction. Fashion accessories and chocobo barding are the kinds where an *unlearned* item can still be worth real gil — so those two are **manual only**, always a deliberate per-item click, even with Auto-collect on.
- **Bozjan field records say so when Charon can't be sure.** The game offers no way to ask whether a field record is already registered — unlike every other kind here, there is simply no check to call — so field notes are listed with *(registration unknown)* next to the name instead of being hidden, and Auto-collect never takes one. Check the Field Records menu before you use it.
- **Phantom job shards are zone-aware** — listed anywhere so you can see you have one, but only collectable in the Occult Crescent where they actually work.

## Retainer Ventures

Venture chores without handing over your character. Open a summoning bell and a small Charon window appears beside the retainer list.

- **One button for all of them, or one retainer at a time.** At a bell with the retainer list open, **Collect & send all** takes each retainer in turn: a finished venture is collected and sent straight back out, an idle one is sent, anyone still out is skipped. Each row has its own **Collect** and **Send** for just that retainer. Retainers are opened **by name** off the list itself, so unpaid retainer slots on your account are never touched.
- **Entrust duplicates to all** — one button at the bell visits each retainer who holds something you are carrying and presses the game's own *Entrust Duplicates* for her, so everything she already has a stack of goes onto that stack. Charon moves no item itself; it only presses the game's buttons. Only items that can actually go onto her stack count: same quality (HQ and NQ never mix), items that stack at all (gear doesn't), a stack with room left, and never crystals. Hover the button to see which items it found for each retainer. Retainers whose last-seen contents share nothing with your bags are skipped; ones never opened are checked, and so is anyone who has collected a venture since she was last opened (the rewards land in her bags unseen).
- **Retainer gear optimiser** (the board's *Gear* tab) — reads what a retainer is wearing and works out the best set from gear you are holding. A gatherer needs enough Gathering to be sent on a venture at all and then earns more per run for each Perception gate cleared; a combat retainer does both on item level. Melded materia is counted. It only proposes a swap that unlocks the venture or reaches a new quantity tier, **never offers anything one of your own gearsets uses**, and puts the gear on at the press of a button — one piece at a time, each checked. (The game will not change the gear of a retainer who is out on a venture; the tab says so rather than trying.)
- **Find gear to get** (same tab) — for every bigger haul a retainer could reach, the **cheapest set** to buy or craft, with its total cost. Stats past what a haul needs bring back nothing more, so it never lists better gear than necessary, and pieces she wears or you hold count as free. Prices are the cheapest on your home world, from [Plutus](https://github.com/ofnature/Plutus) (needed for market prices), next to NPC prices. **You do the buying**: click a price to open the item in Plutus, or a name to copy it for the market board search. Craftable pieces can go to [Hephaestus](https://github.com/ofnature/Hephaestus)'s queue. A retainer has to be opened at a bell once; after that the list works anywhere. New pieces are counted unmelded, and scrip and tomestone gear is not listed.
- **Choose the venture, and see what it pays** — per retainer: *best it can do*, *pick one*, or *from the farm list*. The catalogue is the game's own sheets (1,114 ventures: what each returns, its five-step quantity tier, the idleness-free gates, exp), ranked by **gil per hour at live market value** with experience as the tiebreak — so it never picks by level. Once a retainer's gear has been read at a bell, the quantity shown is the real one for her stats rather than an assumption. A retainer is only sent out by a button.
- **Retainer contents, readable by other plugins** — what each retainer holds, as last seen, over IPC (`Charon.Retainers.GetContentsJson` / `GetItemJson`): HQ counted separately, every answer carrying the time it was captured, and retainers nobody has opened reported as *unknown* rather than empty. Requests to fetch items back out (`RequestFetch`) and to refresh the store (`RequestRefresh`) are provided, and are off until switched on (Gil → Retainers → *Let other plugins move retainer items*).
- **It cannot lock you out.** Charon never walks you to a bell, and nothing starts without a button press. A round is not a queue decided in advance: after each retainer it looks again at who still needs doing, so **Stop** takes effect on the very next step, a retainer you handled yourself is simply skipped, and one the game will not send is left after a single try. If you have eight retainers, you are never committed to eight of them.
- **Optional: let it work the bell for you** (Retainers — *At the bell*, off by default). While you are standing at a bell, Charon opens whichever retainer a refresh or fetch is waiting for, opens their items, reads them, closes up and moves on — every retainer is reachable from the same bell, so it never has to move you. It clears the retainer's greeting and goodbye, picks each retainer **by name** off the list itself (so unpaid retainer slots on your account are never touched), and finishes by putting you back at the list. It only tidies up a session it started; a retainer you opened yourself is left alone.
- **Refresh all means all.** Your own button re-reads every retainer however recently it was seen. When another plugin asks for a refresh, only retainers that are unknown or over an hour old are re-read, since it is asking because it is short on something.
- **A venture board at a glance** — every retainer with *ready*, *idle*, or the time left. Timers the game has not sent yet show as *unknown* rather than guessing, so you are never walked to a bell for nothing.
- **It gives up out loud.** A click that changes nothing four times over stops the run and says so, instead of hammering a menu that is not responding.

## Grand Company Dailies

The Supply / Provisioning / Expert Delivery board, read as data — and answered with what the game's own board cannot tell you.

- **Where the item actually is.** The board's own column counts your *inventory* only, so a row reads `0/0` while the item sits in a retainer. This page shows **bags and retainers separately** and says which to do something about: *ready in the bags*, *in a retainer — fetch it*, *short 1 — a craft (Supply)*, *short 2 — a gather (Provisioning)*.
- **Nothing already done is called short.** A capped row says *already handed in*, from the game's own availability flag, so you never get sent to craft something you delivered an hour ago.
- **Bonus rows are marked** (★), and the EXP and seals each row is worth are read per row, not estimated.
- **Read-only.** Handing in wants the mission *selected* at the officer, and Charon does not click rows in a list whose selection mechanism it has not verified. Once the game opens the delivery window, the turn-in fill (TWEAKS) puts the item in for you.

## Consumables

Items that exist only to be used, used.

- **Untradable only, verified kinds only.** Today that is the MGP family — voucher, bronze, gold and platinum cards — which credit the Gold Saucer directly and cannot be sold or traded, so using one loses nothing. The page shows what a full run is worth before you press anything.
- **It is an allowlist, not "anything untradable."** The game reports an ordinary potion as *not unlocked* exactly like a genuinely unlearned mount, so a blanket rule would drink your potions and eat your food. A kind gets added with evidence from the sheets, never by inference.
- **A tradable copy is left alone** even when its kind is allowed — that one has a market value, and using it would destroy it.
- **Manual by default**, with a per-item Use button. The automatic toggle is off until you switch it on, because consuming something unprompted is opt-in; it then works out of combat, not while busy, one every 1.5s.
- **Claim all, up to the cap.** One button uses the whole list in turn, biggest card first, and stops before your MGP would pass 9,999,999. Near the cap a card worth more than the room left is skipped so smaller ones can still top you up; the page shows your MGP against the cap, and the per-item button reads *over cap* when one would not fit. The automatic toggle respects the cap too.
- **A use that does nothing is noticed.** Success is judged by the stack actually shrinking, not by the game accepting the call (for MGP cards the game turns down every other use and takes the next), so a miss is simply tried again; an item that fails to leave the bags three times in a row is skipped for the session instead of retried forever.

## Fleet Item Search

"Who has this item?", answered across every box — including ones on a different PC.

- **It crosses machines, which nothing else here does.** Plugin-to-plugin IPC only reaches the same game client, and an item database keeps its file on one computer. Charon already has a LAN relay between your boxes, so it asks over that: every client replies with what it can see, and the asker merges the answers.
- **Live bags, plus the chest and retainer snapshots**, each answer stamped with the *oldest* source behind it — your bags are current, a retainer nobody has opened in months is not, and the honest number is the worse of the two.
- **A silent box is silent, never empty.** The result says how many boxes answered and whether the window has closed. A box might be zoning, loading, or simply off, and treating that as "they have none" is how you craft something the fleet already owns.
- **Free trial toons are counted but marked unreachable.** They cannot trade, use the market board or join a free company, so their stacks are real but nothing can ever move them.
- Read-only, and available to other plugins over IPC (`Charon.Containers.AskFleet`, then `Charon.Containers.GetFleetJson`). Asking moves nothing.

## Gil Tools

Money errands for unattended toons, under the GIL section:

- **FT Gil Capping** — free trial accounts cap at 300,000 gil, so a stockpile of GC-bought Duck Bones is how a bot stays solvent. One button splits the exact quantity needed (one bone *over* the cap rather than one short — passing it just prints a chat line), walks to the nearest gil vendor via vnavmesh, opens the shop and sells. Vendors are found by data — any NPC carrying a gil-shop handler — not from a hand-kept list.

## Weeklies

A per-character to-do board under its own WEEKLIES section: what this toon can still spend before the next reset, at a glance — with a sidebar dot that lights up while anything is left.

- **Doman donation, Custom Deliveries, Allied Society dailies**, each with its remaining count and its own reset countdown (weeklies Tuesday, dailies at the daily reset). Read from the game's own state — the same sources the Timers window uses.
- **Honest about unknowns** — a source the client hasn't populated shows `?`, never a confident zero. The Doman figure is cached per character between enclave visits (and seeded one-time from DailyDuty's cache when present), marked "(from last visit)".
- **Doman Donate** lives here too — the Enclave's donation basket pays a gratuity (vendor value × rate) up to a weekly budget that varies by reconstruction stage, and **anything over the budget is eaten**. Charon reads the live budget and rate, splits exactly enough to meet it by the smallest possible margin, stages the stack, presses Donate and answers the confirmation. It refuses to stage any stack larger than the target — that rail exists because a stale number once donated a 999-pile for a fraction of its value. Opening the basket brings up a companion window on the spot: the week's budget and rate, the two steps with the one that is next marked, and the exact stack the game would take — so the flow reads as two steps instead of two buttons.
- Charon only *reads* deliveries and tribe allowances — running them is [Odysseus](https://github.com/ofnature/Daedalus)'s job.

## Tweaks

Game-wide conveniences under their own TWEAKS section, most adapted from [Pandora's Box](https://github.com/PunishXIV/PandorasBox) (BSD-3-Clause, with attribution) — so the fleet needs one fewer plugin. The page is split into five collapsible groups (Interface, In duties, Dialogue and hand-ins, Mouse cursor, Background clients), and it remembers which ones you left open:

- **Auto-open treasure chests** — walk within reach (configurable range) and the chest opens. Never in high-end duties, never a chest someone already opened, out of combat only.
- **Auto Active Time Maneuver** — mashes the button when an ATM appears, so an unattended toon never fails one. Direct Chat is parked off during the mash and restored after.
- **Saddlebag: Entrust Duplicates** — a button riding the saddlebag window itself, including the saddlebag shown beside a retainer's inventory. Same duplicates-only doctrine as the FC chest: only items the saddlebag *already holds* move in, unique items skipped. Anything the game refuses is skipped and reported, never a stalled pass.
- **Auto-commendation** — commends a party member when the end-of-duty banner appears, with a role priority (tank / healer / dps) and an option to skip anyone who died. Never people you queued with (the game refuses premades), never in PvP.
- **Auto-select turn-ins** — fills every slot of an item hand-in window (quest turn-ins, supply missions) automatically. Pressing Hand Over is a separate opt-in — handing items over is a decision, filling the window is not. Stands back while Odysseus runs, which fills those windows itself.
- **Stay logged in when idle** — watches the client's *own* idle timer and sends it one keystroke before it logs us out. A keystroke, not a keypress history: it fires only when the client says it has been idle, it works while the window is in the background, and it reports the timer it saw. This is the tweak for a box that is being kept moving by a plugin — see below — since movement is not input to the client. Inside a duty it acts sooner: a duty expels you after 10 minutes idle and warns at 5, so there the keystroke goes at 4 minutes at the latest, whatever the setting says.
- **Edge tabs** (off by default) — tabs on the edge of the screen that only appear when they apply: **Retainers** at a summoning bell, **Deep Dungeon** in a deep dungeon (the floor map, with the deep dungeon switches folded under it), **Chest** at the company chest, **Riders** while you drive a multi-seat mount. Point at one and its panel pops out beside it; click to pin it open. While it is on, those four windows stay behind their tabs instead of opening themselves. **Drag a tab to put it anywhere on any edge** — left, right, top or bottom, wherever along it you let go; a tab dropped onto another sits beside it. Tabs share the edges with Daedalus's, and the two plugins' tabs never cover each other.
- **Minimise to a tab** — the button at the top right of Charon's window tucks the whole window into a **Charon** tab on the edge, as Odysseus does. Point at the tab and the window pops out beside it; click the tab (or type `/charon`) to restore it. Works whether or not the other edge tabs are on.
- **Auto-advance dialogue** — clicks through quest dialogue (Talk boxes). Off by default, because on a box a human is playing it eats the story; unattended toons switch it on. Other plugins can also force it over IPC with a **self-expiring lease** (`Charon.TextAdvance.Force(seconds)`) — built for Odysseus, so it can delegate dialogue while questing, and if the caller dies mid-run the lease simply expires rather than leaving dialogue hijacked.
- **Skip cutscenes** (off by default) — during a cutscene the game lets you skip, it raises the game's own *Skip cutscene?* prompt and answers Yes. No key is pressed, so it works whatever your Esc is bound to (the trigger is ECommons' cutscene skipper, MIT — the same one TextAdvance uses). Never over another choice, and a cutscene the game marks unskippable is left alone. Off by default for the same reason as auto-advance: on a box someone is playing, it skips their story. Other plugins can lease it either way over IPC (`Charon.Cutscene.Set(skip, seconds)`) — Odysseus uses this to let you watch the story or skip it.
- **Turn rendering down in the background** (per character, off by default) — for a bot nobody is watching: once its window has been in the background for a few seconds, Charon turns down the game's own graphics settings for that client — the background **frame-rate cap**, the **fewest characters on screen**, and a **3D resolution** you choose on a slider, down to 10% (below the 50% the game's settings offer). With DLSS, upscaling switches to AMD FSR while it's down, since DLSS ignores the scale. Click into the window and everything comes straight back. **In combat the whole profile comes off** (on by default), so the rotation and dodging keep every frame and the picture is normal for the fight; it goes back down ten seconds after combat ends. Set per character, so it never touches the toon you're playing; and since every client on a PC shares one game settings file, anything left down by a crash is put back the next time that character logs in. The Debug page also gains a **Frames** line: each client's frame rate and hitches, in the foreground and in the background.
- **Window dock** (per character, off by default) — for running several clients on one PC, where video memory is what runs out first and a smaller window is the one setting that lowers it while the game runs. One *main* region and a row of small *dock* slots, on the same screen or on another one: a **docked** client always stays small, a **swap** client takes the main region when you click it and the one it displaces goes back to a slot. The game itself refuses a picture smaller than 1024x720, which is bigger than a dock slot on a 1080p screen; while a character is docked Charon lifts that limit, so the windows really fit their slots instead of hanging over each other. The clients never talk to each other — each one places its own window from where the others are. A swap waits for the background render settings to turn the picture back up before it resizes the window, so the two never land in the same frames. Your window goes back where it was when you turn it off or log out; a plugin reload or update leaves a docked window where it is instead of blowing it up to full size and shrinking it again.
- **Fill a screen** (per character, a window dock mode) — maximises the client on the screen you pick after each login, so a client that was started again doesn't come up small or on the wrong monitor. Screens are named by where they sit, and one button picks the screen the window is on now.
- **Hide other players beyond a distance** (per character, off by default) — the game can limit how many characters it draws, but not how far away. This stops it drawing other players past the distance you set (5–100 yalms), optionally with their nameplates. Your party and alliance, friends, the fleet and whoever you have targeted are always shown; it is off in PvP and steps aside in cutscenes and group pose. The players are still there for follow and Heal Watch — only the picture changes.
- **Performance capture** — measures what a client costs before you decide what to cut: one row a second of frame rate, CPU, memory, GPU load and video memory for that client alone, written to a file. **Sweep** steps through frame caps, resolutions and the character limit and prints what each one saved; **Memory probe** does the same for texture, shadow and window-size settings. Every setting it touches is put back.
- **Refined Character window** (off by default) — rebuilds the game's Character window to show what your stats *do*: crit and direct hit chance, determination and tenacity as percentages, recast times, physical and magic mitigation, and the average damage and healing of a 100-potency action. Hover a stat and its tooltip says how many points the next tier needs and how many you are wasting. Hold Ctrl to see recast times without your job's speed buff. In a synced duty it shows the item level sync, and item tooltips show the stats the item really has there. Crafters and gatherers get their stats without food. This is [Character Panel Refined](https://github.com/Kouzukii/ffxiv-characterstatus-refined) by Kouzukii (MIT), built into Charon with Beastmaster added — one fewer plugin to keep installed. While that plugin is loaded Charon leaves the window to it, so switch one of the two off.
- **Allow more than two clients on this PC** (off by default) — the game allows two: each client takes one of two Windows locks as it starts, and a third finds none free. With this on, each client gives up its own lock once Charon has loaded, so the next one can start. Nothing else about the client changes. Turn it on in every launcher folder you use, and let each client reach the title screen before starting the next. Switching it off counts from the next start. Adapted from [BossMod](https://github.com/awgil/ffxiv_bossmod) (BSD-3-Clause, with its licence in the source).
- **Name the game window** (on by default) — adds the client's process id and the logged-in character to the game window's title, e.g. `25508 - FINAL FANTASY XIV - Korha Ishere`, so the taskbar and alt-tab tell your clients apart. Either part can be switched off. It stands down while XASlave's Window Renamer is on in the same client, and puts the game's own title back when switched off.
- **Clear the Dalamud log before it fills** (on by default) — Dalamud stops writing `dalamud.log` once it reaches 100 MiB, and nothing more is logged until the game restarts. Charon checks the size once a minute and clears it at 90 MiB, keeping the most recent 10 MiB in `dalamud.old.log` (what Dalamud keeps at startup); new entries carry on in the same file. A **Clear now** button does it on demand. Stands down while XASlave's automatic log cleanup is on in the same client.
- **Says when the log isn't being written** — a second client started from the same launcher folder can't open `dalamud.log`, and nothing tells you. Charon checks after loading and every 30 minutes, and says so in red.
- **Quiet chosen plugins in the Dalamud log** (off by default) — tick the plugins whose chatter you do not want and choose what they still log (Information and above, Warnings and above, Errors and above, or nothing). Charon raises Dalamud's own per-plugin log level, so the lines never reach `/xllog` or `dalamud.log`; the plugins run exactly as before. Unticking puts the level back, and a reloaded plugin is quieted again by itself. Stands down while XASlave's Dalamud Log Disabler is on in the same client.
- **Frame rate limits** (per character, off by default) — a **background** limit (10–60 fps slider) that starts once the window has been in the background for 3 seconds and, by default, comes off in combat; and a **foreground** limit with lower, base and upper rates and a choice for each of 11 activities (combat, crafting, cutscenes, duties, high-end duties, group pose and more), including no limit. The highest choice among what is going on wins, and with nothing going on it is the base rate. Loading screens are never limited. While the background limit is on, it replaces the render profile's "Cap the frame rate". One button copies your Chill Frames settings. The idea is [Chill Frames](https://github.com/MidoriKami/ChillFrames)' (AGPL, so none of its code is used).
- **Frame rate in the server info bar** — green while a frame limit is holding, and a click switches the foreground limit on or off. It shows this client's frame rate beside the game's clock, refreshed once a second. It counts every frame, so a client sitting in the background shows the rate it is really running at.
- **Ping in the server info bar** (on by default) — `Ping: 83 ms`, the round trip to the game server this client is connected to, pinged every 2 seconds on a thread of its own and averaged over the last three answers. The tooltip names the server. Stands down while XASlave's network latency display is on in the same client.
- **Instance id in Eureka, Bozja and the Occult Crescent** (on by default) — `Instance 1234` in the server info bar, and once in chat on arrival, so you can tell whether two characters landed in the same instance. The number arrives with the zone's loading, so after a reload inside the zone it shows once you next change zone. It is also on the Eureka page. Stands down while XASlave's field operations instance display is on in the same client.
- **No screen fades** (off by default) — the game's full-screen black, white and event fades (teleports, cutscenes, NPC events) are not drawn; you see the world instead. The fade still takes its usual time. Not yet seen working in game. Stands down while XASlave's No UI Fade is on in the same client.
- **Hide login announcements and gold-seller adverts in chat** (two switches, both off by default) — the server's login lines ("Welcome to FINAL FANTASY XIV!", "Welcome to <world>!", the seasonal and Moogle Treasure Trove notices, the phishing reminder) are recognised by their exact wording and only hidden when every line of a message is one of them. Gil-selling adverts are looked for only in strangers' Say, Shout, Yell and Tells — never yours, your party's, your alliance's or a fleet toon's — as a known seller's site name (also disguised) or gil, real money and a website together, so crafters' shouts and Eureka tracker links stay. The last few hidden messages are listed under the switches. Stands down while XASlave's Clean Chat is on in the same client.
- **Search bar on the bags** (on by default) — type in the field on your bags' title bar (normal, large or expanded layout) and every slot whose item name doesn't match dims out, like the FC chest's search. Charon checks which bag page each grid is really showing against the icons on screen, and leaves a grid alone rather than guess. Stands down while XASlave's inventory search bar is on in the same client.
- **Main scenario progress** (on by default) — adds what is left of the main scenario after the next quest in the game's scenario guide, e.g. `A Rush of Cold Wind (3 / 99.7%)`: quests left (the one you are on included) and how much of the story is done. Branches you did not take (starting city, Grand Company) are not counted. Stands down while XASlave's MSQ progress is on in the same client.
- **Slidecast marker on the cast bar** (on by default) — a line on your cast bar at the point after which moving no longer cancels the cast, amber until the cast passes it and green after. The window is a slider (100–1500 ms, default 500). The first cast after Charon loads finds the bar, so the marker shows from the second one. Stands down while XASlave's Better cast bar is on in the same client.
- **Upkeep page** (TWEAKS → Upkeep):
  - **Merge and sort** (per character) — gathers part-stacks of the same item in your bags into one, then sorts the bags and the armoury chest with the game's own `/itemsort` (choose the order for each). On the button, or automatically 20 seconds after logging in and every 30 minutes — never in combat, in a duty, in a window, or while another Charon run is moving items. Stands down while XASlave's Auto Merge / Auto Sort Items is on.
  - **Refuse trades from strangers** (per character, off by default) — cancels a trade window opened with anyone who is not a trusted fleet toon. Meant for unattended characters.
  - **Never play the title screen's intro movie** (on by default) — keeps the title menu up on a client waiting at the title screen. Stands down while XASlave's Disable Title Screen Movie is on.
  - **Unattended characters** (per character, all off by default) — close the game's help popups (Play Guide, recommendations, Active Help, achievements approaching completion, optionally the new-help notice) as they appear; close the System (Esc) menu once it has been left open longer than a set time; answer the aetheryte ticket prompt with *pay gil* or *use a ticket*, so a teleport never waits on it.
  - **Keep the online status on Busy** (per character, off by default) — the game itself then turns away strangers' trade requests, party invites, friend requests and tells. Busy turns the fleet away too, so over the Daedalus LAN relay Charon lifts it for 2 minutes on every Busy toon when Charon's party invites go to one of them (the invites wait a moment) or when a trade or invite to one is refused for Busy (try again and it goes through). Busy you set yourself is never touched.
  - **Repeat a teleport refused by a stuck teleport lock** (on by default) — when the game says *Another teleport is already underway* while none is, Charon asks for the same teleport again, up to twice. A teleport that really is under way is never repeated.
- **Plugins tab** (off by default) — a tab on the screen edge that opens Dalamud's plugin installer with one click, title screen included. Point at it for installed plugins, plugins with updates, Dalamud settings and the Dalamud log (`/xllog`, also `/charon log` and a button on the Debug page).
- **Find your cursor** (off by default) — **shake the mouse** and a circle with lines across the whole screen points at the cursor, fading as you stop; ordinary movement never sets it off. Or keep a **dot on the cursor** all the time, with its own size and opacity. One colour for both, optionally only in combat. Ported from [Where's Mouse?](https://github.com/paissaheavyindustries/WheresMouse) by Paissa Heavy Industries (MIT).

## Leveling Support (IPC)

Groundwork for SealBreaker's leveling mode: `Charon.Leveling.*` gates expose every combat job's level and unlock state (one entry per exp *track* — a class and its job share one), each carrying its own blocker ("below 15 — run class hunts", "run the class quest", "needs Endwalker — not available on this account") so a round-robin leveler always knows *why* a job was skipped. Plus job switching via gearsets with a verified completion event, and the gil commands above. The account's level cap is derived live from its expansion ceiling, so a free trial reads 80 today and follows automatically if the trial ever grows.

## Stop After This Run (IPC)

The same two gates every plugin in the family answers, so one plugin can clear the way before it moves your character (Argus does, before it sends your submarines back out): `Charon.IsBusy` says whether any Charon run is in progress — a chest move, a retainer pass, ventures, entrusting, a gear pass, a fleet follow — and `Charon.RequestStopAfterRun` asks it to finish the step in hand (the item being moved, the retainer in front of you) and then stop, without starting the next one. Features that simply react when something happens, like auto-accepting invites or Heal Watch, stay as you set them.

## Deep Dungeon

Palace of the Dead, Heaven-on-High, Eureka Orthos and Pilgrim's Traverse support, shown only while actually inside one:

- **Use a pomander when the pouch is full of it** (per character, off by default) — when the party holds three of one pomander, one toon uses one so the next to drop is not turned away. Steel goes tank, then healer, then damage; strength goes damage, then healer, then tank, passing over a toon whose buff is still running unless it has a minute or less left. Every other kind is used by one toon; witching and the transformations wait for a fight, a kind already in effect is not used again, and any kind can be excluded. If the toon whose turn it is does not use one, the turn passes to the next after ten seconds.
- **Votive floor effects** — in Pilgrim's Traverse the floor window names the votive lit on this floor and the one lit for the next, with what it does underneath (red when it is one of the three harmful ones). The Deep Dungeon page lists all ten under "What the candelabra do".
- **Aetherpool levels across the fleet** — the floor window lists your aetherpool arm and armor and those of every other toon of yours in the same deep dungeon (each client reports its own over the LAN relay), in amber when one is behind you. When another toon's arm or armor goes up, a line says so in your chat (only you see it; the game only tells each toon about its own).
- **Floor window** — the full 5×5 room layout with connections, passage, return, chest markers and party positions, *including rooms the game hasn't revealed yet* (drawn dim), plus a **heading arrow** marking the room you're in and the way you're facing. Above the map, a floor panel in the style of [NecroLens](https://github.com/Jukkales/NecroLens): the **respawn countdown**, whether traps are active, revealed or removed, passage and return progress, the **time spent on each floor** of the set, and the **floor effects** in force — with a green (+) when one is already queued for the next floor. In Pilgrim's Traverse the list also has **Devotion**, so you can see when a pomander of devotion has guaranteed a candelabra on the next floor.
- **Pomander tracking** — every pomander the party uses is recorded from the game's own log data (not chat text, so any client language works), and tied to the right floor: Affluence, Flight, Alteration and Devotion count for the *next* floor, the rest for the one they were used on.
- **Likely trap and hoard spots** — every floor set draws its traps and hoards from a fixed pool of positions, so every place one has ever appeared is a place one may appear again. Likely traps show as orange rings near you; likely hoard spots as cyan **triple rings** anywhere on the floor. Rings appear only in rooms this floor actually has (room boxes read from the game's own layout files — BossMod's approach, BSD-3) and disappear once Sight, Safety or Intuition has told you the truth.
  - **Palace Pal's data, imported** — Palace Pal is decommissioned, but its saved spots are still on your PC; Charon reads them once (read-only) — 19,000+ spots on the install it was built against.
  - **Palantir's data too** (on by default) — [Palantir](https://github.com/PunishXIV/Palantir) is Palace Pal's live, crowdsourced successor. With it installed, Charon reads the spots it has synced for the floor set you are in and passes them on, so one client with Palantir is enough for the whole fleet.
  - **Shared across the fleet** — every trap or hoard a box reveals is broadcast to the rest over the Daedalus LAN relay, and a box entering a floor set asks the fleet for what it is missing. A PC with no Palace Pal history gets the other PC's, and Pilgrim's Traverse — which Palace Pal never covered — fills in as you play.
  - **Learned from traps you step on** — when a trap goes off under one of your toons, the spot is saved and shared too. The game tells only the client of the toon that stepped on it, so that client records it.
- **A line to the hoard** — once Intuition reveals the Accursed Hoard, a line runs from you to it, at any distance.
- **ESP overlay** (ported from [NecroLens](https://github.com/Jukkales/NecroLens), MIT) — chests, passage, return, revealed traps, and mob aggro ranges drawn over the world. Aggro shapes follow how each mob notices you: circle = proximity, circle with a core = sound, facing cone = sight — from NecroLens's curated dataset of ~700 mobs. Patrols get a facing arrow. Mobs already in combat draw nothing.
- **Votive candelabra** (Pilgrim's Traverse) — drawn on the overlay, and its room marked **V** on the floor map, so you know where it is before you get there.
- **Mimics flagged** — the coffer colour that can be a mimic on the current floor set (silver on floors 31–60, gold above) is labelled **"(mimic?)"** in red — gold ones **"(mimic? stun-immune)"**, since gold-set mimics shrug off stuns — and the known mimic coffer reads **MIMIC?**.
- **Coffers open themselves** — bronze, silver, gold and dug-up hoards — *except* the colour that can be a mimic on this floor set, which is left for you to decide. A silver coffer is opened only when the whole party is at full HP and nothing is fighting any of you — those can be trap chests, and opening one mid-pull or beside a low partner is what kills unattended toons.
- Traps draw at any distance once revealed — but an unrevealed trap is server-side and exists in no plugin's world until a Pomander of Sight reveals it. That is what the likely-spot rings are for.
- Boss fights stay the boss AI's job, exactly as with Fleet Follow — Charon adds the pieces it doesn't have.

## Variant Dungeons

Every route through the Sil'dihn Subterrane, Mount Rokkon, Aloalo Island and the Merchant's Tale, under DUNGEON → Variant:

- **Your record, from the game** — which of the 49 records this character has, read from the game's own notebook data, so runs done before Charon count too. Record names come from the game in your client's language.
- **Every route, step by step** — which way to go at the first fork, then the choices that decide the record: the puzzle answers, who to save or leave, what to interact with, and the exact phrases and emotes for the secret routes. Steps are the community's solutions (the FFXIV Console Games Wiki), rewritten short and checked against Splatoon's route layouts.
- **A guide window in the dungeon** — opens once when you enter, showing the route you are running. With edge tabs on it sits behind a **Route** tab instead.
- **The route labelled in the world** — only the guided route's things get a label, so a lever says *pull the RIGHT lever* rather than every route's instruction at once: levers, statues, the NPCs to save or leave, and (Aloalo Island and the Merchant's Tale) where to stand.
- **Who needs what, across the fleet** — every box reports its record over the Daedalus LAN relay, so in a party the suggested route is **the one that earns a record for the most of you**, and the guide says who gets one from this run. The Variant page lists, per route, who still needs it, and per toon, the routes left on each path — for the party or the whole fleet. A party member whose record hasn't been heard from is shown as unknown, never guessed.
- **A route map** — each dungeon's routes drawn as the branches you actually walk: the opening fork, each choice that splits the routes, and the record each branch ends in. Records you have are green, ones the group still needs are amber with a count; hover a route for the full trail of choices, click it to guide it.
- **Secret routes first** — each secret route is another route plus a few extra steps, so a failed attempt still earns that other route's record. When nobody has chosen, the suggestion tries the secret first.

## Eureka

An aggro ESP for Anemos, Pagos, Pyros and Hydatos, under DUNGEON → Eureka, shown only while you're there:

- **How each mob notices you** — a cone for sight (pink for "true sight"), a ring with a filled core for sound, a violet ring for magic (sprites — don't cast near them), a dark red ring for low HP (the Ashkin undead that come out at night), and a grey ring for a mob nobody has documented. Unknown is never guessed: a mob with no aggro on record says so, and a type that comes from a family rule rather than a per-mob source carries a **?**.
- **Mobs that won't come for you are faded** — in Eureka a mob two or more elemental levels below you leaves you alone unless you hit it. Charon reads your elemental level from the game and fades those mobs, labelled *ignores you*.
- **What a kill is worth** — each label says what a mob pays at your elemental level: bright green for peak EXP (6–8 levels above you), green for EXP that keeps a chain going (your level up to 5 above), white for low EXP (below you, no chain) and grey for none (more than 8 levels apart).
- **Lines to live NMs** — whenever a notorious monster, bunny FATE or Ovni is up anywhere in the zone, a line runs from you to it, labelled with the boss, its level, progress and distance.
- **NM spawn conditions** — a mob whose kills spawn a notorious monster says which one, and whether the weather and time of day allow it now (amber *kill to spawn*) or how long until they do. The Eureka page lists every NM in a zone with its trigger mob, what it needs, and when that next comes round, alongside the current weather and day/night. The ~2-hour respawn after a kill can't be seen from the game, so that part is left to a respawn tracker. NM data from [EurekaHelper](https://github.com/snorux/EurekaHelper), Apache-2.0.
- **Elementals** — the friendly elemental that buffs damage and elemental EXP is highlighted, and the spots it can spawn on are drawn around you (from [EurekaHelper](https://github.com/snorux/EurekaHelper), Apache-2.0).
- **Bunny coffers** — while the coffer hunt is on, every possible coffer spot nearby is drawn, with a line to the nearest; the coffers themselves are labelled gold, silver or bronze (spots from [Eureka Linker](https://github.com/Infiziert90/EurekaTrackerAutoPopper), MIT).
- **Honest coverage** — the aggro facts come from public sources (a community Eureka bestiary, the Console Games Wiki and guides). Pyros is covered almost mob by mob and Hydatos partly; most of Anemos and Pagos has never been documented anywhere, so expect grey rings there. Eureka's real aggro distances aren't published either, so rings are drawn at hitbox + 10 yalms.

## Spawn Tracker

A name watchlist under FEATURES → Spawns: add a mob by typing part of its name, or click it from a list of what's nearby, and a small log window records each one as it turns up — time and distance, newest first — popping itself open on a sighting.

- Matching ignores case and works on part of a name.
- Each mob is logged once per zone visit. A client can't tell a fresh spawn from a mob that just came into view, so the log honestly answers "is it up, and when did it appear" rather than pretending to know the difference.
- Read-only: it never targets or attacks anything.

## Movement

Every Charon movement — fleet follow, walking to a mount before boarding, the trip to a gil vendor — runs through one navigation client, so a single dropdown in **General → Movement** switches all of it at once:

- **vnavmesh** (default) or **[Ariadne](https://github.com/ofnature/Ariadne)**, applied instantly, no reload.
- Either way it fails open: with the chosen provider missing or not ready, movement features degrade exactly as they always have (boarding just needs the toons already stood near the mount) rather than erroring.

## Daedalus Integration

When [Daedalus](https://github.com/ofnature/Daedalus) is loaded, Charon consumes its LAN party roster + vitals over IPC and its LAN relay for cross-machine coordination — reconnects survive plugin reloads, and everything degrades gracefully to the manual whitelist when Daedalus is absent.

Bonus for screenshots: a **Scramble** toggle swaps every character name for a session-stable underworld alias (Styx, Acheron, Lethe…) — cosmetic and draw-time only.

## Installation

Add the repo URL to Dalamud (Settings → Experimental → Custom Plugin Repositories):

```
https://raw.githubusercontent.com/ofnature/Daedalus/main/repo.json
```

Then install **Charon** from the plugin installer. `/charon` toggles the window — or `/cha` for short.

One URL, whole family: the same repository also serves [Daedalus](https://github.com/ofnature/Daedalus) and [SealBreaker](https://github.com/ofnature/SealBreaker).

## Building

```
dotnet build Charon.sln -c Release
dotnet test Charon.Tests
```

Targets `Dalamud.NET.Sdk/15.0.0`; the test suite covers the seat state machine, deterministic seat picking, relay seat commands, whitelist matching, heal-watch triage, mass-invite eligibility, FC chest planning, follow gating, and IPC fallback.

*Window images above are stylized mockups of the in-game UI (names scrambled).*
