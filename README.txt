V'S QUARTERMASTER 0.4.4 — SPT 5.0.1
================================
Targets SPT 5.0.1, EFT client 1.3.5.1.48982, BepInEx 6 / IL2CPP.
Rounded graphite-and-crimson edition with sidebar navigation. A private, offline-only supply terminal for your local SPT PMC.
Does not work in live EFT and is intentionally disabled during raids.

INSTALL / UPGRADE
-----------------
1. Close the SPT game, launcher and server.
2. BACK UP D:\Games\SPT\SPT_Runtime\user\profiles.
   Try direct drops on a disposable test profile first.
3. Extract the mod ZIP into D:\Games\SPT (the directory containing
   EscapeFromTarkov.exe, BepInEx and SPT_Runtime).
   Merge the folders and overwrite ONLY the two Quartermaster DLLs:
   BepInEx\plugins\Quartermaster\Quartermaster.Client.dll
   SPT_Runtime\user\mods\Quartermaster\Quartermaster.Server.dll
   Both are version 0.4.4 in this full release. Do not copy any dependencies or SPT core files.
4. Start the server and verify it lists Quartermaster 0.4.4 (author: velling).
5. Launch your offline PMC and press F8 in the main menu, Gear, traders
   or hideout. F8 or X closes the window. The hideout has its own game
   lifecycle and is no longer treated as an active raid.
   Screen transitions reset transient UI and pointer resources while
   preserving pending delivery receipts. If opening fails, check
   BepInEx/LogOutput.log for "Quartermaster key ignored" or UI errors.
   In the hideout, the cursor is released while the window is open.
   Direct placement is restricted to the active main Gear stash.
   Use Messenger or Add TarCoins from traders and the hideout.

CONTROLS
--------
Move: hold the title bar and drag.
Resize: drag the bottom-right corner; the window scales proportionally.
The window's position and size are saved in the BepInEx plugin config.
Search and use the category picker to find items. Scroll the catalogue with
the mouse wheel, or browse with arrow buttons. Star a card to save it to
Favorites, or drag a catalogue card onto the Favorites sidebar tab. You can
also drag a real item from the main Gear stash (including stash containers)
onto the Favorites sidebar tab or the open Favorites grid. Release to save
its catalogue template for ordinary items. For items with attachment slots,
including weapons, helmets and plate carriers, the mod saves the exact slot
tree (including nested attachments and plates) as a separate Build favorite.
Different layouts of the same item are saved separately. The original item
stays in place. The native drop explicitly invokes drag cancellation and
checks the source view for a stale drag state after normal cleanup.
Saved builds can be delivered assembled through the cart, Messenger,
auto-place or direct stash drop (up to 20 copies per request). Saved builds
retain attachment templates, not wear, loaded ammunition, loose items in
containers, or settings such as sight zero. Previously saved base-template
favorites cannot recover attachments retroactively; drag the original again.
Repeat drops do not remove favorites. Version 0.4.3 fixes a false rejection
of saved mounts and other attachments. Alongside normal slot filters, the
server recognizes exact parent/slot/part relationships in your existing
PMC inventory, saved native builds and stock presets. Slot names are
matched without case sensitivity and emitted in their canonical form.
A removed template or slot, or an incompatible part with no evidence of
compatibility, is still rejected rather than silently replaced or omitted.
Version 0.4.4 fixes the original slot capture bug: the game exposes a
generic slot Name (e.g. mod_mount) and a precise container ID
(e.g. mod_mount_001). New favorites record the precise ID so multiple
mounts can coexist and exact positions are preserved. For older favorites,
the server uses existing inventory, native builds, presets or unique
template compatibility to recover numbered positions. If multiple positions
are equally plausible, re-drag the ORIGINAL weapon or equipment item from
your stash into Favorites; the old favorite may be removed manually after
verifying the new entry. Old favorites are not automatically deleted.
Both Messenger and direct stash delivery use the corrected materializer.
Right-click a card to inspect catalogue metadata and item size.
Unlabeled flare-only categories are named Signal Flares.
Selection-box compatibility: the mod optionally patches the start-of-selection
hit test of MultiSelect and UI Fixes so a click inside Quartermaster does not
begin a stash selection rectangle. Normal clicks outside remain unchanged.
If the box still appears, look for "Quartermaster selection-box compatibility"
in BepInEx/LogOutput.log and send the relevant log lines.
Select Gear, Weapons, Attachments or another root to show its actual handbook
subcategories. Click a group with an arrow to drill further down; use the
back arrow to return. 'All [category]' includes every descendant. Counts are
for each category before text search; unlisted items are under Unclassified.
Select a card, set its quantity at the bottom, and optionally set Found in raid.
Drag the card onto an EMPTY cell of the visible main stash (not a container
or equipment slot). Hold the mouse button down; press R to toggle rotation.
The first stack uses the selected cell; further stacks are auto-placed.
Auto-place skips choosing a cell and finds open space.
Both stash operations are experimental, limited to 20 stacks per request.
The game now loads icons through its native ItemViewFactory API. Requests
are throttled and a loading state is displayed while each sprite renders.
v0.2.0 could accidentally produce tiny thumbnail textures. v0.3.0 detects
undersized cached thumbnails and requests native regeneration when encountered
in the catalogue or by a native inventory card. It never deletes icon caches.
If an existing stash item still looks blank, reopen Gear after waiting.
If it persists, send BepInEx/LogOutput.log; don't delete your stash or profile.
The server uses real assembled default presets and checks actual dimensions.
If the native inventory updater isn't detected, try moving an existing item
or reopening Gear. If that still fails, use Send to Messenger instead.

