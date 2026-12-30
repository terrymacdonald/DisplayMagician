using DisplayMagicianShared;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Windows.Forms;


namespace DisplayMagician
{

    public struct SettingsFile
    {
        public string SettingsFileVersion;
        public DateTime LastUpdated;
        public ProgramSettings Settings;

        public override bool Equals(object obj) => obj is SettingsFile other && this.Equals(other);
        public bool Equals(SettingsFile other)
        => SettingsFileVersion.Equals(other.SettingsFileVersion) &&
           LastUpdated.Equals(other.LastUpdated) &&
           Settings.Equals(other.Settings);
        public override int GetHashCode()
        {
            return (SettingsFileVersion, LastUpdated, Settings).GetHashCode();
        }

        public static bool operator ==(SettingsFile lhs, SettingsFile rhs) => lhs.Equals(rhs);

        public static bool operator !=(SettingsFile lhs, SettingsFile rhs) => !(lhs == rhs);
    }

    public enum NotifyIconDoubleClickAction
    {
        DoNothing,
        MainForm,
        ShortcutLibraryForm,
        DisplayProfileForm
    }

    public class ProgramSettings
    {
        #region Class Variables
        // Other constants that are useful
        public const string CurrentProgramSettingsFileVersion = "5";
        public const string ProgramSettingsStorageJsonFileName = "Settings.json";
        public static string ProgramSettingsStorageJsonFullFileName = Path.Combine(Program.AppDataPath, ProgramSettingsStorageJsonFileName);
        public static string _programSettingsStorageJsonFullFileName = ProgramSettingsStorageJsonFullFileName;
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        #endregion

        #region Instance Variables
        private bool _startOnBootUp = false;
        private bool _minimiseOnStart = false;
        private bool _showSplashScreen = true;
        private bool _showMinimiseMessageInActionCenter = true;
        private bool _showStatusMessageInActionCenter = true;
        private bool _showMessageToasts = true;
        private bool _upgradeToPrereleases = false;
        private int _audioDeviceWaitSecs = 20;
        private int _displayProfileWaitSecs = 30;
        private int _displayProfileStepDelayMs = ProfileRepository.DefaultDisplayProfileStepDelayMs;
        private bool _upgradeEnabled = true;
        private bool _installDesktopContextMenu = true;
        private bool _wakeUpGpus = true;
        private string _logLevel = NLog.LogLevel.Warn.ToString();
        private string _displayMagicianVersion = null;
        private string _installId = "";
        private DateTime _installDate = DateTime.UtcNow;
        private DateTime? _nextClientSyncUtc;
        private DateTime? _lastSuccessfulClientSyncUtc;
        private int _consecutiveClientSyncFailures;
        private DateTime? _nextMetricsHeartbeatUtc;
        private int _consecutiveMetricsHeartbeatFailures;
        private string _lastMetricsReportedVersion;
        private bool _shareAnonymousUsageMetrics = true;
        private long _totalAnonymousMetricLaunches;
        private long _totalAnonymousMetricActiveMinutes;
        private List<HotkeyKeyboard> _keyboardHotkeys = new List<HotkeyKeyboard>();
        private List<HotkeyJoystick> _joystickHotkeys = new List<HotkeyJoystick>();
        private ScreenLayout _fovCalcScreenLayout = ScreenLayout.TripleScreen;
        private double _fovCalcScreenSize = 27;
        private ScreenMeasurementUnit _fovCalcScreenSizeUnit = ScreenMeasurementUnit.Inch;
        private ScreenAspectRatio _fovCalcAspectRatio = ScreenAspectRatio.SixteenByNine;
        private double _fovCalcAspectRatioX = 16;
        private double _fovCalcAspectRatioY = 9;
        private double _fovCalcDistanceToScreen = 56;
        private ScreenMeasurementUnit _fovCalcDistanceToScreenUnit = ScreenMeasurementUnit.CM; 
        private double _fovCalcBezelSize = 3;
        private ScreenMeasurementUnit _fovCalcBezelSizeUnit = ScreenMeasurementUnit.MM;
        private NotifyIconDoubleClickAction _notifyIconDoubleClickAction = NotifyIconDoubleClickAction.MainForm;
        private bool _shortcutLibraryFormMaximized = false;
        private int _shortcutLibraryFormWidth = 0;
        private int _shortcutLibraryFormHeight = 0;
        #endregion

