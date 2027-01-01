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
