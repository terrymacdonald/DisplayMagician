# DisplayMagician.ConfigurationDefinitions

This class library owns portable persisted configuration definitions, their schema versions, JSON conversion, and pure configuration validation. `ShortcutDefinition` is the current primary model.

It deliberately has no dependency on WinForms, named pipes, hardware, files, processes, game discovery, or display/audio runtime behaviour. Keep persisted member names backwards compatible; a substantive format change needs an explicit migration in the owning persistence layer.

Shortcut window placements are optional portable definitions. They store stable Start Program IDs, executable/window matching information, normal bounds, optional maximized position, show state, and required display names; runtime PIDs and handles stay in UserAgent memory. Version 8 keeps version 7 snapshots without maximized coordinates for best-effort restoration until recaptured.

`MonitorLaunchedExecutable` is the property and JSON field used throughout the shortcut model. True selects the launched executable and false selects `DifferentExecutablePathToMonitor`. Both choices require lifetime monitoring. The UserAgent shortcut migration preserves values from the older `ProcessNameToMonitorUsesExecutable` and `MonitorExecutablePath` fields when migrating to the canonical field.

Shortcut file version 9 adds optional delays for pre-game actions. The portable Start Program and Stop Program definitions store delays as whole seconds from 0 to 999. An omitted delay defaults to zero.

A Steam shortcut with the stable game ID `steam.big-picture` targets the Big Picture session. It uses the existing manual launch mode and the existing shortcut file schema.

## Build

```powershell
dotnet build .\DisplayMagician.ConfigurationDefinitions\DisplayMagician.ConfigurationDefinitions.csproj
```

Use `DisplayMagician.Contracts` for cross-process request, response, and enum types. Use this project only for portable persisted definitions.
