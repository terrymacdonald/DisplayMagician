using DisplayMagicianShared;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DisplayMagician.Processes;

namespace DisplayMagician
{
    internal static class ConfigMigrationRunner
    {
        internal const string LegacyFileVersion = "3";
        internal const string PreviousSettingsFileVersion = "4";

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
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

        public enum MigrationStatus
        {
            Success,
            NoSettingsFile,
            InvalidJson,
            UnsupportedVersion,
            MissingSettingsObject,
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

        public static MigrationResult RunMigrationsDetailed()
        {
            string settingsFileName = ProgramSettings.ProgramSettingsStorageJsonFullFileName;
            try
            {
                ProfileRepository.MigrateIntelProfileCaptureVersion();
                if (!File.Exists(settingsFileName))
                {
                    logger.Trace($"ConfigMigrationRunner/RunMigrationsDetailed: No settings migration is needed because {settingsFileName} does not exist.");
                    return new MigrationResult(MigrationStatus.NoSettingsFile);
                }

                JObject settingsFile = JObject.Parse(File.ReadAllText(settingsFileName, AtomicFile.JsonEncoding));
                string version = settingsFile["SettingsFileVersion"]?.ToString();
                if (version != LegacyFileVersion && version != PreviousSettingsFileVersion && version != ProgramSettings.CurrentProgramSettingsFileVersion)
                {
                    string message = $"Unsupported Settings.json file version '{version ?? "unversioned"}'. Expected '{LegacyFileVersion}', '{PreviousSettingsFileVersion}' or '{ProgramSettings.CurrentProgramSettingsFileVersion}'.";
                    logger.Error($"ConfigMigrationRunner/RunMigrationsDetailed: {message} File: {settingsFileName}.");
                    return new MigrationResult(MigrationStatus.UnsupportedVersion, message);
                }

                if (settingsFile["Settings"] is not JObject settings)
                {
                    string message = $"Settings.json file version '{version}' did not contain a Settings object.";
                    logger.Error($"ConfigMigrationRunner/RunMigrationsDetailed: {message} File: {settingsFileName}.");
                    return new MigrationResult(MigrationStatus.MissingSettingsObject, message);
                }

                if (version == LegacyFileVersion)
                    return MigrateLegacySettings(settingsFileName, settingsFile, settings);
                if (version == PreviousSettingsFileVersion)
                    MigratePreviousSettings(settingsFileName, settingsFile, settings);
                return new MigrationResult(MigrationStatus.Success);
            }
            catch (Exception ex) when (ex is JsonReaderException or DecoderFallbackException)
            {
                logger.Error(ex, $"ConfigMigrationRunner/RunMigrationsDetailed: Could not read JSON while migrating {settingsFileName}.");
                return new MigrationResult(MigrationStatus.InvalidJson, "DisplayMagician could not read JSON while migrating the settings.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"ConfigMigrationRunner/RunMigrationsDetailed: Could not migrate configuration from {settingsFileName}.");
                return new MigrationResult(MigrationStatus.UnexpectedError, $"Could not migrate configuration from {settingsFileName}.");
            }
        }

        internal static void MigratePreviousSettings(string settingsFileName, JObject settingsFile, JObject settings)
        {
            ProgramSettings.ReadSettings(settingsFile.ToString(Formatting.None));
            string backup = CreateLegacyBackup(settingsFileName, PreviousSettingsFileVersion);
            logger.Info($"ConfigMigrationRunner/MigratePreviousSettings: Backed up {settingsFileName} at {backup}.");
            if (settings[nameof(ProgramSettings.DisplayProfileStepDelayMs)] == null || settings[nameof(ProgramSettings.DisplayProfileStepDelayMs)].Type == JTokenType.Null)
                settings[nameof(ProgramSettings.DisplayProfileStepDelayMs)] = ProfileRepository.DefaultDisplayProfileStepDelayMs;
            settingsFile["SettingsFileVersion"] = ProgramSettings.CurrentProgramSettingsFileVersion;
            settingsFile["LastUpdated"] = DateTime.UtcNow;
            AtomicFile.WriteAllText(settingsFileName, settingsFile.ToString(Formatting.None), AtomicFile.JsonEncoding,
                json => ProgramSettings.ReadSettings(json), preserveBackup: true);
        }

        private static MigrationResult MigrateLegacySettings(string settingsFileName, JObject settingsFile, JObject settings)
        {
            ProgramSettings.ReadSettings(settingsFile.ToString(Formatting.None));
            string backup = CreateLegacyBackup(settingsFileName);
            logger.Info($"ConfigMigrationRunner/MigrateLegacySettings: Backed up {settingsFileName} at {backup}.");

            foreach (string field in LegacyHotkeyFieldNames)
                settings.Remove(field);
            settings["KeyboardHotkeys"] = new JArray();
            settings["JoystickHotkeys"] = new JArray();
            SplitDonationSettings(settings);

            List<MigrationNotice> notices = new List<MigrationNotice>();
            bool shortcutsMigrated = false;
            string shortcutsFileName = Path.Combine(Program.AppShortcutPath, "Shortcuts.json");
            try
            {
                shortcutsMigrated = MigrateLegacyShortcuts(shortcutsFileName, notices);
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"ConfigMigrationRunner/MigrateLegacySettings: Could not migrate {shortcutsFileName}.");
                notices.Add(new MigrationNotice("Some game shortcuts could not be migrated",
                    "DisplayMagician was not able to migrate your Game Shortcuts. You may need to create a new Game Shortcut JSON file if the Game Shortcuts library does not open."));
            }

            bool profilesRetired = ProfileRepository.RetireLegacyDisplayProfiles();
            if (settings[nameof(ProgramSettings.DisplayProfileStepDelayMs)] == null || settings[nameof(ProgramSettings.DisplayProfileStepDelayMs)].Type == JTokenType.Null)
                settings[nameof(ProgramSettings.DisplayProfileStepDelayMs)] = ProfileRepository.DefaultDisplayProfileStepDelayMs;
            settingsFile["SettingsFileVersion"] = ProgramSettings.CurrentProgramSettingsFileVersion;
            settingsFile["LastUpdated"] = DateTime.UtcNow;
            AtomicFile.WriteAllText(settingsFileName, settingsFile.ToString(Formatting.None), AtomicFile.JsonEncoding,
                json => ProgramSettings.ReadSettings(json), preserveBackup: true);

            string summary = "Your settings were migrated and incompatible settings from the legacy configuration, such as hotkeys, were removed. A settings backup is in the DisplayMagician data folder.";
            if (profilesRetired)
                summary += " Your Display Profiles were removed as they are incompatible with this version of DisplayMagician and they will need to be recreated. Update your Game Shortcuts with the new Display Profiles once you have created them.";
            if (shortcutsMigrated)
                summary += " Shortcuts were migrated to the latest version and their audio profile assignments were reset. Edit the Game Shortcuts to make sure that they use valid Display Profiles and audio settings.";
            notices.Add(new MigrationNotice("Your DisplayMagician data was migrated", summary));
            return new MigrationResult(MigrationStatus.Success, notices: notices);
        }