        #region Class Properties
        [DefaultValue(0)]
        public string DisplayMagicianVersion
        {
            get 
            {
                if (_displayMagicianVersion == null)
                {
                    return Program.AppVersion;
                }
                return _displayMagicianVersion;
            }
            set
            {
                _displayMagicianVersion = value;
            }
        }

        [JsonIgnore]
        public bool HasStoredDisplayMagicianVersion
        {
            get
            {
                return !string.IsNullOrWhiteSpace(_displayMagicianVersion);
            }
        }

        public string InstallId
        {
            get
            {
                return _installId;
            }
            set
            {
                _installId = value;
            }
        }
        
        public DateTime InstallDate
        {
            get
            {
                return _installDate;
            }
            set
            {
                _installDate = value;
            }
        }

        public DateTime? NextClientSyncUtc { get => _nextClientSyncUtc; set => _nextClientSyncUtc = value?.ToUniversalTime(); }
        public DateTime? LastSuccessfulClientSyncUtc { get => _lastSuccessfulClientSyncUtc; set => _lastSuccessfulClientSyncUtc = value?.ToUniversalTime(); }
        public int ConsecutiveClientSyncFailures { get => _consecutiveClientSyncFailures; set => _consecutiveClientSyncFailures = Math.Max(0, value); }
        public DateTime? NextMetricsHeartbeatUtc { get => _nextMetricsHeartbeatUtc; set => _nextMetricsHeartbeatUtc = value?.ToUniversalTime(); }
        public int ConsecutiveMetricsHeartbeatFailures { get => _consecutiveMetricsHeartbeatFailures; set => _consecutiveMetricsHeartbeatFailures = Math.Max(0, value); }
        public string LastMetricsReportedVersion { get => _lastMetricsReportedVersion; set => _lastMetricsReportedVersion = value; }
        [DefaultValue(true)]
        public bool ShareAnonymousUsageMetrics { get => _shareAnonymousUsageMetrics; set => _shareAnonymousUsageMetrics = value; }
        public long TotalAnonymousMetricLaunches { get => _totalAnonymousMetricLaunches; set => _totalAnonymousMetricLaunches = Math.Max(0, value); }
        public long TotalAnonymousMetricActiveMinutes { get => _totalAnonymousMetricActiveMinutes; set => _totalAnonymousMetricActiveMinutes = Math.Max(0, value); }

        [DefaultValue(false)]
        public bool StartOnBootUp
        {
            get
            {
                return _startOnBootUp;
            }
            set
            {
                _startOnBootUp = value;
            }
        }

        [DefaultValue(true)]
        public bool ShowSplashScreen
        {
            get
            {
                return _showSplashScreen;
            }
            set
            {
                _showSplashScreen = value;
            }
        }

        [DefaultValue(true)]
        public bool ShowMinimiseMessageInActionCenter
        {
            get
            {
                return _showMinimiseMessageInActionCenter;
            }
            set
            {
                _showMinimiseMessageInActionCenter = value;
            }
        }

        [DefaultValue(true)]
        public bool ShowStatusMessageInActionCenter
        {
            get
            {
                return _showStatusMessageInActionCenter;
            }
            set
            {
                _showStatusMessageInActionCenter = value;               
            }
        }

        [DefaultValue(true)]
        public bool ShowMessageToasts
        {
            get
            {
                return _showMessageToasts;
            }
            set
            {
                _showMessageToasts = value;
            }
        }

        [DefaultValue(false)]
        public bool UpgradeToPreReleases
        {
            get
            {
                return _upgradeToPrereleases;
            }
            set
            {
                _upgradeToPrereleases = value;
            }
        }

        [DefaultValue(20)]
        public int AudioDeviceWaitSecs
        {
            get
            {
                return _audioDeviceWaitSecs;
            }
            set
            {
                _audioDeviceWaitSecs = value;
            }
        }

        [DefaultValue(30)]
        public int DisplayProfileWaitSecs
        {
            get
            {
                return _displayProfileWaitSecs;
            }
            set
            {
                _displayProfileWaitSecs = value;
            }
        }

        [DefaultValue(ProfileRepository.DefaultDisplayProfileStepDelayMs)]
        public int DisplayProfileStepDelayMs
        {
            get => _displayProfileStepDelayMs;
            set
            {
                if (value < 0 || value > ProfileRepository.MaxDisplayProfileStepDelayMs)
                    throw new ArgumentOutOfRangeException(nameof(value), value, "Display profile step delay must be between 0 and 5000 ms.");
                _displayProfileStepDelayMs = value;
            }
        }