WEAPON BUILD EDITOR
-------------------
Open the game's Edit Build screen, complete your desired weapon build,
then open Quartermaster (F8 by default). Click Queue missing build parts.
Quartermaster reads the game's native missing-build-items list and queues
only attachment templates, accounting for already installed mods and
quantities already in the cart. Unavailable templates are reported; the
weapon body itself is not added. The button does not buy, assemble or deliver
anything automatically. Review the cart and use its normal delivery button.

CART, LOADOUTS AND SETTINGS
---------------------------
Use + Add to cart on the selected item. Deliver all sends one line at a time
via Messenger. It stops on an uncertain or rejected receipt; do not resend
until you have verified Messenger. Closing the menu stops the queue after
the current request. TarCoins use the dedicated balance button instead.
Save a named cart as a loadout, then load it into the cart later. A loadout is
a repeatable item list, not an automatically equipped or assembled kit.
Favorites and named loadouts persist in the existing BepInEx config. History
shows successful deliveries for the current client session.
Settings lets you select the menu key, adjust background opacity and resize
the window. Escape cancels key capture.

CHARACTER PROGRESSION
---------------------
Open Character, then Skills, Traders or Hideout. The server provides the XP
thresholds and skill data for this profile. Set XP directly or enter a target
level and choose Set level from XP table. Click a skill's progress bar or use
the +/- or 51 buttons; Max all sets existing skills to Elite.
Trader loyalty and standing can be edited; SPT may adjust requirements.
Hideout upgrades are upgrade-only; SPT performs normal upgrade completion.
Apply changes, then Confirm & save. The server validates edits, checks for
changes since the snapshot and copies the current profile into:
  SPT_Runtime\user\quartermaster-backups
before using SPT's ProfileEditorService to save and notify the running client.
If backup creation fails, the edit is cancelled. Close/reopen Character or
restart the game if the vanilla screen does not update. Do not retry an
unconfirmed save until restarting and checking the profile. Test with a
disposable profile and make your own backup before the first use.
To restore a backup manually: close game, launcher and server; copy the
backup back to user/profiles using its original profile ID only (the 24 hex
characters before the first hyphen), overwriting that profile's .json.
This version does not contain a quest editor, weapon mastery editor or
automatic equipment/loadout placement.

CURRENCY
--------
Choose RUB, USD, EUR or TC. The amount presets SET the quantity.
RUB/USD/EUR can be placed in stash or sent through Messenger.
TarCoins are an account balance; Add TarCoins credits that balance.
If the vanilla currency display does not update immediately, reopen the
relevant menu or restart the game. The mod shows the server's returned balance.

FALLBACK
--------
Send to Messenger uses the ordinary system-message delivery path and is
available for items or currency other than TC. Collect in Messenger > System.
If no free cells fit, the whole direct order is rejected; no partial placement.
If a stash delivery returns a restart warning, it may already be saved.
DO NOT repeat the delivery or move inventory items. Restart the game first
and verify the stash. If a receipt is lost, retry the same order button
checks/reuses its ID, rather than creating a second order.
Server-side saving and local inventory updates can be tested only in SPT.

PROTECTION
----------
Local loopback session only. No live EFT, no raid use.
Network: the client talks only to your local SPT server using the active
SPT session. Catalogue and delivery requests include item template, quantity,
optional found-in-raid flag and target stash coordinates; responses include
the profile name, local balance and inventory updates. No external servers,
analytics or telemetry are used by this mod.
No direct JSON profile edits; the server uses SPT's profile save service.
Progression backups are local copies of the saved profile; never share them.
The server validates coordinates and stack limits, and deduplicates
transport retries within the running server (old requests after restart
are refused). Messenger max 500 stacks, TarCoins max 1,000,000 per request.

UNINSTALL
---------
Close the game, launcher and server. Remove ONLY:
  BepInEx\plugins\Quartermaster
  SPT_Runtime\user\mods\Quartermaster
Optional: BepInEx\config\com.mikkel.quartermaster.cfg.
For pre-0.3.3 upgrades, the previous com.mikkel.quartermaster.client.cfg
may also remain. To preserve old menu settings, with SPT closed and before
first launching 0.3.3 or later, rename the old file to com.mikkel.quartermaster.cfg
if the new file does not exist.
Items/currency and progression already changed remain unless you restore a
profile backup. Optional: keep or remove SPT_Runtime\user\quartermaster-backups
after you no longer need the backups.

TEST STATUS
-----------
Client and server built against SPT 5.0.1 public modding packages.
138 automated checks cover the real SPT delivery router with a simulated
backend, stash placement, category hierarchy and flare naming, validation,
retries, scene classification, character protocol, remote-route rejection,
favorite drop geometry, build-cart quantity planning, saved assembly trees,
slot uniqueness, quantity limits and request idempotency. The new
materializer checks exercise real SPT item models and the actual Upd
generator, including nested mounts, existing inventory evidence, malformed
layouts, plate filters, unique IDs and empty fire-mode configuration.
Additional regressions cover exact numbered container IDs, multiple mounts,
safe legacy migration, ambiguous positions and the reported MPX mount pair
using synthetic slots and the reported IDs.
No live game installation was available here. Native Unity drag/drop,
icons, overlay input handling and game-side inventory synchronization
still need an in-game test. Progression save/notification and MultiSelect /
UI Fixes compatibility, native stash favorites and the build editor's
missing-parts import also require real in-game validation. Direct stash
placement remains experimental.

If launch or drop fails:
  Server: SPT_Runtime\user\logs\spt\spt*.log
  Game / menu: BepInEx\LogOutput.log
  Search logs for Quartermaster. If necessary remove both mod directories.
  Do not remove any SPTushonka core files.
