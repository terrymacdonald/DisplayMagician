# DMv3.0.0.450 fixes to bring into DMv4

Reviewed 28 December 2026. The local v3 release branch and tag point to `44f52f21`. Compared with v4 `develop` at `ab8900df` from common ancestor `546d7827` (25 September). The range contains 133 non-merge commits and two merges. The two additional commits on local `origin/develop` only bring in WebView2. This is a source review. No installed upgrade, hardware or launcher tests were run.

Use the hashes as references for individual changes. For each group, compare the **final tagged implementation** with v4. Several intermediate commits were revised before release. Run `git show <hash>` for a patch or `git log --no-merges --oneline ab8900df..v3.0.0.450` for the full list.

## First pass

| Order | DMv3 commits | What to carry over and why | Acceptance check |
|---|---|---|---|
| 1 | `da796d59` `b79d8061` `c45a9c71` `63618af5` | **Upgrade compatibility.** V3 saves display profile format 5. V4 UserAgent currently writes 4. ControlService copies profiles and rewrites wallpaper paths. Check field preservation before deciding whether v4 needs a schema change. Keep missing profile references distinguishable from an explicit skip. | Import a copy of a .450 installation, edit one profile, save and reload. Compare IDs, display settings, wallpaper, shortcut references and untouched fields. Repeat with non-ASCII paths and verify backups. Do not copy v3's profile retirement or assignment resets. |
| 2 | `84000bb5` `f2290c12` `20b1fd87` `15baa72c` `87bdfec0` | **Clone detection and profile equality.** Bring over the v3 ProfileEqualityTests first. Group mirrors across adapters, verify cloned layouts after apply, and keep equality and hashing consistent across reboot. Normalize absent versus zero-filled NVIDIA board numbers. Compare NvLink Version and LinkMask while ignoring live LinkInfo. | Same layout after reboot or a telemetry change must match. Different board data, link mask or real display changes must still differ. Test single-GPU clones, cross-GPU clones and extended desktops. |
| 3 | `628ba3de` `06726565` `44f52f21` | **Shortcut import.** Normalize null program lists. For older data with commands embedded in executable fields, port the unambiguous path/argument split and migration notices. V3 .450 already writes shortcut format 5. V4's migration to 9 supplies monitoring, placement and delay defaults but lacks this split. | Test pre-.450 combined commands, already split .450 data, quoted paths with spaces, conflicting arguments, missing executables and a second import. Preserve ambiguous input and existing arguments. |
| 4 | `7529db6e` `dbf6f90f` `ec8b8fa7` | **No Game shortcuts.** Check validation of helper programs independently of the main executable. V4's editor still allows temporary settings and the runner derives restore flags from them. V3 forces permanent display and audio changes for No Game. This is a behaviour decision for existing shortcuts. | Test an old Temporary shortcut, switching launch categories, and execution from both GUI and console. Confirm the desired permanence policy before implementing it. |
| 5 | `4a14ae9f` `aaa46371` | **Epic and Steam discovery.** Epic needs the installation journal, including updates and deletions, alongside legacy manifests. Steam needs structured manifest parsing, installed-state checks, library path handling and executable fallback. | Check Epic journal-only, old and malformed installs. Test Steam with multiple libraries, incomplete downloads, missing app metadata and a valid game alongside a broken manifest. |
| 6 | `01d10d76` with selected parts of `aaba5348` `ca372044` | **Audio failure recovery.** Audit v4's existing AudioEndpointRollback against v3's capture-before-write, exact endpoint visibility restoration and default device routing on partial failure. Port uncovered cases only. | Force failure after changing one endpoint and verify original playback, recording, visibility, routing and effects. Check the reported outcome if restoration also fails. |

### Evidence in v4