        internal static bool MigrateLegacyShortcuts(string fileName, List<MigrationNotice> notices = null)
        {
            if (!File.Exists(fileName))
                return false;

            if (JToken.Parse(File.ReadAllText(fileName, AtomicFile.JsonEncoding)) is not JObject file
                || file["ShortcutFileVersion"]?.ToString() != LegacyFileVersion)
                return false;

            JToken entries = file["Shortcuts"];
            JArray shortcuts = entries as JArray ?? (entries as JObject)?["$values"] as JArray;
            if (shortcuts == null || shortcuts.Any(item => item is not JObject))
                throw new InvalidDataException("The legacy Shortcuts.json file did not contain a valid shortcut collection.");

            foreach (JObject shortcut in shortcuts.Cast<JObject>())
            {
                // Keep the old display profile ID so the user can see which shortcuts need to be reassigned.
                shortcut["AudioProfileUUID"] = AudioProfileItem.SkipAudioProfilesChangeUUID;
                shortcut["OverrideAudioSpeakerVolume"] = false;
                shortcut["OverrideAudioMicrophoneVolume"] = false;
                shortcut.Remove("Hotkey");
                foreach (string field in LegacyShortcutAudioFieldNames)
                    shortcut.Remove(field);
            }

            MigrateShortcutCommandFields(file, notices ?? new List<MigrationNotice>());
            string backup = CreateLegacyBackup(fileName);
            logger.Info($"ConfigMigrationRunner/MigrateLegacyShortcuts: Backed up {fileName} at {backup}.");
            file["ShortcutFileVersion"] = ShortcutRepository.CurrentShortcutFileVersion;
            file["LastUpdated"] = DateTime.UtcNow;
            AtomicFile.WriteAllText(fileName, file.ToString(Formatting.None), AtomicFile.JsonEncoding, validate: null, preserveBackup: true);
            return true;
        }

