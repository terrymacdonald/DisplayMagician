using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using DisplayMagicianShared;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DisplayMagician
{
    internal static class ConfigMigrationRunner
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private static readonly List<IConfigMigrationRule> MigrationRules = new List<IConfigMigrationRule>
        {
            new LegacyUnwrappedSettingsToV3Migration(),
            new SettingsV3ToV4LegacyDataMigration(),
            new SettingsV4ToV5DonationSplitMigration(),
            new SettingsV5ToV6ClientSyncMigration(),
            new SettingsV6ToV7DisplayProfileWaitMigration(),
            new SettingsV7ToV8MetricsRetryMigration()
        };

        public enum MigrationStatus
        {
            Success,
            NoSettingsFile,
            InvalidJson,
            UnsupportedVersion,
            MissingSettingsObject,
            MigrationFailed,
            UnexpectedError
        }

        public sealed class MigrationResult
        {
            public MigrationResult(MigrationStatus status, string message = "", IReadOnlyList<MigrationNotice> notices = null)
            {
                Status = status;
                Message = message;
                Notices = notices ?? Array.Empty<MigrationNotice>();
            }

            public MigrationStatus Status { get; }
            public string Message { get; }
            public IReadOnlyList<MigrationNotice> Notices { get; }
            public bool Success => Status == MigrationStatus.Success || Status == MigrationStatus.NoSettingsFile;
        }

        public sealed class MigrationNotice
        {
            public MigrationNotice(string title, string message)
            {
                Title = title;
                Message = message;
            }

            public string Title { get; }
            public string Message { get; }
        }

        public static bool RunMigrations()
        {
            return RunMigrationsDetailed().Success;
        }

        public static MigrationResult RunMigrationsDetailed()
        {
            string settingsFileName = ProgramSettings.ProgramSettingsStorageJsonFullFileName;

            if (!File.Exists(settingsFileName))
            {
                logger.Trace($"ConfigMigrationRunner/RunMigrations: No {settingsFileName} file exists, so no settings migration is needed.");
                return new MigrationResult(MigrationStatus.NoSettingsFile);
            }

            try
            {
                JObject settingsFile = ReadJsonObject(settingsFileName);
                MigrationContext context = new MigrationContext(settingsFileName, DonationSettings.DonationSettingsStorageJsonFullFileName, settingsFile);

                bool ranRule;
                do
                {
                    ranRule = false;
                    foreach (IConfigMigrationRule rule in MigrationRules)
                    {
                        if (rule.Applies(context))
                        {
                            logger.Info($"ConfigMigrationRunner/RunMigrations: Applying config migration rule {rule.Name}.");
                            if (!rule.Apply(context))
                            {
                                logger.Error($"ConfigMigrationRunner/RunMigrations: Config migration rule {rule.Name} failed.");
                                return new MigrationResult(MigrationStatus.MigrationFailed, $"Config migration rule {rule.Name} failed.");
                            }

                            ranRule = true;
                            break;
                        }
                    }
                }
                while (ranRule);

                string currentVersion = context.GetSettingsFileVersion();
                if (!string.Equals(currentVersion, ProgramSettings.CurrentProgramSettingsFileVersion, StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(currentVersion) && context.GetSettingsObject() == null)
                    {
                        logger.Info($"ConfigMigrationRunner/RunMigrations: Settings.json appears to use the legacy unwrapped settings format. ProgramSettings.LoadSettings will convert it.");
                        return new MigrationResult(MigrationStatus.Success);
                    }

                    logger.Error($"ConfigMigrationRunner/RunMigrations: Unsupported Settings.json file version '{currentVersion}'. Expected '{ProgramSettings.CurrentProgramSettingsFileVersion}'.");
                    return new MigrationResult(MigrationStatus.UnsupportedVersion, $"Unsupported Settings.json file version '{currentVersion}'. Expected '{ProgramSettings.CurrentProgramSettingsFileVersion}'.");
                }

                if (context.GetSettingsObject() == null)
                {
                    logger.Error($"ConfigMigrationRunner/RunMigrations: Settings.json file version '{currentVersion}' did not contain a Settings object.");
                    return new MigrationResult(MigrationStatus.MissingSettingsObject, $"Settings.json file version '{currentVersion}' did not contain a Settings object.");
                }

                if (context.SettingsFileChanged)
                {
                    WriteJsonObject(context.SettingsFileName, context.SettingsFile);
                }

                return new MigrationResult(MigrationStatus.Success, notices: context.Notices);
            }
            catch (JsonReaderException ex)
            {
                logger.Error(ex, $"ConfigMigrationRunner/RunMigrations: Settings migration failed because {settingsFileName} contains invalid JSON.");
                return new MigrationResult(MigrationStatus.InvalidJson, $"{settingsFileName} contains invalid JSON.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"ConfigMigrationRunner/RunMigrations: Settings migration failed unexpectedly while processing {settingsFileName}.");
                return new MigrationResult(MigrationStatus.UnexpectedError, $"Settings migration failed unexpectedly while processing {settingsFileName}.");
            }
        }

        internal static MigrationResult MigrateShortcutProgramDelays(string fileName)
        {
            if (!File.Exists(fileName))
            {
                logger.Trace($"ConfigMigrationRunner/MigrateShortcutProgramDelays: No {fileName} exists, so no shortcut migration is needed.");
                return new MigrationResult(MigrationStatus.Success);
            }

            try
            {
                JToken root = JToken.Parse(File.ReadAllText(fileName, Encoding.Unicode));
                JObject shortcutFile;
                JArray shortcuts;
                if (root is JObject wrappedFile)
                {
                    string version = wrappedFile["ShortcutFileVersion"]?.ToString();
                    if (version == ShortcutRepository.CurrentShortcutFileVersion)
                        return new MigrationResult(MigrationStatus.Success);

                    if (!string.IsNullOrWhiteSpace(version) &&
                        (!int.TryParse(version, out int versionNumber) || versionNumber < 1 || versionNumber > 6))
                    {
                        logger.Error($"ConfigMigrationRunner/MigrateShortcutProgramDelays: Unsupported shortcut file version '{version}' in {fileName}.");
                        return new MigrationResult(MigrationStatus.UnsupportedVersion, $"Unsupported shortcut file version '{version}' in {fileName}.");
                    }

                    shortcutFile = wrappedFile;
                    JToken collection = wrappedFile["Shortcuts"];
                    shortcuts = collection as JArray ?? (collection as JObject)?["$values"] as JArray;
                }
                else if (root is JArray legacyShortcuts)
                {
                    shortcuts = legacyShortcuts;
                    shortcutFile = new JObject { ["Shortcuts"] = shortcuts };
                }
                else
                {
                    throw new InvalidDataException("The shortcut file did not contain a shortcut collection.");
                }

                if (shortcuts == null)
                    throw new InvalidDataException("The shortcut file did not contain a valid Shortcuts array.");

                foreach (JToken shortcutToken in shortcuts)
                {
                    if (!(shortcutToken is JObject shortcut))
                        throw new InvalidDataException("The shortcut file contained an invalid shortcut entry.");

                    foreach (string collectionName in new[] { "StartPrograms", "StopPrograms", "AfterPrograms" })
                    {
                        JToken collection = shortcut[collectionName];
                        if (collection == null || collection.Type == JTokenType.Null)
                            continue;

                        JArray programs = collection as JArray ?? (collection as JObject)?["$values"] as JArray;
                        if (programs == null)
                            throw new InvalidDataException($"The shortcut contained an invalid {collectionName} collection.");

                        string fieldName = collectionName == "StopPrograms" ? "WaitAfterStopSecs" : "WaitAfterStartSecs";
                        foreach (JToken programToken in programs)
                        {
                            if (!(programToken is JObject program))
                                throw new InvalidDataException($"The shortcut contained an invalid {collectionName} entry.");

                            if (program.Property(fieldName) == null)
                                program[fieldName] = 0;
                            if (collectionName == "StopPrograms" && program.Property("ForceClose") == null)
                                program["ForceClose"] = false;
                        }
                    }
                }

                string backupFileName = CreateBackup(fileName, "shortcuts-to-v7");
                logger.Info($"ConfigMigrationRunner/MigrateShortcutProgramDelays: Created shortcut backup at {backupFileName}.");
                shortcutFile["ShortcutFileVersion"] = ShortcutRepository.CurrentShortcutFileVersion;
                shortcutFile["LastUpdated"] = DateTime.UtcNow;
                WriteJsonObject(fileName, shortcutFile);
                logger.Info($"ConfigMigrationRunner/MigrateShortcutProgramDelays: Migrated {fileName} with program delay and force-close defaults.");
                return new MigrationResult(MigrationStatus.Success);
            }
            catch (JsonReaderException ex)
            {
                logger.Error(ex, $"ConfigMigrationRunner/MigrateShortcutProgramDelays: Invalid JSON in {fileName}.");
                return new MigrationResult(MigrationStatus.InvalidJson, $"The shortcut file {fileName} contains invalid JSON.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"ConfigMigrationRunner/MigrateShortcutProgramDelays: Could not migrate {fileName}.");
                return new MigrationResult(MigrationStatus.MigrationFailed, $"Could not migrate the shortcut file {fileName}: {ex.Message}");
            }
        }

        private static JObject ReadJsonObject(string fileName)
        {
            string json = File.ReadAllText(fileName, Encoding.Unicode);
            return JObject.Parse(json);
        }

        private static void WriteJsonObject(string fileName, JObject jsonObject)
        {
            WriteTextSafely(fileName, jsonObject.ToString(Formatting.Indented));
        }

        private static void WriteTextSafely(string fileName, string contents)
        {
            string directory = Path.GetDirectoryName(fileName);
            if (!string.IsNullOrWhiteSpace(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            AtomicFile.WriteAllText(fileName, contents, Encoding.Unicode);
        }

        private static string CreateBackup(string fileName, string migrationName)
        {
            string backupFileName = GetBackupFileName(fileName, migrationName);
            File.Copy(fileName, backupFileName);
            return backupFileName;
        }

        private static string GetBackupFileName(string fileName, string migrationName)
        {
            string backupFileName = $"{fileName}.{migrationName}.bak";
            if (File.Exists(backupFileName))
            {
                backupFileName = $"{fileName}.{migrationName}.{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}.bak";
            }

            return backupFileName;
        }

        private interface IConfigMigrationRule
        {
            string Name { get; }
            bool Applies(MigrationContext context);
            bool Apply(MigrationContext context);
        }

        private sealed class MigrationContext
        {
            public MigrationContext(string settingsFileName, string donationSettingsFileName, JObject settingsFile)
            {
                SettingsFileName = settingsFileName;
                DonationSettingsFileName = donationSettingsFileName;
                SettingsFile = settingsFile;
            }

            public string SettingsFileName { get; }
            public string DonationSettingsFileName { get; }
            public JObject SettingsFile { get; }
            public bool SettingsFileChanged { get; private set; }
            public List<MigrationNotice> Notices { get; } = new List<MigrationNotice>();

            public string GetSettingsFileVersion()
            {
                return SettingsFile["SettingsFileVersion"]?.ToString() ?? "";
            }

            public JObject GetSettingsObject()
            {
                return SettingsFile["Settings"] as JObject;
            }

            public void MarkSettingsFileChanged()
            {
                SettingsFileChanged = true;
            }

            public void AddNotice(string title, string message)
            {
                Notices.Add(new MigrationNotice(title, message));
            }
        }

        private sealed class SettingsV4ToV5DonationSplitMigration : IConfigMigrationRule
        {
            private const string MigrationName = "v4-to-v5";
            private static readonly string[] DonationFieldNames =
            {
                "LastDonationDate",
                "LastDonateButtonAnimationDate",
                "LastDonationFormDate",
                "NumberOfDonations",
                "NumberOfStartsSinceLastDonationButtonAnimation",
                "NumberOfStartsSinceLastDonationForm",
                "NumberOfTimesRun"
            };

            public string Name => "Settings v4 to v5 donation split";

            public bool Applies(MigrationContext context)
            {
                return string.Equals(context.GetSettingsFileVersion(), "4", StringComparison.OrdinalIgnoreCase);
            }

            public bool Apply(MigrationContext context)
            {
                JObject programSettings = context.GetSettingsObject();
                if (programSettings == null)
                {
                    logger.Error($"ConfigMigrationRunner/{nameof(SettingsV4ToV5DonationSplitMigration)}: Settings.json version 4 did not contain a Settings object.");
                    return false;
                }

                try
                {
                    string backupFileName = CreateBackup(context.SettingsFileName, MigrationName);
                    logger.Info($"ConfigMigrationRunner/{nameof(SettingsV4ToV5DonationSplitMigration)}: Created Settings.json backup at {backupFileName}.");

                    JObject donationSettingsFile = LoadDonationSettingsFile(context.DonationSettingsFileName);
                    JObject donationSettings = donationSettingsFile["DonationSettings"] as JObject ?? new JObject();

                    foreach (string fieldName in DonationFieldNames)
                    {
                        JProperty existingDonationProperty = donationSettings.Property(fieldName);
                        JToken oldSettingsValue = programSettings[fieldName];
                        if (existingDonationProperty == null && oldSettingsValue != null)
                        {
                            donationSettings[fieldName] = oldSettingsValue.DeepClone();
                        }
                    }

                    AddMissingDonationDefaults(donationSettings);

                    foreach (string fieldName in DonationFieldNames)
                    {
                        programSettings.Property(fieldName)?.Remove();
                    }

                    donationSettingsFile["DonationSettingsFileVersion"] = DonationSettings.CurrentDonationSettingsFileVersion;
                    donationSettingsFile["LastUpdated"] = DateTime.UtcNow;
                    donationSettingsFile["DonationSettings"] = donationSettings;

                    WriteJsonObject(context.DonationSettingsFileName, donationSettingsFile);

                    context.SettingsFile["SettingsFileVersion"] = "5";
                    context.SettingsFile["LastUpdated"] = DateTime.UtcNow;
                    context.MarkSettingsFileChanged();

                    return true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ConfigMigrationRunner/{nameof(SettingsV4ToV5DonationSplitMigration)}: Failed to split donation data from Settings.json.");
                    return false;
                }
            }

            private static JObject LoadDonationSettingsFile(string donationSettingsFileName)
            {
                if (!File.Exists(donationSettingsFileName))
                {
                    return new JObject();
                }

                return ReadJsonObject(donationSettingsFileName);
            }

            private static void AddMissingDonationDefaults(JObject donationSettings)
            {
                JObject defaultDonationSettings = JObject.FromObject(new DonationSettings(), JsonSerializer.Create(DefaultSerializerSettings()));
                foreach (JProperty defaultProperty in defaultDonationSettings.Properties())
                {
                    if (donationSettings.Property(defaultProperty.Name) == null)
                    {
                        donationSettings[defaultProperty.Name] = defaultProperty.Value.DeepClone();
                    }
                }
            }

            private static JsonSerializerSettings DefaultSerializerSettings()
            {
                return new JsonSerializerSettings
                {
                    NullValueHandling = NullValueHandling.Include,
                    DefaultValueHandling = DefaultValueHandling.Include,
                    TypeNameHandling = TypeNameHandling.Auto,
                    SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                    MissingMemberHandling = MissingMemberHandling.Ignore,
                    ObjectCreationHandling = ObjectCreationHandling.Replace,
                };
            }
        }

        private sealed class LegacyUnwrappedSettingsToV3Migration : IConfigMigrationRule
        {
            public string Name => "Legacy unwrapped settings to v3";

            public bool Applies(MigrationContext context)
            {
                return string.IsNullOrWhiteSpace(context.GetSettingsFileVersion()) &&
                       context.GetSettingsObject() == null &&
                       context.SettingsFile.Property("StartOnBootUp") != null;
            }

            public bool Apply(MigrationContext context)
            {
                try
                {
                    string backupFileName = CreateBackup(context.SettingsFileName, "legacy-unwrapped-to-v3");
                    logger.Info($"ConfigMigrationRunner/{nameof(LegacyUnwrappedSettingsToV3Migration)}: Created Settings.json backup at {backupFileName}.");

                    JObject oldSettings = (JObject)context.SettingsFile.DeepClone();
                    context.SettingsFile.RemoveAll();
                    context.SettingsFile["SettingsFileVersion"] = "3";
                    context.SettingsFile["LastUpdated"] = DateTime.UtcNow;
                    context.SettingsFile["Settings"] = oldSettings;
                    context.MarkSettingsFileChanged();
                    return true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ConfigMigrationRunner/{nameof(LegacyUnwrappedSettingsToV3Migration)}: Failed to wrap legacy Settings.json.");
                    return false;
                }
            }
        }

        private sealed class SettingsV3ToV4LegacyDataMigration : IConfigMigrationRule
        {
            private const string MigrationName = "v3-legacy";
            private const string NoChangeProfileUuid = "00000000-0000-4000-8000-000000000000";
            private static readonly string[] LegacyHotkeyFieldNames =
            {
                "HotkeyMainWindow",
                "HotkeyDisplayProfileWindow",
                "HotkeyShortcutLibraryWindow"
            };
            private static readonly string[] LegacyShortcutAudioFieldNames =
            {
                "AudioDevice",
                "ChangeAudioDevice",
                "UseAsCommsAudioDevice",
                "SetAudioVolume",
                "AudioVolume",
                "CaptureDevice",
                "ChangeCaptureDevice",
                "UseAsCommsCaptureDevice",
                "SetCaptureVolume",
                "CaptureVolume",
                "CapturePermanence"
            };

            public string Name => "Settings v3 legacy data migration";

            public bool Applies(MigrationContext context)
            {
                return string.Equals(context.GetSettingsFileVersion(), "3", StringComparison.OrdinalIgnoreCase);
            }

            public bool Apply(MigrationContext context)
            {
                JObject settings = context.GetSettingsObject();
                if (settings == null)
                {
                    logger.Error($"ConfigMigrationRunner/{nameof(SettingsV3ToV4LegacyDataMigration)}: Settings.json version 3 did not contain a Settings object.");
                    return false;
                }

                try
                {
                    string settingsBackupFileName = CreateBackup(context.SettingsFileName, MigrationName);
                    logger.Info($"ConfigMigrationRunner/{nameof(SettingsV3ToV4LegacyDataMigration)}: Created Settings.json backup at {settingsBackupFileName}.");

                    RemoveProperties(settings, LegacyHotkeyFieldNames);
                    settings["KeyboardHotkeys"] = new JArray();
                    settings["JoystickHotkeys"] = new JArray();

                    bool shortcutsMigrated = false;
                    try
                    {
                        shortcutsMigrated = MigrateLegacyShortcuts();
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, "ConfigMigrationRunner/SettingsV3ToV4LegacyDataMigration: Legacy shortcut migration failed. The settings migration will continue.");
                        context.AddNotice("Some game shortcuts could not be migrated",
                            "DisplayMagician kept the shortcut file. Restore a valid shortcut backup if the Game Shortcuts library cannot open.");
                    }
                    bool profilesRetired = RetireLegacyDisplayProfiles();
                    string summary = "Your settings were migrated and legacy hotkeys were removed. A settings backup is in the DisplayMagician data folder.";
                    if (shortcutsMigrated)
                        summary += " Legacy shortcuts were migrated with their display and audio profile assignments reset.";
                    if (profilesRetired)
                        summary += " Legacy display profiles were backed up and need to be recreated.";
                    context.AddNotice("Your DisplayMagician data was migrated", summary);

                    context.SettingsFile["SettingsFileVersion"] = "4";
                    context.SettingsFile["LastUpdated"] = DateTime.UtcNow;
                    context.MarkSettingsFileChanged();
                    return true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ConfigMigrationRunner/{nameof(SettingsV3ToV4LegacyDataMigration)}: Failed to migrate legacy v3 configuration data.");
                    return false;
                }
            }

            private static bool MigrateLegacyShortcuts()
            {
                string shortcutsFileName = Path.Combine(Program.AppDataPath, "Shortcuts", "Shortcuts.json");
                if (!File.Exists(shortcutsFileName))
                    return false;

                JToken shortcutsRoot = JToken.Parse(File.ReadAllText(shortcutsFileName, Encoding.Unicode));
                if (shortcutsRoot is JObject file && !IsLegacyDataVersion(file["ShortcutFileVersion"]))
                {
                    logger.Info($"ConfigMigrationRunner/MigrateLegacyShortcuts: Preserving {shortcutsFileName} with shortcut version {file["ShortcutFileVersion"]}.");
                    return false;
                }

                JObject shortcutsFile;
                JArray shortcuts;
                if (shortcutsRoot is JObject wrappedShortcutsFile)
                {
                    shortcutsFile = wrappedShortcutsFile;
                    JToken collection = shortcutsFile["Shortcuts"];
                    shortcuts = collection as JArray ?? (collection as JObject)?["$values"] as JArray;
                }
                else if (shortcutsRoot is JArray legacyShortcuts)
                {
                    shortcuts = legacyShortcuts;
                    shortcutsFile = new JObject
                    {
                        ["Shortcuts"] = shortcuts
                    };
                }
                else
                {
                    throw new InvalidDataException("The legacy Shortcuts.json file did not contain a shortcut collection.");
                }

                if (shortcuts == null)
                {
                    throw new InvalidDataException("The legacy Shortcuts.json file did not contain a Shortcuts array.");
                }

                foreach (JToken shortcutToken in shortcuts)
                {
                    if (!(shortcutToken is JObject shortcut))
                    {
                        throw new InvalidDataException("The legacy Shortcuts.json file contained an invalid shortcut entry.");
                    }

                    shortcut["ProfileUUID"] = NoChangeProfileUuid;
                    shortcut["AudioProfileUUID"] = NoChangeProfileUuid;
                    shortcut["OverrideAudioSpeakerVolume"] = false;
                    shortcut["OverrideAudioMicrophoneVolume"] = false;
                    shortcut.Property("Hotkey")?.Remove();
                    RemoveProperties(shortcut, LegacyShortcutAudioFieldNames);
                }

                string backupFileName = CreateBackup(shortcutsFileName, MigrationName);
                logger.Info($"ConfigMigrationRunner/MigrateLegacyShortcuts: Created shortcut backup at {backupFileName}.");
                shortcutsFile["ShortcutFileVersion"] = "5";
                shortcutsFile["LastUpdated"] = DateTime.UtcNow;
                WriteJsonObject(shortcutsFileName, shortcutsFile);
                return true;
            }

            private static bool RetireLegacyDisplayProfiles()
            {
                using IDisposable profileStorageLock = ProfileRepository.AcquireProfileStorageLock();
                bool retired = false;
                string path = Path.Combine(Program.AppDataPath, "Profiles", "DisplayProfiles.json");
                foreach (string file in new[] { path, path + ".bak" })
                {
                    if (!File.Exists(file))
                        continue;

                    JToken profileFile;
                    try
                    {
                        profileFile = JToken.Parse(File.ReadAllText(file, Encoding.Unicode));
                    }
                    catch (Exception ex) when (ex is JsonException || ex is IOException || ex is UnauthorizedAccessException)
                    {
                        logger.Warn(ex, $"ConfigMigrationRunner/RetireLegacyDisplayProfiles: Could not identify {file}. The file was preserved.");
                        continue;
                    }

                    JArray legacyProfiles = profileFile as JArray;
                    if (profileFile is JObject wrapped && IsLegacyDataVersion(wrapped["ProfileFileVersion"]))
                    {
                        JToken entries = wrapped["Profiles"];
                        legacyProfiles = entries as JArray ?? (entries as JObject)?["$values"] as JArray;
                    }
                    if (legacyProfiles == null || legacyProfiles.Any(entry => entry is not JObject))
                    {
                        logger.Info($"ConfigMigrationRunner/RetireLegacyDisplayProfiles: Preserving {file} because it is not a recognized legacy profile file.");
                        continue;
                    }

                    string backup = GetBackupFileName(file, MigrationName);
                    File.Move(file, backup);
                    retired = true;
                    logger.Info($"ConfigMigrationRunner/RetireLegacyDisplayProfiles: Retired {file} to {backup}.");
                }
                return retired;
            }

            // DisplayMagician v2.7 writes version 3. Later versions belong to the newer schemas.
            private static bool IsLegacyDataVersion(JToken version) => version?.ToString() is "1" or "2" or "2.6" or "3";

            private static void RemoveProperties(JObject jsonObject, IEnumerable<string> propertyNames)
            {
                foreach (string propertyName in propertyNames)
                {
                    jsonObject.Property(propertyName)?.Remove();
                }
            }
        }

        private sealed class SettingsV5ToV6ClientSyncMigration : IConfigMigrationRule
        {
            public string Name => "Settings v5 to v6 client sync and anonymous metrics";

            public bool Applies(MigrationContext context)
            {
                return string.Equals(context.GetSettingsFileVersion(), "5", StringComparison.OrdinalIgnoreCase);
            }

            public bool Apply(MigrationContext context)
            {
                try
                {
                    string backupFileName = CreateBackup(context.SettingsFileName, "v5-to-v6");
                    logger.Info($"ConfigMigrationRunner/{nameof(SettingsV5ToV6ClientSyncMigration)}: Created Settings.json backup at {backupFileName}.");
                    JObject settings = context.GetSettingsObject();
                    if (settings == null)
                    {
                        return false;
                    }

                    if (settings.Property("ShareAnonymousUsageMetrics") == null)
                    {
                        settings["ShareAnonymousUsageMetrics"] = true;
                    }

                    context.SettingsFile["SettingsFileVersion"] = "6";
                    context.SettingsFile["LastUpdated"] = DateTime.UtcNow;
                    context.MarkSettingsFileChanged();
                    return true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ConfigMigrationRunner/{nameof(SettingsV5ToV6ClientSyncMigration)}: Failed to migrate Settings.json.");
                    return false;
                }
            }
        }

        private sealed class SettingsV6ToV7DisplayProfileWaitMigration : IConfigMigrationRule
        {
            public string Name => "Settings v6 to v7 display profile wait";

            public bool Applies(MigrationContext context)
            {
                return string.Equals(context.GetSettingsFileVersion(), "6", StringComparison.OrdinalIgnoreCase);
            }

            public bool Apply(MigrationContext context)
            {
                try
                {
                    string backupFileName = CreateBackup(context.SettingsFileName, "v6-to-v7");
                    logger.Info($"ConfigMigrationRunner/{nameof(SettingsV6ToV7DisplayProfileWaitMigration)}: Created Settings.json backup at {backupFileName}.");
                    JObject settings = context.GetSettingsObject();
                    if (settings == null)
                        return false;

                    if (settings.Property("DisplayProfileWaitSecs") == null)
                        settings["DisplayProfileWaitSecs"] = 30;

                    context.SettingsFile["SettingsFileVersion"] = ProgramSettings.CurrentProgramSettingsFileVersion;
                    context.SettingsFile["LastUpdated"] = DateTime.UtcNow;
                    context.MarkSettingsFileChanged();
                    return true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ConfigMigrationRunner/{nameof(SettingsV6ToV7DisplayProfileWaitMigration)}: Failed to migrate Settings.json.");
                    return false;
                }
            }
        }

        private sealed class SettingsV7ToV8MetricsRetryMigration : IConfigMigrationRule
        {
            public string Name => "Settings v7 to v8 anonymous metrics retry";

            public bool Applies(MigrationContext context)
            {
                return string.Equals(context.GetSettingsFileVersion(), "7", StringComparison.OrdinalIgnoreCase);
            }

            public bool Apply(MigrationContext context)
            {
                try
                {
                    string backupFileName = CreateBackup(context.SettingsFileName, "v7-to-v8");
                    logger.Info($"ConfigMigrationRunner/{nameof(SettingsV7ToV8MetricsRetryMigration)}: Created Settings.json backup at {backupFileName}.");
                    JObject settings = context.GetSettingsObject();
                    if (settings == null)
                        return false;

                    if (settings.Property("ConsecutiveMetricsHeartbeatFailures") == null)
                        settings["ConsecutiveMetricsHeartbeatFailures"] = 0;

                    context.SettingsFile["SettingsFileVersion"] = ProgramSettings.CurrentProgramSettingsFileVersion;
                    context.SettingsFile["LastUpdated"] = DateTime.UtcNow;
                    context.MarkSettingsFileChanged();
                    return true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ConfigMigrationRunner/{nameof(SettingsV7ToV8MetricsRetryMigration)}: Failed to migrate Settings.json.");
                    return false;
                }
            }
        }
    }
}
