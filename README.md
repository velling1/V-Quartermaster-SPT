# V's Quartermaster

**Version 0.4.4 · SPT 5.0.1**

A standalone, offline-only supply terminal for your local SPT PMC. Browse the item catalogue, filter by detailed categories, and deliver items or currency without leaving the main menu.

<img width="721" height="959" alt="2" src="https://github.com/user-attachments/assets/97e12876-17d0-4a47-8aec-17b1a06b2b86" />
<img width="718" height="697" alt="3" src="https://github.com/user-attachments/assets/55bf7155-857c-44cd-a9ab-7bf9536bf6be" />

## Features
- Moveable, resizable graphite-and-crimson window (F8 by default).
- Searchable item catalogue with nested categories, native item thumbnails and assembled presets.
- Experimental drag-and-drop or automatic placement in the main stash.
- Messenger delivery as a fallback.
- RUB, USD, EUR and TarCoin support, with optional found-in-raid status for items.
- Local loopback sessions only; the mod is disabled during raids and is not intended for live EFT. No external network connections or telemetry.

## What's new in 0.4.4
- Fixed saved builds by capturing precise numbered slot IDs instead of generic slot names.
- Recovers older favorites when the original slot can be identified; re-favorite the original item if a position is ambiguous.
- Both stash and Messenger delivery use the corrected materializer.
- Replace both DLLs together.

## Previous features (0.4.2)
- Rounded sidebar interface, persistent Favorites, delivery cart, saved loadouts and configurable menu shortcut.
- Character progression tools and hideout/menu access improvements.
- Drag stash items into Favorites; scoped native drag cancellation addresses the stuck-item bug.
- Save weapon attachments and armor plate configurations as separate assembled build favorites.
- Queue missing attachments from the weapon build editor.
- Requires both updated DLLs. Re-favorite existing custom builds to capture their attachments.

## Installation and use
Requires SPT 5.0.1 (EFT client 1.3.5.1.48982, BepInEx 6 / IL2CPP).
Back up your SPT profile first. Install both Quartermaster DLLs from the matching release into the corresponding plugin and server mod directories. Open Character > Gear and press F8. Download the matching installer from [Releases](../../releases).

See [the full release documentation](README.txt) for exact installation paths, controls, troubleshooting, limitations and uninstall instructions.

## Building the source
See [BUILD.md](BUILD.md) for .NET 10 build instructions, dependencies and the automated test suite. This repository includes original client and server code, shared code and tests, but no game files or third-party binaries.

## Test status
The client and server were compiled against SPT 5.0.1; the automated harness covers 138 checks. Direct stash placement remains experimental, and native UI, icon loading, drag/drop and game-side inventory synchronization require in-game validation. Back up profiles and test on a disposable profile.

## License
[MIT](LICENSE.txt). V's Quartermaster is an independent fan-made mod for SPT, not affiliated with Battlestate Games.
