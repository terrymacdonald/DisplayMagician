using DisplayMagician.GameLibraries;
//using DisplayMagician.Resources;
using System.Drawing;
using DisplayMagicianShared;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Drawing.Drawing2D;
using IconLib;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using System.Text.RegularExpressions;
using TsudaKageyu;
using System.ComponentModel;
using DisplayMagician.AppLibraries;
using DisplayMagician.Processes;
using DisplayMagicianShared.NVIDIA;
using DisplayMagicianShared.Windows;

namespace DisplayMagician
{
    public enum ShortcutPermanence : int
    {
        Permanent = 0,
        Temporary = 1,
    }

    public enum ShortcutCategory : int
    {
        Executable = 0,
        Game = 1,
        NoGame = 2,
        Application = 3,
    }

    public enum ShortcutValidity : int
    {
        Valid = 0,
        Warning = 1,
        Error = 2,
    }

    public enum ProcessPriority : int
    {
        High = 2,
        AboveNormal = 1,
        Normal = 0,
        BelowNormal =-1,
        Idle = -24,
    }


    public struct StartProgram
    {
        public int Priority;
        public bool Disabled;
        public ProcessPriority ProcessPriority;
        public string Executable;
        public string ApplicationId;
        public string ApplicationName;
        public string Arguments;
        public bool ExecutableArgumentsRequired;
        public bool CloseOnFinish;
        public bool DontStartIfAlreadyRunning;
        public bool RunAsAdministrator;
        public int WaitAfterStartSecs;
    }

    public struct AfterProgram
    {
        public int Priority;
        public bool Disabled;
        public ProcessPriority ProcessPriority;
        public string Executable;
        public string Arguments;
        public bool ExecutableArgumentsRequired;
        public bool DontStartIfAlreadyRunning;
        public bool RunAsAdministrator;
        public int WaitAfterStartSecs;
    }

    public struct StopProgram
    {
        public int Priority;
        public bool Disabled;
        public string Executable;
        public bool RestartAfterwards;
        public ProcessPriority RestartProcessPriority;
        public bool RunAsAdministrator;
        public int WaitAfterStopSecs;
        public bool ForceClose;
    }

    public struct ExecutableShortcutData
    {
        public string DifferentExecutableToMonitor;
        public string ExecutableNameAndPath;
        public bool RunAsAdministrator;
        public int ExecutableTimeout;
        public string ExecutableArguments;
        public bool ExecutableArgumentsRequired;
        public bool ProcessNameToMonitorUsesExecutable;
        public ProcessPriority ProcessPriority;
    }

    public struct AppShortcutData
    {
        public App AppToUse;
        public string DifferentExecutableToMonitor;
        public bool RunAsAdministrator;
        public int ExecutableTimeout;
        public bool ProcessNameToMonitorUsesExecutable;
        public ProcessPriority ProcessPriority;
    }

    public struct GameShorcutData
    {
        public Game GameToPlay;
        public int StartTimeout;
        public string GameArguments;
        public bool GameArgumentsRequired;
        public string DifferentGameExeToMonitor;
        public bool MonitorDifferentGameExe;
        public ProcessPriority ProcessPriority;
    }

    public struct ShortcutError
    {
        public string Name;
        public ShortcutValidity Validity;
        public string Message;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Copies of this value share the bitmap with the selection and image list. Disposing one copy would invalidate the others.")]
    public struct ShortcutBitmap
    {
        public string UUID;
        public string Name;
        public int Order;
        public string Source;
        [JsonConverter(typeof(CustomBitmapConverter))]
        public Bitmap Image;
        public Size Size;

        public ShortcutBitmap()
        {
            UUID = "";
            Name = "";
            Order = 0;
            Source = "";
            Size = new Size(1, 1);
            Image = new Bitmap(1, 1);
        }

        public override bool Equals(object obj) => obj is ShortcutBitmap other && this.Equals(other);

        public bool Equals(ShortcutBitmap other)
        => Size.Equals(other.Size) &&
            Image.Equals(other.Image);

        public override int GetHashCode()
        {
            return (Size, Image).GetHashCode();
        }
        public static bool operator ==(ShortcutBitmap lhs, ShortcutBitmap rhs) => lhs.Equals(rhs);

        public static bool operator !=(ShortcutBitmap lhs, ShortcutBitmap rhs) => !(lhs == rhs);
    }

    public class ShortcutItem : IComparable
    {

        private string _profileUuid = "";
        private ProfileItem _profileToUse;
        private string _uuid = "";
        private string _name = "";
        private ShortcutCategory _category = ShortcutCategory.Game;
        private string _differentExecutableToMonitor;
        private string _applicationId = "";
        private string _applicationName = "";
        private SupportedAppLibraryType _applicationLibrary = SupportedAppLibraryType.Unknown;
        private App _application = null;
        private string _executableNameAndPath = "";
        private string _executableArguments = "";
        private bool _executableArgumentsRequired = false;
        private bool _runExeAsAdministrator = false;
        private bool _processNameToMonitorUsesExecutable = true;
        private ProcessPriority _processPriority = ProcessPriority.Normal;
        private string _gameAppId = "";
        private string _gameName = "";
        private SupportedGameLibraryType _gameLibrary = SupportedGameLibraryType.Unknown;
        private Game _game = null;
        private int _startTimeout = 60;
        private string _gameArguments = "";
        private bool _gameArgumentsRequired = false;
        private string _differentGameExeToMonitor = "";
        private bool _monitorDifferentGameExe = false;
        private string _audioProfileUUID = AudioProfileItem.SkipAudioProfilesChangeUUID;
        private bool _overrideAudioSpeakerVolume = false;
        private bool _overrideAudioMicrophoneVolume = false;
        private int _overrideAudioSpeakerVolumeLevel = 50;
        private int _overrideAudioMicrophoneVolumeLevel = 50;
        private AudioProfileItem _audioProfileToUse = null;
        private ShortcutPermanence _displayPermanence = ShortcutPermanence.Temporary;
        private ShortcutPermanence _audioPermanence = ShortcutPermanence.Temporary;
        private bool _autoName = true;
        private ShortcutValidity _isValid;
        private List<ShortcutError> _shortcutErrors = new List<ShortcutError>();
        private List<StartProgram> _startPrograms = new List<StartProgram> ();
        private List<AfterProgram> _afterPrograms = new List<AfterProgram>();
        private List<StopProgram> _stopPrograms = new List<StopProgram>();
        private Bitmap _shortcutBitmap, _originalBitmap;

#pragma warning disable CS3008 // Identifier is not CLS-compliant
        private string _originalIconPath;
        private ShortcutBitmap _selectedImage = new ShortcutBitmap();
        private List<ShortcutBitmap> _availableImages = new List<ShortcutBitmap>();
        public string _savedShortcutIconCacheFilename;
        private static ProfileItem _skipDisplayChangeProfile;
#pragma warning restore CS3008 // Identifier is not CLS-compliant

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public ShortcutItem()
        {
            // Create a new UUID for the shortcut if one wasn't created already
            if (String.IsNullOrWhiteSpace(_uuid))
                _uuid = Guid.NewGuid().ToString("D");

            // If there are no GameLibraries then choose executable instead
            if (!(UplayLibrary.GetLibrary().IsGameLibraryInstalled &&
                SteamLibrary.GetLibrary().IsGameLibraryInstalled &&
                GogLibrary.GetLibrary().IsGameLibraryInstalled &&
                EpicLibrary.GetLibrary().IsGameLibraryInstalled &&
                OriginLibrary.GetLibrary().IsGameLibraryInstalled))
            {
                _gameLibrary = SupportedGameLibraryType.Unknown;
                _gameName = "";
                _gameArguments = "";
                _category = ShortcutCategory.Executable;
            }
            // Autocreate a name for the shortcut if AutoName is on
            // (and if we have a profile to use)
            if (AutoName && _profileToUse is ProfileItem)
            {
                // If Autoname is on, and then lets autoname it!
                // That populates all the right things
                AutoSuggestShortcutName();
            }
        }

        public static Version Version
        {
            get => new Version(1, 0);
        }

