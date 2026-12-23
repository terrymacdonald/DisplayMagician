# DisplayMagicianBundle

This WiX Burn project creates the end-user `DisplayMagicianSetup` bootstrapper. It chains the DisplayMagician MSI with the required .NET Desktop Runtime 10 package and presents the themed installer experience. ASP.NET Core is not bundled.

## Set up a Windows development machine

Install Visual Studio with the .NET desktop development workload. Setup checks for the x64 Windows SDK packaging tools (MakeAppx, MakePri and SignTool) and offers to install the Windows 11 SDK via WinGet if needed. The build script locates Visual Studio MSBuild. Run the commands below from the repository root in PowerShell.

On a new machine, open PowerShell as administrator and run the setup script. Setup prepares the local tooling and developer signing, downloads the Microsoft-signed .NET Desktop Runtime 10 installer, and writes the local runtime configuration for WiX.

```powershell
.\prepare_displaymagician.ps1
dotnet --version
```

Both scripts check the .NET SDK against `global.json`. If a compatible SDK is missing, either script can offer to install the x64 .NET 10 SDK through WinGet. If installation changes your PATH, open a new PowerShell window and rerun the script.

The checkout includes the sparse MSIX manifest at `DisplayMagicianIdentityPkg/AppxManifest.xml`. The build copies it to `DisplayMagicianIdentityPkg/obj/MsixStaging/` and sets the staged manifest version from `DisplayMagician.exe`. Local builds use the publisher from the source manifest by default. When a build supplies a publisher override, it applies to the staged copy.

The setup script stores the developer PFX under `%LOCALAPPDATA%\DisplayMagicianDev\Certs`, outside the app-data folder that uninstall can remove. Keep the generated signing configuration and private signing material on your development machine.

## Build for everyday development

Run this from the repository root after setup. The defaults are Debug and x64. The script runs Clean, Restore and Build on the full solution.

```powershell
.\build_displaymagician.ps1
```

## Build a local Release/x64 installer

Use Release/x64 to check packaging changes or reproduce Release-only issues before a GitHub Actions run.

```powershell
.\build_displaymagician.ps1 -Configuration Release -Platform x64
```

The setup filename includes the build version. Check the build output for the exact versioned path, since the output directory can contain setup files from earlier runs.

| Configuration | MSI | Setup executable |
| --- | --- | --- |
| Debug/x64 | `DisplayMagicianPackage/bin/x64/Debug/en-US/DisplayMagicianPackage.msi` | `DisplayMagicianBundle/bin/x64/Debug/DisplayMagicianSetup_v<version>.exe` |
| Release/x64 | `DisplayMagicianPackage/bin/x64/Release/en-US/DisplayMagicianPackage.msi` | `DisplayMagicianBundle/bin/x64/Release/DisplayMagicianSetup_v<version>.exe` |

Use the GitHub Actions and SignPath pipeline for a production-signed candidate you intend to share with testers.

## Test in Windows Sandbox

Enable **Windows Sandbox** in Windows Features on the host and restart if Windows prompts you. Build the local installer first, then run the launcher from the repository root. It selects the newest Release/x64 v3 setup EXE by default.

```powershell
.\Sandbox\Start-DisplayMagicianSandbox.ps1
```

The launcher stages the selected EXE and exports only the public certificate from the locally signed sparse MSIX. The selected installer must use the same developer signer as the current MSIX. The guest receives a read-only copy of the staged files, trusts the certificate inside Windows Sandbox, and runs the installer from its writable desktop.

For an upgrade test, use manual install mode. Install the old build in the same Sandbox session first and create or load test profiles and shortcuts. Then run the v3 setup EXE from the Sandbox desktop. Closing Windows Sandbox discards the guest state.

```powershell
.\Sandbox\Start-DisplayMagicianSandbox.ps1 -ManualInstall
```

Use `-Configuration Debug` for the newest Debug/x64 installer or supply `-InstallerPath` for a specific local v3 setup EXE. Use `-NoLaunch` to generate the configuration and print its path for inspection. Generated files live under `Sandbox/Generated/`.
