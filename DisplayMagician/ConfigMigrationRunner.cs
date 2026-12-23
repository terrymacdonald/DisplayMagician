using DisplayMagicianShared;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DisplayMagician
{
    internal static class ConfigMigrationRunner
    {
        internal const string LegacyFileVersion = "3";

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
            if (!File.Exists(settingsFileName))
            {
                logger.Trace($"ConfigMigrationRunner/RunMigrationsDetailed: No settings migration is needed because {settingsFileName} does not exist.");
                return new MigrationResult(MigrationStatus.NoSettingsFile);
            }

            try
            {
                JObject settingsFile = JObject.Parse(File.ReadAllText(settingsFileName, AtomicFile.JsonEncoding));
                string version = settingsFile["SettingsFileVersion"]?.ToString();
                if (version != LegacyFileVersion && version != ProgramSettings.CurrentProgramSettingsFileVersion)
                {
                    string message = $"Unsupported Settings.json file version '{version ?? "unversioned"}'. Expected '{LegacyFileVersion}' or '{ProgramSettings.CurrentProgramSettingsFileVersion}'.";
                    logger.Error($"ConfigMigrationRunner/RunMigrationsDetailed: {message} File: {settingsFileName}.");
                    return new MigrationResult(MigrationStatus.UnsupportedVersion, message);
                }

                if (settingsFile["Settings"] is not JObject settings)
                {
                    string message = $"Settings.json file version '{version}' did not contain a Settings object.";
                    logger.Error($"ConfigMigrationRunner/RunMigrationsDetailed: {message} File: {settingsFileName}.");
                    return new MigrationResult(MigrationStatus.MissingSettingsObject, message);
                }

                return version == LegacyFileVersion
                    ? MigrateLegacySettings(settingsFileName, settingsFile, settings)
                    : new MigrationResult(MigrationStatus.Success);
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
                shortcutsMigrated = MigrateLegacyShortcuts(shortcutsFileName);
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"ConfigMigrationRunner/MigrateLegacySettings: Could not migrate {shortcutsFileName}.");
                notices.Add(new MigrationNotice("Some game shortcuts could not be migrated",
                    "DisplayMagician was not able to migrate your Game Shortcuts. You may need to create a new Game Shortcut JSON file if the Game Shortcuts library does not open."));
            }

            bool profilesRetired = ProfileRepository.RetireLegacyDisplayProfiles();
            settingsFile["SettingsFileVersion"] = ProgramSettings.CurrentProgramSettingsFileVersion;
            settingsFile["LastUpdated"] = DateTime.UtcNow;
            AtomicFile.WriteAllText(settingsFileName, settingsFile.ToString(Formatting.None), AtomicFile.JsonEncoding,
                json => ProgramSettings.ReadSettings(json), preserveBackup: true);

            string summary = "Your settings were migrated and incompatible settings from the legacy configuration, such as hotkeys, were removed. A settings backup is in the DisplayMagician data folder.";
            if (shortcutsMigrated)
                summary += " Shortcuts were migrated to the latest version and their audio profile assignments were reset. Reassign any display profiles marked missing in the Game Shortcut Library and check your audio settings.";
            if (profilesRetired)
                summary += " Your Display Profiles were removed as they are incompatible with this version of DisplayMagician and they will need to be recreated. Update your Game Shortcuts with the new Display Profiles once you have created them.";
            notices.Add(new MigrationNotice("Your DisplayMagician data was migrated", summary));
            return new MigrationResult(MigrationStatus.Success, notices: notices);
        }

        internal static bool MigrateLegacyShortcuts(string fileName)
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

            string backup = CreateLegacyBackup(fileName);
            logger.Info($"ConfigMigrationRunner/MigrateLegacyShortcuts: Backed up {fileName} at {backup}.");
            file["ShortcutFileVersion"] = ShortcutRepository.CurrentShortcutFileVersion;
            file["LastUpdated"] = DateTime.UtcNow;
            AtomicFile.WriteAllText(fileName, file.ToString(Formatting.None), AtomicFile.JsonEncoding, validate: null, preserveBackup: true);
            return true;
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

        private static string CreateLegacyBackup(string fileName)
        {
            string backup = $"{fileName}.v3-legacy.bak";
            if (File.Exists(backup))
                backup = $"{fileName}.v3-legacy.{Guid.NewGuid():N}.bak";

            File.Copy(fileName, backup);
            return backup;
        }
    }
}