        internal static IReadOnlyList<MigrationNotice> MigrateExecutableCommands(string fileName)
        {
            List<MigrationNotice> notices = new List<MigrationNotice>();
            if (!File.Exists(fileName))
                return notices;
            JObject file = JObject.Parse(File.ReadAllText(fileName, AtomicFile.JsonEncoding));
            string version = file["ShortcutFileVersion"]?.ToString();
            if (version == ShortcutRepository.CurrentShortcutFileVersion)
                return notices;
            if (version != ShortcutRepository.PreviousShortcutFileVersion)
                throw new InvalidDataException($"Cannot migrate executable commands from shortcut file version '{version}'.");

            MigrateShortcutCommandFields(file, notices);
            string backup = CreateLegacyBackup(fileName, version);
            file["ShortcutFileVersion"] = ShortcutRepository.CurrentShortcutFileVersion;
            file["LastUpdated"] = DateTime.UtcNow;
            AtomicFile.WriteAllText(fileName, file.ToString(Formatting.None), AtomicFile.JsonEncoding,
                json => JObject.Parse(json), preserveBackup: true);
            logger.Info($"ConfigMigrationRunner/MigrateExecutableCommands: Migrated {fileName}; original data is backed up at {backup}.");
            notices.Insert(0, new MigrationNotice("Game shortcut commands migrated",
                $"Executable paths and embedded command-line arguments were checked and safely separated where possible. Your original shortcuts are backed up at {backup}."));
            return notices;
        }

        private static void MigrateShortcutCommandFields(JObject file, List<MigrationNotice> notices)
        {
            JToken entries = file["Shortcuts"];
            JArray shortcuts = entries as JArray ?? (entries as JObject)?["$values"] as JArray;
            if (shortcuts == null || shortcuts.Any(item => item is not JObject))
                throw new InvalidDataException("The shortcut file did not contain a valid shortcut collection.");
            foreach (JObject shortcut in shortcuts.Cast<JObject>())
            {
                string name = shortcut["Name"]?.ToString() ?? shortcut["UUID"]?.ToString() ?? "Unnamed shortcut";
                MigrateCommandFields(shortcut, "ExecutableNameAndPath", "ExecutableArguments", "ExecutableArgumentsRequired",
                    $"{name}: executable to start", notices);
                foreach (string field in new[] { "StartPrograms", "AfterPrograms", "StopPrograms" })
                {
                    JToken collection = shortcut[field];
                    if (collection == null || collection.Type == JTokenType.Null)
                        continue;
                    JArray programs = collection as JArray ?? (collection as JObject)?["$values"] as JArray;
                    if (programs == null || programs.Any(item => item is not JObject))
                        throw new InvalidDataException($"Shortcut '{name}' has an invalid {field} collection.");
                    foreach (JObject program in programs.Cast<JObject>())
                    {
                        string context = $"{name}: {field} #{program["Priority"]}";
                        if (field != "StopPrograms")
                        {
                            if (!String.IsNullOrWhiteSpace(program["ApplicationId"]?.ToString()))
                                continue;
                            MigrateCommandFields(program, "Executable", "Arguments", "ExecutableArgumentsRequired", context, notices);
                        }
                        else
                        {
                            string executable = program["Executable"]?.ToString();
                            if (String.IsNullOrWhiteSpace(executable))
                                continue;
                            if (ProcessUtils.TryResolveExecutable(executable, out string path))
                                program["Executable"] = path;
                            else
                            {
                                string message = $"{context}: '{executable}' was preserved because it could not be resolved. Stop Program selects a process to stop, not a command to execute. Use Choose to select the target program.";
                                logger.Warn($"ConfigMigrationRunner/MigrateShortcutCommandFields: {message}");
                                notices.Add(new MigrationNotice("A stop program needs attention", message));
                            }
                        }
                    }
                }
            }
        }

