using System;
using System.Collections.Generic;
using DisplayMagician.Contracts;

namespace DisplayMagician.ConfigurationDefinitions;

/// <summary>
/// The portable, persisted information required to identify and execute a
/// shortcut. Runtime state, UI images, and hardware objects do not belong here.
/// </summary>
public sealed class ShortcutDefinition
{
    public const int CurrentFileVersion = 9;
    public const int MaximumProgramDelaySeconds = 999;
    public const string SteamBigPictureGameId = "steam.big-picture";

    public static bool IsValidProgramDelay(int seconds) => seconds is >= 0 and <= MaximumProgramDelaySeconds;

    public static bool IsSteamBigPicture(SupportedGameLibraryType library, string gameId) =>
        library == SupportedGameLibraryType.Steam && string.Equals(gameId, SteamBigPictureGameId, StringComparison.OrdinalIgnoreCase);

    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public ShortcutDefinitionCategory Category { get; init; }

    public bool AutoName { get; init; } = true;
    public string ProfileId { get; init; } = string.Empty;
    public string AudioProfileId { get; init; } = string.Empty;
    public ShortcutDefinitionPermanence DisplayPermanence { get; init; } = ShortcutDefinitionPermanence.Temporary;
    public ShortcutDefinitionPermanence AudioPermanence { get; init; } = ShortcutDefinitionPermanence.Temporary;
    public ShortcutDefinitionProcessPriority ProcessPriority { get; init; } = ShortcutDefinitionProcessPriority.Normal;

    public string ExecutablePath { get; init; } = string.Empty;
    public string OriginalIconPath { get; init; } = string.Empty;
    public string ExecutableArguments { get; init; } = string.Empty;
    public bool ExecutableArgumentsRequired { get; init; }
    public bool RunExecutableAsAdministrator { get; init; }
    // This flag selects the executable; it never disables lifetime monitoring.
    public bool MonitorLaunchedExecutable { get; init; } = true;
    public string DifferentExecutablePathToMonitor { get; init; } = string.Empty;

    public string ApplicationId { get; init; } = string.Empty;
    public string ApplicationName { get; init; } = string.Empty;
    public int ApplicationLibrary { get; init; } = -1;

    public string GameAppId { get; init; } = string.Empty;
    public string GameName { get; init; } = string.Empty;
    public int GameLibrary { get; init; }
    public GameLaunchMode GameLaunchMode { get; init; }
    public int StartTimeoutSeconds { get; init; } = 60;
    public string GameArguments { get; init; } = string.Empty;
    public bool GameArgumentsRequired { get; init; }
    public string DifferentGameExecutablePathToMonitor { get; init; } = string.Empty;
    public bool MonitorDifferentGameExecutable { get; init; }

    public bool OverrideAudioSpeakerVolume { get; init; }
    public int OverrideAudioSpeakerVolumeLevel { get; init; } = 50;
    public bool OverrideAudioMicrophoneVolume { get; init; }
    public int OverrideAudioMicrophoneVolumeLevel { get; init; } = 50;

    public IReadOnlyList<ShortcutStartProgramDefinition> StartPrograms { get; init; } = Array.Empty<ShortcutStartProgramDefinition>();
    public IReadOnlyList<ShortcutWindowPlacementDefinition> WindowPlacements { get; init; } = Array.Empty<ShortcutWindowPlacementDefinition>();
    public int WindowPlacementTimeoutSeconds { get; init; } = 20;
    public IReadOnlyList<ShortcutAfterProgramDefinition> AfterPrograms { get; init; } = Array.Empty<ShortcutAfterProgramDefinition>();
    public IReadOnlyList<ShortcutStopProgramDefinition> StopPrograms { get; init; } = Array.Empty<ShortcutStopProgramDefinition>();
}

public sealed class ShortcutStartProgramDefinition
{
    public string Id { get; init; } = string.Empty;
    public int Priority { get; init; }
    public bool Disabled { get; init; }
    public ShortcutDefinitionProcessPriority ProcessPriority { get; init; } = ShortcutDefinitionProcessPriority.Normal;
    public string ExecutablePath { get; init; } = string.Empty;
    public string ApplicationId { get; init; } = string.Empty;
    public string ApplicationName { get; init; } = string.Empty;
    public string Arguments { get; init; } = string.Empty;
    public bool ArgumentsRequired { get; init; }
    public bool CloseOnFinish { get; init; }
    public bool DoNotStartIfAlreadyRunning { get; init; }
    public bool RunAsAdministrator { get; init; }
    public int WaitAfterStartSeconds { get; init; }
}

public sealed class ShortcutWindowPlacementDefinition
{
    public string ProgramId { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string WindowClass { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public int OccurrenceIndex { get; init; }
    public int Left { get; init; }
    public int Top { get; init; }
    public int Right { get; init; }
    public int Bottom { get; init; }
    public int? MaximizedLeft { get; init; }
    public int? MaximizedTop { get; init; }
    public int ShowCommand { get; init; }
    public string[] DisplayNames { get; init; } = Array.Empty<string>();
}

public sealed class ShortcutAfterProgramDefinition
{
    public int Priority { get; init; }
    public bool Disabled { get; init; }
    public ShortcutDefinitionProcessPriority ProcessPriority { get; init; } = ShortcutDefinitionProcessPriority.Normal;
    public string ExecutablePath { get; init; } = string.Empty;
    public string Arguments { get; init; } = string.Empty;
    public bool ArgumentsRequired { get; init; }
    public bool DoNotStartIfAlreadyRunning { get; init; }
    public bool RunAsAdministrator { get; init; }
}

public sealed class ShortcutStopProgramDefinition
{
    public int Priority { get; init; }
    public bool Disabled { get; init; }
    public string ExecutablePath { get; init; } = string.Empty;
    public bool RestartAfterwards { get; init; }
    public ShortcutDefinitionProcessPriority RestartProcessPriority { get; init; } = ShortcutDefinitionProcessPriority.Normal;
    public bool RunAsAdministrator { get; init; }
    public int WaitAfterStopSeconds { get; init; }
}

/// <summary>Matches the persisted values of the existing ShortcutCategory.</summary>
public enum ShortcutDefinitionCategory
{
    Unknown = -1,
    Executable = 0,
    Game = 1,
    NoGame = 2,
    Application = 3
}

/// <summary>Matches the persisted values of the existing ShortcutPermanence.</summary>
public enum ShortcutDefinitionPermanence
{
    Permanent = 0,
    Temporary = 1
}

/// <summary>Matches the persisted values of the existing ProcessPriority.</summary>
public enum ShortcutDefinitionProcessPriority
{
    High = 2,
    AboveNormal = 1,
    Normal = 0,
    BelowNormal = -1,
    Idle = -24
}