        [DefaultValue("")]
        public string UUID
        {
            get
            {
                return _uuid;
            }
            set
            {
                string uuidV4Regex = @"[0-9A-F]{8}-[0-9A-F]{4}-4[0-9A-F]{3}-[89AB][0-9A-F]{3}-[0-9A-F]{12}";
                Match match = Regex.Match(value, uuidV4Regex, RegexOptions.IgnoreCase);
                if (match.Success)
                    _uuid = value;
            }
        }

        [DefaultValue("")]
        public string Name
        {
            get
            {
                return _name;
            }
            set
            {
                _name = value;
            }
        }

        [DefaultValue(true)]
        public bool AutoName
        {
            get
            {
                return _autoName;
            }
            set
            {
                _autoName = value;
            }
        }


        [JsonIgnore]
#pragma warning disable CS3003 // Type is not CLS-compliant
        public ProfileItem ProfileToUse {
#pragma warning restore CS3003 // Type is not CLS-compliant
            get
            {
                return _profileToUse;
            }
            set
            {
                if (value is ProfileItem)
                {
                    _profileToUse = value;
                    _profileUuid = _profileToUse.UUID;
                    // We should try to set the Profile
                    // And we rename the shortcut if the AutoName is on
                    if (AutoName)
                        AutoSuggestShortcutName();
                }
            }
        }

        [DefaultValue("")]
        public string ProfileUUID
        {
            get
            {
                return _profileUuid;
            }
            set
            {
                _profileUuid = value;
                _profileToUse = null;

                // The skip UUID is a special virtual profile.
                if (string.Equals(_profileUuid, ProfileItem.SkipDisplayChangeUUID, StringComparison.OrdinalIgnoreCase))
                {
                    _profileToUse = CreateSkipDisplayChangeProfile();
                    return;
                }

                // We try to find and set the ProfileToUse
                foreach (ProfileItem profileToTest in ProfileRepository.AllProfiles)
                {
                    if (profileToTest.UUID.Equals(_profileUuid, StringComparison.OrdinalIgnoreCase))
                        _profileToUse = profileToTest;
                }
            }
        }

        // Older No Game shortcuts can store Temporary, but there is no main process to wait for before reverting.
        [DefaultValue(ShortcutPermanence.Temporary)]
        public ShortcutPermanence DisplayPermanence
        {
            get
            {
                return Category == ShortcutCategory.NoGame ? ShortcutPermanence.Permanent : _displayPermanence;
            }

            set
            {
                _displayPermanence = value;
            }
        }

        [DefaultValue(ShortcutPermanence.Temporary)]
        public ShortcutPermanence AudioPermanence
        {
            get
            {
                return Category == ShortcutCategory.NoGame ? ShortcutPermanence.Permanent : _audioPermanence;
            }

            set
            {
                _audioPermanence = value;
            }
        }

        [DefaultValue(ShortcutCategory.Game)]
        public ShortcutCategory Category
        {
            get
            {
                return _category;
            }

            set
            {
                _category = value;
            }
        }

        [DefaultValue(ProcessPriority.Normal)]
        public ProcessPriority ProcessPriority
        {
            get
            {
                return _processPriority;
            }

            set
            {
                _processPriority = value;
            }
        }

        [DefaultValue("")]
        public string DifferentExecutableToMonitor
        {
            get
            {
                return _differentExecutableToMonitor;
            }

            set
            {
                if (value == null)
                {
                    _differentExecutableToMonitor = "";
                }
                else
                {
                    _differentExecutableToMonitor = value;
                }

            }
        }

        [DefaultValue("")]
        public string ApplicationId
        {
            get
            {
                return _applicationId;
            }

            set
            {
                _applicationId = value;

            }
        }

        [DefaultValue("")]
        public string ApplicationName
        {
            get
            {
                return _applicationName;
            }

            set
            {
                _applicationName = value;

            }
        }

        [DefaultValue(SupportedAppLibraryType.Unknown)]
        public SupportedAppLibraryType ApplicationLibrary
        {
            get
            {
                return _applicationLibrary;
            }

            set
            {
                _applicationLibrary = value;

            }
        }

        public App Application
        {
            get
            {
                return _application;
            }

            set
            {
                _application = value;

            }
        }

        [DefaultValue("")]
        public string ExecutableNameAndPath
        {
            get
            {
                return _executableNameAndPath;
            }

            set
            {
                _executableNameAndPath = value;

                // If the executableNameandPath is set then we also want to update the originalIconPath
                // so it's the path to the application. This will kick of the icon grabbing processes
                if (Category.Equals(ShortcutCategory.Executable))
                    _originalIconPath = value;

            }
        }

        [DefaultValue("")]
        public string ExecutableArguments
        {
            get
            {
                return _executableArguments;
            }

            set
            {
                _executableArguments = value;
            }
        }

        [DefaultValue(false)]
        public bool ExecutableArgumentsRequired
        {
            get
            {
                return _executableArgumentsRequired;
            }

            set
            {
                _executableArgumentsRequired = value;
            }
        }

        [DefaultValue(false)]
        public bool RunExeAsAdministrator
        {
            get
            {
                return _runExeAsAdministrator;
            }

            set
            {
                _runExeAsAdministrator = value;
            }
        }

        [DefaultValue(true)]
        public bool ProcessNameToMonitorUsesExecutable
        {
            get
            {
                return _processNameToMonitorUsesExecutable;
            }

            set
            {
                _processNameToMonitorUsesExecutable = value;
            }
        }

        [DefaultValue("")]
        public string GameAppId
        {
            get
            {
                return _gameAppId;
            }

            set
            {
                _gameAppId = value;
            }
        }

        [DefaultValue("")]
        public string GameName
        {
            get
            {
                return _gameName;
            }

            set
            {
                _gameName = value;
            }
        }

        [DefaultValue(SupportedGameLibraryType.Unknown)]
        public SupportedGameLibraryType GameLibrary
        {
            get
            {
                return _gameLibrary;
            }

            set
            {
                _gameLibrary = value;
            }
        }

        public Game Game
        {
            get
            {
                return _game;
            }

            set
            {
                _game = value;
            }
        }

        [DefaultValue(60)]
        public int StartTimeout
        {
            get
            {
                return _startTimeout;
            }

            set
            {
                _startTimeout = value;
            }
        }

        [DefaultValue("")]
        public string GameArguments
        {
            get
            {
                return _gameArguments;
            }

            set
            {
                if (value == null)
                {
                    _gameArguments = "";
                }
                else
                {
                    _gameArguments = value;
                }
            }
        }

        [DefaultValue(false)]
        public bool GameArgumentsRequired
        {
            get
            {
                return _gameArgumentsRequired;
            }

            set
            {
                _gameArgumentsRequired = value;
            }
        }

        [DefaultValue("")]
        public string DifferentGameExeToMonitor
        {
            get
            {
                return _differentGameExeToMonitor;
            }

            set
            {
                if (value == null)
                {
                    _differentGameExeToMonitor = "";
                }
                else
                {
                    _differentGameExeToMonitor = value;
                }
            }
        }

        [DefaultValue(false)]
        public bool MonitorDifferentGameExe
        {
            get
            {
                return _monitorDifferentGameExe;
            }

            set
            {
                _monitorDifferentGameExe = value;
            }
        }

        [JsonIgnore]
        public AudioProfileItem AudioProfileToUse
        {
            get
            {
                return _audioProfileToUse;
            }
            set
            {
                if (value is AudioProfileItem)
                {
                    _audioProfileToUse = value;
                    _audioProfileUUID = _audioProfileToUse.UUID ?? string.Empty;
                }
            }
        }

