# Changelog

## [1.7.1] - Keep Your Gates To Yourselves (2026-12-10)

*Only the server needs this version. Players on 1.7.0 and 1.7.1 can join a 1.7.1 server, and a 1.7.1 player can join a 1.7.0 one. On a server with a mod pack or a mod whitelist, players should stay on the version it names.*

- **New server setting `HidePublicPortalsFromOthers` (section 2 - Limits, off by default, not sent to players).** When on, every portal that is Public is shown to players as private: it is not on their map and not in their destination list, except for the player who built it, the builder's Smoothbrain Guilds guild and admins. Portals built by admins, and ones with no builder on record, stay public as shared hubs. Nothing is written to any portal, so switching it off brings every portal back at the next index refresh.
- A builder the server has not seen connect since this build counts as an ordinary player until they log in once, so their portals are owner-only for others in the meantime (or their guild's, when exactly one guild member has their character name). The server now keeps each player's platform id beside the name register, in `playerhosts.json`.
- Standing at a portal you have found still lets you leave by it; this setting only hides portals from the lists.

## [1.7.0] - Who May Pass, In Your Language (2026-12-04)

*⚠️ **Floor raised: `MinimumRequiredVersion` is now 1.7.0.** The server and every player must update together. Portal access profiles travel in the server's portal index, and a 1.6.6 player cannot read them: they would see, mark and open every restricted portal. The server's messages still go out in English, and a 1.7.0 player sees them in their own language.*

### 🔐 Who may use a portal
- **Every portal now has an access profile**, set by its owner in the configuration window's new **Access** button: **Public** (the default, as before), **Owner only**, **Guild** or **Admins only**.
- **A portal you may not use does not exist for you as a destination.** It is not in your destination list or favorites strip, it has no marker on your map, and clicking where it stands on the map does nothing.
- **Nor can you leave by it.** Walking up to it opens no window. The centre of the screen says *This portal is restricted: Owner only.* (or the profile in question).
- **Guild** is the owner's guild in Smoothbrain's **Guilds** mod. It is offered in the configuration window while you are in a guild, and stores that guild. Membership is read live from Guilds, so joining or leaving the guild changes what you can use. Without Guilds installed nobody is in a guild, so a Guild portal acts as Owner only.
- **Admins only** means the server's admins (the adminlist, or the host).
- **The owner may always use their own portal**, and so may admins while `AdminBypass` is on, as with PIN locks. A PIN still applies on top of the profile.
- The destination window's details now show each portal's access profile.
- Like the PIN, the profile is enforced by each player's own TortalPortal. Corpse gates and concealed gates keep their own rules and have no profile.

### 🗺️ Eight new map icons
- **Places to mark your gates with**, in the same white map-pin style as the first eight: `home_longhouse`, `farm_wheat`, `mine_pickaxe`, `forge_anvil`, `dock_boat`, `trader_pouch`, `dungeon_crypt` and `boss_altar`. Pick them from the configuration window's **Map icon** grid.
- They ship in `plugins/TortalPortalPins` like the others, so a server never sends them to players.

### 🪟 Windows you can move
- **Every TortalPortal window is a real window now** (the destination list and its favorites strip, the PIN window, the configuration window): drag it by any empty part of the frame and it stays where you put it, saved once when you let go, in six new local settings under `7 - Windows` (`-1` = the default spot). A spot saved on a bigger screen is pulled back onto this one.
- **Never taller than the screen.** On a short screen the window's contents scroll instead of running off the bottom.
- **A Close button at the bottom of the destination window**, and a footer on every window saying how to close and move it. **Esc closes** whichever window is open (the PIN window and the full-size picture go back to the list, the configuration window cancels), and Esc no longer opens the pause menu on the same press.
- **Hover hints**: the buttons, the list rows, the heart and the icons now explain themselves in a small note at the cursor. What the destination window's footer used to say lives there now.
- **One window at a time**, and any window closes the moment the inventory or the pause menu opens, when its portal is destroyed, or when you die. While the configuration window, the PIN window or the full-size picture is open you stand still and the mouse wheel does not zoom the camera.
- The destination window still opens as you walk up and closes as you walk away, beside the map, as before.
- The windows now draw with the studio's shared gilt frame (the same as Njord, Fatty and Let It Grow); your `UIGoldColour`, `UITextScale` and `UIFontSizeDelta` still apply.

### 🌍 Your language
- **TortalPortal speaks your game language**: English, German, French, Spanish, Portuguese (Brazil), Russian, Polish, Chinese (Simplified), Korean and Japanese. The windows, messages, gate hover texts and the server's corpse-run and found-gate messages follow the language set in Valheim's own settings; biome names use the game's own words.
- **The nine translations are machine translations** and have not yet been checked by a native speaker. Corrections are welcome.
- **Fix a word, or add your language**: put a JSON file in `BepInEx/config/TortalPortal/Translations/<Language>/` (for example `German/fix.json` with `{ "tortal_ui_close": "Schließen" }`). `TEMPLATE-English.json` beside that folder lists every key in English. A broken file is skipped with a warning.
- Portal names, owners and the setting names in the config file stay as they are.

## [1.6.6] - 2026-11-27

*No floor change: `MinimumRequiredVersion` stays at **1.5.0**. The notice is shown by each player's own client; nothing on the wire changed.*

### 📢 The gate tells you why
- **Added:** walking up to a portal while carrying something that may not travel now shows a centre-screen notice naming the items (up to four, then "and N more"): *You can't teleport with: Copper Ore, Tin Ore. Store or drop them to use the portal.* Until now the destination window simply did not open, which read as a broken portal. Vanilla's own "can't teleport" message only fires from the walk-in trigger this mod's window replaces.
- The names follow the same rules as the gate: vanilla's metal and ore ban (and its hard block that no setting lifts), the portal's own allow-all flag, the `TeleportAll` world key, and the server's `FilterMode` whitelist and blacklist.
- Shown once per walk-up, cleared when you step away. Never at a concealed gate nobody has found, and on a corpse gate only to its owner at the bed end.

## [1.6.5] - 2026-11-27

*No floor change: `MinimumRequiredVersion` stays at **1.5.0**. The ward runs on each player's own client; a client below 1.6.5 simply gets no ward, and the new setting is one more synced float.*

### 🛡️ The grave ward
- **Added:** **`CorpseRunArrivalWardSeconds`** (synced, `6 - Corpse Run`, default **20**, 0 to 60): after a player steps through their own corpse gate, they cannot be hurt for that many seconds once they land at the grave. 0 turns it off.
- **Counts from landing, not from stepping in.** A corpse trip is a distant teleport and can sit in the loading screen for several seconds; vanilla already keeps a teleporting player safe, so the clock waits for the player to stand on the ground.
- **Refuses every hit**: blows, arrows, fall damage, burning, poison and drowning, and the stagger that comes with them. It is applied where vanilla applies damage to a player, on that player's own client.
- **Ends early on a swing**, so it covers picking up your gear and not a free round against what killed you. A banner announces it and a line says when it fades; a death or respawn never carries it over.

### 🩹 Fixed
- **A corpse gate reached within 2 s of respawning (or of any teleport) no longer goes dead.** The game refuses a teleport for 2 s after the last one, and the gate counted that refused trip as used, so it did nothing until you walked away and came back. It now tries again until the trip starts. Found by the new in-game test.
- Checked in a single-player Valheim 1.0.31 client run: die 250 m out, respawn, through the gate, ward up 20 s, a hit refused, still up at 18 s, gone at 21 s, hits land; a swing ends it; 0 turns it off.

## [1.6.4] - 2026-11-23

*No floor change: `MinimumRequiredVersion` stays at **1.5.0**. The server leaves skipped gates out of the destination index, so even a 1.6.2 client is never offered one, and nothing on the wire changed shape; the new setting is one more synced string. A client below 1.6.4 still takes a skipped gate over for itself when it walks up to one, which affects only that player.*

### 🌀 Portals from other mods are left alone
- **Added:** **`SkipPortalPrefabs`** (synced, `1 - General`, empty by default): a comma-separated list of portal prefab names TortalPortal leaves alone. Other mods add portals that work their own way (one-way gates, dungeon or instance portals, gates with their own menu), and they are still portal pieces to the game, so until now TortalPortal took every one of them over: its window opened on them, vanilla tag pairing was cut, and they turned up in everybody's destination list.
- **A listed gate is not ours at all.** Use, rename (the tag), the per-frame update and the teleport itself fall straight through to vanilla and to whatever the owning mod patches in. It is never in the destination index, on the map, in the portal export, in the health scan or counted against `MaxPortalsPerPlayer`, and placing one is never refused by the cap or photographed. It wears its own prefab's look (no runic gateway) and gets no damage immunity from `SelfHealingPortals`. Only the item filter still applies, and it already defers to a portal that allows all items.
- **Names are prefab names, not case-sensitive; `*` matches anything**, so `MWL_*` covers a whole family. A trailing `(Clone)` is ignored.
- **The gates this mod raises are never skipped**, whatever the list says: corpse and concealed gates carry their own marker, so skipping the prefab they are minted from cannot strand a corpse run.
- **Applies live.** Changing the list strips or restores the gateway and immunity on gates already standing, closes a window open on a gate that was just handed back, and logs the list this peer settled on. The destination list catches up at the next index refresh (`PortalIndexRefreshSeconds`).
- Checked on a Valheim 1.0.21 dedicated server against a 121-portal test world, five boots: empty list 121 portals indexed; `PORTAL_WOOD` 0 (case ignored); `portal_*` 0 (glob); `portal_stone, portal_blackmarble` 121 (nothing matched, nothing skipped); empty again 121. No errors in any run.

### 📦 Package
- **The package now ships `plugins/TortalPortal.pdb`**, matching the DLL, so an error in a player's log carries file and line numbers. Built deterministic and path-mapped with SourceLink off, so neither file records the builder's home folder.
- **The store README moves to schema v3.1**: rune-sealed banners, a HUD strip, one "new in" section, and a ledger of default dials read straight from the code, so the page cannot drift from the DLL. The full detail that used to live on the page is here in the changelog.

## [1.6.3] - 2026-11-12

- Store page rewritten to the new layout, and now the same on every store. The website link now goes to https://ravenirongames.com/.
- No change to the mod: `TortalPortal.dll` is the same file as in 1.6.2.

## [1.6.2] - 2026-11-01

*A rebuild for Valheim 1.0.21 (network version 41). No floor change: `MinimumRequiredVersion` stays at **1.5.0**, nothing on the wire and nothing written to the world.*

### 🔧 Rebuilt and checked against Valheim 1.0.21
- Rebuilt against Valheim 1.0.21 and re-verified: static reference check on both the client and the dedicated server, plus a headless 1.0.21 dedicated-server boot. Every game method this mod patches (the portal, minimap, teleport, spawn-system and peer-info paths among them) was read against the 1.0.21 changes and none needed a change.
- Website link moved to https://www.rossgilsonlabs.dev.
- The package now declares BepInExPack_Valheim 5.4.2360.

## [1.6.1]

*No floor change. `MinimumRequiredVersion` stays at **1.5.0** — this is a window that opened itself at the far end of a trip: entirely local, nothing on the wire and nothing written to the world. A 1.6.0 client behaves identically apart from being greeted by its own destination window on arrival.*

### 🪟 The destination window greeted you at the far end again
- **Fixed (#146, and this time at the cause):** **the menu came back the instant you arrived.** The same symptom 1.4.6 went after, and the thing keeping it alive was 1.4.6's own fix.
- **What 1.4.6 had right.** Arriving somewhere leaves you standing well inside the destination gate's range, so the gate being travelled to is noted down and holds its menu shut when it reports you in range. 1.4.6 widened that from one way of recognising the gate to three, and that part stands.
- **What it had wrong.** It also put all three behind a stopwatch started when you *left* — a few seconds, called generous, to cover the loading fade. It was not generous, it was unreachable. Vanilla will not end a **distant** teleport before **eight seconds** have gone by, and every trip this mod starts is a distant one; it then holds on until the destination area reports itself ready and solid ground is found under you, up to fifteen. So the note expired before you could possibly have landed — *every* time, on *every* route — the gate you stepped out of was never recognised as an arrival at all, and it did the only other thing it knows how to do.
- **Changed:** **the grace is measured from the landing now, not from the departure,** and on the clock the game already keeps for exactly this: vanilla zeroes a timer when a trip begins, pins it at zero for as long as the trip runs, and counts up from zero the moment it ends. That figure *is* "how long since this player landed", whatever the loading screen cost — so no world, however large or slow to stream in, can outlast the window again.
- **Changed:** **the note is no longer eaten by the first gate to read it.** It used to be cleared as soon as any one portal answered with it, which left it good for one gate and one instance of that gate: a second gate near enough to where you land opened its menu in the same frame, and a destination whose object was rebuilt by the zone still loading in behind you came back with nothing left holding it shut. It expires on its own clock instead, so every gate and every rebuild inside the window reads the same answer. The blanket "you cannot have walked anywhere yet" answer keeps a far shorter leash than the two that actually name the gate, so landing in a hub and stepping to the gate next door still opens that gate's window.
- **Changed:** **every trip is noticed now, whoever starts it.** The guard used to be told about a trip by the two routes that ask for one, so any *other* way of moving a player — a console teleport, another mod, whatever gets added here next — landed you unguarded. It watches the teleport itself now, and there is no route left that can forget to mention it.
- The debug log carries the figure each decision turned on, and says so outright when a note goes stale before the gate it names has had its say. That line is the fingerprint of this entire family of bug: if it ever comes back, the log names the cause instead of handing over another hunt.


## [1.6.0]

*Gates the world was seeded with that nobody has been told about. No floor change - `MinimumRequiredVersion` stays at **1.5.0**: concealed gates are withheld from the published index, so a 1.5.x client is never sent one and simply never has them as destinations, and the reveal rides a routed RPC an older client never registered, which the receiving peer drops as an unknown method. Nothing existing changed shape on the wire or in the world.*

### 🕯️ Concealed gates
- **Added:** **a second kind of seeded portal, one that has to be found.** `tortal_scatterconcealed [count] [radius]` raises real portals across the world that are deliberately kept **out of the published portal index** - so no client is sent their position, their name, or the fact that they exist. They are in nobody's destination list and on nobody's map. You find one by walking into it and pressing **E**, and at that point the server hands **that one gate to that one player**.
- **The secret is kept by the machine that owns it, not by the window that draws it.** The destination index is a single ServerSync value, one blob broadcast identically to every peer at login - there is no per-player variant of it. A concealed gate riding in that blob would land in every client's memory the moment they joined, and "concealed" would mean no more than *our own list declines to draw it*: one config edit, one rival mod or one teleport-to-coordinate away from nothing. So they are withheld from the blob entirely and each player's own finds are sent to them over their own routed RPC. The filter that does it is the same one that has always kept corpse gates out of the index, the map, the export and the portal cap - one place, four consequences.
- **A claim is checked against the world, not taken on trust.** The only thing a client sends is which gate it touched. The server reads everything else for itself: that the gate exists, that it is concealed, who the claimant actually is (`s_playerID` off their character ZDO, never the connection id), and that they are genuinely standing within 30 m of the gate they named. A claim it cannot resolve - a peer whose character has not arrived yet - is *unknown*, not *refused*, and can simply be made again.
- **Discovery is recorded on the gate itself**, as a list of player IDs in the world save. No side file, so it survives a client reinstall, cannot be edited by the player it is about, and is still true after a server rebuild. A client standing close enough to hold that ZDO can read the list off it, which costs nothing - they are at the gate, they have already found it - and says nothing whatsoever about any *other* concealed gate in the world.
- **Added:** **`EnableConcealedPortals`** (synced, default on - and dormant until somebody seeds a world). Switching it off leaves standing gates exactly where they are and stops them being discovered or handed out; it does not make them visible, and `tortal_concealedclear` is how you actually get rid of them.
- **Added:** **`ConcealedDiscoveryShared`** (synced, default off). Off, every player finds every gate for themselves. On, the first player to touch one reveals it for the whole server. Turning it on does not retroactively publish what individuals had already found on their own - it applies from the next discovery onwards.
- **Added:** **`tortal_concealedclear`** (removes every concealed gate, found or not, and pushes the emptied list so nobody keeps a destination that is no longer there) and **`tortal_concealed`** (how many are standing, how many are found, and by whom).
- The health scan reports a **`Concealed`** line with those counts, and holds these gates apart from every other check - a gate that records no builder, carries a name nobody is meant to read and is in no index by design would otherwise trip half the findings meant for public portals. The one check it keeps is **buried**, which matters more here than anywhere: the whole purpose of one of these is to be walked up to.

### 🌱 Seeded where a player can actually stand
- Spots are settled by the **corpse run's own placement scanner** rather than by the coordinate they were sampled at: clearance measured edge to edge from every tree, rock, building piece, portal and generated location, on dry, level, contiguous ground, at least 128 m from every portal already standing.
- Ground height comes from the **server-side terrain recipe** (`GroundProbe`, terraforming included) and **not** from `WorldGenerator.GetHeight`, which is what `tortal_scatter` uses. Bare `GetHeight` returns the un-blended single-biome height, and at a biome border that sits metres above or below the mesh a player actually walks on. Test litter nobody visits can afford that; a gate whose entire purpose is to be found cannot.
- Every seeded name is checked for **uniqueness against every portal already in the world**, because vanilla connects two portals whose tags match exactly - a seeded gate sharing a name with somebody's would quietly hook the two together.
- Seeded gates are **immune and cannot be hammered down**, and they carry the same refusal of a removal this mod did not ask for that corpse gates do. The removal locks are re-taken at every server start, so a gate seeded by a previous run is protected exactly like one seeded five minutes ago. A landmark the world was seeded with is not one gate's worth of wood to whoever finds it first.
- **They are deliberately NOT marked as `tortal_scatter` litter.** `tortal_scatterclear` sweeps everything carrying that marker and the health scan reports it as leftovers to tidy, so a seeded world feature wearing it would have been quietly deleted by the first admin who cleared up after a test.

### 🧭 Under the hood
- The three new commands are registered with **`isCheat: false`**, unlike `tortal_scatter`'s. `ConsoleCommand.IsValid` tests `IsCheatsEnabled()`, which returns `ZNet.IsServer()` - so a cheat command can never be run by an admin on a **dedicated** server, which is precisely where seeding a world matters. The gate that replaces it is the server's own `adminlist.txt`, checked server-side on the one RPC all three share. They also register from `ZNet.Start` as well as from `Terminal.InitTerminal`, because registration is only a write into a static dictionary and a headless host may never build a Terminal at all.
- Typed at a client, all three are **routed to the server and answer back into your console** - including the seeding summary, which arrives when the last gate is placed rather than leaving the admin with "seeding 25 gates" and no outcome. A console command runs on the machine it was typed into, and that machine has no world to seed.
- The destination list is now **two sources merged** - the server's index and this player's own finds - rebuilt only when one of them actually changes, because it is read once per frame per open window. The persistent map markers gained the same trigger, so a gate just discovered gets its marker immediately instead of waiting for the server's next index publish to happen to differ.
- Seeding spends a frame per gate: one placement search is a couple of thousand ground probes, and one gate's failure can no longer take the rest of the run down with it. The per-player push reads the standing gates **once** for the whole round rather than once per player, and records a send only after it has gone out - marked before, a send that threw would leave that peer flagged as told and the poll would skip them from then on, which is the one failure a poll exists to heal.