- [Display profile writer](../DisplayMagician.UserAgent/Runtime/Display/ProfileRepository.cs) lines 87 and 1255 and [migration](../DisplayMagician.ControlService/UserDataMigrationRunner.cs) lines 110–115 show why a round-trip test comes first. Different version numbers alone do not establish data loss.
- [Windows capture](../DisplayMagician.UserAgent/Runtime/Display/Windows/WinLibrary.cs) lines 912–921 marks clones when another path uses the same GDI source. [NVIDIA comparison](../DisplayMagician.UserAgent/Runtime/Display/NVIDIA/NVIDIALibrary.cs) lines 801–853 compares entire NvLinkStatus and BoardInfo values.
- [ShortcutStore](../DisplayMagician.UserAgent/ShortcutStore.cs) lines 203–235, [ShortcutItem](../DisplayMagician/ShortcutItem.cs) lines 738–748 and 1014, [ShortcutForm](../DisplayMagician/UIForms/ShortcutForm.cs) line 1984 and [ShortcutRunner](../DisplayMagician.UserAgent/ShortcutRunner.cs) lines 182–183 cover different parts of import, editing and execution.
- [EpicLibrary](../DisplayMagician.UserAgent/GameLibraries/EpicLibrary.cs) lines 471–498 expects .item files. [SteamLibrary](../DisplayMagician.UserAgent/GameLibraries/SteamLibrary.cs) lines 646–654 reads app IDs by regex.

## Second pass

| DMv3 commits | Recommendation |
|---|---|
| `0256dfe0` `1e2261c2` `d064a0b8` `15f4cc5e` | Review adapter disappearance, topology-only fallback, EDID and vendor readback against v4's existing RemapDisplayConfig. Carry over missing diagnostics and test ambiguous adapters before broadening matches. |
| `2e42fa51` `00038c77` | Check false save conflicts from comparing reserialized profiles. Test an unchanged edit and a concurrent edit from another client. Keep v4's existing save rollback and concurrency protections. |
| `e44b80d7` | Adapt staged .lnk replacement and icon fallback to the actual WinForms DisplayProfileForm save path. A failed replacement should leave an existing shortcut usable. |
| `01d10d76` `c3d4390d` `ec0c919f` `90ebb339` `edaedc48` `a99f56d6` | Bring EA App, Ubisoft Connect and Xbox package and legacy discovery into UserAgent. Recheck installation on refresh. Preserve serialized Origin and Uplay identifiers and test old shortcuts. |
| `f4b6c90f` `c3e6a869` `95b2a2b9` `222128d4` `8779932c` `82c18a4f` `c076dc63` | Take the final icon selection and rendering logic together. Test game and installed-app icons, UWP targetsize-256 preference, transparency and preview scaling. Keep extraction in UserAgent. |
| `d2a0744e` `f1dc6b21` | Distinguish active and modified audio profiles after external changes. Derive state in UserAgent and expose any missing client-safe status through Contracts. |
| `3642c712` `3b340960` `7b2a2636` | Check early DPI setup, splash sizing, parent centring and restored windows after primary monitor or scaling changes. Exercise mixed DPI and a modal child during a profile switch. |
| `bcc93647` `9226b4f5` `cc256a4a` `2abc46ee` | Check launcher list rendering, disabled Apply painting and launcher text contrast. Only adapt controls present in v4. |
| `4fd7e184` `0276a0fd` `89a752be` | Check WebView2 fallback flashes, dark-mode contrast and message selection/read transitions. V4 already preserves read state during sync. |
| `2a7d6999` `35401593` | Verify warnings survive support ZIP collection in logs and the manifest. Keep protected file staging in ControlService. |
| `ecdd76a9` | Review shared native call sites for Unicode, handle lifetime and disposal fixes individually. Avoid importing obsolete process-launch code. |

## Avoid duplicate work

- Steam app-info v42/shards and Big Picture (`5dc3e61c`, `71adf98b`) have v4 counterparts `3ee605c8` and `c6d02f0b`. Program delays (`4162db41`, `bbb06037`) are covered in principle by `4aa93c71`. Keep their regression tests when adapting discovery and migration.
- Compare October AMD and Windows fixes (`873df15c`, `9eef1481`, `9b540b83`) against v4 `83d3b977`, `13b62b01`, `73b23a83` before taking any residual changes.
- The working tree NVAPIWrapper.dll already matches the v3 tag byte for byte (`8639b674`). The tracked v4 HEAD differs. Keep the existing local DLL, XML and deps.json changes separate from the comparison fixes.
- V4 already has AutoUpdater 1.10.0 (`ce90eaa4`) and the remote-tracking develop branch has WebView2 (`cbe2f72a`). Skip duplicate bumps. Evaluate release automation, documentation, credits, layout polish and new feature requests separately.
- Large mixed commits such as `ae7e80e7`, `56d841ae`, `ca372044` and `3351085c` span unrelated responsibilities. Use targeted test cases for any remaining process tracking, update or rollback differences. Keep runtime work in UserAgent, routing in ControlService and UI work in WinForms.
