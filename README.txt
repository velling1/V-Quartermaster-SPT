V'S QUARTERMASTER 0.3.3 — SPT 5.0.1
================================
Targets SPT 5.0.1, EFT client 1.3.5.1.48982, BepInEx 6 / IL2CPP.
Graphite-and-crimson edition. A private, offline-only supply terminal for your local SPT PMC.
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
   Both are version 0.3.3 in this full release. Do not copy any dependencies or SPT core files.
4. Start the server and verify it lists Quartermaster 0.3.3 (author: velling).
5. Launch your offline PMC, open Character > Gear and press F8.
   F8 or X closes the window. The cursor state no longer gates opening.
   If a clinic/menu transition interrupts the UI, press F8 again to recover.
   If it remains unavailable, check BepInEx/LogOutput.log for Quartermaster.

CONTROLS
--------
Move: hold the title bar and drag.
Resize: drag the bottom-right corner; the window scales proportionally.
The window's position and size are saved in the BepInEx plugin config.
Search and use the category picker to find items. Browse with arrow buttons.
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
No direct JSON profile writes; the server uses SPT's profile save service.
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
first launching 0.3.3, rename the old file to com.mikkel.quartermaster.cfg
if the new file does not exist.
Items/currency already delivered remain unless you restore a profile backup.

TEST STATUS
-----------
Client and server built against SPT 5.0.1 public modding packages.
47 automated checks cover the real SPT router with a simulated delivery
backend, pure stash placement, category hierarchy, caps, retries, rotation and rejection logic.
No live game installation was available here. Native Unity drag/drop,
icons, overlay input handling and game-side inventory synchronization
still need an in-game test. Direct stash placement remains experimental.

If launch or drop fails:
  Server: SPT_Runtime\user\logs\spt\spt*.log
  Game / menu: BepInEx\LogOutput.log
  Search logs for Quartermaster. If necessary remove both mod directories.
  Do not remove any SPTushonka core files.
