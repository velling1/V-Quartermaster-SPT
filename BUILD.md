# Quartermaster source

This project contains original client and server plugins targeting SPT 5.0.1.
It does not include game files or any third-party binaries.

Install the .NET 10 SDK. From this directory:

    dotnet build Server/Quartermaster.Server.csproj -c Release
    dotnet build Client/Quartermaster.Client.csproj -c Release
    dotnet run --project Tests/Quartermaster.Tests.csproj -c Release

The package sources are pinned in NuGet.Config. SPTushonka stable 5.0.1 and
game library signatures 1.3.5.1-48982.8 are used as compile-time references.
BepInEx and Il2CppInterop assemblies are supplied by the actual game install.

For installation, copy only the two Quartermaster DLLs into the paths in
README.txt; do not copy any package dependencies, deps.json, or PDB files.

The test harness uses the actual SPT StaticRouter and JsonUtil with an
in-memory backend. It does not start Tarkov or modify a real profile.

References (API documentation and source, not packaged):
- https://wiki.sp-tushonka.com/modding/SPT_50_Modding
- https://github.com/SP-Tushonka/server-csharp/tree/e29211c
- https://github.com/SP-Tushonka/modules/tree/2c2ace6a058f7d462fd98c85e6add3750809cd94

The runtime server adapter delegates to the exposed ItemGiveService, which
handles assembled presets, stack splitting, mailbox notifications, TarCoin
credit and saving. The custom code handles UI and local authenticated routes,
not a new game implementation.

Version 0.2.0 adds a floating IMGUI catalogue, runtime icons, uGUI pointer
shield, and an experimental direct-stash path. The server plans placements
against InventoryHelper's stash map, saves generated item trees only after
the full order fits, and returns a delta. The client attempts to apply it
using the current PMC's native ProfileUpdatesHandler, validates the result
and requests a restart on uncertain synchronization. The game-side
interaction is not covered by the offline test harness.

Version 0.3.0 preserves each giveable item's real handbook ancestry. The
CategoryTree helper independently tests root counts, deep filters, malformed
hierarchy protection and search. Protocol revision 3 requires upgrading both
client and server. Preview loading uses ItemViewFactory.LoadItemIcon, not
raw inventory-cell sizes passed to ItemIconCreator. An optional native hook
observes tiny cached icons and queues one regeneration at a time; it does not
delete files or replace the game's cache implementation.

Version 0.3.1 changes the display name to V's Quartermaster and updates the
window styling to graphite and crimson. Plugin GUID, installation paths,
profile handling and protocol revision 3 are unchanged.

Version 0.3.2 (full release) includes client UI recovery after menu
transitions, actual raid-status detection, and the same revision 3 server
protocol. The server and client metadata now both report 0.3.2.

Version 0.3.3 aligns the BepInEx plugin GUID and server mod GUID to
com.mikkel.quartermaster for the Forge. The client metadata name is
velling-Quartermaster and the server metadata is Quartermaster by velling.
The in-game title remains V's Quartermaster. The protocol is unchanged.
The BepInEx config filename changes to com.mikkel.quartermaster.cfg;
see README.txt for optional migration of window/hotkey preferences.


Version 0.3.4 distinguishes HideoutGame/HideoutGameWorld from raid instances
using IL2CPP-aware casts. A confirmed menu screen can recover from a stale
running game reference if no live raid world remains. Battle UI remains
blocked. Transient GUI resources and pointer shields reset on screen change
without losing in-flight orders. Direct placement still requires the live
Gear stash and matching updater. Hideout cursor release is restored on close
when remaining on the same screen. Rounded panels, soft shadows and cached
nine-sliced control backgrounds replace the previous square UI.
Protocol revision 3 and both GUIDs are unchanged.