        private static void MigrateCommandFields(JObject entry, string executableField, string argumentsField, string enabledField,
            string context, List<MigrationNotice> notices)
        {
            string command = entry[executableField]?.ToString();
            if (String.IsNullOrWhiteSpace(command))
                return;
            if (Uri.TryCreate(command, UriKind.Absolute, out Uri target) && !target.IsFile)
                return; // Existing shell activation targets are not executable command lines.
            if (!ProcessUtils.TrySplitExecutableCommand(command, out string path, out string arguments, out string failure))
            {
                string message = $"{context}: '{command}' was preserved. {failure} Use Choose to select the executable and enter its arguments separately.";
                logger.Warn($"ConfigMigrationRunner/MigrateCommandFields: {message}");
                notices.Add(new MigrationNotice("A program command needs attention", message));
                return;
            }
            if (arguments.Length > 0 && !String.IsNullOrWhiteSpace(entry[argumentsField]?.ToString()))
            {
                string message = $"{context}: '{command}' was preserved because the arguments field is already populated. Resolve the conflict before saving.";
                logger.Warn($"ConfigMigrationRunner/MigrateCommandFields: {message}");
                notices.Add(new MigrationNotice("A program command needs attention", message));
                return;
            }
            entry[executableField] = path;
            if (arguments.Length > 0)
            {
                entry[argumentsField] = arguments;
                entry[enabledField] = true;
            }
        }

        private static void SplitDonationSettings(JObject settings)
        {
            string fileName = DonationSettings.DonationSettingsStorageJsonFullFileName;
            JObject file;
            try
            {
                file = AtomicFile.ReadWithBackup(fileName, AtomicFile.JsonEncoding, DonationSettings.ReadSettingsDocument, _ => true) ?? new JObject();
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or DecoderFallbackException)
            {
                logger.Warn(ex, $"ConfigMigrationRunner/SplitDonationSettings: Could not read {fileName}. Migrating donation data from Settings.json.");
                file = new JObject();
            }

            JProperty donationProperty = file.Property(nameof(DonationSettingsFile.DonationSettings), StringComparison.OrdinalIgnoreCase);
            JObject donationSettings = donationProperty?.Value as JObject ?? new JObject();
            foreach (string field in DonationFieldNames)
            {
                JToken oldValue = settings[field];
                if ((donationSettings[field] == null || donationSettings[field].Type == JTokenType.Null)
                    && oldValue != null && oldValue.Type != JTokenType.Null)
                    donationSettings[field] = oldValue.DeepClone();

                settings.Remove(field);
            }

            foreach (JProperty defaultProperty in JObject.FromObject(new DonationSettings()).Properties())
            {
                JToken current = donationSettings[defaultProperty.Name];
                if (current == null || current.Type == JTokenType.Null)
                    donationSettings[defaultProperty.Name] = defaultProperty.Value.DeepClone();
            }

            file["DonationSettingsFileVersion"] = DonationSettings.CurrentDonationSettingsFileVersion;
            file["LastUpdated"] = DateTime.UtcNow;
            if (donationProperty == null)
                file[nameof(DonationSettingsFile.DonationSettings)] = donationSettings;

            AtomicFile.WriteAllText(fileName, file.ToString(Formatting.None), AtomicFile.JsonEncoding,
                json => DonationSettings.ReadSettingsDocument(json));
        }

        private static string CreateLegacyBackup(string fileName, string version = LegacyFileVersion)
        {
            string backup = $"{fileName}.v{version}-legacy.bak";
            if (File.Exists(backup))
                backup = $"{fileName}.v{version}-legacy.{Guid.NewGuid():N}.bak";

            File.Copy(fileName, backup);
            return backup;
        }
    }
}
