## What to test

- With fresh settings, double-click the tray icon and check that only the main window opens. Select **Open Game Shortcuts** in Settings and confirm the tray icon still opens Game Shortcuts.
- Install and launch DisplayMagician. When testing an upgrade, start with a copy of your v2 data. Create new display profiles in v3 and check your shortcut assignments.
- Save and switch between two display and audio profiles. Try a temporary game shortcut and check that your starting layout and audio come back when the game exits.
- With a saved audio profile matching your Windows settings, open Audio Profiles and check that the matching profile is selected. In the shortcut editor, uncheck 'Don't change audio settings' and check for the same selection. Change Windows audio settings so no saved profile matches, then repeat both checks and verify that neither list selects a profile. Reopen an existing shortcut with an assigned audio profile and confirm its saved choice is preserved.
- Start creating an audio profile from both Audio Profiles and the shortcut editor. In each, check that the editable name starts as 'Current Audio Profile' and that an existing profile with that name cannot be overwritten.
- In both audio profile lists, check that only the profile matching Windows audio settings shows ' (In Use)', even when another profile is selected. Apply another profile or change Windows audio settings and return to the window. Check that the label moves or clears without changing the selection or the saved name.
- Open a game shortcut, close the Game Shortcuts window, and reopen it in the same session. Check that all game thumbnails are still visible and **Swap** still offers the game's artwork. After changing a game's icon, use **Refresh Games List** and check that its thumbnail updates.
- Test repair and uninstall on a spare Windows installation. Check that uninstall keeps your data unless you ask Windows Installer to remove it.
- Open Messages with several unread entries. Check that dates run newest first and the first displayed message is marked read. Press Up and Down repeatedly: the list should keep focus, and each newly opened unread message should be marked read. Use **Mark Unread** and confirm the selected message stays unread until you reopen it.

When reporting an issue, include the installer version, Windows build, GPU and driver, your display and audio setup, and the steps to reproduce it. Attach a DisplayMagician support bundle if you can share it.