        [DefaultValue(true)]
        public bool UpgradeEnabled
        {
            get
            {
                return _upgradeEnabled;
            }
            set
            {
                _upgradeEnabled = value;
            }
        }

        [DefaultValue(NotifyIconDoubleClickAction.MainForm)]
        public NotifyIconDoubleClickAction NotifyIconDoubleClickAction
        {
            get
            {
                return _notifyIconDoubleClickAction;
            }
            set
            {
                _notifyIconDoubleClickAction = value;
            }
        }

        [DefaultValue(false)]
        public bool MinimiseOnStart {
            get
            {
                return _minimiseOnStart;
            }
            set 
            {
                _minimiseOnStart = value;
            } 
        }

        [DefaultValue(true)]
        public bool InstallDesktopContextMenu
        {
            get
            {
                return _installDesktopContextMenu;
            }
            set
            {
                _installDesktopContextMenu = value;
            }
        }

        [DefaultValue("warn")]
        public string LogLevel
        {
            get
            {
                return _logLevel;
            }
            set
            {

                switch (value?.ToUpperInvariant())
                {
                    case "TRACE":
                        _logLevel = NLog.LogLevel.Trace.ToString();
                        break;
                    case "DEBUG":
                        _logLevel = NLog.LogLevel.Debug.ToString();
                        break;
                    case "INFO":
                        _logLevel = NLog.LogLevel.Info.ToString();
                        break;
                    case "WARN":
                        _logLevel = NLog.LogLevel.Warn.ToString();
                        break;
                    case "ERROR":
                        _logLevel = NLog.LogLevel.Error.ToString();
                        break;
                    case "FATAL":
                        _logLevel = NLog.LogLevel.Fatal.ToString();
                        break;
                    default:
                        _logLevel = NLog.LogLevel.Warn.ToString();
                        break;

                }
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Settings loading and editing replace the complete KeyboardHotkeys list.")]
        public List<HotkeyKeyboard> KeyboardHotkeys
        {
            get
            {
                return _keyboardHotkeys;
            }
            set
            {
                _keyboardHotkeys = value ?? new List<HotkeyKeyboard>();
            }
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Settings loading and editing replace the complete JoystickHotkeys list.")]
        public List<HotkeyJoystick> JoystickHotkeys
        {
            get
            {
                return _joystickHotkeys;
            }
            set
            {
                _joystickHotkeys = value ?? new List<HotkeyJoystick>();
            }
        }

        [DefaultValue(ScreenLayout.TripleScreen)]
        public ScreenLayout FovCalcScreenLayout
        {
            get
            {
                return _fovCalcScreenLayout;
            }
            set
            {
                _fovCalcScreenLayout = value;
            }
        }

        [DefaultValue(27)]
        public double FovCalcScreenSize
        {
            get
            {
                return _fovCalcScreenSize;
            }
            set
            {
                _fovCalcScreenSize = value;
            }
        }

        [DefaultValue(ScreenMeasurementUnit.Inch)]
        public ScreenMeasurementUnit FovCalcScreenSizeUnit
        {
            get
            {
                return _fovCalcScreenSizeUnit;
            }
            set
            {
                _fovCalcScreenSizeUnit = value;
            }
        }

        [DefaultValue(ScreenAspectRatio.SixteenByNine)]
        public ScreenAspectRatio FovCalcAspectRatio
        {
            get
            {
                return _fovCalcAspectRatio;
            }
            set
            {
                _fovCalcAspectRatio = value;
            }
        }

        [DefaultValue(16)]
        public double FovCalcAspectRatioX
        {
            get
            {
                return _fovCalcAspectRatioX;
            }
            set
            {
                _fovCalcAspectRatioX = value;
            }
        }

        [DefaultValue(9)]
        public double FovCalcAspectRatioY
        {
            get
            {
                return _fovCalcAspectRatioY;
            }
            set
            {
                _fovCalcAspectRatioY = value;
            }
        }

        [DefaultValue(56)]
        public double FovCalcDistanceToScreen
        {
            get
            {
                return _fovCalcDistanceToScreen;
            }
            set
            {
                _fovCalcDistanceToScreen = value;
            }
        }

        [DefaultValue(ScreenMeasurementUnit.CM)]
        public ScreenMeasurementUnit FovCalcDistanceToScreenUnit
        {
            get
            {
                return _fovCalcDistanceToScreenUnit;
            }
            set
            {
                _fovCalcDistanceToScreenUnit = value;
            }
        }

        [DefaultValue(3)]
        public double FovCalcBezelSize
        {
            get
            {
                return _fovCalcBezelSize;
            }
            set
            {
                _fovCalcBezelSize = value;
            }
        }

        [DefaultValue(ScreenMeasurementUnit.MM)]
        public ScreenMeasurementUnit FovCalcBezelSizeUnit
        {
            get
            {
                return _fovCalcBezelSizeUnit;
            }
            set
            {
                _fovCalcBezelSizeUnit = value;
            }
        }

        [DefaultValue(true)]
        public bool WakeUpGpus
        {
            get
            {
                return _wakeUpGpus;
            }
            set
            {
                _wakeUpGpus = value;
            }
        }

        [DefaultValue(false)]
        public bool ShortcutLibraryFormMaximized
        {
            get
            {
                return _shortcutLibraryFormMaximized;
            }
            set
            {
                _shortcutLibraryFormMaximized = value;
            }
        }

        [DefaultValue(0)]
        public int ShortcutLibraryFormWidth
        {
            get
            {
                return _shortcutLibraryFormWidth;
            }
            set
            {
                _shortcutLibraryFormWidth = value;
            }
        }

        [DefaultValue(0)]
        public int ShortcutLibraryFormHeight
        {
            get
            {
                return _shortcutLibraryFormHeight;
            }
            set
            {
                _shortcutLibraryFormHeight = value;
            }
        }

        #endregion

        #region Class Methods

        public bool EnsureInstallIdentity(bool resetInstallDate)
        {
            bool changed = false;

            if (string.IsNullOrWhiteSpace(_installId))
            {
                _installId = Guid.NewGuid().ToString();
                changed = true;
            }

            if (resetInstallDate || _installDate == DateTime.MinValue)
            {
                _installDate = DateTime.UtcNow;
                changed = true;
            }

            return changed;
        }

        public static ProgramSettings LoadSettings()
        {
            try
            {
                if (!File.Exists(_programSettingsStorageJsonFullFileName))
                {
                    ProgramSettings defaults = new ProgramSettings();
                    return defaults.SaveSettings() ? defaults : null;
                }

                return ReadSettings(File.ReadAllText(_programSettingsStorageJsonFullFileName, AtomicFile.JsonEncoding));
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"ProgramSettings/LoadSettings: Could not read {_programSettingsStorageJsonFullFileName}.");
                return null;
            }
        }

        internal static ProgramSettings ReadSettings(string json)
        {
            JObject root = JObject.Parse(json);
            string version = root["SettingsFileVersion"]?.ToString();
            if (version != ConfigMigrationRunner.LegacyFileVersion && version != ConfigMigrationRunner.PreviousSettingsFileVersion && version != CurrentProgramSettingsFileVersion)
                throw new InvalidDataException($"Unsupported settings file version {version}.");
            JToken settings = root["Settings"];
            if (settings is not JObject)
                throw new InvalidDataException("The file did not contain a settings object.");

            JsonSerializer serializer = JsonSerializer.Create(new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Populate,
                TypeNameHandling = TypeNameHandling.Auto,
                SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                ObjectCreationHandling = ObjectCreationHandling.Replace,
            });
            return settings.ToObject<ProgramSettings>(serializer);
        }

        internal static readonly object SettingsWriteLock = new object();

        public bool SaveSettings() => UpdateAndSave(null);

        internal bool UpdateAndSave(Action<ProgramSettings> update)
        {
            lock (SettingsWriteLock)
            {
                try
                {
                    update?.Invoke(this);
                    DisplayMagicianVersion = Program.AppVersion;
                    SettingsFile file = new SettingsFile
                    {
                        SettingsFileVersion = CurrentProgramSettingsFileVersion,
                        LastUpdated = DateTime.UtcNow,
                        Settings = this,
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
                    AtomicFile.WriteAllText(_programSettingsStorageJsonFullFileName, json, AtomicFile.JsonEncoding, candidate => ReadSettings(candidate));
                    return true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ProgramSettings/SaveSettings: Could not save {_programSettingsStorageJsonFullFileName}.");
                    return false;
                }
            }
        }

        #endregion
    }


}