Version 0.4.0 uses protocol revision 4 (replace both DLLs). The sidebar
keeps the movable/scalable original catalogue while adding favorites,
scroll-by-row browsing, inspection, a sequential Messenger cart, saved
cart lists, session history and hotkey/window settings. Favorites and
lists are stored in BepInEx config. The optional SelectionStartPatch uses
SPT ModulePatch to intercept only the MultiSelect.SelectionBox.IsClickable
and UIFixes.DrawMultiSelect.IsBlocked/IsClickable start checks inside the
window. It has no hard dependency on either mod.
CharacterService uses the SPT 5.0.1 ProfileEditorService, validates a
single-use snapshot, creates a local backup before saving, and relies on
the built-in live profile change notifications. Character edits include
XP/level, PMC skills, trader loyalty/standing and upgrade-only hideout
levels. The test harness checks pure progression bounds, XP thresholds,
wire format and loopback enforcement; real in-game edits and
notifications have not been tested. Both modules target SPT 5.0.1 and
retain the previous GUID.


Version 0.4.1 adds drop-to-Favorites on the sidebar, including a hover
highlight, idempotent addition and persistent favorites. Hit testing uses the
same scaled, moved window geometry as the layout; the drop is handled before
native stash delivery. The protocol is unchanged (revision 4).


The native stash-to-Favorites path uses ItemView.OnBeginDrag and OnEndDrag
to identify the actual stash item, and a narrow ProcessItem prefix to
prevent the normal inventory transaction on the Favorites target while
preserving vanilla cleanup. The main stash ancestry is checked. The
weapon-build cart import uses EditBuildScreen.GetMissingBuildItems with
the selected weapon body's installed mods, excludes the body and
non-mod items, and subtracts already queued quantities. No game files
are shipped. Both features compile against the pinned references; real
in-game testing is still needed.

Version 0.4.2 bumps the protocol to revision 5 and requires both updated
DLLs. Native favorites explicitly call DragItemContext.DragCancelled when
suppressing ProcessItem and run a scoped post-EndDrag source-state cleanup
if needed. The saved assembly format is a bounded array of template IDs with
parent indexes and named slots; no original inventory identifiers are stored.
The server verifies slot filters, constructs independent trees with fresh IDs
and generated Upd, then sends via native mail or the existing atomic stash
placement. Client previews are reconstructed on detached items, never on
the actual stash item. Generic slot capture includes armor plates. Loose
container contents and loaded ammunition are not saved. Previous plain
favorites and cart/loadout entries remain compatible. The 99 automated
checks use a simulated backend for route behavior and validate saved
assembly structural invariants, not native Unity drag cleanup itself.


Version 0.4.3 retains protocol revision 5 and existing favorite data.
The shared server materializer resolves slot names case-insensitively,
accepts a compatible non-ammo part without treating the patron flag as a
blanket ban, tolerates null filter sets and recognizes exact relationships
in current PMC inventory, native saved builds and stock presets when
the declared slot filter does not include the part. Unknown slots and
unavailable/forbidden templates remain rejected. It emits canonical slot
names and fresh independent IDs. SPT 5.0.1's empty fire-mode list handling
is avoided with a detached template copy; no global database data is
modified. Both stash and mail use the same materializer. The new 20
regressions exercise actual item construction (including the SPT Upd
generator) rather than only testing the simulated routing backend.
The client preview performs a case-insensitive lookup. 119 automated
checks pass; in-game validation remains outstanding.


Version 0.4.4 fixes capture at its source: native Slot.ID (rather than
Slot.Name) is recorded, sorted and used for detached previews. The server
accepts legacy generic names only when the corresponding numbered slot is
uniquely recoverable. Exact compatible container IDs take precedence.
Current PMC inventory evidence outranks native saved builds and stock
presets. Equally supported positions are rejected with a re-save instruction
instead of silently choosing a mount. Existing configuration and protocol
revision 5 remain unchanged. The detached legacy preview only chooses
a numbered slot when native compatibility gives a unique match.
138 automated checks pass, including 19 new slot identity and migration
regressions. Both modules compile against SPT 5.0.1. A live game was not
available, so native Slot.ID capture still requires in-game verification.