        [DefaultValue("")]
        public string AudioProfileUUID
        {
            get
            {
                return _audioProfileUUID;
            }
            set
            {
                _audioProfileUUID = value ?? string.Empty;
                _audioProfileToUse = null;

                // Only an assigned audio profile needs to be resolved from the repository.
                if (string.IsNullOrWhiteSpace(_audioProfileUUID) ||
                    string.Equals(_audioProfileUUID, AudioProfileItem.SkipAudioProfilesChangeUUID, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                // Try to find and set AudioProfileToUse from the repository
                foreach (AudioProfileItem profileToTest in AudioProfileRepository.AllAudioProfiles)
                {
                    if (profileToTest.UUID.Equals(_audioProfileUUID, StringComparison.OrdinalIgnoreCase))
                    {
                        _audioProfileToUse = profileToTest;
                        return;
                    }
                }
            }
        }

        [DefaultValue(false)]
        public bool OverrideAudioSpeakerVolume
        {
            get
            {
                return _overrideAudioSpeakerVolume;
            }
            set
            {
                _overrideAudioSpeakerVolume = value;
            }
        }

        [DefaultValue(false)]
        public bool OverrideAudioMicrophoneVolume
        {
            get
            {
                return _overrideAudioMicrophoneVolume;
            }

            set
            {
                _overrideAudioMicrophoneVolume = value;
            }
        }

        [DefaultValue(50)]
        public int OverrideAudioSpeakerVolumeLevel
        {
            get
            {
                return _overrideAudioSpeakerVolumeLevel;
            }
            set
            {
                _overrideAudioSpeakerVolumeLevel = Math.Clamp(value, 0, 100);
            }
        }

        [DefaultValue(50)]
        public int OverrideAudioMicrophoneVolumeLevel
        {
            get
            {
                return _overrideAudioMicrophoneVolumeLevel;
            }
            set
            {
                _overrideAudioMicrophoneVolumeLevel = Math.Clamp(value, 0, 100);
            }
        }

        [DefaultValue(default(List<StartProgram>))]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "The shortcut contract accepts replacement StartPrograms lists and normalizes null to an empty list.")]
        public List<StartProgram> StartPrograms
        {
            get
            {
                return _startPrograms;
            }

            set
            {
                _startPrograms = value ?? new List<StartProgram>();
            }
        }

        [DefaultValue(default(List<AfterProgram>))]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "The shortcut contract accepts replacement AfterPrograms lists and normalizes null to an empty list.")]
        public List<AfterProgram> AfterPrograms
        {
            get
            {
                return _afterPrograms;
            }

            set
            {
                _afterPrograms = value ?? new List<AfterProgram>();
            }
        }

