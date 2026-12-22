# DisplayMagicianBundle

This WiX Burn project creates the end-user `DisplayMagicianSetup` bootstrapper. It chains the DisplayMagician MSI with the required .NET desktop runtime package and presents the themed installer experience.

## Build

Build through the repository release workflow:

```powershell
.\build_displaymagician.ps1
```

Run `.\prepare_displaymagician.ps1` once to obtain the .NET runtime installers used by the bundle. Later runs reuse valid signed installers already in `Packages`; use `.\prepare_displaymagician.ps1 -RefreshRuntimes` when you want to download newer runtime versions.

The bundle requires .NET Desktop and ASP.NET Core runtime 10.0.13 or later. Run `.\prepare_displaymagician.ps1 -RefreshRuntimes` if an existing `RuntimeConfig.props` names an older version.

For a development build, build the MSI first and then the bundle:

```powershell
dotnet build .\DisplayMagicianPackage\DisplayMagicianPackage.wixproj
dotnet build .\DisplayMagicianBundle\DisplayMagicianBundle.wixproj
```

The bundle renames its completed output through `renamedisplaymagician.ps1`. When the untracked repository-level `SigningConfig.props` contains the development PFX created by `prepare_displaymagician.ps1`, the final versioned bundle EXE is signed after that rename. Test the generated setup executable in the Windows Sandbox workflow described in [Sandbox](../Sandbox/README.md), not on a development machine that contains an unrelated installation.

Local Burn signing uses WiX's supported two-stage flow: it signs the detached Burn engine, reattaches it, then signs the completed bundle. This preserves the engine signature needed for prerequisite, repair, and uninstall operations.

GitHub Actions deliberately does not use the local PFX. The production SignPath workflow verifies the signed Burn engine before reattaching it, then signs and verifies the completed bundle. WiX's `burn detach` does not restore the embedded engine's signature metadata, so its output cannot be used to verify an engine after reattachment. The test SignPath workflow signs the final bundle with the project test certificate.
