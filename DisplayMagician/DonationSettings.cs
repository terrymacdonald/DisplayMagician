using DisplayMagicianShared;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.ComponentModel;
using System.IO;
using System.Text;

namespace DisplayMagician
{
    public struct DonationSettingsFile
    {
        public string DonationSettingsFileVersion;
        public DateTime LastUpdated;
        public DonationSettings DonationSettings;
    }

    public class DonationSettings
    {
        public const string CurrentDonationSettingsFileVersion = "1";
        public const string DonationSettingsStorageJsonFileName = "Donation.json";
        public static string DonationSettingsStorageJsonFullFileName = Path.Combine(Program.AppDataPath, DonationSettingsStorageJsonFileName);

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        private DateTime _lastDonationDate = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private DateTime _lastDonateButtonAnimationDate = DateTime.UtcNow;
        private DateTime _lastDonationFormDate = DateTime.UtcNow;
        private int _numberOfDonations = 0;
        private int _numberOfStartsSinceLastDonationButtonAnimation = 0;
        private int _numberOfStartsSinceLastDonationForm = 0;
        private int _numberOfTimesRun = 0;
        private bool _saveAllowed = true;

        public DateTime LastDonationDate
        {
            get
            {
                return _lastDonationDate;
            }
            set
            {
                _lastDonationDate = value;
            }
        }

        public DateTime LastDonateButtonAnimationDate
        {
            get
            {
                return _lastDonateButtonAnimationDate;
            }
            set
            {
                _lastDonateButtonAnimationDate = value;
            }
        }

        [DefaultValue(0)]
        public int NumberOfStartsSinceLastDonationButtonAnimation
        {
            get
            {
                return _numberOfStartsSinceLastDonationButtonAnimation;
            }
            set
            {
                _numberOfStartsSinceLastDonationButtonAnimation = value;
            }
        }

        public DateTime LastDonationFormDate
        {
            get
            {
                return _lastDonationFormDate;
            }
            set
            {
                _lastDonationFormDate = value;
            }
        }

        [DefaultValue(0)]
        public int NumberOfStartsSinceLastDonationForm
        {
            get
            {
                return _numberOfStartsSinceLastDonationForm;
            }
            set
            {
                _numberOfStartsSinceLastDonationForm = value;
            }
        }

        [DefaultValue(0)]
        public int NumberOfTimesRun
        {
            get
            {
                return _numberOfTimesRun;
            }
            set
            {
                _numberOfTimesRun = value;
            }
        }

        [DefaultValue(0)]
        public int NumberOfDonations
        {
            get
            {
                return _numberOfDonations;
            }
            set
            {
                _numberOfDonations = value;
            }
        }

        public static DonationSettings LoadSettings()
        {
            try
            {
                DonationSettings saved = AtomicFile.ReadWithBackup(DonationSettingsStorageJsonFullFileName,
                    AtomicFile.JsonEncoding, ReadSettings, _ => true);
                if (saved != null)
                    return saved;

                DonationSettings defaults = new DonationSettings();
                defaults.SaveSettings();
                return defaults;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or NotSupportedException or DecoderFallbackException)
            {
                logger.Warn(ex, $"DonationSettings/LoadSettings: Could not read {DonationSettingsStorageJsonFullFileName}. Using in-memory defaults and preserving the file.");
                return new DonationSettings { _saveAllowed = false };
            }
        }

        internal static JObject ReadSettingsDocument(string json)
        {
            JObject document = JObject.Parse(json);
            string version = document.GetValue(nameof(DonationSettingsFile.DonationSettingsFileVersion), StringComparison.OrdinalIgnoreCase)?.ToString();
            if (!string.IsNullOrWhiteSpace(version) && version != CurrentDonationSettingsFileVersion)
                throw new NotSupportedException($"Unsupported donation settings version {version}.");
            if (document.GetValue(nameof(DonationSettingsFile.DonationSettings), StringComparison.OrdinalIgnoreCase) is not JObject)
                throw new InvalidDataException("The file did not contain a donation settings object.");
            return document;
        }

        private static DonationSettings ReadSettings(string json)
        {
            JsonSerializerSettings settings = new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Populate,
                TypeNameHandling = TypeNameHandling.Auto,
                SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                ObjectCreationHandling = ObjectCreationHandling.Replace,
            };
            DonationSettingsFile file = ReadSettingsDocument(json).ToObject<DonationSettingsFile>(JsonSerializer.Create(settings));
            return file.DonationSettings ?? throw new InvalidDataException("The file did not contain a donation settings object.");
        }

        public bool SaveSettings()
        {
            if (!_saveAllowed)
                return false;

            try
            {
                DonationSettingsFile file = new DonationSettingsFile
                {
                    DonationSettingsFileVersion = CurrentDonationSettingsFileVersion,
                    LastUpdated = DateTime.UtcNow,
                    DonationSettings = this
                };
                JsonSerializerSettings settings = new JsonSerializerSettings
                {
                    NullValueHandling = NullValueHandling.Include,
                    DefaultValueHandling = DefaultValueHandling.Include,
                    TypeNameHandling = TypeNameHandling.Auto,
                    SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                    ObjectCreationHandling = ObjectCreationHandling.Replace,
                };
                string json = JsonConvert.SerializeObject(file, Formatting.None, settings);
                AtomicFile.WriteAllText(DonationSettingsStorageJsonFullFileName, json, AtomicFile.JsonEncoding, candidate => ReadSettings(candidate));
                return true;
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"DonationSettings/SaveSettings: Could not save {DonationSettingsStorageJsonFullFileName}.");
                return false;
            }
        }
    }
}
