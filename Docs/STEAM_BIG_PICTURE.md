# Steam Big Picture shortcuts in DisplayMagician v3

**Status** · Unreleased. [Issue #417](https://github.com/terrymacdonald/DisplayMagician/issues/417)

## User requirements

1. Show **Steam Big Picture** under **Steam** in the existing game picker whenever DisplayMagician detects an installed Steam client. The entry is available with zero installed games and when the Steam game scan fails.
2. The user creates a regular Game Shortcut and selects **Steam Big Picture**. They choose a display profile, optional audio profile, and the existing rollback setting. They can save, edit, and run the shortcut through the usual entry points, including the tray, desktop, and hotkeys.
3. Running the shortcut applies the selected profiles before opening Big Picture. The user launches and switches games from Steam. DisplayMagician keeps the chosen setup active between games while Big Picture is open.
4. With rollback enabled, exiting Big Picture restores the display and audio settings captured before the shortcut. Big Picture exit ends the shortcut even if a game is still running. Steam itself stays open.

## Design

- Register Big Picture in `SteamLibrary` as a built-in `Game` entry with a stable DisplayMagician ID. Resolve it through the same Steam game lookup used to save, edit, and run existing Game Shortcuts. Keep the entry independent of Steam app manifests and the app-info cache.
- Use the existing game picker and shortcut editor. Big Picture's provider owns its availability, launch, and running-state checks. The shortcut runner owns profile changes and rollback.
- Dispatch `steam://open/bigpicture` through the existing launch helper. The visible Steam-owned Big Picture window confirms readiness. Read the window title from Steam's installed language files and verify the owning executable. [Big Picture prototype](https://github.com/giacogiac/DisplayMagician/commit/107642b4b9904a16a3fe239fa9e2ed39ac3dc7bd)
- Track the Big Picture window while it is hidden and allow it time to reappear after a Steam UI restart. Roll back after confirming Big Picture has exited. On launch failure or timeout, report the outcome and restore any profile changes applied by that attempt.

## First-version scope

One DisplayMagician shortcut owns the session. Launching a second DisplayMagician shortcut during that session is out of scope. Steam game launches from Big Picture are part of the normal flow.

Automatic profile switching when Big Picture is opened from Steam or a controller is follow-up work. Additional launcher modes, including Xbox Mode, need their own launch and lifecycle verification before being added to the game picker. [Automatic detection issue #423](https://github.com/terrymacdonald/DisplayMagician/issues/423)

## Acceptance checks

- Select, save, and reopen a Steam Big Picture shortcut with Steam installed and with zero games or an unreadable game cache. Check that ordinary Steam game entries and shortcuts still work.
- Launch the shortcut with Steam closed, with the Steam desktop client open, and with Big Picture already open. Confirm the selected display and optional audio profiles are applied and that the shortcut tracks the Big Picture session.
- Launch and exit games through Steam while Big Picture remains open. Check that the selected profiles stay active between games and during a temporary window disappearance.
- Exit Big Picture with a game still running. Check that rollback restores the prior settings once while Steam and the game stay open. Check that disabling rollback keeps the selected profiles after exit.
- Simulate a launch failure or startup timeout. Check that DisplayMagician reports it and restores any setup changes from the failed attempt.
