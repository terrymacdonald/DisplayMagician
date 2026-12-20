# DisplayMagician desktop application

This project is the designer-backed WinForms desktop application. It provides the main window, system-tray experience, profile and shortcut editors, notifications, and support-ZIP export.

The desktop application is a client of `DisplayMagician.ControlService`; it must not directly perform Agent-owned display, audio, game, process, or authoritative per-user storage work. Shared transport types come from `DisplayMagician.Contracts`, while portable shortcut definitions come from `DisplayMagician.ConfigurationDefinitions`.

Messages and release notes render in a restricted WebView2 control. Images are retrieved as verified media from the User Agent through the Control Service. HTTPS links opened by the user go to the default browser.

The updater verifies the download checksum, Authenticode signature, expected publisher and installer version before asking Windows to launch it. Release builds supply the trusted publisher through SignPath configuration. The explicit `--test-update-feed` mode uses the test update feed and requires a configured test publisher.

While an eligible shortcut runs, Save Window Positions is available beside Cancel in the Shortcut Library, in its running notification, and in the system tray menu. The tray menu uses cached session state and refreshes it asynchronously so opening the menu does not wait for a service response. Saving replaces the shortcut's previous complete window snapshot after confirmation. A confirmed Clear Saved Window Positions action in the Shortcut Library context menu removes an existing snapshot. The desktop shows one short restoration summary with the count and program names; per-window details go to Agent logs. The Windows desktop background context menu remains unchanged.

The game shortcut editor accepts an actual `.exe` for Monitor different executable. Game launches and automatic game detection require this path when the game library cannot provide a usable executable path. Previously saved scripts or links remain in the shortcut data and show a validation warning until changed.

Select **Steam Big Picture** from the Steam game list to create a shortcut that applies its display and audio profiles before opening Big Picture. When DisplayMagician detects a configured game during that session, the game runs its full shortcut, including its Start and Stop Programs. Its display and audio changes are temporary for that game, even if its shortcut is set to Permanent. When the game exits, the Big Picture setup returns. If you close Big Picture while the game is running, the game keeps its settings until it exits, then the Big Picture shortcut finishes and restores any profiles you set to temporary.

Executable and unpackaged application shortcuts wait for whichever executable the user selected for monitoring. Selecting the launched executable ignores retained alternative-path text. Selecting an alternative waits for a new matching process, including broker launches, and then follows that selected process tree. Existing matching processes do not keep the shortcut running after its selected instance closes.

The desktop shortcut model and saved JSON use `MonitorLaunchedExecutable`. The desktop legacy configuration migration and the UserAgent shortcut migration preserve choices saved under older flag names. The shortcut editor lets you set a 0–999 second delay after each Start Program or Stop Program action. The delay applies when the action successfully starts or stops a program.

Shortcut editors work on a separate draft and close successfully only after the service accepts the save. A failed save keeps the editor open with its proposed changes and restores the library cache to its authoritative snapshot. Revision conflicts refresh the library and tell the user to retry. Creation, copying, and deletion propagate commit failures, and local icon/hotkey cleanup occurs only after a successful commit. Retrying an edit preserves window snapshots captured or cleared through their separate actions.

The pairing and server-settings forms show the local/routed-network workflow for the first REST release. Their Remote Network controls remain in the Designer and code but are hidden until user-enabled Internet access is supported.
Server Settings can also allow paired devices on Windows Public networks after administrator approval and a confirmation. This changes the Gateway firewall rule for Public networks; it does not configure router port forwarding.
Server Settings also has an administrator-confirmed TLS key replacement action for identity recovery. The Gateway restarts and all paired devices must pair again after its TLS pin changes.

## Development

Build the project from the repository root:

```powershell
dotnet build .\DisplayMagician\DisplayMagician.csproj
```

The desktop project has no build-time COM references; its shell shortcut calls use Windows COM at runtime.

Run the project from Visual Studio in an interactive Windows session. The forms are designer-backed: change static layout in `UIForms\*.Designer.cs` and behaviour in the matching form file.

The Display Profile and Game Shortcut forms request a detailed layout image for the selected profile; ordinary profile lists use compact thumbnails. The detailed image includes saved per-monitor wallpapers when the profile applies them. Profile desktop shortcut icons use the multi-size `.ico` rendered by UserAgent (with a compact-thumbnail fallback for older Agents); game desktop shortcuts use the saved game-and-layout composite. These `.ico` files are kept under the current user's LocalAppData `DisplayMagician\Icons` folder so Explorer can read them after restarts and upgrades.

For a complete installable build, use `build_displaymagician.ps1` from the repository root rather than treating this project output as an installer.

## Related components

- `DisplayMagician.ControlService` routes desktop requests and owns machine-wide coordination.
- `DisplayMagician.UserAgent` executes interactive-session display, audio, and shortcut work.
- `DisplayMagicianConsole` offers the same local service through a command-line interface.

See the [repository README](../README.md) for product usage and the [control-service plan](../DISPLAYMAGICIAN_V4_CONTROL_SERVICE_PLAN.md) for the component architecture.