        [DefaultValue(default(List<StopProgram>))]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "The shortcut contract accepts replacement StopPrograms lists and normalizes null to an empty list.")]
        public List<StopProgram> StopPrograms
        {
            get
            {
                return _stopPrograms;
            }

            set
            {
                _stopPrograms = value ?? new List<StopProgram>();
            }
        }

        [DefaultValue("")]
        public string OriginalIconPath {
            get
            {
                return _originalIconPath;
            }

            set
            {
                _originalIconPath = value;

                // And we do the same for the OriginalBitmap
                //_originalLargeBitmap = ToLargeBitmap(_originalIconPath);
            }
        }

        [DefaultValue(default(Bitmap))]
        [JsonConverter(typeof(CustomBitmapConverter))]
        public Bitmap OriginalLargeBitmap
        {
            get
            {
                return _originalBitmap;
            }

            set
            {
                _originalBitmap = value;

                // And we do the same for the Bitmap overlay, but only if the ProfileToUse is set
                //if (_profileToUse is ProfileItem)
                //    _shortcutBitmap = ToBitmapOverlay(_originalLargeBitmap, _profileToUse.ProfileTightestBitmap, 256, 256);

            }
        }

        [DefaultValue(default(Bitmap))]
        [JsonConverter(typeof(CustomBitmapConverter))]
        public Bitmap ShortcutBitmap
        {
            get
            {
                return _shortcutBitmap;
            }

            set
            {
                _shortcutBitmap = value;
            }
        }

        [DefaultValue("")]
        public string SavedShortcutIconCacheFilename
        {
            get
            {
                return _savedShortcutIconCacheFilename;
            }
            set
            {
                _savedShortcutIconCacheFilename = value;
            }
        }


        [JsonIgnore]
        public ShortcutValidity IsValid
        {
            get
            {
                return _isValid;
            }
            set
            {
                _isValid = value;
            }
        }

        [JsonIgnore]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "The caller supplies the current validation results.")]
        public List<ShortcutError> Errors
        {
            get
            {
                return _shortcutErrors;
            }
            set
            {
                _shortcutErrors = value;
            }
        }

        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Include)]
        public ShortcutBitmap SelectedImage
        {
            get
            {
                return _selectedImage;
            }

            set
            {
                _selectedImage = value;

            }
        }

        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Include)]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "The shortcut contract accepts replacement AvailableImages lists and normalizes null to an empty list.")]
        public List<ShortcutBitmap> AvailableImages
        {
            get
            {
                return _availableImages;
            }

            set
            {
                _availableImages = value ?? new List<ShortcutBitmap>();

            }
        }


        [JsonIgnore]
        public static ProfileItem SkipDisplayChangeProfile
        {
            get
            {
                if (_skipDisplayChangeProfile == null)
                {
                    _skipDisplayChangeProfile  = CreateSkipDisplayChangeProfile();
                }
                return _skipDisplayChangeProfile;
            }
        }

        public void UpdateNoGameShortcut(
            string name,
#pragma warning disable CS3001 // Argument type is not CLS-compliant
            ProfileItem profile,
#pragma warning restore CS3001 // Argument type is not CLS-compliant
            ShortcutPermanence displayPermanence,
            ShortcutPermanence audioPermanence,
            AudioProfileItem audioProfileToUse = null,
            bool overrideAudioSpeakerVolume = false,
            int overrideAudioSpeakerVolumeLevel = 50,
            bool overrideAudioMicrophoneVolume = false,
            int overrideAudioMicrophoneVolumeLevel = 50,
            List<StartProgram> startPrograms = null,
            List<AfterProgram> afterPrograms = null,
            List<StopProgram> stopPrograms = null,
            bool autoName = true,
            string uuid = ""
            )
        {
            if (!String.IsNullOrWhiteSpace(uuid))
                _uuid = uuid;
            _name = name;
            _category = ShortcutCategory.NoGame;
            _profileToUse = profile;
            _audioProfileToUse = audioProfileToUse;
            _audioProfileUUID = audioProfileToUse?.UUID ?? AudioProfileItem.SkipAudioProfilesChangeUUID;
            _displayPermanence = displayPermanence;
            _audioPermanence = audioPermanence;
            _overrideAudioSpeakerVolume = overrideAudioSpeakerVolume;
            _overrideAudioSpeakerVolumeLevel = overrideAudioSpeakerVolumeLevel;
            _overrideAudioMicrophoneVolume = overrideAudioMicrophoneVolume;
            _overrideAudioMicrophoneVolumeLevel = overrideAudioMicrophoneVolumeLevel;

            _autoName = autoName;
            StartPrograms = startPrograms;
            AfterPrograms = afterPrograms;
            StopPrograms = stopPrograms;
            _originalIconPath = "";

            // Now we need to find and populate the profileUuid
            _profileUuid = profile.UUID;
            _originalBitmap = profile.ProfileBitmap;
            _shortcutBitmap = profile.ProfileBitmap;

            // Empty out the unused shortcut data
            _executableNameAndPath = "";
            _executableArgumentsRequired = false;
            _executableArguments = "";
            _runExeAsAdministrator = false;
            _processNameToMonitorUsesExecutable = false;
            _differentExecutableToMonitor = "";

            _applicationId = "";
            _applicationName = "";
            _applicationLibrary = SupportedAppLibraryType.Unknown;
            _application = new App();

            _gameAppId = "";
            _gameArgumentsRequired = false;
            _gameArguments = "";
            _gameLibrary = SupportedGameLibraryType.Unknown;
            _game = new Game();
            _monitorDifferentGameExe = false;
            _differentGameExeToMonitor = "";
            _processPriority = ProcessPriority.Normal;
            _startTimeout = 60;

            ReplaceShortcutIconInCache();
            RefreshValidity();
        }

        public void UpdateGameShortcut(
            string name,
#pragma warning disable CS3001 // Argument type is not CLS-compliant
            ProfileItem profile,
#pragma warning restore CS3001 // Argument type is not CLS-compliant
            GameShorcutData game,
            ShortcutPermanence displayPermanence,
            ShortcutPermanence audioPermanence,
            string originalIconPath,
            ShortcutBitmap selectedImage,
            List<ShortcutBitmap> availableImages,
            AudioProfileItem audioProfileToUse = null,
            bool overrideAudioSpeakerVolume = false,
            int overrideAudioSpeakerVolumeLevel = 50,
            bool overrideAudioMicrophoneVolume = false,
            int overrideAudioMicrophoneVolumeLevel = 50,
            List<StartProgram> startPrograms = null,
            List<AfterProgram> afterPrograms = null,
            List<StopProgram> stopPrograms = null,
            bool autoName = true,
            string uuid = ""
            )
        {
            // Create a new UUID for the shortcut if one wasn't created already
            if (!String.IsNullOrWhiteSpace(uuid))
                _uuid = uuid;
            _name = name;
            _profileToUse = profile;
            _category = ShortcutCategory.Game;
            _gameAppId = game.GameToPlay.Id;
            _gameName = game.GameToPlay.Name;
            _gameLibrary = game.GameToPlay.GameLibraryType;
            _game = game.GameToPlay;
            _startTimeout = game.StartTimeout;
            _gameArguments = game.GameArguments;
            _gameArgumentsRequired = game.GameArgumentsRequired;
            _differentGameExeToMonitor = game.DifferentGameExeToMonitor;
            _monitorDifferentGameExe = game.MonitorDifferentGameExe;
            _processPriority = game.ProcessPriority;
            _audioProfileToUse = audioProfileToUse;
            _audioProfileUUID = audioProfileToUse?.UUID ?? AudioProfileItem.SkipAudioProfilesChangeUUID;
            _displayPermanence = displayPermanence;
            _audioPermanence = audioPermanence;
            _overrideAudioSpeakerVolume = overrideAudioSpeakerVolume;
            _overrideAudioSpeakerVolumeLevel = overrideAudioSpeakerVolumeLevel;
            _overrideAudioMicrophoneVolume = overrideAudioMicrophoneVolume;
            _overrideAudioMicrophoneVolumeLevel = overrideAudioMicrophoneVolumeLevel;
            _autoName = autoName;
            StartPrograms = startPrograms;
            AfterPrograms = afterPrograms;
            StopPrograms = stopPrograms;
            _originalIconPath = originalIconPath;
            _selectedImage = selectedImage;
            AvailableImages = availableImages;

            // Now we need to find and populate the profileUuid
            _profileUuid = profile.UUID;

            // We create the Bitmaps for the game
            _originalBitmap = selectedImage.Image;
            // Now we use the originalBitmap or userBitmap, and create the shortcutBitmap from it
            _shortcutBitmap = ImageUtils.MakeBitmapOverlay(_originalBitmap, _profileToUse.ProfileTightestBitmap, 256, 256);

            // Empty out the unused shortcut data
            _executableNameAndPath = "";
            _executableArgumentsRequired = false;
            _executableArguments = "";
            _runExeAsAdministrator = false;
            _processNameToMonitorUsesExecutable = false;
            _differentExecutableToMonitor = "";

            _applicationId = "";
            _applicationName = "";
            _applicationLibrary = SupportedAppLibraryType.Unknown;
            _application = new App();

            ReplaceShortcutIconInCache();
            RefreshValidity();
        }

        public void UpdateExecutableShortcut(
            string name,
#pragma warning disable CS3001 // Argument type is not CLS-compliant
            ProfileItem profile,
#pragma warning restore CS3001 // Argument type is not CLS-compliant
            ExecutableShortcutData executable,
            ShortcutPermanence displayPermanence,
            ShortcutPermanence audioPermanence,
            string originalIconPath,
            ShortcutBitmap selectedImage,
            List<ShortcutBitmap> availableImages,
            AudioProfileItem audioProfileToUse = null,
            bool overrideAudioSpeakerVolume = false,
            int overrideAudioSpeakerVolumeLevel = 50,
            bool overrideAudioMicrophoneVolume = false,
            int overrideAudioMicrophoneVolumeLevel = 50,
            List<StartProgram> startPrograms = null,
            List<AfterProgram> afterPrograms = null,
            List<StopProgram> stopPrograms = null,
            bool autoName = true,
            string uuid = ""
            )
        {
            if (!String.IsNullOrWhiteSpace(uuid))
                _uuid = uuid;
            _name = name;
            _profileToUse = profile;
            _category = ShortcutCategory.Executable;
            _differentExecutableToMonitor = executable.DifferentExecutableToMonitor;
            _executableNameAndPath = executable.ExecutableNameAndPath;
            _runExeAsAdministrator = executable.RunAsAdministrator;
            _startTimeout = executable.ExecutableTimeout;
            _executableArguments = executable.ExecutableArguments;
            _executableArgumentsRequired = executable.ExecutableArgumentsRequired;
            _processNameToMonitorUsesExecutable = executable.ProcessNameToMonitorUsesExecutable;
            _processPriority = executable.ProcessPriority;
            _audioProfileToUse = audioProfileToUse;
            _audioProfileUUID = audioProfileToUse?.UUID ?? AudioProfileItem.SkipAudioProfilesChangeUUID;
            _displayPermanence = displayPermanence;
            _audioPermanence = audioPermanence;
            _overrideAudioSpeakerVolume = overrideAudioSpeakerVolume;
            _overrideAudioSpeakerVolumeLevel = overrideAudioSpeakerVolumeLevel;
            _overrideAudioMicrophoneVolume = overrideAudioMicrophoneVolume;
            _overrideAudioMicrophoneVolumeLevel = overrideAudioMicrophoneVolumeLevel;
            _autoName = autoName;
            StartPrograms = startPrograms;
            AfterPrograms = afterPrograms;
            StopPrograms = stopPrograms;
            _originalIconPath = originalIconPath;
            _selectedImage = selectedImage;
            AvailableImages = availableImages;

            // Now we need to find and populate the profileUuid
            _profileUuid = profile.UUID;

            // We create the Bitmaps for the executable
            _originalBitmap = selectedImage.Image;
            // Now we use the originalBitmap or userBitmap, and create the shortcutBitmap from it
            _shortcutBitmap = ImageUtils.MakeBitmapOverlay(_originalBitmap, _profileToUse.ProfileTightestBitmap, 256, 256);

            // Empty out the unused shortcut data
            _gameAppId = "";
            _gameArgumentsRequired = false;
            _gameArguments = "";
            _gameLibrary = SupportedGameLibraryType.Unknown;
            _game = new Game();
            _monitorDifferentGameExe = false;
            _differentGameExeToMonitor = "";

            _applicationId = "";
            _applicationName = "";
            _applicationLibrary = SupportedAppLibraryType.Unknown;
            _application = new App();

            ReplaceShortcutIconInCache();
            RefreshValidity();
        }

        public void UpdateAppShortcut(
            string name,
#pragma warning disable CS3001 // Argument type is not CLS-compliant
            ProfileItem profile,
#pragma warning restore CS3001 // Argument type is not CLS-compliant
            AppShortcutData app,
            ShortcutPermanence displayPermanence,
            ShortcutPermanence audioPermanence,
            ShortcutBitmap selectedImage,
            List<ShortcutBitmap> availableImages,
            SupportedAppLibraryType supportedAppLibraryType,
            AudioProfileItem audioProfileToUse = null,
            bool overrideAudioSpeakerVolume = false,
            int overrideAudioSpeakerVolumeLevel = 50,
            bool overrideAudioMicrophoneVolume = false,
            int overrideAudioMicrophoneVolumeLevel = 50,
            List<StartProgram> startPrograms = null,
            List<AfterProgram> afterPrograms = null,
            List<StopProgram> stopPrograms = null,
            bool autoName = true,
            string uuid = ""
            )
        {
            if (!String.IsNullOrWhiteSpace(uuid))
                _uuid = uuid;
            _name = name;
            _profileToUse = profile;
            _category = ShortcutCategory.Application;
            _applicationId = app.AppToUse.Id;
            _applicationName = app.AppToUse.Name;
            _applicationLibrary = app.AppToUse.AppLibraryType;
            _application = app.AppToUse;
            _differentExecutableToMonitor = app.DifferentExecutableToMonitor;
            _executableNameAndPath = app.AppToUse.ExePath;
            _runExeAsAdministrator = app.RunAsAdministrator;
            _startTimeout = app.ExecutableTimeout;
            _executableArguments = app.AppToUse.Arguments;
            _executableArgumentsRequired = app.AppToUse.ExecutableArgumentsRequired;
            _processNameToMonitorUsesExecutable = app.ProcessNameToMonitorUsesExecutable;
            _processPriority = app.ProcessPriority;
            _audioProfileToUse = audioProfileToUse;
            _audioProfileUUID = audioProfileToUse?.UUID ?? AudioProfileItem.SkipAudioProfilesChangeUUID;
            _displayPermanence = displayPermanence;
            _audioPermanence = audioPermanence;
            _overrideAudioSpeakerVolume = overrideAudioSpeakerVolume;
            _overrideAudioSpeakerVolumeLevel = overrideAudioSpeakerVolumeLevel;
            _overrideAudioMicrophoneVolume = overrideAudioMicrophoneVolume;
            _overrideAudioMicrophoneVolumeLevel = overrideAudioMicrophoneVolumeLevel;
            _autoName = autoName;
            StartPrograms = startPrograms;
            AfterPrograms = afterPrograms;
            StopPrograms = stopPrograms;
            _selectedImage = selectedImage;
            AvailableImages = availableImages;

            _originalIconPath = app.AppToUse.IconPath;

            // Now we need to find and populate the profileUuid
            _profileUuid = profile.UUID;


            // We create the Bitmaps for the executable
            _originalBitmap = selectedImage.Image;
            // Now we use the originalBitmap or userBitmap, and create the shortcutBitmap from it
            _shortcutBitmap = ImageUtils.MakeBitmapOverlay(_originalBitmap, _profileToUse.ProfileTightestBitmap, 256, 256);

            // Empty out the unused shortcut data
            _gameAppId = "";
            _gameArgumentsRequired = false;
            _gameArguments = "";
            _gameLibrary = SupportedGameLibraryType.Unknown;
            _game = new Game();
            _monitorDifferentGameExe = false;
            _differentGameExeToMonitor = "";

            ReplaceShortcutIconInCache();
            RefreshValidity();
        }

        internal ShortcutItem CopyForEdit()
        {
            ShortcutItem draft = (ShortcutItem)MemberwiseClone();
            draft._shortcutErrors = new List<ShortcutError>(_shortcutErrors);
            draft._startPrograms = new List<StartProgram>(_startPrograms);
            draft._stopPrograms = new List<StopProgram>(_stopPrograms);
            draft._afterPrograms = new List<AfterProgram>(_afterPrograms);
            draft._availableImages = new List<ShortcutBitmap>(_availableImages);
            return draft;
        }

        public bool CopyTo (ShortcutItem shortcut, bool overwriteUUID = true)
        {
            if (!(shortcut is ShortcutItem))
                return false;

            if (overwriteUUID)
                shortcut.UUID = UUID;

            // Copy all the shortcut data over to the other Shortcut
            shortcut.Name = Name + " (Copy)";
            shortcut.AutoName = false; // Force the autoname to be off, as it's a copy.
            shortcut.DisplayPermanence = DisplayPermanence;
            shortcut.AudioPermanence = AudioPermanence;
            shortcut.Category = Category;
            shortcut.DifferentExecutableToMonitor = DifferentExecutableToMonitor;
            shortcut.ExecutableNameAndPath = ExecutableNameAndPath;
            shortcut.ExecutableArguments = ExecutableArguments;
            shortcut.ExecutableArgumentsRequired = ExecutableArgumentsRequired;
            shortcut.RunExeAsAdministrator = RunExeAsAdministrator;
            shortcut.ProcessNameToMonitorUsesExecutable = ProcessNameToMonitorUsesExecutable;
            shortcut.ApplicationId = ApplicationId;
            shortcut.ApplicationName = ApplicationName;
            shortcut.ApplicationLibrary = ApplicationLibrary;
            shortcut.Application = Application;
            shortcut.ProcessPriority = ProcessPriority;
            shortcut.GameAppId = GameAppId;
            shortcut.GameName = GameName;
            shortcut.GameLibrary = GameLibrary;
            shortcut.Game = Game;
            shortcut.StartTimeout = StartTimeout;
            shortcut.GameArguments = GameArguments;
            shortcut.GameArgumentsRequired = GameArgumentsRequired;
            shortcut.OriginalIconPath = OriginalIconPath;
            shortcut.IsValid = IsValid;
            shortcut.Errors.AddRange(Errors);
            shortcut.AudioProfileToUse = AudioProfileToUse;
            shortcut.OverrideAudioSpeakerVolume = OverrideAudioSpeakerVolume;
            shortcut.OverrideAudioSpeakerVolumeLevel = OverrideAudioSpeakerVolumeLevel;
            shortcut.OverrideAudioMicrophoneVolume = OverrideAudioMicrophoneVolume;
            shortcut.OverrideAudioMicrophoneVolumeLevel = OverrideAudioMicrophoneVolumeLevel;

            // Duplicate the Images

            shortcut.OriginalLargeBitmap = (Bitmap)OriginalLargeBitmap?.Clone();
            shortcut.ShortcutBitmap = (Bitmap)ShortcutBitmap?.Clone();
            //shortcut.SavedShortcutIconCacheFilename = SavedShortcutIconCacheFilename; // We want a new shortcut icon!
            shortcut.SelectedImage = ImageUtils.ShortcutBitmapClone(SelectedImage);
            shortcut.AvailableImages = ImageUtils.ShortcutBitmapClone(AvailableImages);

            // Duplicate the start programs
            shortcut.StartPrograms = new List<StartProgram>();
            foreach (StartProgram sp in StartPrograms)
            {
                StartProgram copiedStartProgram = new StartProgram();
                copiedStartProgram.Arguments = sp.Arguments;
                copiedStartProgram.CloseOnFinish = sp.CloseOnFinish;
                copiedStartProgram.Disabled = sp.Disabled;
                copiedStartProgram.DontStartIfAlreadyRunning = sp.DontStartIfAlreadyRunning;
                copiedStartProgram.Executable = sp.Executable;
                copiedStartProgram.ApplicationId = sp.ApplicationId;
                copiedStartProgram.ApplicationName = sp.ApplicationName;
                copiedStartProgram.ExecutableArgumentsRequired = sp.ExecutableArgumentsRequired;
                copiedStartProgram.Priority = sp.Priority;
                copiedStartProgram.ProcessPriority = sp.ProcessPriority;
                copiedStartProgram.RunAsAdministrator = sp.RunAsAdministrator;
                copiedStartProgram.WaitAfterStartSecs = sp.WaitAfterStartSecs;
                shortcut.StartPrograms.Add(copiedStartProgram);
            }

            // Duplicate the stop programs
            shortcut.AfterPrograms = new List<AfterProgram>();
            foreach (AfterProgram sp in AfterPrograms)
            {
                AfterProgram copiedStopProgram = new AfterProgram();
                copiedStopProgram.Arguments = sp.Arguments;
                copiedStopProgram.Disabled = sp.Disabled;
                copiedStopProgram.DontStartIfAlreadyRunning = sp.DontStartIfAlreadyRunning;
                copiedStopProgram.Executable = sp.Executable;
                copiedStopProgram.ExecutableArgumentsRequired = sp.ExecutableArgumentsRequired;
                copiedStopProgram.Priority = sp.Priority;
                copiedStopProgram.ProcessPriority = sp.ProcessPriority;
                copiedStopProgram.WaitAfterStartSecs = sp.WaitAfterStartSecs;
                shortcut.AfterPrograms.Add(copiedStopProgram);
            }

            // Duplicate the stop-before programs
            shortcut.StopPrograms = new List<StopProgram>();
            foreach (StopProgram sp in StopPrograms)
            {
                StopProgram copiedEntry = new StopProgram();
                copiedEntry.Disabled = sp.Disabled;
                copiedEntry.Executable = sp.Executable;
                copiedEntry.Priority = sp.Priority;
                copiedEntry.RestartAfterwards = sp.RestartAfterwards;
                copiedEntry.RestartProcessPriority = sp.RestartProcessPriority;
                copiedEntry.RunAsAdministrator = sp.RunAsAdministrator;
                copiedEntry.WaitAfterStopSecs = sp.WaitAfterStopSecs;
                copiedEntry.ForceClose = sp.ForceClose;
                shortcut.StopPrograms.Add(copiedEntry);
            }

            // Do the display and audio profiles last as AutoName will error if done earlier
            shortcut.ProfileToUse = ProfileToUse;
            shortcut.ProfileUUID = ProfileUUID;
            shortcut.AudioProfileToUse = AudioProfileToUse;
            shortcut.AudioProfileUUID = AudioProfileUUID;

            // Save the shortcut incon to the icon cache
            shortcut.SaveShortcutIconToCache();
            shortcut.RefreshValidity();

            return true;
        }

        public void ReplaceShortcutIconInCache()
        {
            // Figure out if we need to remove the old file
            if (_savedShortcutIconCacheFilename != null)
            {
                // Work out the name of the shortcut we'll save.
                string oldShortcutIconFilename = _savedShortcutIconCacheFilename;
                logger.Trace($"ShortcutItem/ReplaceShortcutIconInCache: Old shortcut Icon filename is {oldShortcutIconFilename}.");
                if (System.IO.File.Exists(oldShortcutIconFilename))
                {
                    logger.Trace($"ShortcutItem/ReplaceShortcutIconInCache: Deleting old shortcut Icon filename {oldShortcutIconFilename}.");
                    System.IO.File.Delete(oldShortcutIconFilename);
                }

            }
            // Now we save the new file
            SaveShortcutIconToCache();
        }


        public void SaveShortcutIconToCache()
        {

            // Work out the name of the shortcut we'll save.
            _savedShortcutIconCacheFilename = Path.Combine(Program.AppShortcutPath, $"{UUID}.ico");
            logger.Trace($"ShortcutItem/SaveShortcutIconToCache: Planning on saving shortcut icon to cache as {_savedShortcutIconCacheFilename}.");
            if (_shortcutBitmap != null)
            {
                try
                {
                    MultiIcon shortcutIcon = new MultiIcon();
                    SingleIcon icon = shortcutIcon.Add("icon");
                    icon.Add(_shortcutBitmap);
                    shortcutIcon.SelectedIndex = 0;
                    shortcutIcon.Save(_savedShortcutIconCacheFilename);
                    return;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutItem/SaveShortcutIconToCache: Could not save the custom icon for {Name} to {_savedShortcutIconCacheFilename}.");
                }
            }

            logger.Trace($"ShortcutItem/SaveShortcutIconToCache: Saving the default icon for {Name} to {_savedShortcutIconCacheFilename}.");
            using FileStream stream = File.Create(_savedShortcutIconCacheFilename);
            Properties.Resources.displaymagician.Save(stream);
        }

        internal bool RequiresAppCatalog => Category == ShortcutCategory.Application
            || StartPrograms.Exists(program => !string.IsNullOrWhiteSpace(program.ApplicationId));

        internal bool RequiresDisplayProfile => !string.Equals(ProfileUUID, ProfileItem.SkipDisplayChangeUUID, StringComparison.OrdinalIgnoreCase);

        public void RefreshValidity() => RefreshValidity(resolveForRun: false);

        internal ProfileItem RefreshValidity(bool resolveForRun)
        {
            ProfileItem resolvedProfile = null;
            // Do some validation checks to make sure the shortcut is sensible
            // And that we have enough to try and action within the shortcut
            // (in other words check everything in the shortcut is still valid)

            Errors.Clear();
            ShortcutValidity worstError = ShortcutValidity.Valid;

            logger.Trace($"ShortcutItem/RefreshValidity: This shortcut is named: {Name}");

            if (RequiresDisplayProfile)
            {
                if (!ProfileRepository.TryResolveShortcutProfile(ProfileUUID, resolveForRun, out resolvedProfile, out string profileError))
                {
                    _profileToUse = null;
                    logger.Warn($"ShortcutItem/RefreshValidity: Display profile {ProfileUUID} could not be resolved. {profileError}");
                    _shortcutErrors.Add(new ShortcutError
                    {
                        Name = "InvalidDisplayProfileConfiguration",
                        Validity = ShortcutValidity.Error,
                        Message = profileError
                    });
                    worstError = ShortcutValidity.Error;
                }
                else
                {
                    _profileToUse = resolvedProfile;
                    List<string> undetectedDisplays = resolvedProfile.GetUndetectedDisplayDescriptions();
                    if (undetectedDisplays.Count > 0)
                    {
                        logger.Warn($"ShortcutItem/RefreshValidity: The profile '{resolvedProfile.Name}' could not detect: {string.Join(", ", undetectedDisplays)}.");
                        _shortcutErrors.Add(new ShortcutError
                        {
                            Name = "DisplayProfileDetectionAdvisory",
                            Validity = ShortcutValidity.Warning,
                            Message = $"The display profile '{resolvedProfile.Name}' could not detect: {string.Join(", ", undetectedDisplays)}. You can still run the shortcut if you want to but it may not work as expected."
                        });
                        worstError = ShortcutValidity.Warning;
                    }
                }
            }

            // Check that the configured saved audio profile still exists. Do not check live audio
            // device availability here: HDMI, DisplayPort, and USB audio devices can appear only
            // after the display profile has been applied when the shortcut runs.
            if (AudioProfileUUID.Equals(AudioProfileItem.SkipAudioProfilesChangeUUID, StringComparison.OrdinalIgnoreCase))
            {
                // Skip Audio Change is a special virtual profile - always valid, never needs checking
                logger.Trace($"ShortcutItem/RefreshValidity: AudioProfileUUID is SkipAudioProfilesChangeUUID - skipping audio profile existence check.");
            }
            else if (!AudioProfileRepository.ContainsAudioProfile(AudioProfileUUID))
            {
                logger.Warn($"ShortcutItem/RefreshValidity: The audio profile UUID {AudioProfileUUID} isn't in the AudioProfileRepository");
                ShortcutError error = new ShortcutError();
                error.Name = "AudioProfileNotExist";
                error.Validity = ShortcutValidity.Error;
                error.Message = "The audio profile selected by this shortcut no longer exists. Please edit the shortcut and select an existing audio profile.";
                _shortcutErrors.Add(error);
                worstError = ShortcutValidity.Error;
            }
            else if (!AudioProfileRepository.CanAccessAudioSettings)
            {
                logger.Warn($"ShortcutItem/RefreshValidity: Windows microphone privacy access is denied, so the audio profile for shortcut '{Name}' cannot be applied.");
                ShortcutError warning = new ShortcutError();
                warning.Name = "AudioAccessDenied";
                warning.Validity = ShortcutValidity.Warning;
                warning.Message = "Windows has denied microphone access, so this shortcut's audio profile will be skipped. You can enable microphone access for DisplayMagician in Windows Settings.";
                _shortcutErrors.Add(warning);
                if (worstError != ShortcutValidity.Error)
                    worstError = ShortcutValidity.Warning;
            }

            // Is the main application still installed?
            if (Category.Equals(ShortcutCategory.Executable))
            {
                logger.Trace($"ShortcutItem/RefreshValidity: This shortcut is an Executable");
                // We need to check if the Application still exists
                if (!ProcessUtils.TryResolveExecutable(ExecutableNameAndPath, out string executablePath))
                {
                    logger.Warn($"ShortcutItem/RefreshValidity: The executable {ExecutableNameAndPath} DOES NOT exist");
                    ShortcutError error = new ShortcutError();
                    error.Name = "InvalidExecutableNameAndPath";
                    error.Validity = ShortcutValidity.Error;
                    error.Message = $"The executable '{ExecutableNameAndPath}' does not exist, or cannot be accessed by DisplayMagician.";
                    _shortcutErrors.Add(error);
                    if (worstError != ShortcutValidity.Error)
                        worstError = ShortcutValidity.Error;
                }
                else
                {
                    if (resolveForRun)
                        ExecutableNameAndPath = executablePath;
                    logger.Trace($"ShortcutItem/RefreshValidity: The Executable {ExecutableNameAndPath} exists");
                }

            }
            // Is the main application still installed?
            else if (Category.Equals(ShortcutCategory.Application))
            {
                logger.Trace($"ShortcutItem/RefreshValidity: This shortcut is an Application");
                // Legacy shortcuts may only have an app ID. Wait for discovery before
                // treating an ID missing from the catalog as an installation error.
                bool checkInstallation = AppLibrary.AppsLoaded || resolveForRun;
                App applicationToValidate = checkInstallation ? AppLibrary.GetAnyAppById(ApplicationId) : null;

                if (string.IsNullOrWhiteSpace(ApplicationId)
                    || (checkInstallation && (applicationToValidate == null || !File.Exists(applicationToValidate.ExePath))))
                {
                    logger.Warn($"ShortcutItem/RefreshValidity: The application '{ApplicationName}' (ID: {ApplicationId}) could not be found or its executable is unavailable.");
                    ShortcutError error = new ShortcutError();
                    error.Name = "ApplicationNotInstalled";
                    error.Validity = ShortcutValidity.Error;
                    error.Message = $"The application '{ApplicationName}' is not installed or its executable cannot be accessed.";
                    _shortcutErrors.Add(error);
                    if (worstError != ShortcutValidity.Error)
                        worstError = ShortcutValidity.Error;
                }
                else
                {
                    logger.Trace($"ShortcutItem/RefreshValidity: The Application {ExecutableNameAndPath} exists");
                }
            }
            else if (Category.Equals(ShortcutCategory.Game))
            {
                // Game shortcuts intentionally leave ExecutableNameAndPath empty. Prefer the
                // current game-library entry when the game list has loaded, and otherwise use
                // the persisted game data so an asynchronous game-library scan cannot make a
                // working shortcut temporarily invalid.
                Game gameToValidate = Game;
                if (DisplayMagician.GameLibraries.GameLibrary.GamesLoaded && DisplayMagician.GameLibraries.GameLibrary.AllInstalledGamesInAllLibraries != null)
                    gameToValidate = DisplayMagician.GameLibraries.GameLibrary.GetGameById(GameLibrary, GameAppId);

                bool hasAlternative = MonitorDifferentGameExe && System.IO.File.Exists(DifferentGameExeToMonitor);
                if (gameToValidate == null || (!gameToValidate.IsInstalled && !hasAlternative))
                {
                    logger.Warn($"ShortcutItem/RefreshValidity: The game '{GameName}' (ID: {GameAppId}) could not be found or its executable is unavailable.");
                    ShortcutError error = new ShortcutError();
                    error.Name = $"{GameName}NotInstalled";
                    error.Validity = ShortcutValidity.Error;
                    error.Message = $"The game '{GameName}' is not installed or its executable cannot be accessed.";
                    _shortcutErrors.Add(error);
                    if (worstError != ShortcutValidity.Error)
                        worstError = ShortcutValidity.Error;
                }
            }
            else if (Category.Equals(ShortcutCategory.NoGame))
            {
                // No main program to check. Continue validating the configured start, stop and after programs.
                logger.Trace($"ShortcutItem/RefreshValidity: Shortcut '{Name}' has no game or application configured.");
            }
            else
            {
                logger.Warn($"ShortcutItem/RefreshValidity: The shortcut '{Name}' has an unknown category '{Category}'.");
                ShortcutError error = new ShortcutError();
                error.Name = "UnknownShortcutCategory";
                error.Validity = ShortcutValidity.Error;
                error.Message = "The shortcut has an unknown type and cannot be run.";
                _shortcutErrors.Add(error);
                worstError = ShortcutValidity.Error;
            }
            // Do all the active/enabled specified start programs still exist?
            foreach (StartProgram sp in StartPrograms)
            {
                if (sp.Disabled)
                    continue;

                if (sp.WaitAfterStartSecs < 0 || sp.WaitAfterStartSecs > 999)
                {
                    logger.Error($"ShortcutItem/RefreshValidity: Shortcut '{Name}' start program #{sp.Priority} has invalid WaitAfterStartSecs {sp.WaitAfterStartSecs}.");
                    _shortcutErrors.Add(new ShortcutError
                    {
                        Name = "InvalidWaitAfterStart",
                        Validity = ShortcutValidity.Error,
                        Message = $"Start program #{sp.Priority} must have a Wait after Start between 0 and 999 seconds."
                    });
                    worstError = ShortcutValidity.Error;
                }

                if (!String.IsNullOrWhiteSpace(sp.ApplicationId))
                {
                    if ((AppLibrary.AppsLoaded || resolveForRun)
                        && AppLibrary.GetAnyAppById(sp.ApplicationId) is not LocalApp { LocalAppType: InstalledAppType.UWP })
                    {
                        logger.Warn($"ShortcutItem/RefreshValidity: The UWP start program '{sp.ApplicationName}' (ID: {sp.ApplicationId}) could not be found.");
                        ShortcutError error = new ShortcutError();
                        error.Name = "UwpStartProgramNotInstalled";
                        error.Validity = ShortcutValidity.Warning;
                        error.Message = $"The UWP start program '{sp.ApplicationName}' is not installed or cannot be accessed.";
                        _shortcutErrors.Add(error);
                        if (worstError != ShortcutValidity.Error)
                            worstError = ShortcutValidity.Warning;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(sp.Executable))
                {
                    if (!ProcessUtils.TryResolveExecutable(sp.Executable, out _))
                    {
                        logger.Warn($"ShortcutItem/RefreshValidity: The start program executable '{sp.Executable}' does not exist");
                        ShortcutError error = new ShortcutError();
                        error.Name = "StartProgramNotExist";
                        error.Validity = ShortcutValidity.Warning;
                        error.Message = $"The start program '{Path.GetFileName(sp.Executable)}' does not exist.";
                        _shortcutErrors.Add(error);
                        if (worstError != ShortcutValidity.Error)
                            worstError = ShortcutValidity.Warning;
                    }
                }
            }

            // Do all the active/enabled specified stop programs still exist?
            foreach (StopProgram sp in StopPrograms)
            {
                if (!sp.Disabled && !string.IsNullOrWhiteSpace(sp.Executable))
                {
                    if (sp.WaitAfterStopSecs < 0 || sp.WaitAfterStopSecs > 999)
                    {
                        logger.Error($"ShortcutItem/RefreshValidity: Shortcut '{Name}' stop program #{sp.Priority} has invalid WaitAfterStopSecs {sp.WaitAfterStopSecs}.");
                        _shortcutErrors.Add(new ShortcutError
                        {
                            Name = "InvalidWaitAfterStop",
                            Validity = ShortcutValidity.Error,
                            Message = $"Stop program #{sp.Priority} must have a Wait after Stop between 0 and 999 seconds."
                        });
                        worstError = ShortcutValidity.Error;
                    }

                    if (!ProcessUtils.TryResolveExecutable(sp.Executable, out _))
                    {
                        logger.Warn($"ShortcutItem/RefreshValidity: The stop program executable '{sp.Executable}' does not exist");
                        ShortcutError error = new ShortcutError();
                        error.Name = "StopProgramNotExist";
                        error.Validity = ShortcutValidity.Warning;
                        error.Message = $"The stop program '{Path.GetFileName(sp.Executable)}' does not exist.";
                        _shortcutErrors.Add(error);
                        if (worstError != ShortcutValidity.Error)
                            worstError = ShortcutValidity.Warning;
                    }
                }
            }

            // After Programs do not prevent the target application or game from running,
            // but the user should know they will be skipped after it closes.
            foreach (AfterProgram ap in AfterPrograms)
            {
                if (!ap.Disabled && !string.IsNullOrWhiteSpace(ap.Executable) && !ProcessUtils.TryResolveExecutable(ap.Executable, out _))
                {
                    logger.Warn($"ShortcutItem/RefreshValidity: The after program executable '{ap.Executable}' does not exist");
                    ShortcutError error = new ShortcutError();
                    error.Name = "AfterProgramNotExist";
                    error.Validity = ShortcutValidity.Warning;
                    error.Message = $"The after program '{Path.GetFileName(ap.Executable)}' does not exist.";
                    _shortcutErrors.Add(error);
                    if (worstError != ShortcutValidity.Error)
                        worstError = ShortcutValidity.Warning;
                }
            }

            if ((Category.Equals(ShortcutCategory.Executable) || Category.Equals(ShortcutCategory.Application)) && !ProcessNameToMonitorUsesExecutable &&
                (String.IsNullOrWhiteSpace(DifferentExecutableToMonitor) || !System.IO.File.Exists(DifferentExecutableToMonitor)))
            {
                ShortcutError error = new ShortcutError();
                error.Name = "AlternativeExecutableToMonitorNotExist";
                error.Validity = ShortcutValidity.Warning;
                error.Message = String.IsNullOrWhiteSpace(DifferentExecutableToMonitor)
                    ? "An alternative executable to monitor has not been selected."
                    : $"The alternative executable to monitor '{Path.GetFileName(DifferentExecutableToMonitor)}' does not exist.";
                _shortcutErrors.Add(error);
                if (worstError != ShortcutValidity.Error)
                    worstError = ShortcutValidity.Warning;
            }

            if (Category.Equals(ShortcutCategory.Game) && MonitorDifferentGameExe &&
                (String.IsNullOrWhiteSpace(DifferentGameExeToMonitor) || !System.IO.File.Exists(DifferentGameExeToMonitor)))
            {
                ShortcutError error = new ShortcutError();
                error.Name = "AlternativeGameExecutableToMonitorNotExist";
                error.Validity = ShortcutValidity.Warning;
                error.Message = String.IsNullOrWhiteSpace(DifferentGameExeToMonitor)
                    ? "An alternative game executable to monitor has not been selected."
                    : $"The alternative game executable to monitor '{Path.GetFileName(DifferentGameExeToMonitor)}' does not exist.";
                _shortcutErrors.Add(error);
                if (worstError != ShortcutValidity.Error)
                    worstError = ShortcutValidity.Warning;
            }

            // Save the worst error level to IsValid property
            IsValid = worstError;
            return resolvedProfile;
        }


        // ReSharper disable once FunctionComplexityOverflow
        // ReSharper disable once CyclomaticComplexity
        public bool CreateShortcut(string shortcutFileName)
        {
            string programName = Path.GetFileNameWithoutExtension(ExecutableNameAndPath);
            string shortcutDescription = Name;
            string shortcutIconFileName;

            var shortcutArgs = new List<string>
            {
                // Add the SwitchProfile command as the first argument to start to switch to another profile
                $"{DisplayMagicianStartupAction.RunShortcut}",
                $"\"{UUID}\""
            };

            if (ProfileToUse is ProfileItem profile)
            {
                string targetName = Category == ShortcutCategory.Executable ? programName : GameName;
                shortcutDescription = DisplayPermanence == ShortcutPermanence.Temporary
                    ? $"Running '{targetName}' with '{profile.Name}' profile."
                    : $"Switching display profile to '{profile.Name}'.";
            }

            // Now we are ready to create a shortcut based on the filename the user gave us
            shortcutFileName = Path.ChangeExtension(shortcutFileName, @"lnk");

            // And we use the Icon from the shortcutIconCache
            //SaveShortcutIconToCache();
            shortcutIconFileName = SavedShortcutIconCacheFilename;

            // If the user supplied a file
            if (shortcutFileName != null)
            {
                try
                {
                    // Remove the old file if it exists to replace it
                    if (System.IO.File.Exists(shortcutFileName))
                    {
                        System.IO.File.Delete(shortcutFileName);
                    }

                    Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                    if (shellType == null)
                        throw new InvalidOperationException("WScript.Shell COM type is unavailable.");

                    dynamic shell = Activator.CreateInstance(shellType);
                    dynamic shortcut = shell.CreateShortcut(shortcutFileName);

                    shortcut.TargetPath = Environment.ProcessPath;
                    shortcut.Arguments = string.Join(" ", shortcutArgs);
                    shortcut.Description = shortcutDescription;
                    shortcut.WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath) ?? string.Empty;
                    shortcut.IconLocation = shortcutIconFileName;
                    shortcut.Save();
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutItem/CreateShortcut: Execption while creating desktop shortcut!");

                    // Clean up a failed attempt
                    if (System.IO.File.Exists(shortcutFileName))
                    {
                        System.IO.File.Delete(shortcutFileName);
                    }
                }
            }

            // Return a status on how it went
            // true if it was a success or false if it was not
            return shortcutFileName != null && System.IO.File.Exists(shortcutFileName);
        }

        public string CreateCommand()
        {
            return $"{Application.ExePath} {DisplayMagicianStartupAction.RunShortcut} \"{UUID}\"";
        }

        public static ProfileItem CreateSkipDisplayChangeProfile()
        {
            return new ProfileItem
            {
                Name = ProfileItem.SkipDisplayChangeName,
                UUID = ProfileItem.SkipDisplayChangeUUID,
                ProfileBitmap = Properties.Resources.skipdisplaychange,
                // The virtual profile has no display layout to render. Reuse its
                // canonical bitmap for the shortcut's bottom-right overlay.
                ProfileTightestBitmap = Properties.Resources.skipdisplaychange
            };
        }


        public void AutoSuggestShortcutName()
        {
            if (AutoName && _profileToUse is ProfileItem)
            {
               if (Category.Equals(ShortcutCategory.Game) && GameName.Length > 0)
                {
                    _name = $"{GameName} ({_profileToUse.Name})";
                }
                else if (Category.Equals(ShortcutCategory.Executable) && ExecutableNameAndPath.Length > 0)
                {
                    string baseName = Path.GetFileNameWithoutExtension(ExecutableNameAndPath);
                    _name = $"{baseName} ({_profileToUse.Name})";
                }
                else if (Category.Equals(ShortcutCategory.Application) && !String.IsNullOrWhiteSpace(ApplicationName))
                {
                    string baseName = Path.GetFileNameWithoutExtension(ExecutableNameAndPath);
                    _name = $"{ApplicationName} ({_profileToUse.Name})";
                }
                else
                {
                    if (DisplayPermanence.Equals(ShortcutPermanence.Permanent))
                        _name = $"{_profileToUse.Name}";
                    else if (DisplayPermanence.Equals(ShortcutPermanence.Temporary))
                        _name = $"{_profileToUse.Name} (Temporary)";
                }
            }
        }

        public int CompareTo(object obj)
        {
            if (!(obj is ShortcutItem)) throw new ArgumentException("Object to CompareTo is not a Shortcut"); ;

            ShortcutItem otherShortcut = (ShortcutItem) obj;
            return this.Name.CompareTo(otherShortcut.Name);
        }

    }


    #region JsonConverterBitmap
    internal class CustomBitmapConverter : JsonConverter
    {
        public override bool CanConvert(Type objectType)
        {
            return true;
        }

        //convert from byte to bitmap (deserialize)

        public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null || reader.Value is string { Length: 0 })
                return null;
            if (reader.Value is not string image)
                throw new JsonSerializationException($"Expected a saved bitmap string at {reader.Path}.");

            try
            {
                using MemoryStream memoryStream = new MemoryStream(Convert.FromBase64String(image));
                using Image decodedImage = Image.FromStream(memoryStream);
                return new Bitmap(decodedImage);
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException)
            {
                throw new JsonSerializationException($"Could not decode the saved bitmap at {reader.Path}.", ex);
            }
        }

        //convert bitmap to byte (serialize)
        public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
        {
            Bitmap bitmap = (Bitmap)value;

            ImageConverter converter = new ImageConverter();
            writer.WriteValue((byte[])converter.ConvertTo(bitmap, typeof(byte[])));
        }

        public static System.Drawing.Imaging.ImageFormat GetImageFormat(Bitmap bitmap)
        {
            ImageFormat img = bitmap.RawFormat;

            if (img.Equals(System.Drawing.Imaging.ImageFormat.Jpeg))
                return System.Drawing.Imaging.ImageFormat.Jpeg;
            if (img.Equals(System.Drawing.Imaging.ImageFormat.Bmp))
                return System.Drawing.Imaging.ImageFormat.Bmp;
            if (img.Equals(System.Drawing.Imaging.ImageFormat.Png))
                return System.Drawing.Imaging.ImageFormat.Png;
            if (img.Equals(System.Drawing.Imaging.ImageFormat.Emf))
                return System.Drawing.Imaging.ImageFormat.Emf;
            if (img.Equals(System.Drawing.Imaging.ImageFormat.Exif))
                return System.Drawing.Imaging.ImageFormat.Exif;
            if (img.Equals(System.Drawing.Imaging.ImageFormat.Gif))
                return System.Drawing.Imaging.ImageFormat.Gif;
            if (img.Equals(System.Drawing.Imaging.ImageFormat.Icon))
                return System.Drawing.Imaging.ImageFormat.Icon;
            if (img.Equals(System.Drawing.Imaging.ImageFormat.MemoryBmp))
                return System.Drawing.Imaging.ImageFormat.MemoryBmp;
            if (img.Equals(System.Drawing.Imaging.ImageFormat.Tiff))
                return System.Drawing.Imaging.ImageFormat.Tiff;
            else
                return System.Drawing.Imaging.ImageFormat.Wmf;
        }

    }

    #endregion
}
