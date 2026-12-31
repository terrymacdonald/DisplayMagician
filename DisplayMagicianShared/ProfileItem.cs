using DisplayMagicianShared.AMD;
using DisplayMagicianShared.Intel;
using DisplayMagicianShared.NVIDIA;
using DisplayMagicianShared.Windows;
using IWshRuntimeLibrary;
using NVAPIWrapper;
using ADLXWrapper;
using IGCLWrapper;
using Newtonsoft.Json;
using NLog.Targets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Forms;

namespace DisplayMagicianShared
{

    public enum ScreenRotation
    {
        ROTATE_0,
        ROTATE_90,
        ROTATE_180,
        ROTATE_270,
    }

    public struct ScreenPosition
    {        
        public int ScreenX;
        public int ScreenY;
        public int ScreenWidth;
        public int ScreenHeight;
        public RECTL ScreenRectangle;
        public string Name;
        public string AdapterName;
        public string Library;
        public bool IsPrimary;
        public bool IsClone;
        public int ClonedCopies;
        public Color Colour;
        public string DisplayConnector;
        internal bool HDRSupported;
        internal bool HDREnabled;
        public List<string> Features;
        public TaskbarPosition TaskbarPosition;
        public ScreenRotation Rotation;
        public double RefreshRateHz;
        public string ColorEncoding;
        public int BitsPerColorChannel;

        public override bool Equals(object obj) => obj is ScreenPosition other && this.Equals(other);
        public bool Equals(ScreenPosition other)
        => // AdapterId.Equals(other.AdapterId) && // Removed the AdapterId from the Equals, as it changes after reboot.
           //Id == other.Id && // Removed the ID too, as that changes if the user has a Clone!
           ScreenX.Equals(other.ScreenX) &&
           ScreenY.Equals(other.ScreenY) &&
           ScreenWidth.Equals(other.ScreenWidth) &&
           ScreenHeight.Equals(other.ScreenHeight);
        public override int GetHashCode()
        {
            return (ScreenX, ScreenY, ScreenWidth, ScreenHeight).GetHashCode();
        }

        public static bool operator ==(ScreenPosition lhs, ScreenPosition rhs) => lhs.Equals(rhs);

        public static bool operator !=(ScreenPosition lhs, ScreenPosition rhs) => !(lhs == rhs);
    }    

    public class ProfileItem : IComparable<ProfileItem>, IEquatable<ProfileItem>
    {
        private static List<ProfileItem> _allSavedProfiles = new List<ProfileItem>();
        private ProfileIcon _profileIcon;
        [JsonIgnore]
        internal string SavedProfileRevision { get; set; }
        private Bitmap _profileBitmap, _profileShortcutBitmap;
        private List<string> _profileDisplayIdentifiers = new List<string>();
        private List<ScreenPosition> _screens = new List<ScreenPosition>();
        private NVIDIA_DISPLAY_CONFIG _nvidiaDisplayConfig;
        private AMD_DISPLAY_CONFIG _amdDisplayConfig;
        private INTEL_DISPLAY_CONFIG _intelDisplayConfig;
        private WINDOWS_DISPLAY_CONFIG _windowsDisplayConfig;

        internal static string AppDataPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayMagician");
        internal static string AppWallpaperPath = Path.Combine(AppDataPath, $"Wallpaper");
        private static readonly string uuidV4Regex = @"(?im)^[{(]?[0-9A-F]{8}[-]?(?:[0-9A-F]{4}[-]?){3}[0-9A-F]{12}[)}]?$";

        public static string SkipDisplayChangeName = "No Change";
        public static string SkipDisplayChangeUUID = "00000000-0000-4000-8000-000000000000";


        private string _uuid = "";
        private bool _forceExplorerRestart = false;
        private WallpaperConfig _wallpaperConfiguration = new WallpaperConfig();
        private int _applyProfileCount = 1;
        private int _applyProfileDelay = 0;


        #region JsonConverterBitmap
        internal class CustomBitmapConverter : JsonConverter
        {
            private readonly bool _isShortcutOverlay;

            public CustomBitmapConverter(bool isShortcutOverlay)
            {
                _isShortcutOverlay = isShortcutOverlay;
            }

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
                    Size size = GetStoredSize(decodedImage);
                    if (size != decodedImage.Size)
                        return new Bitmap(decodedImage, size);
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
                Size size = GetStoredSize(bitmap);
                using Bitmap resized = size != bitmap.Size ? new Bitmap(bitmap, size) : null;

                ImageConverter converter = new ImageConverter();
                writer.WriteValue((byte[])converter.ConvertTo(resized ?? bitmap, typeof(byte[])));
            }

            private Size GetStoredSize(Image image) => _isShortcutOverlay ? ProfileIcon.GetShortcutOverlaySize(image.Size) : image.Size;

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
        public ProfileItem()
        {
            // Create a default profile Name to avoid null exceptions
            Name = "Current Display Profile";

            // Create default filenames to avoid null exceptions
            SavedProfileIconCacheFilename = "";
            WallpaperConfiguration = new WallpaperConfig { WallpaperMode = Wallpaper.Mode.DoNothing };


            // Fill out a new NVIDIA and AMD object when a profile is being created
            // so that it will save correctly. Json.NET will save null references by default
            // unless we fill them up first, and that in turn causes NullReference errors when
            // loading the DisplayProfiles_2.0.json into DisplayMagician next time.
            // We cannot make the structs themselves create the default entry, so instead, we 
            // make each library create the default.
            try
            {
                _nvidiaDisplayConfig = NVIDIALibrary.GetLibrary().CreateDefaultConfig();
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex,$"ProfileItem/ProfileItem: Exception getting the default configuration from NVIDIALibrary - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            try
            {
                _amdDisplayConfig = AMDLibrary.GetLibrary().CreateDefaultConfig();
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/ProfileItem: Exception getting the default configuration from AMDLibrary - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            try 
            {
                _intelDisplayConfig = IntelLibrary.GetLibrary().CreateDefaultConfig();
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/ProfileItem: Exception getting the default configuration from IntelLibrary - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            try 
            {
                _windowsDisplayConfig = WinLibrary.GetLibrary().CreateDefaultConfig();
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/ProfileItem: Exception getting the default configuration from WinLibrary - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }            
        }

        public static Version Version = new Version(2, 1);


        #region Instance Properties

        [DefaultValue("")]

        public string UUID
        {
            get
            {
                if (String.IsNullOrWhiteSpace(_uuid))
                    _uuid = Guid.NewGuid().ToString("D");
                return _uuid;
            }
            set
            {
                Match match = Regex.Match(value, uuidV4Regex, RegexOptions.IgnoreCase);
                if (match.Success)
                    _uuid = value;
            }
        }

        [JsonIgnore]
        public virtual bool IsActive
        {
            get
            {
                
                return ProfileRepository.IsActiveProfile(this);

            }
        }


        [DefaultValue("")]
        public virtual string Name { get; set; }

        [JsonRequired]       
        public NVIDIA_DISPLAY_CONFIG NVIDIADisplayConfig
        {
            get
            {
                return _nvidiaDisplayConfig;
            }
            set
            {
                _nvidiaDisplayConfig = value;
            }
        }

        [JsonRequired]
        public AMD_DISPLAY_CONFIG AMDDisplayConfig
        {
            get
            {
                return _amdDisplayConfig;
            }
            set
            {
                _amdDisplayConfig = value;
            }
        }

        [JsonRequired]
        public INTEL_DISPLAY_CONFIG IntelDisplayConfig
        {
            get
            {
                return _intelDisplayConfig;
            }
            set
            {
                _intelDisplayConfig = value;
            }
        }

        [JsonRequired]
        public WINDOWS_DISPLAY_CONFIG WindowsDisplayConfig
        {
            get
            {
                return _windowsDisplayConfig;
            }
            set
            {
                _windowsDisplayConfig = value;
            }
        }


        [JsonIgnore]
        public virtual ProfileIcon ProfileIcon
        {
            get
            {
                if (_profileIcon != null)
                    return _profileIcon;
                else
                {
                    _profileIcon = new ProfileIcon(this);
                    return _profileIcon;
                }
            }
            set
            {
                _profileIcon = value;
            }

        }

        [JsonIgnore]
        public virtual List<ScreenPosition> Screens
        {
            get
            {
                if (_screens.Count == 0 && ProfileRepository.ProfilesLoaded)
                {
                    _screens = GetScreenPositions();
                }
                return _screens;
            }
            set
            {
                _screens = value;
            }
        }

        [DefaultValue("")]
        public string SavedProfileIconCacheFilename { get; set; }

        [JsonRequired]
        public WallpaperConfig WallpaperConfiguration
        {
            get => _wallpaperConfiguration;
            set => _wallpaperConfiguration = value ?? new WallpaperConfig { WallpaperMode = Wallpaper.Mode.DoNothing };
        }

        [DefaultValue(default(List<string>))]
        public virtual List<string> ProfileDisplayIdentifiers
        {
            get
            {
                if (_profileDisplayIdentifiers.Count == 0)
                {
                    _profileDisplayIdentifiers = ProfileRepository.GetCurrentDisplayIdentifiers(); 
                }
                return _profileDisplayIdentifiers;
            }
            set
            {
                if (value is List<string>)
                    _profileDisplayIdentifiers = value;
            }
        }

        [JsonIgnore]
        public virtual List<string> UndetectedDisplayIdentifiers
        {
            get => GetUndetectedDisplayIdentifiers();
        }

        [JsonIgnore]
        public virtual bool HasDisplayDetectionAdvisory => UndetectedDisplayIdentifiers.Count > 0;

        [DefaultValue(default(Bitmap))]
        [JsonConverter(typeof(CustomBitmapConverter), false)]
        public virtual Bitmap ProfileBitmap
        {
            get
            {
                if (_profileBitmap != null)
                    return _profileBitmap;
                else
                {
                    _profileBitmap = this.ProfileIcon.ToBitmap(256, 256);
                    return _profileBitmap;
                }
            }
            set
            {
                _profileBitmap = value;
            }

        }

        [DefaultValue(default(Bitmap))]
        [JsonConverter(typeof(CustomBitmapConverter), true)]
        public virtual Bitmap ProfileTightestBitmap
        {
            get
            {
                if (ProfileRepository.ProfilesLoaded)
                {
                    if (_profileShortcutBitmap != null)
                        return _profileShortcutBitmap;
                    else
                    {
                        _profileShortcutBitmap = this.ProfileIcon.ToTightestBitmap();
                        return _profileShortcutBitmap;
                    }
                }
                else
                {
                    return null;
                }
            }
            set
            {
                _profileShortcutBitmap = value;
            }

        }

        // Number of times to apply this profile before we're considered finished
        // This feature is here to ensure that devices such as the Samsung Oddessy G9 will work
        // as it sometimes requires the profile applied a second time.
        [DefaultValue(1)]
        public int ApplyProfileCount
        {
            get
            {
                return _applyProfileCount;
            }
            set
            {
                _applyProfileCount = value;
            }
        }

        // The delay in seconds between profile attempts. Is only used if there is more than one attempt set in ApplyProfileCount
        [DefaultValue(0)]
        public int ApplyProfileDelay
        {
            get
            {
                return _applyProfileDelay;
            }
            set
            {
                _applyProfileDelay = value;
            }
        }

        // The setting that controls whether or not we force a restart of the explorer process to restore missing windows taskbars
        [DefaultValue(false)]
        public bool ForceExplorerRestart
        {
            get
            {
                return _forceExplorerRestart;
            }
            set
            {
                _forceExplorerRestart = value;
            }
        }

        #endregion

        public static bool IsValidName(string testName)
        {
            foreach (ProfileItem loadedProfile in _allSavedProfiles)
            {
                if (loadedProfile.Name == testName)
                {
                    return false;
                }
            }

            return true;
        }

        public static bool IsValidUUID(string testId)
        {
            Match match = Regex.Match(testId, uuidV4Regex, RegexOptions.IgnoreCase);
            if (match.Success)
                return true;
            else
                return false;
        }

        public bool HasUsableSavedConfiguration(out string errorMessage)
        {
            errorMessage = String.Empty;

            if (_windowsDisplayConfig.DisplayConfigPaths == null || _windowsDisplayConfig.DisplayConfigPaths.Length == 0)
            {
                errorMessage = "The profile does not contain a saved Windows display layout.";
                return false;
            }

            if (_windowsDisplayConfig.DisplayConfigModes == null)
            {
                errorMessage = "The profile's saved Windows display modes are missing.";
                return false;
            }

            if (_nvidiaDisplayConfig.IsInUse && (_nvidiaDisplayConfig.DisplayIdentifiers == null || _nvidiaDisplayConfig.PhysicalAdapters == null))
            {
                errorMessage = "The profile's saved NVIDIA display configuration is incomplete.";
                return false;
            }

            if (_amdDisplayConfig.IsInUse && (_amdDisplayConfig.DisplayIdentifiers == null || _amdDisplayConfig.Displays == null || _amdDisplayConfig.GPUs == null))
            {
                errorMessage = "The profile's saved AMD display configuration is incomplete.";
                return false;
            }

            if (_intelDisplayConfig.IsInUse && (_intelDisplayConfig.DisplayIdentifiers == null || _intelDisplayConfig.PhysicalAdapters == null || _intelDisplayConfig.Displays == null))
            {
                errorMessage = "The profile's saved Intel display configuration is incomplete.";
                return false;
            }

            return true;
        }

        public virtual List<string> GetUndetectedDisplayIdentifiers()
        {
            List<string> connectedDisplayIdentifiers = ProfileRepository.ConnectedDisplayIdentifiers;

            List<string> undetectedDisplayIdentifiers = ProfileDisplayIdentifiers
                .Where(identifier => !String.IsNullOrWhiteSpace(identifier))
                .Where(identifier => !connectedDisplayIdentifiers.Contains(identifier, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            IntelLibrary intelLibrary = IntelLibrary.GetLibrary();
            if (intelLibrary.IsInstalled && undetectedDisplayIdentifiers.Count > 0)
            {
                List<string> topologyHiddenIdentifiers = intelLibrary.GetCombinedDisplayTopologyHiddenIdentifiers(IntelDisplayConfig, undetectedDisplayIdentifiers);
                undetectedDisplayIdentifiers = undetectedDisplayIdentifiers
                    .Except(topologyHiddenIdentifiers, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            return undetectedDisplayIdentifiers;
        }

        public virtual List<string> GetUndetectedDisplayDescriptions()
        {
            return GetUndetectedDisplayIdentifiers()
                .Select(GetDisplayDescription)
                .ToList();
        }

        private string GetDisplayDescription(string displayIdentifier)
        {
            string[] parts = displayIdentifier.Split('|');
            if (parts.Length == 0)
                return "An unknown display";

            if (parts[0].Equals("NVIDIA", StringComparison.OrdinalIgnoreCase) && parts.Length >= 9)
            {
                string displayName = GetWindowsDisplayName(parts[5], parts[6]);
                string gpuName = parts[1];
                string connectionType = GetFriendlyConnectionType(parts[4]);
                string displayNumber = GetNvidiaDisplayNumber(parts[8]);

                if (String.IsNullOrWhiteSpace(displayName))
                    displayName = "An external display";

                if (!String.IsNullOrWhiteSpace(displayNumber))
                    displayName = $"{displayName} ({displayNumber})";

                return $"{displayName} was previously connected by {connectionType} to {gpuName}.";
            }

            if (parts[0].Equals("AMDADLX", StringComparison.OrdinalIgnoreCase) && parts.Length >= 6)
            {
                string gpuName = parts[1];
                string connectionType = GetFriendlyConnectionType(parts[4]);
                bool isBuiltInDisplay = parts.Any(part => part.Equals("DISPLAY_TYPE_LCD_PANEL", StringComparison.OrdinalIgnoreCase));
                string displayName = isBuiltInDisplay ? "The built-in laptop display" : "An external display";

                return isBuiltInDisplay
                    ? $"{displayName} was previously driven by {gpuName}."
                    : $"{displayName} was previously connected by {connectionType} to {gpuName}.";
            }

            if (parts[0].Equals("WINAPI", StringComparison.OrdinalIgnoreCase))
            {
                string displayName = parts.LastOrDefault();
                string connectionType = parts.Length > 2 ? GetFriendlyConnectionType(parts[2]) : String.Empty;

                if (!String.IsNullOrWhiteSpace(displayName))
                    return String.IsNullOrWhiteSpace(connectionType)
                        ? $"{displayName}"
                        : $"{displayName} was previously connected by {connectionType}.";
            }

            return "An unavailable display in this profile";
        }

        private string GetWindowsDisplayName(string manufacturerCode, string productCode)
        {
            if (!UInt32.TryParse(productCode, out uint productCodeValue) || _windowsDisplayConfig.DisplayIdentifiers == null)
                return String.Empty;

            string monitorIdentifier = $"DISPLAY#{manufacturerCode}{productCodeValue:X4}";
            string matchingIdentifier = _windowsDisplayConfig.DisplayIdentifiers.FirstOrDefault(identifier => identifier.IndexOf(monitorIdentifier, StringComparison.OrdinalIgnoreCase) >= 0);
            if (String.IsNullOrWhiteSpace(matchingIdentifier))
                return String.Empty;

            string displayName = matchingIdentifier.Split('|').LastOrDefault();
            return displayName ?? String.Empty;
        }

        private string GetNvidiaDisplayNumber(string displayId)
        {
            if (String.IsNullOrWhiteSpace(displayId) || _nvidiaDisplayConfig.DisplayNames == null || !_nvidiaDisplayConfig.DisplayNames.TryGetValue(displayId, out string displayName))
                return String.Empty;

            return displayName.Replace("\\\\.\\DISPLAY", "Windows display ", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetFriendlyConnectionType(string connectionType)
        {
            if (String.IsNullOrWhiteSpace(connectionType) || connectionType == "#")
                return "an unknown connection";

            string friendlyConnectionType = connectionType
                .Replace("NV_MONITOR_CONN_TYPE_", String.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("DISPLAY_CONTYPE_", String.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace('_', ' ');

            if (friendlyConnectionType.Equals("EDP", StringComparison.OrdinalIgnoreCase))
                return "the built-in display connection";

            return friendlyConnectionType;
        }



        public virtual bool CopyTo(ProfileItem profile, bool overwriteId = true)
        {
            if (overwriteId == true)
            {
                profile.UUID = UUID;
                profile.SavedProfileRevision = SavedProfileRevision;
            }

            // Copy all our profile data over to the other profile
            profile.Name = Name;
            profile.AMDDisplayConfig = AMDDisplayConfig;
            profile.NVIDIADisplayConfig = NVIDIADisplayConfig; 
            profile.IntelDisplayConfig = IntelDisplayConfig;
            profile.WindowsDisplayConfig = WindowsDisplayConfig;            
            profile.ProfileIcon = ProfileIcon;
            profile.SavedProfileIconCacheFilename = SavedProfileIconCacheFilename;
            profile.ProfileBitmap = ProfileBitmap;
            profile.ProfileTightestBitmap = ProfileTightestBitmap;
            profile.ProfileDisplayIdentifiers = ProfileDisplayIdentifiers;
            profile._screens = _screens;
            profile.WallpaperConfiguration = Wallpaper.Copy(WallpaperConfiguration);
            profile.ApplyProfileCount = ApplyProfileCount;
            profile.ApplyProfileDelay = ApplyProfileDelay;
            profile.ForceExplorerRestart = ForceExplorerRestart;
            return true;
        }

        internal ProfileItem WithWallpaper(WallpaperConfig configuration)
        {
            ProfileItem copy = (ProfileItem)MemberwiseClone();
            copy.WallpaperConfiguration = configuration;
            return copy;
        }

        internal ProfileItem WithDisplayConfiguration(WINDOWS_DISPLAY_CONFIG windowsConfig, Dictionary<ulong, ulong> adapterMap)
        {
            ProfileItem copy = (ProfileItem)MemberwiseClone();
            NVIDIA_DISPLAY_CONFIG nvidiaConfig = NVIDIADisplayConfig;
            if (nvidiaConfig.IsInUse && adapterMap.Any(adapter => adapter.Key != adapter.Value))
                NVIDIALibrary.GetLibrary().PatchNVIDADisplayConfig(ref nvidiaConfig, adapterMap);
            copy.NVIDIADisplayConfig = nvidiaConfig;
            copy.WindowsDisplayConfig = windowsConfig;
            return copy;
        }

        public virtual bool PreSave()
        {
            // Return if it is valid and we should continue
            return HasUsableSavedConfiguration(out _);
        }


        public bool CreateProfileFromCurrentDisplaySettings(bool captureWallpaper = true) =>
            CreateProfileFromCurrentDisplaySettings(captureWallpaper, allowVendorFallback: false, includePresentation: true, collectConnectedIdentifiers: false, out _);

        internal bool CreateProfileFromCurrentDisplaySettings(bool captureWallpaper, out List<string> connectedIdentifiers) =>
            CreateProfileFromCurrentDisplaySettings(captureWallpaper, allowVendorFallback: false, includePresentation: true, collectConnectedIdentifiers: true, out connectedIdentifiers);

        /// <summary>
        /// Captures configuration for temporary comparisons or rollback without generating presentation images.
        /// </summary>
        public bool CaptureCurrentDisplayConfiguration(bool captureWallpaper = true) =>
            CaptureCurrentDisplayConfiguration(captureWallpaper, allowVendorFallback: false);

        internal bool CaptureCurrentDisplayConfiguration(bool captureWallpaper, bool allowVendorFallback) =>
            CreateProfileFromCurrentDisplaySettings(captureWallpaper, allowVendorFallback, includePresentation: false, collectConnectedIdentifiers: false, out _);

        private bool CreateProfileFromCurrentDisplaySettings(bool captureWallpaper, bool allowVendorFallback, bool includePresentation,
            bool collectConnectedIdentifiers, out List<string> connectedIdentifiers)
        {
            connectedIdentifiers = null;
            // Calling the 3 different libraries automatically gets the different configs from each of the 3 video libraries.
            // If the video library isn't in use then it also fills in the defaults so that the JSON file can save properly
            // (C# Structs populate with default values which mean that arrays start with null)

            Stopwatch totalTimer = Stopwatch.StartNew();
            try
            {
                //await Program.AppBackgroundTaskSemaphoreSlim.WaitAsync(0);
                NVIDIALibrary nvidiaLibrary = NVIDIALibrary.GetLibrary();
                AMDLibrary amdLibrary = AMDLibrary.GetLibrary();
                IntelLibrary intelLibrary = IntelLibrary.GetLibrary();
                WinLibrary winLibrary = WinLibrary.GetLibrary();

                Stopwatch stageTimer = Stopwatch.StartNew();
                bool windowsCaptured = winLibrary.UpdateActiveConfig(out List<string> windowsConnected, collectConnectedIdentifiers);
                SharedLogger.logger.Debug($"ProfileItem/CreateProfileFromCurrentDisplaySettings: Windows capture for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={windowsCaptured}).");
                if (!windowsCaptured)
                {
                    SharedLogger.logger.Warn($"ProfileItem/CreateProfileFromCurrentDisplaySettings: Could not refresh the active Windows display configuration while capturing profile '{Name}'.");
                    return false;
                }

                stageTimer.Restart();
                List<string> nvidiaConnected = collectConnectedIdentifiers ? new List<string>() : null;
                bool nvidiaCaptured = !nvidiaLibrary.IsInstalled || nvidiaLibrary.UpdateActiveConfig(out nvidiaConnected, collectConnectedIdentifiers);
                if (nvidiaLibrary.IsInstalled)
                    SharedLogger.logger.Debug($"ProfileItem/CreateProfileFromCurrentDisplaySettings: NVIDIA capture for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={nvidiaCaptured}).");
                stageTimer.Restart();
                List<string> amdConnected = collectConnectedIdentifiers ? new List<string>() : null;
                bool amdCaptured = !amdLibrary.IsInstalled || amdLibrary.UpdateActiveConfig(out amdConnected, collectConnectedIdentifiers);
                if (amdLibrary.IsInstalled)
                    SharedLogger.logger.Debug($"ProfileItem/CreateProfileFromCurrentDisplaySettings: AMD capture for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={amdCaptured}).");
                stageTimer.Restart();
                List<string> intelConnected = collectConnectedIdentifiers ? new List<string>() : null;
                bool intelCaptured = !intelLibrary.IsInstalled || intelLibrary.UpdateActiveConfig(out intelConnected, collectConnectedIdentifiers);
                if (intelLibrary.IsInstalled)
                    SharedLogger.logger.Debug($"ProfileItem/CreateProfileFromCurrentDisplaySettings: Intel capture for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={intelCaptured}).");
                if (!nvidiaCaptured || !amdCaptured || !intelCaptured)
                {
                    SharedLogger.logger.Warn($"ProfileItem/CreateProfileFromCurrentDisplaySettings: Could not capture fresh vendor display settings for {Name}.");
                    if (!allowVendorFallback)
                        return false;
                }

                _nvidiaDisplayConfig = nvidiaCaptured ? nvidiaLibrary.ActiveDisplayConfig : nvidiaLibrary.CreateDefaultConfig();
                _amdDisplayConfig = amdCaptured ? amdLibrary.ActiveDisplayConfig : amdLibrary.CreateDefaultConfig();
                _intelDisplayConfig = intelCaptured ? intelLibrary.ActiveDisplayConfig : intelLibrary.CreateDefaultConfig();
                _windowsDisplayConfig = winLibrary.ActiveDisplayConfig;
                _profileDisplayIdentifiers = ActiveDisplayInventory.GetIdentifiers(_windowsDisplayConfig, _nvidiaDisplayConfig, _amdDisplayConfig, _intelDisplayConfig);

                // Capture per-monitor wallpaper settings for this profile (only when explicitly saving/updating)
                if (captureWallpaper)
                {
                    stageTimer.Restart();
                    _wallpaperConfiguration = Wallpaper.CaptureCurrentWallpaperConfig();
                    SharedLogger.logger.Debug($"ProfileItem/CreateProfileFromCurrentDisplaySettings: Wallpaper capture for '{Name}' took {stageTimer.ElapsedMilliseconds} ms.");
                }

                stageTimer.Restart();
                UpdateCapturedPresentation(includePresentation, GetScreenPositions);
                if (includePresentation)
                    SharedLogger.logger.Debug($"ProfileItem/CreateProfileFromCurrentDisplaySettings: Screen positions and icons for '{Name}' took {stageTimer.ElapsedMilliseconds} ms.");

                if (collectConnectedIdentifiers)
                    connectedIdentifiers = CombineConnectedIdentifiers(nvidiaConnected, amdConnected, intelConnected, windowsConnected);

                return true;
                
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/CreateProfileFromCurrentDisplaySettings: Exception within CreateProfileFromCurrentDisplaySettings function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                return false;
            }
            finally
            {
                SharedLogger.logger.Debug($"ProfileItem/CreateProfileFromCurrentDisplaySettings: Total capture for '{Name}' took {totalTimer.ElapsedMilliseconds} ms.");
            }
        }

        private static List<string> CombineConnectedIdentifiers(params List<string>[] sources)
        {
            if (sources.Any(source => source == null))
                return null;

            List<string> identifiers = new List<string>();
            foreach (List<string> source in sources)
                identifiers.AddRange(source);
            identifiers.Sort();
            return identifiers;
        }

        private void UpdateCapturedPresentation(bool includePresentation, Func<List<ScreenPosition>> getScreenPositions)
        {
            if (!includePresentation)
            {
                _screens = new List<ScreenPosition>();
                _profileIcon = null;
                _profileBitmap = null;
                _profileShortcutBitmap = null;
                return;
            }

            _screens = getScreenPositions();
            _profileIcon = new ProfileIcon(this);
            _profileBitmap = ProfileIcon.ToBitmap(256, 256);
            _profileShortcutBitmap = ProfileIcon.ToTightestBitmap();
        }


        public bool CreateShortcut(string shortcutFileName)
        {
            if (string.IsNullOrWhiteSpace(shortcutFileName))
                return false;

            string temporaryShortcutFileName = null;
            try
            {
                shortcutFileName = Path.GetFullPath(Path.ChangeExtension(shortcutFileName, ".lnk"));
                // Save the new link before replacing any existing shortcut.
                temporaryShortcutFileName = Path.Combine(Path.GetDirectoryName(shortcutFileName), $"{Guid.NewGuid():N}.lnk");
                WshShell shell = new WshShell();
                IWshShortcut shortcut = (IWshShortcut)shell.CreateShortcut(temporaryShortcutFileName);
                shortcut.TargetPath = Environment.ProcessPath;
                shortcut.Arguments = $"{DisplayMagicianStartupAction.ChangeProfile} \"{UUID}\"";
                shortcut.Description = $"Change to the '{Name}' DisplayMagician Display Profile.";
                shortcut.WorkingDirectory = Path.GetDirectoryName(Environment.ProcessPath) ?? string.Empty;

                // Windows uses the target's icon when no custom icon is specified.
                if (System.IO.File.Exists(SavedProfileIconCacheFilename))
                    shortcut.IconLocation = $"{SavedProfileIconCacheFilename},0";

                shortcut.Save();
                System.IO.File.Move(temporaryShortcutFileName, shortcutFileName, overwrite: true);
                return true;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, $"ProfileItem/CreateShortcut: Could not save the shortcut for profile '{Name}' to '{shortcutFileName}' using icon '{SavedProfileIconCacheFilename}'.");
                try
                {
                    if (System.IO.File.Exists(temporaryShortcutFileName))
                        System.IO.File.Delete(temporaryShortcutFileName);
                }
                catch (Exception cleanupException) when (cleanupException is IOException or UnauthorizedAccessException)
                {
                    SharedLogger.logger.Warn(cleanupException, $"ProfileItem/CreateShortcut: Could not remove temporary shortcut '{temporaryShortcutFileName}'.");
                }
                return false;
            }
        }

        // Actually set this profile active
        public bool SetActive(bool useADLEyefinity = false, int delayInMs = ProfileRepository.DefaultDisplayProfileStepDelayMs)
        {
            WinLibrary winLibrary = null;
            try
            {
                NVIDIALibrary nvidiaLibrary = NVIDIALibrary.GetLibrary();
                AMDLibrary amdLibrary = AMDLibrary.GetLibrary();
                IntelLibrary intelLibrary = IntelLibrary.GetLibrary();
                winLibrary = WinLibrary.GetLibrary();

                bool applyNVIDIASettings = false;
                bool applyAMDSettings = false;
                bool applyIntelSettings = false;
                bool itWorkedforNVIDIA = false;
                bool itWorkedforAMD = false;
                bool itWorkedforIntel = false;
                bool itWorkedforWindows = false;
                bool itWorkedforNVIDIAOverride = false;
                bool itWorkedforAMDOverride = false;
                bool itWorkedforIntelOverride = false;
                bool errorApplyingSomething = false;
                Stopwatch stageTimer = Stopwatch.StartNew();

                // Wake up all attached displays in case they have gone to sleep
                WinLibrary.WakeUpAllDisplays(delayInMs);
                SharedLogger.logger.Debug($"ProfileItem/SetActive: Display wake-up for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (stepDelay={delayInMs} ms).");

                stageTimer.Restart();
                if (nvidiaLibrary.IsInstalled)
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: The NVIDIA NvAPI DLL is available to use on this computer.");
                    if (NVIDIADisplayConfig.IsInUse)
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: The NVIDIA display settings are used in this display profile.");
                        if (NVIDIADisplayConfig.DisplayIdentifiers.Count > 0)
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: There are {NVIDIADisplayConfig.DisplayIdentifiers.Count} displays connected to the NVIDIA video card.");
                            if (nvidiaLibrary.IsPossibleConfig(NVIDIADisplayConfig))
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: The NVIDIA display settings in {Name} are possible to use right now, so we'll use attempt to use them shortly.");
                                applyNVIDIASettings = true;
                            }
                            else
                            {
                                SharedLogger.logger.Warn($"ProfileItem/SetActive: The NVIDIA display settings in {Name} were NOT possible to be applied.");
                            }
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying NVIDIA display settings as no screens are connected to the NVIDIA video card.");
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying NVIDIA display settings as the NVIDIA settings are not in use in this display profile.");
                    }
                }
                else
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying NVIDIA display settings as the NVIDIA library isn't installed.");
                }

                if (amdLibrary.IsInstalled)
                {
                    if (AMDDisplayConfig.IsInUse)
                    {
                        if (AMDDisplayConfig.DisplayIdentifiers.Count > 0)
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: There are {AMDDisplayConfig.DisplayIdentifiers.Count} displays connected to the AMD video card.");
                            if (amdLibrary.IsPossibleConfig(AMDDisplayConfig))
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: The AMD display settings in {Name} are possible to use right now, so we'll use attempt to use them.");
                                applyAMDSettings = true;
                            }
                            else
                            {
                                SharedLogger.logger.Warn($"ProfileItem/SetActive: The AMD display settings in {Name} are NOT possible to be applied.");
                            }
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying AMD display settings as there are no displays connected to the AMD video card.");
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying AMD display settings as the AMD settings are not in use in this display profile.");
                    }

                }
                else
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying AMD display settings as the AMD library isn't installed.");
                }

                if (intelLibrary.IsInstalled)
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: The Intel IGCL DLL is available to use on this computer.");
                    if (IntelDisplayConfig.IsInUse)
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: The Intel display settings are used in this display profile.");
                        if (IntelDisplayConfig.DisplayIdentifiers.Count > 0)
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: There are {IntelDisplayConfig.DisplayIdentifiers.Count} displays connected to the Intel video card.");
                            if (intelLibrary.IsPossibleConfig(IntelDisplayConfig))
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: The Intel display settings in {Name} are possible to use right now, so we'll use attempt to use them shortly.");
                                applyIntelSettings = true;
                            }
                            else
                            {
                                SharedLogger.logger.Warn($"ProfileItem/SetActive: The Intel display settings in {Name} were NOT possible to be applied.");
                            }
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying Intel display settings as no screens are connected to the Intel video card.");
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying Intel display settings as the Intel settings are not in use in this display profile.");
                    }
                }
                else
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying Intel display settings as the Intel library isn't installed.");
                }
                SharedLogger.logger.Debug($"ProfileItem/SetActive: Vendor eligibility checks for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (NVIDIA={applyNVIDIASettings}, AMD={applyAMDSettings}, Intel={applyIntelSettings}).");

                winLibrary.InvalidateActiveConfig();
                if (applyNVIDIASettings)
                {
                    // If a Surround/Mosaic Display is required, all source monitors must be active
                    // before NvAPI can create it.
                    // A previous profile may have disabled one of the required monitors, so
                    // we enable all connected displays in Windows first just to be sure.
                    if (NVIDIADisplayConfig.MosaicConfig.IsMosaicEnabled)
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: NVIDIA Surround/Mosaic Display required – enabling all connected displays so NvAPI can see them as active outputs.");
                        stageTimer.Restart();
                        WinLibrary.EnableAllConnectedDisplays();
                        Thread.Sleep(delayInMs);
                        SharedLogger.logger.Debug($"ProfileItem/SetActive: NVIDIA topology preparation for '{Name}' took {stageTimer.ElapsedMilliseconds} ms including the step delay.");
                    }
                    stageTimer.Restart();
                    itWorkedforNVIDIA = nvidiaLibrary.SetActiveConfig(NVIDIADisplayConfig, delayInMs);
                    SharedLogger.logger.Debug($"ProfileItem/SetActive: NVIDIA configuration for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={itWorkedforNVIDIA}).");
                    Thread.Sleep(delayInMs); // Give it a second to wake up the displays
                    if (itWorkedforNVIDIA)
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: The NVIDIA display settings in {Name} were sucessfully applied.");
                    }
                    else
                    {
                        SharedLogger.logger.Warn($"ProfileItem/SetActive: The NVIDIA display settings in {Name} were NOT applied successfully.");
                        errorApplyingSomething = true;
                    }
                }
                else
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping NVIDIA Settings as they are not used in {Name}.");
                }


                if (applyAMDSettings)
                {
                    // If an Eyefinity Display is required, all source monitors must be active
                    // before ADLX can create it.
                    // A previous profile may have disabled one of the required monitors, so
                    // we enable all connected displays in Windows first just to be sure.
                    if (AMDDisplayConfig.IsEyefinity)
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: AMD Eyefinity Display required – enabling all connected displays so ADLX can see them as active outputs.");
                        stageTimer.Restart();
                        WinLibrary.EnableAllConnectedDisplays();
                        Thread.Sleep(delayInMs);
                        SharedLogger.logger.Debug($"ProfileItem/SetActive: AMD topology preparation for '{Name}' took {stageTimer.ElapsedMilliseconds} ms including the step delay.");
                    }
                    stageTimer.Restart();
                    itWorkedforAMD = amdLibrary.SetActiveConfig(AMDDisplayConfig, useADLEyefinity, delayInMs);
                    SharedLogger.logger.Debug($"ProfileItem/SetActive: AMD configuration for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={itWorkedforAMD}).");
                    Thread.Sleep(delayInMs); // Give it a second to wake up the displays
                    if (itWorkedforAMD)
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: The AMD display settings in {Name} were sucessfully applied.");
                    }
                    else
                    {
                        SharedLogger.logger.Warn($"ProfileItem/SetActive: The AMD display settings in {Name} were NOT applied successfully.");
                        errorApplyingSomething = true;
                    }
                }
                else
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping AMD Settings as they are not used in {Name}.");
                }

                if (applyIntelSettings)
                {
                    // If a Combined Display is required, all source monitors must be active
                    // (CTL_DISPLAY_CONFIG_FLAG_DISPLAY_ACTIVE) before IGCL can create it.
                    // A previous profile may have disabled one of the required monitors, so
                    // we enable all connected displays in Windows first just to be sure.
                    if (IntelDisplayConfig.CombinedDisplayIsInUse)
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: Intel Combined Display required – enabling all connected displays so IGCL can see them as active outputs.");
                        stageTimer.Restart();
                        WinLibrary.EnableAllConnectedDisplays();
                        Thread.Sleep(delayInMs);
                        SharedLogger.logger.Debug($"ProfileItem/SetActive: Intel topology preparation for '{Name}' took {stageTimer.ElapsedMilliseconds} ms including the step delay.");
                    }

                    SharedLogger.logger.Trace($"ProfileItem/SetActive: Attempting to apply Intel display config from {Name}...");
                    stageTimer.Restart();
                    itWorkedforIntel = intelLibrary.SetActiveConfig(IntelDisplayConfig, delayInMs);
                    SharedLogger.logger.Debug($"ProfileItem/SetActive: Intel configuration for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={itWorkedforIntel}).");
                    Thread.Sleep(delayInMs); // Give it a second to wake up the displays
                    if (itWorkedforIntel)
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: The Intel display settings within {Name} were sucessfully applied.");
                    }
                    else
                    {
                        SharedLogger.logger.Warn($"ProfileItem/SetActive: The Intel display settings within {Name} were NOT applied successfully.");
                        errorApplyingSomething = true;
                    }
                }
                else
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping Intel Settings as they are not used in {Name}.");
                }
                

                // Re-enable connected displays after vendor topology changes before applying the Windows layout.
                if ((intelLibrary.IsInstalled && itWorkedforIntel) || (amdLibrary.IsInstalled && itWorkedforAMD) || (nvidiaLibrary.IsInstalled && itWorkedforNVIDIA))
                {
                    stageTimer.Restart();
                    WinLibrary.EnableAllConnectedDisplays();
                    Thread.Sleep(delayInMs);
                    winLibrary.InvalidateActiveConfig();
                    // Get the current display layout so that Windows has an accurate view of the connected displays before applying the Windows layout. It will ensure that the known displays are accurately reflected.
                    if (!winLibrary.UpdateActiveConfig())
                        SharedLogger.logger.Warn($"ProfileItem/SetActive: Could not refresh the Windows display configuration after applying vendor settings in '{Name}'.");
                    SharedLogger.logger.Debug($"ProfileItem/SetActive: Windows topology preparation and refresh after vendor configuration for '{Name}' took {stageTimer.ElapsedMilliseconds} ms including the step delay.");
                }

                // Then let's try to also apply the windows changes
                // Note: we are unable to check if the Windows CCD display config is possible, as it won't match if either the current display config is a Mosaic config,
                // or if the display config we want to change to is a Mosaic config. So we just have to assume that it will work!
                SharedLogger.logger.Trace($"ProfileItem/SetActive: Attempting to apply Windows display config in{Name}...");
                stageTimer.Restart();
                itWorkedforWindows = winLibrary.SetActiveConfig(WindowsDisplayConfig, delayInMs);
                SharedLogger.logger.Debug($"ProfileItem/SetActive: Windows configuration for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={itWorkedforWindows}).");
                Thread.Sleep(delayInMs);
                if (itWorkedforWindows)
                {
                    SharedLogger.logger.Trace($"ProfileItem/SetActive: The Windows CCD display settings within {Name} were applied correctly, so now attempting to apply any overrides.");

                    if (applyNVIDIASettings)
                    {
                        if (itWorkedforNVIDIA)
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: Attempting to apply 2nd part of the NVIDIA display config from {Name}...");
                            stageTimer.Restart();
                            itWorkedforNVIDIAOverride = nvidiaLibrary.SetActiveConfigOverride(NVIDIADisplayConfig, delayInMs);
                            SharedLogger.logger.Debug($"ProfileItem/SetActive: NVIDIA overrides for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={itWorkedforNVIDIAOverride}).");
                            Thread.Sleep(delayInMs);
                            if (itWorkedforNVIDIAOverride)
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: The NVIDIA display settings that override windows within {Name} were applied correctly.");
                            }
                            else
                            {
                                SharedLogger.logger.Warn($"ProfileItem/SetActive: The NVIDIA display settings that override windows within {Name} were NOT applied correctly.");
                                errorApplyingSomething = true;
                            }
                        }
                        else
                        {
                            if (nvidiaLibrary.IsInstalled)
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying NVIDIA display overrides as the NVIDIA display settings didn't apply correctly!");
                            }
                            else
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying NVIDIA display overrides as the NVIDIA library isn't installed.");
                            }
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying NVIDIA display overrides as the NVIDIA video card doesn't have any displays in this profile.");
                    }

                    if (applyAMDSettings)
                    {
                        if (itWorkedforAMD)
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: Attempting to apply 2nd part of the AMD display config in {Name}...");
                            stageTimer.Restart();
                            itWorkedforAMDOverride = amdLibrary.SetActiveConfigOverride(AMDDisplayConfig, delayInMs);
                            SharedLogger.logger.Debug($"ProfileItem/SetActive: AMD overrides for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={itWorkedforAMDOverride}).");
                            Thread.Sleep(delayInMs);
                            if (itWorkedforAMDOverride)
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: The AMD display settings that override windows within {Name} were applied correctly.");
                            }
                            else
                            {
                                SharedLogger.logger.Warn($"ProfileItem/SetActive: The AMD display settings that override windows within {Name} were NOT applied correctly.");
                                errorApplyingSomething = true;
                            }
                        }
                        else
                        {
                            if (amdLibrary.IsInstalled)
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying AMD display overrides as the AMD display settings didn't apply correctly!");
                            }
                            else
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying AMD display overrides as the AMD library isn't installed.");
                            }
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying AMD display overrides as the AMD video card doesn't have any displays in this profile.");
                        Console.WriteLine("Skipping applying AMD display overrides as the AMD video card doesn't have any displays in this profile.");
                    }

                    if (applyIntelSettings)
                    {
                        if (itWorkedforIntel)
                        {
                            SharedLogger.logger.Trace($"ProfileItem/SetActive: Attempting to apply 2nd part of the Intel display config in {Name}...");
                            stageTimer.Restart();
                            itWorkedforIntelOverride = intelLibrary.SetActiveConfigOverride(IntelDisplayConfig, delayInMs);
                            SharedLogger.logger.Debug($"ProfileItem/SetActive: Intel overrides for '{Name}' took {stageTimer.ElapsedMilliseconds} ms (success={itWorkedforIntelOverride}).");
                            Thread.Sleep(delayInMs);
                            if (itWorkedforIntelOverride)
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: The Intel display settings that override windows within {Name} were applied correctly.");
                            }
                            else
                            {
                                SharedLogger.logger.Warn($"ProfileItem/SetActive: The Intel display settings that override windows within {Name} were NOT applied correctly.");
                                errorApplyingSomething = true;
                            }
                        }
                        else
                        {
                            if (intelLibrary.IsInstalled)
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying Intel display overrides as the Intel display settings didn't apply correctly!");
                            }
                            else
                            {
                                SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying Intel display overrides as the Intel library isn't installed.");
                            }
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Trace($"ProfileItem/SetActive: Skipping applying Intel display overrides as the Intel video card doesn't have any displays in this profile.");
                    }

                }
                else
                {
                    SharedLogger.logger.Error($"ProfileItem/SetActive: The Windows CCD display settings in {Name} were NOT applied correctly, so skipping setting the overrides.");
                    errorApplyingSomething = true;
                }

                // Give the final error if there are any
                if (errorApplyingSomething)
                {
                    SharedLogger.logger.Error($"ProfileItem/SetActive: ProfileItem was unable to successfully apply your display profile within {Name}.");
                }
                else
                {
                    SharedLogger.logger.Debug($"ProfileItem/SetActive: Applied display settings for {Name}; final layout verification is still pending.");
                }
            
                return !errorApplyingSomething;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/SetActive: Exception within SetActive function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                return false;
            }
            finally
            {
                winLibrary?.InvalidateActiveConfig();
            }

        }

        public List<ScreenPosition> GetScreenPositions()
        {

            List<ScreenPosition> allScreens = new List<ScreenPosition>() { };

            List<ScreenPosition> nvidiaScreens = new List<ScreenPosition>() { };

            try
            {
                if (NVIDIALibrary.GetLibrary().IsInstalled)
                {
                    nvidiaScreens.AddRange(GetNVIDIAScreenPositions());

                    // Ignore any windows screens that already exist from AMD and NVIDIA
                    // IMPORTANT: This logic depends on allScreens only containing NVIDIA and AMD screens, and also that AMD and NVIDIA don't each add the same screen
                    // If you change any code above this, then you need to make suyre this is still true!
                    foreach (var screen in nvidiaScreens)
                    {
                        if (!allScreens.Contains(screen))
                        {
                            allScreens.Add(screen);
                        }
                    }
                }

                List<ScreenPosition> amdScreens = new List<ScreenPosition>() { };

                if (AMDLibrary.GetLibrary().IsInstalled)
                {
                    amdScreens.AddRange(GetAMDScreenPositions());

                    // Ignore any windows screens that already exist from AMD and NVIDIA
                    // IMPORTANT: This logic depends on allScreens only containing NVIDIA and AMD screens, and also that AMD and NVIDIA don't each add the same screen
                    // If you change any code above this, then you need to make suyre this is still true!
                    foreach (var screen in amdScreens)
                    {
                        if (!allScreens.Contains(screen))
                        {
                            allScreens.Add(screen);
                        }
                    }

                }

                List<ScreenPosition> intelScreens = new List<ScreenPosition>() { };

                if (IntelLibrary.GetLibrary().IsInstalled)
                {
                    intelScreens.AddRange(GetIntelScreenPositions());
                    // Ignore any windows screens that already exist from AMD and NVIDIA
                    // IMPORTANT: This logic depends on allScreens only containing NVIDIA and AMD screens, and also that AMD and NVIDIA don't each add the same screen
                    // If you change any code above this, then you need to make suyre this is still true!
                    foreach (var screen in intelScreens)
                    {
                        if (!allScreens.Contains(screen))
                        {
                            allScreens.Add(screen);
                        }
                    }
                }

                List<ScreenPosition> winScreens = new List<ScreenPosition>() { };
                winScreens.AddRange(GetWindowsScreenPositions());

                // Now we need to merge the windows screens with the Intel, AMD and NVIDIA screens,
                // but we also need to ensure that the cloned screen data is copied across if it matches one of the 
                // earlier screens provided by the other video libraries.
                foreach (var screen in winScreens)
                {
                    int existingIndex = allScreens.FindIndex(s =>
                        s.ScreenX == screen.ScreenX &&
                        s.ScreenY == screen.ScreenY &&
                        s.ScreenWidth == screen.ScreenWidth &&
                        s.ScreenHeight == screen.ScreenHeight);

                    if (existingIndex >= 0)
                    {
                        ScreenPosition existingScreen = allScreens[existingIndex];

                        // Preserve the vendor/library label, but merge Windows clone metadata.
                        if (screen.IsClone)
                        {
                            existingScreen.IsClone = true;
                            existingScreen.ClonedCopies = screen.ClonedCopies;
                        }

                        // Also merge useful Windows metadata if the vendor screen did not already have it.
                        if (existingScreen.RefreshRateHz <= 0 && screen.RefreshRateHz > 0)
                            existingScreen.RefreshRateHz = screen.RefreshRateHz;

                        if (string.IsNullOrEmpty(existingScreen.ColorEncoding) && !string.IsNullOrEmpty(screen.ColorEncoding))
                            existingScreen.ColorEncoding = screen.ColorEncoding;

                        if (existingScreen.BitsPerColorChannel <= 0 && screen.BitsPerColorChannel > 0)
                            existingScreen.BitsPerColorChannel = screen.BitsPerColorChannel;

                        allScreens[existingIndex] = existingScreen;
                    }
                    else
                    {
                        allScreens.Add(screen);
                    }
                }

                // Record the taskbar locations for each display
                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Recording the taskbar locations for each display");
                for (int i = 0; i < allScreens.Count; i++)
                {
                    ScreenPosition screen = allScreens[i];

                    foreach (var taskbarPosition in _windowsDisplayConfig.TaskbarPositions)
                    {
                        if (screen.ScreenX == taskbarPosition.Key.Left &&
                            screen.ScreenY == taskbarPosition.Key.Top &&
                            screen.ScreenWidth + screen.ScreenX == taskbarPosition.Key.Right &&
                            screen.ScreenHeight + screen.ScreenY == taskbarPosition.Key.Bottom)
                        {
                            screen.TaskbarPosition = taskbarPosition.Value;
                            continue;
                        }

                    }
                    allScreens[i] = screen;
                }

            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/GetScreenPositions: Exception within GetScreenPositions function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            return allScreens;
        }        

        private static string FormatColorEncoding(DISPLAYCONFIG_COLOR_ENCODING encoding) => encoding switch
        {
            DISPLAYCONFIG_COLOR_ENCODING.DISPLAYCONFIG_COLOR_ENCODING_RGB      => "RGB",
            DISPLAYCONFIG_COLOR_ENCODING.DISPLAYCONFIG_COLOR_ENCODING_YCBCR444 => "YCbCr444",
            DISPLAYCONFIG_COLOR_ENCODING.DISPLAYCONFIG_COLOR_ENCODING_YCBCR422 => "YCbCr422",
            DISPLAYCONFIG_COLOR_ENCODING.DISPLAYCONFIG_COLOR_ENCODING_YCBCR420 => "YCbCr420",
            DISPLAYCONFIG_COLOR_ENCODING.DISPLAYCONFIG_COLOR_ENCODING_INTENSITY => "Intensity",
            _ => encoding.ToString(),
        };

        private List<ScreenPosition> GetNVIDIAScreenPositions()
        {
            // If NVIDIA is not installed or not in use, then we can't get the screen positions so return an empty list
            if (!NVIDIALibrary.GetLibrary().IsInstalled || !_nvidiaDisplayConfig.IsInUse)
            {
                return new List<ScreenPosition>() { };
            }

            // Set up some colours
            Color primaryScreenColor = Color.FromArgb(0, 174, 241); // represents Primary screen blue
            Color spannedScreenColor = Color.FromArgb(118, 185, 0); // represents NVIDIA Green
            Color normalScreenColor = Color.FromArgb(155, 155, 155); // represents normal screen colour (gray)

            // Now we create the screens structure from the NVIDIA profile information
            _screens = new List<ScreenPosition>() { };

            try
            {
                int pathCount = _windowsDisplayConfig.DisplayConfigPaths.Length;
                // First of all we need to figure out how many display paths we have.
                if (pathCount < 1)
                {
                    // Return an empty screen if we have no Display Config Paths to use!
                    return _screens;
                }

                // Gather the mosaic grids from the new DTO
                var mosaicGrids = _nvidiaDisplayConfig.MosaicConfig.MosaicGridTopologies.Grids ?? Array.Empty<NVAPIMosaicGridTopoDto>();

                // Now we need to check for Spanned screens (Surround)
                if (_nvidiaDisplayConfig.MosaicConfig.IsMosaicEnabled && mosaicGrids.Length > 0)
                {
                    for (int i = 0; i < mosaicGrids.Length; i++)
                    {
                        ScreenPosition screen = new ScreenPosition();
                        screen.Library = "NVIDIA";
                        if (mosaicGrids[i].Displays.Length > 1)
                        {
                            // It's a spanned screen across multiple subscreens!
                            // Set some basics about the screen
                            screen.Name = "NVIDIA Surround/Mosaic";
                            screen.Colour = spannedScreenColor;
                            screen.Rotation = ScreenRotation.ROTATE_0;
                            // Set the initial taskbar location for this screen at the bottom
                            screen.TaskbarPosition = TaskbarPosition.Bottom;

                            // The same display size is used across the entire grid, so we can calculate here and reuse
                            var dispSettings = mosaicGrids[i].DisplaySettings;
                            int eachDisplayWidth = (int)dispSettings.Width;
                            int eachDisplayHeight = (int)dispSettings.Height;
                            int numRows = (int)mosaicGrids[i].Rows;
                            int numColumns = (int)mosaicGrids[i].Columns;

                            // Look up the position/resolution for this spanned screen from the adapter display config paths
                            try
                            {
                                uint displayId = mosaicGrids[i].Displays[0].DisplayId;
                                bool found = false;
                                foreach (var adapterKvp in _nvidiaDisplayConfig.PhysicalAdapters)
                                {
                                    if (found) break;
                                    foreach (var path in adapterKvp.Value.DisplayConfig.Paths ?? Array.Empty<NVAPIDisplayConfigPathDto>())
                                    {
                                        if (!path.HasSourceModeInfo) continue;
                                        foreach (var target in path.Targets ?? Array.Empty<NVAPIDisplayConfigTargetDto>())
                                        {
                                            if (target.DisplayId == displayId)
                                            {
                                                screen.Name = displayId.ToString();
                                                screen.ScreenX = path.SourceModeInfo.Position.x;
                                                screen.ScreenY = path.SourceModeInfo.Position.y;
                                                screen.ScreenWidth = (int)path.SourceModeInfo.Resolution.width;
                                                screen.ScreenHeight = (int)path.SourceModeInfo.Resolution.height;
                                                found = true;
                                                break;
                                            }
                                        }
                                        if (found) break;
                                    }
                                }
                            }
                            catch (KeyNotFoundException ex)
                            {
                                // Thrown if the Windows display doesn't match the NVIDIA display.
                                // Typically happens during configuration of a new Mosaic mode.
                                // If we hit this issue, then we just want to skip over it, as we can update it later when the user pushes the button.
                                // This only happens due to the auto detection stuff functionality we have built in to try and update as quickly as we can.
                                // So its something that we can safely ignore if we hit this exception as it is part of the expect behaviour
                                SharedLogger.logger.Trace(ex, $"ProfileItem/GetNVIDIAScreenPositions: The windows screen doesn't match the NVIDIA screen. This can happen during a transition to Mosaic.");
                                continue;
                            }
                            catch (Exception ex)
                            {
                                SharedLogger.logger.Trace(ex, $"ProfileItem/GetNVIDIAScreenPositions: Exception ocurred whilst looking for the Windows layout details now we know the size of this display.");
                                // If something else happens we need to put in some sensible defaults to avoid a crash to desktop
                                screen.ScreenX = 0;
                                screen.ScreenY = 0;
                                screen.ScreenWidth = eachDisplayWidth * numColumns;
                                screen.ScreenHeight = eachDisplayHeight * numRows;
                                screen.Rotation = ScreenRotation.ROTATE_0;
                            }
                        }
                        else
                        {
                            // It's a standalone screen within a mosaic topology
                            screen.Name = mosaicGrids[i].Displays[0].DisplayId.ToString();
                            screen.Colour = normalScreenColor;

                            try
                            {
                                uint displayId = mosaicGrids[i].Displays[0].DisplayId;
                                bool found = false;
                                foreach (var adapterKvp in _nvidiaDisplayConfig.PhysicalAdapters)
                                {
                                    if (found) break;
                                    foreach (var path in adapterKvp.Value.DisplayConfig.Paths ?? Array.Empty<NVAPIDisplayConfigPathDto>())
                                    {
                                        if (!path.HasSourceModeInfo) continue;
                                        foreach (var targetInfo in path.Targets ?? Array.Empty<NVAPIDisplayConfigTargetDto>())
                                        {
                                            if (targetInfo.DisplayId == displayId)
                                            {
                                                screen.Name = displayId.ToString();
                                                screen.ScreenX = path.SourceModeInfo.Position.x;
                                                screen.ScreenY = path.SourceModeInfo.Position.y;

                                                if (targetInfo.HasDetails)
                                                {
                                                    if (targetInfo.Details.Rotation == _NV_ROTATE.NV_ROTATE_0)
                                                    {
                                                        screen.ScreenWidth = (int)path.SourceModeInfo.Resolution.width;
                                                        screen.ScreenHeight = (int)path.SourceModeInfo.Resolution.height;
                                                        screen.Rotation = ScreenRotation.ROTATE_0;
                                                    }
                                                    else if (targetInfo.Details.Rotation == _NV_ROTATE.NV_ROTATE_90)
                                                    {
                                                        screen.ScreenWidth = (int)path.SourceModeInfo.Resolution.height;
                                                        screen.ScreenHeight = (int)path.SourceModeInfo.Resolution.width;
                                                        screen.Rotation = ScreenRotation.ROTATE_90;
                                                    }
                                                    else if (targetInfo.Details.Rotation == _NV_ROTATE.NV_ROTATE_180)
                                                    {
                                                        screen.ScreenWidth = (int)path.SourceModeInfo.Resolution.width;
                                                        screen.ScreenHeight = (int)path.SourceModeInfo.Resolution.height;
                                                        screen.Rotation = ScreenRotation.ROTATE_180;
                                                    }
                                                    else if (targetInfo.Details.Rotation == _NV_ROTATE.NV_ROTATE_270)
                                                    {
                                                        screen.ScreenWidth = (int)path.SourceModeInfo.Resolution.height;
                                                        screen.ScreenHeight = (int)path.SourceModeInfo.Resolution.width;
                                                        screen.Rotation = ScreenRotation.ROTATE_270;
                                                    }
                                                    else
                                                    {
                                                        screen.ScreenWidth = (int)path.SourceModeInfo.Resolution.width;
                                                        screen.ScreenHeight = (int)path.SourceModeInfo.Resolution.height;
                                                        screen.Rotation = ScreenRotation.ROTATE_0;
                                                    }
                                                }
                                                else
                                                {
                                                    screen.ScreenWidth = (int)path.SourceModeInfo.Resolution.width;
                                                    screen.ScreenHeight = (int)path.SourceModeInfo.Resolution.height;
                                                    screen.Rotation = ScreenRotation.ROTATE_0;
                                                }

                                                if (screen.ScreenWidth == 0)
                                                {
                                                    SharedLogger.logger.Error($"ProfileItem/GetNVIDIAScreenPositions: The mosaic screen width is 0 and it shouldn't be! Skipping this display id #{targetInfo.DisplayId.ToString()}.");
                                                }
                                                if (screen.ScreenHeight == 0)
                                                {
                                                    SharedLogger.logger.Error($"ProfileItem/GetNVIDIAScreenPositions: The mosaic screen height is 0 and it shouldn't be! Skipping this display id #{targetInfo.DisplayId.ToString()}.");
                                                }

                                                found = true;
                                                break;
                                            }
                                        }
                                        if (found) break;
                                    }
                                }
                            }
                            catch (KeyNotFoundException ex)
                            {
                                // Thrown if the Windows display doesn't match the NVIDIA display.
                                // Typically happens during configuration of a new Mosaic mode.
                                // If we hit this issue, then we just want to skip over it, as we can update it later when the user pushes the button.
                                // This only happens due to the auto detection stuff functionality we have built in to try and update as quickly as we can.
                                // So its something that we can safely ignore if we hit this exception as it is part of the expect behaviour
                                SharedLogger.logger.Trace(ex, $"ProfileItem/GetNVIDIAScreenPositions: Exception thrown as the Windows display doesn't match the NVIDIA display. This is expected behaviour and can be safely ignored.");
                                continue;
                            }
                            catch (Exception ex)
                            {
                                // Some other exception has occurred and we need to report it.
                                SharedLogger.logger.Error(ex, $"ProfileItem/GetNVIDIAScreenPositions: Unable to get the non-mosaic screen size for a secondary screen to a surround screen.");
                            }
                        }

                        // If we're at the 0,0 coordinate then we're the primary monitor
                        if (screen.ScreenX == 0 && screen.ScreenY == 0)
                        {
                            // Record we're primary screen
                            screen.IsPrimary = true;
                            // Change the colour to be the primary colour, but only if it isn't a surround screen
                            if (screen.Colour != spannedScreenColor)
                            {
                                screen.Colour = primaryScreenColor;
                            }
                        }

                        // Force the taskbar edge to the bottom as it is an NVIDIA surround screen
                        screen.TaskbarPosition = TaskbarPosition.Bottom;

                        SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: Added a new NVIDIA Spanned Screen {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) at position {screen.ScreenX},{screen.ScreenY}.");

                        _screens.Add(screen);
                    }
                }
                else
                {
                    // If mosaic isn't enabled then we use the NVIDIA DisplayConfig structure to find the details
                    try
                    {
                        SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: Mosaic isn't enabled so using the DisplayConfig based screen details.");
                        foreach (var adapterKvp in _nvidiaDisplayConfig.PhysicalAdapters)
                        {
                            foreach (var displaySource in adapterKvp.Value.DisplayConfig.Paths ?? Array.Empty<NVAPIDisplayConfigPathDto>())
                            {
                                if (!displaySource.HasSourceModeInfo) continue;
                                int targetInfoIndex = 0;
                                SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: Processing screen source index #{targetInfoIndex}.");

                                foreach (NVAPIDisplayConfigTargetDto targetInfo in displaySource.Targets ?? Array.Empty<NVAPIDisplayConfigTargetDto>())
                                {
                                    SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: Processing target screen ID:{targetInfo.DisplayId}.");

                                    ScreenPosition screen = new ScreenPosition();
                                    screen.Library = "NVIDIA";
                                    screen.Name = targetInfo.DisplayId.ToString();
                                    screen.Colour = normalScreenColor;
                                    screen.Rotation = ScreenRotation.ROTATE_0;
                                    // Set the initial taskbar location for this screen at the bottom
                                    screen.TaskbarPosition = TaskbarPosition.Bottom;
                                    screen.ScreenX = displaySource.SourceModeInfo.Position.x;
                                    screen.ScreenY = displaySource.SourceModeInfo.Position.y;

                                    // Find out if we're a cloned screen
                                    if (_nvidiaDisplayConfig.IsCloned && displaySource.Targets.Length > 1)
                                    {
                                        if (targetInfoIndex == 0)
                                        {
                                            // Show that this window has clones, and show how many there are.
                                            SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: The screen ID:{targetInfo.DisplayId} is the source of a cloned group.");
                                            screen.IsClone = true;
                                            screen.ClonedCopies = displaySource.Targets.Length;
                                        }
                                        else
                                        {
                                            // Skip getting layout details from the clones themselves, as we have no idea where they are!
                                            SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: The screen ID:{targetInfo.DisplayId} is part of a cloned group (but we don'tt need to show it so skipping).");
                                            continue;
                                        }
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: The screen ID:{targetInfo.DisplayId} is NOT part of a cloned group.");
                                    }

                                    if (targetInfo.HasDetails)
                                    {
                                        if (targetInfo.Details.Rotation == _NV_ROTATE.NV_ROTATE_0)
                                        {
                                            screen.ScreenWidth = (int)displaySource.SourceModeInfo.Resolution.width;
                                            screen.ScreenHeight = (int)displaySource.SourceModeInfo.Resolution.height;
                                            screen.Rotation = ScreenRotation.ROTATE_0;
                                        }
                                        else if (targetInfo.Details.Rotation == _NV_ROTATE.NV_ROTATE_90)
                                        {
                                            screen.ScreenWidth = (int)displaySource.SourceModeInfo.Resolution.height;
                                            screen.ScreenHeight = (int)displaySource.SourceModeInfo.Resolution.width;
                                            screen.Rotation = ScreenRotation.ROTATE_90;
                                        }
                                        else if (targetInfo.Details.Rotation == _NV_ROTATE.NV_ROTATE_180)
                                        {
                                            screen.ScreenWidth = (int)displaySource.SourceModeInfo.Resolution.width;
                                            screen.ScreenHeight = (int)displaySource.SourceModeInfo.Resolution.height;
                                            screen.Rotation = ScreenRotation.ROTATE_180;
                                        }
                                        else if (targetInfo.Details.Rotation == _NV_ROTATE.NV_ROTATE_270)
                                        {
                                            screen.ScreenWidth = (int)displaySource.SourceModeInfo.Resolution.height;
                                            screen.ScreenHeight = (int)displaySource.SourceModeInfo.Resolution.width;
                                            screen.Rotation = ScreenRotation.ROTATE_270;
                                        }
                                        else
                                        {
                                            screen.ScreenWidth = (int)displaySource.SourceModeInfo.Resolution.width;
                                            screen.ScreenHeight = (int)displaySource.SourceModeInfo.Resolution.height;
                                            screen.Rotation = ScreenRotation.ROTATE_0;
                                        }
                                    }
                                    else
                                    {
                                        screen.ScreenWidth = (int)displaySource.SourceModeInfo.Resolution.width;
                                        screen.ScreenHeight = (int)displaySource.SourceModeInfo.Resolution.height;
                                        screen.Rotation = ScreenRotation.ROTATE_0;
                                    }

                                    if (screen.ScreenWidth == 0)
                                    {
                                        SharedLogger.logger.Error($"ProfileItem/GetNVIDIAScreenPositions: The screen width is 0 and it shouldn't be! Skipping this display id #{targetInfo.DisplayId.ToString()}.");
                                    }
                                    if (screen.ScreenHeight == 0)
                                    {
                                        SharedLogger.logger.Error($"ProfileItem/GetNVIDIAScreenPositions: The screen height is 0 and it shouldn't be! Skipping this display id #{targetInfo.DisplayId.ToString()}.");
                                    }

                                    // If we're at the 0,0 coordinate then we're the primary monitor
                                    if (screen.ScreenX == 0 && screen.ScreenY == 0)
                                    {
                                        SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: NVIDIA Screen {screen.Name} is the primary monitor.");
                                        // Record we're primary screen
                                        screen.IsPrimary = true;
                                        // Change the colour to be the primary colour, but only if it isn't a surround screen
                                        if (screen.Colour != spannedScreenColor)
                                        {
                                            screen.Colour = primaryScreenColor;
                                        }
                                    }

                                    SharedLogger.logger.Trace($"ProfileItem/GetNVIDIAScreenPositions: (2) Added a non-surround NVIDIA Screen {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) at position {screen.ScreenX},{screen.ScreenY}.");

                                    _screens.Add(screen);
                                    targetInfoIndex++;
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        // Some other exception has occurred and we need to report it.
                        SharedLogger.logger.Error(ex, $"ProfileItem/GetNVIDIAScreenPositions: Exception while trying to get the screen details. (#2) Mosaic isn't enabled, but unable to get the screen details. ");
                    }
                }
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/GetNVIDIAScreenPositions: Exception within GetNVIDIAScreenPositions function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            PopulateWindowsMetadata(_screens);
            return _screens;
        }

        private List<ScreenPosition> GetAMDScreenPositions()
        {
            // If AMD is not installed or not in use, then we can't get the screen positions so return an empty list
            if (!AMDLibrary.GetLibrary().IsInstalled || !_amdDisplayConfig.IsInUse)
            {
                return new List<ScreenPosition>() { };
            }

            // Set up some colours
            Color primaryScreenColor = Color.FromArgb(0, 174, 241); // represents Primary screen blue
            Color spannedScreenColor = Color.FromArgb(221, 0, 49); // represents AMD Red
            Color normalScreenColor = Color.FromArgb(155, 155, 155); // represents normal screen colour (gray)

            // Now we create the screens structure from the AMD profile information
            _screens = new List<ScreenPosition>() { };

            try
            {
                int pathCount = _windowsDisplayConfig.DisplayConfigPaths.Length;
                // First of all we need to figure out how many display paths we have.
                if (pathCount < 1)
                {
                    // Return an empty screen if we have no Display Config Paths to use!
                    return _screens;
                }

                // Go through the AMD Eyefinity screens
                if (_amdDisplayConfig.IsEyefinity)
                {
                    foreach (var desktop in _amdDisplayConfig.Desktops)
                    {
                        if (desktop.Type != ADLX_DESKTOP_TYPE.DESKTOP_EYEFINITY)
                            continue;

                        ScreenPosition screen = new ScreenPosition();
                        screen.Library = "AMD";
                        screen.Name = "AMD Eyefinity";
                        screen.Colour = spannedScreenColor;
                        screen.ScreenX = desktop.TopLeftX;
                        screen.ScreenY = desktop.TopLeftY;
                        screen.ScreenWidth = desktop.SizeWidth;
                        screen.ScreenHeight = desktop.SizeHeight;
                        screen.Rotation = ScreenRotation.ROTATE_0;

                        // If we're at the 0,0 coordinate then we're the primary monitor
                        if (screen.ScreenX == 0 && screen.ScreenY == 0)
                        {
                            // Record we're primary screen
                            screen.IsPrimary = true;
                            // Change the colour to be the primary colour, but only if it isn't a surround screen
                            if (screen.Colour != spannedScreenColor)
                            {
                                screen.Colour = primaryScreenColor;
                            }
                        }

                        // Set the initial taskbar location for this screen at the bottom
                        screen.TaskbarPosition = TaskbarPosition.Bottom;

                        SharedLogger.logger.Trace($"ProfileItem/GetAMDScreenPositions: Added a new AMD Eyefinity Screen {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) at position {screen.ScreenX},{screen.ScreenY}.");

                        _screens.Add(screen);
                    }
                }

                // Next, go through the screens as Windows knows them, and then enhance the info with Eyefinity data if it applies
                foreach (var path in _windowsDisplayConfig.DisplayConfigPaths)
                {
                    // For each path we go through and get the relevant info we need.
                    if (_windowsDisplayConfig.DisplayConfigPaths.Length > 0)
                    {
                        UInt64 adapterId = path.SourceInfo.AdapterId.Value;
                        UInt32 sourceId = path.SourceInfo.Id;
                        UInt32 targetId = path.TargetInfo.Id;

                        // Set some basics about the screen
                        ScreenPosition screen = new ScreenPosition();
                        screen.Library = "AMD";
                        screen.Name = "DISPLAY";
                        screen.Colour = normalScreenColor; // this is the default unless overridden by the primary screen
                        screen.IsClone = false;
                        screen.ClonedCopies = 0;
                        // Set the default taskbar position as the bottom of the screen                        
                        screen.TaskbarPosition = TaskbarPosition.Bottom;

                        // Go through the screens as Windows knows them, and then enhance the info with Mosaic data if it applies
                        foreach (DISPLAYCONFIG_MODE_INFO displayMode in _windowsDisplayConfig.DisplayConfigModes)
                        {
                            // Find the matching Display Config Source Mode
                            if (displayMode.InfoType == DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE && displayMode.Id == sourceId && displayMode.AdapterId.Value == adapterId)
                            {
                                screen.Name = targetId.ToString();
                                screen.ScreenX = displayMode.SourceMode.Position.X;
                                screen.ScreenY = displayMode.SourceMode.Position.Y;

                                if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_IDENTITY)
                                {
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                    screen.Rotation = ScreenRotation.ROTATE_0;
                                }
                                else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE90)
                                {
                                    // Portrait screen so need to change width and height
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Height;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Width;
                                    screen.Rotation = ScreenRotation.ROTATE_90;
                                }
                                else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE180)
                                {
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                    screen.Rotation = ScreenRotation.ROTATE_180;
                                }
                                else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE270)
                                {
                                    // Portrait screen so need to change width and height
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Height;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Width;
                                    screen.Rotation = ScreenRotation.ROTATE_270;
                                }
                                else
                                {
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                    screen.Rotation = ScreenRotation.ROTATE_0;
                                }

                                // If we're at the 0,0 coordinate then we're the primary monitor
                                if (screen.ScreenX == 0 && screen.ScreenY == 0)
                                {
                                    screen.IsPrimary = true;
                                    screen.Colour = primaryScreenColor;
                                }
                                break;
                            }
                        }

                        // Decide if this screen is one we've had earlier, and if so, skip it
                        if (_screens.Any(s => s.ScreenX == screen.ScreenX && s.ScreenY == screen.ScreenY && s.ScreenWidth == screen.ScreenWidth && s.ScreenHeight == screen.ScreenHeight))
                        {
                            SharedLogger.logger.Trace($"ProfileItem/GetAMDScreenPositions: We've already got the {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) screen from the AMD driver, so skipping it from the Windows driver.");
                            continue;
                        }

                        if (_windowsDisplayConfig.DisplayHDRStates.Count > 0)
                        {
                            foreach (ADVANCED_HDR_INFO_PER_PATH hdrInfo in _windowsDisplayConfig.DisplayHDRStates)
                            {
                                // Find the matching HDR information
                                if (hdrInfo.Id == targetId)
                                {
                                    // HDR information
                                    if (hdrInfo.AdvancedColorInfo.AdvancedColorSupported)
                                    {
                                        screen.HDRSupported = true;
                                        if (hdrInfo.AdvancedColorInfo.AdvancedColorEnabled)
                                        {
                                            screen.HDREnabled = true;
                                        }
                                        else
                                        {
                                            screen.HDREnabled = false;
                                        }

                                    }
                                    else
                                    {
                                        screen.HDRSupported = false;
                                        screen.HDREnabled = false;
                                    }
                                    break;
                                }
                            }

                        }

                        SharedLogger.logger.Trace($"ProfileItem/GetAMDScreenPositions: Added a new Screen {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) at position {screen.ScreenX},{screen.ScreenY}.");

                        _screens.Add(screen);
                    }
                }
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/GetAMDScreenPositions: Exception within GetAMDScreenPositions function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            PopulateWindowsMetadata(_screens);
            return _screens;
        }

        private List<ScreenPosition> GetIntelScreenPositions()
        {
            // If Intel is not installed or not in use, then we can't get the screen positions so return an empty list
            if (!IntelLibrary.GetLibrary().IsInstalled || !_intelDisplayConfig.IsInUse)
            {
                return new List<ScreenPosition>() { };
            }

            // Set up some colours
            Color primaryScreenColor = Color.FromArgb(0, 174, 241); // represents Primary screen blue
            Color spannedScreenColor = Color.FromArgb(0, 113, 197); // represents Intel Blue
            Color normalScreenColor = Color.FromArgb(155, 155, 155); // represents normal screen colour (gray)

            // Now we create the screens structure from the Intel profile information
            _screens = new List<ScreenPosition>() { };

            try
            {
                int pathCount = _windowsDisplayConfig.DisplayConfigPaths.Length;
                // First of all we need to figure out how many display paths we have.
                if (pathCount < 1)
                {
                    // Return an empty screen if we have no Display Config Paths to use!
                    return _screens;
                }

                // Build a set of combined display sizes from the Intel driver to identify Intel Combined Displays
                var combinedDisplaySizes = new HashSet<(uint Width, uint Height)>();
                if (_intelDisplayConfig.CombinedDisplayIsInUse)
                {
                    foreach (var adapterKvp in _intelDisplayConfig.PhysicalAdapters)
                    {
                        if (adapterKvp.Value.IsCombinedDisplay)
                        {
                            combinedDisplaySizes.Add((adapterKvp.Value.CombinedDisplay.CombinedDesktopWidth, adapterKvp.Value.CombinedDisplay.CombinedDesktopHeight));
                            SharedLogger.logger.Trace($"ProfileItem/GetIntelScreenPositions: Intel Combined Display found on adapter {adapterKvp.Value.Name}: {adapterKvp.Value.CombinedDisplay.CombinedDesktopWidth}x{adapterKvp.Value.CombinedDisplay.CombinedDesktopHeight}.");
                        }
                    }
                }

                // Next, go through the screens as Windows knows them
                foreach (var path in _windowsDisplayConfig.DisplayConfigPaths)
                {
                    // For each path we go through and get the relevant info we need.
                    if (_windowsDisplayConfig.DisplayConfigPaths.Length > 0)
                    {
                        UInt64 adapterId = path.SourceInfo.AdapterId.Value;
                        UInt32 sourceId = path.SourceInfo.Id;
                        UInt32 targetId = path.TargetInfo.Id;

                        // Set some basics about the screen
                        ScreenPosition screen = new ScreenPosition();
                        screen.Library = "INTEL";
                        screen.Name = "DISPLAY";
                        screen.Colour = normalScreenColor; // this is the default unless overridden by the primary screen
                        screen.IsClone = false;
                        screen.ClonedCopies = 0;
                        // Set the default taskbar position as the bottom of the screen                        
                        screen.TaskbarPosition = TaskbarPosition.Bottom;

                        // Go through the screens as Windows knows them, and then enhance the info with Mosaic data if it applies
                        foreach (DISPLAYCONFIG_MODE_INFO displayMode in _windowsDisplayConfig.DisplayConfigModes)
                        {
                            // Find the matching Display Config Source Mode
                            if (displayMode.InfoType == DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE && displayMode.Id == sourceId && displayMode.AdapterId.Value == adapterId)
                            {
                                screen.Name = targetId.ToString();
                                screen.ScreenX = displayMode.SourceMode.Position.X;
                                screen.ScreenY = displayMode.SourceMode.Position.Y;

                                if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_IDENTITY)
                                {
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                    screen.Rotation = ScreenRotation.ROTATE_0;
                                }
                                else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE90)
                                {
                                    // Portrait screen so need to change width and height
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Height;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Width;
                                    screen.Rotation = ScreenRotation.ROTATE_90;
                                }
                                else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE180)
                                {
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                    screen.Rotation = ScreenRotation.ROTATE_180;
                                }
                                else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE270)
                                {
                                    // Portrait screen so need to change width and height
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Height;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Width;
                                    screen.Rotation = ScreenRotation.ROTATE_270;
                                }
                                else
                                {
                                    screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                    screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                    screen.Rotation = ScreenRotation.ROTATE_0;
                                }

                                // Check if this screen is an Intel Combined Display
                                if (combinedDisplaySizes.Contains(((uint)screen.ScreenWidth, (uint)screen.ScreenHeight)))
                                {
                                    screen.Colour = spannedScreenColor;
                                    SharedLogger.logger.Trace($"ProfileItem/GetIntelScreenPositions: Screen {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) is an Intel Combined Display.");
                                }

                                // If we're at the 0,0 coordinate then we're the primary monitor
                                if (screen.ScreenX == 0 && screen.ScreenY == 0)
                                {
                                    screen.IsPrimary = true;
                                    screen.Colour = primaryScreenColor;
                                }
                                break;
                            }
                        }

                        // Decide if this screen is one we've had earlier, and if so, skip it
                        if (_screens.Any(s => s.ScreenX == screen.ScreenX && s.ScreenY == screen.ScreenY && s.ScreenWidth == screen.ScreenWidth && s.ScreenHeight == screen.ScreenHeight))
                        {
                            SharedLogger.logger.Trace($"ProfileItem/GetIntelScreenPositions: We've already got the {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) screen from the Intel driver, so skipping it from the Windows driver.");
                            continue;
                        }

                        if (_windowsDisplayConfig.DisplayHDRStates.Count > 0)
                        {
                            foreach (ADVANCED_HDR_INFO_PER_PATH hdrInfo in _windowsDisplayConfig.DisplayHDRStates)
                            {
                                // Find the matching HDR information
                                if (hdrInfo.Id == targetId)
                                {
                                    // HDR information
                                    if (hdrInfo.AdvancedColorInfo.AdvancedColorSupported)
                                    {
                                        screen.HDRSupported = true;
                                        if (hdrInfo.AdvancedColorInfo.AdvancedColorEnabled)
                                        {
                                            screen.HDREnabled = true;
                                        }
                                        else
                                        {
                                            screen.HDREnabled = false;
                                        }

                                    }
                                    else
                                    {
                                        screen.HDRSupported = false;
                                        screen.HDREnabled = false;
                                    }
                                    break;
                                }
                            }

                        }

                        SharedLogger.logger.Trace($"ProfileItem/GetIntelScreenPositions: Added a new Intel Display {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) at position {screen.ScreenX},{screen.ScreenY}.");

                        _screens.Add(screen);
                    }
                }
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/GetIntelScreenPositions: Exception within GetIntelScreenPositions function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            PopulateWindowsMetadata(_screens);
            return _screens;
        }


        private List<ScreenPosition> GetWindowsScreenPositions()
        {
            _screens = FindAllWindowsScreens();
            return _screens;
        }

        private List<ScreenPosition> FindAllWindowsScreens()
        {
            // Set up some colours
            Color primaryScreenColor = Color.FromArgb(0, 174, 241); // represents Primary screen blue
            Color normalScreenColor = Color.FromArgb(155, 155, 155); // represents normal screen colour (gray)

            // Now we create the screens structure from the Windows profile information
            List<ScreenPosition> windowsScreens = new List<ScreenPosition>() { };
            try
            {
                int pathCount = _windowsDisplayConfig.DisplayConfigPaths.Length;
                // First of all we need to figure out how many display paths we have.
                if (pathCount < 1)
                {
                    // Return an empty screen if we have no Display Config Paths to use!
                    return windowsScreens;
                }

                var cloneSizes = _windowsDisplayConfig.GetCloneGroupSizes();
                foreach (var path in _windowsDisplayConfig.DisplayConfigPaths)
                {

                    UInt64 adapterId = path.SourceInfo.AdapterId.Value;
                    UInt32 sourceId = path.SourceInfo.Id;
                    UInt32 targetId = path.TargetInfo.Id;

                    // Set some basics about the screen
                    ScreenPosition screen = new ScreenPosition();
                    screen.Library = "WINDOWS";
                    screen.Name = "SCREEN";
                    screen.Colour = normalScreenColor; // this is the default unless overridden by the primary screen
                    screen.IsClone = cloneSizes.TryGetValue((path.TargetInfo.AdapterId.Value, targetId), out int groupSize);
                    screen.ClonedCopies = groupSize;
                    // Set the default taskbar position as the bottom of the screen                        
                    screen.TaskbarPosition = TaskbarPosition.Bottom;

                    // Go through the screens as Windows knows them, and then enhance the info with Mosaic data if it applies
                    foreach (DISPLAYCONFIG_MODE_INFO displayMode in _windowsDisplayConfig.DisplayConfigModes)
                    {
                        // Find the matching Display Config Source Mode
                        if (displayMode.InfoType == DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE && displayMode.Id == sourceId && displayMode.AdapterId.Value == adapterId)
                        {
                            screen.Name = targetId.ToString();
                            screen.ScreenX = displayMode.SourceMode.Position.X;
                            screen.ScreenY = displayMode.SourceMode.Position.Y;
                            if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_IDENTITY)
                            {
                                screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                screen.Rotation = ScreenRotation.ROTATE_0;
                            }
                            else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE90)
                            {
                                // Portrait screen so need to change width and height
                                screen.ScreenWidth = (int)displayMode.SourceMode.Height;
                                screen.ScreenHeight = (int)displayMode.SourceMode.Width;
                                screen.Rotation = ScreenRotation.ROTATE_90;
                            }
                            else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE180)
                            {
                                screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                screen.Rotation = ScreenRotation.ROTATE_180;
                            }
                            else if (path.TargetInfo.Rotation == DISPLAYCONFIG_ROTATION.DISPLAYCONFIG_ROTATION_ROTATE270)
                            {
                                // Portrait screen so need to change width and height
                                screen.ScreenWidth = (int)displayMode.SourceMode.Height;
                                screen.ScreenHeight = (int)displayMode.SourceMode.Width;
                                screen.Rotation = ScreenRotation.ROTATE_270;
                            }
                            else
                            {
                                screen.ScreenWidth = (int)displayMode.SourceMode.Width;
                                screen.ScreenHeight = (int)displayMode.SourceMode.Height;
                                screen.Rotation = ScreenRotation.ROTATE_0;
                            }
                            // If we're at the 0,0 coordinate then we're the primary monitor
                            if (screen.ScreenX == 0 && screen.ScreenY == 0)
                            {
                                screen.IsPrimary = true;
                                screen.Colour = primaryScreenColor;
                            }
                            break;
                        }
                        else
                        {
                            // Skip DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_DESKTOP_IMAGE
                            continue;
                        }
                    }

                    foreach (ADVANCED_HDR_INFO_PER_PATH hdrInfo in _windowsDisplayConfig.DisplayHDRStates)
                    {
                        // Find the matching HDR information
                        if (hdrInfo.Id == targetId)
                        {
                            // HDR information
                            if (hdrInfo.AdvancedColorInfo.AdvancedColorSupported)
                            {
                                screen.HDRSupported = true;
                                if (hdrInfo.AdvancedColorInfo.AdvancedColorEnabled)
                                {
                                    screen.HDREnabled = true;
                                }
                                else
                                {
                                    screen.HDREnabled = false;
                                }

                            }
                            else
                            {
                                screen.HDRSupported = false;
                                screen.HDREnabled = false;
                            }
                            break;
                        }
                    }
                  
                    SharedLogger.logger.Trace($"ProfileItem/GetWindowsScreenPositions: Added a new Screen {screen.Name} ({screen.ScreenWidth}x{screen.ScreenHeight}) at position {screen.ScreenX},{screen.ScreenY}.");

                    windowsScreens.Add(screen);

                }
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/GetWindowsScreenPositions: Exception within GetWindowsScreenPositions function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            PopulateWindowsMetadata(windowsScreens);
            return windowsScreens;
        }

        /// <summary>
        /// Fills RefreshRateHz, ColorEncoding, and BitsPerColorChannel on each ScreenPosition
        /// by matching its X/Y origin against the Windows display config paths.
        /// </summary>
        private void PopulateWindowsMetadata(List<ScreenPosition> screens)
        {
            try
            {
                // Build a lookup: source position -> (refreshRate, targetId) from Windows paths + modes
                // Step 1: map each source mode to its position
                var sourcePosById = new Dictionary<(ulong adapterId, uint sourceId), (int x, int y)>();
                foreach (var mode in _windowsDisplayConfig.DisplayConfigModes)
                {
                    if (mode.InfoType == DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                    {
                        sourcePosById[(mode.AdapterId.Value, mode.Id)] = (mode.SourceMode.Position.X, mode.SourceMode.Position.Y);
                    }
                }

                // Step 2: map (adapterId, targetId) -> HDR/color info
                var colorByTarget = new Dictionary<(ulong adapterId, uint targetId), DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
                foreach (var hdrInfo in _windowsDisplayConfig.DisplayHDRStates)
                {
                    // We don't have the adapterId on ADVANCED_HDR_INFO_PER_PATH.Id directly; use path to find it
                    colorByTarget[(hdrInfo.AdapterId.Value, hdrInfo.Id)] = hdrInfo.AdvancedColorInfo;
                }

                // Step 3: for each path, determine the screen position and record refresh rate + target id
                var posToRefreshRate = new Dictionary<(int x, int y), double>();
                var posToColor = new Dictionary<(int x, int y), (string encoding, int bpc)>();

                foreach (var path in _windowsDisplayConfig.DisplayConfigPaths)
                {
                    ulong sourceAdapterId = path.SourceInfo.AdapterId.Value;
                    ulong targetAdapterId = path.TargetInfo.AdapterId.Value;
                    uint sourceId = path.SourceInfo.Id;
                    uint targetId = path.TargetInfo.Id;

                    if (!sourcePosById.TryGetValue((sourceAdapterId, sourceId), out var pos))
                        continue;

                    // Refresh rate
                    if (path.TargetInfo.RefreshRate.Denominator > 0)
                    {
                        double hz = (double)path.TargetInfo.RefreshRate.Numerator / path.TargetInfo.RefreshRate.Denominator;
                        posToRefreshRate[(pos.x, pos.y)] = hz;
                    }

                    // Color encoding & bpc — keyed by target adapter + target id (matches how WinLibrary stores HDR states)
                    if (colorByTarget.TryGetValue((targetAdapterId, targetId), out var colorInfo))
                    {
                        string enc = FormatColorEncoding(colorInfo.ColorEncoding);
                        int bpc = (int)colorInfo.BitsPerColorChannel;
                        posToColor[(pos.x, pos.y)] = (enc, bpc);
                    }
                }

                // Step 4: apply to the screen list
                for (int i = 0; i < screens.Count; i++)
                {
                    var screen = screens[i];
                    var key = (screen.ScreenX, screen.ScreenY);

                    if (posToRefreshRate.TryGetValue(key, out double refreshHz))
                        screen.RefreshRateHz = refreshHz;

                    if (posToColor.TryGetValue(key, out var color))
                    {
                        screen.ColorEncoding = color.encoding;
                        screen.BitsPerColorChannel = color.bpc;
                    }

                    screens[i] = screen;
                }
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/PopulateWindowsMetadata: Exception populating Windows metadata - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }
        }

        private bool GetTaskbarLocations(ref List<ScreenPosition> screensToLocate)
        {
            // We first get all of the taskbar locations in a list, so we know what we're looking for
            // We're going to use the taskbar rectangle to figure out which screen its on, so we can do this with any screen position
            try
            {

                for (int i = 0; i < screensToLocate.Count; i++)
                {
                    var screenToLocate = screensToLocate[i];

                    // Set a default
                    screenToLocate.TaskbarPosition = TaskbarPosition.Bottom;

                    // find which taskbar is in this window
                    foreach ((Rect taskbarRectangle, TaskbarPosition taskbarPosition) in _windowsDisplayConfig.TaskbarPositions)
                    {
                        if (taskbarRectangle.X == screenToLocate.ScreenX &&
                            taskbarRectangle.Y == screenToLocate.ScreenY &&
                            taskbarRectangle.Width == screenToLocate.ScreenWidth &&
                            taskbarRectangle.Height== screenToLocate.ScreenHeight)
                        {
                            // This taskbar is on the screen we're looking at
                            screenToLocate.TaskbarPosition = taskbarPosition;
                            break;
                        }
                    }

                    // Write the (possibly modified) struct back into the list
                    screensToLocate[i] = screenToLocate;
                }
                return true;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileItem/GetTaskbarLocationsForNonWindowsScreens: Exception within GetTaskbarLocationsForNonWindowsScreens function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                return false;
            }
                       
        }


        public int CompareTo(ProfileItem other)
        {

            int result = CompareToValues(other);

            // If comparison based solely on values
            // returns zero, indicating that two instances
            // are equal in those fields they have in common,
            // only then we break the tie by comparing
            // data types of the two instances.
            if (result == 0)
                result = CompareTypes(other);

            return result;

        }

        protected virtual int CompareToValues(ProfileItem other)
        {

            if (object.ReferenceEquals(other, null))
                return 1;   // All instances are greater than null

            // Base class simply compares Mark properties
            return Name.CompareTo(other.Name);

        }

        protected int CompareTypes(ProfileItem other)
        {

            // Base type is considered less than derived type
            // when two instances have the same values of
            // base fields.

            // Instances of two distinct derived types are
            // ordered by comparing full names of their
            // types when base fields are equal.
            // This is consistent comparison rule for all
            // instances of the two derived types.

            int result = 0;

            Type thisType = this.GetType();
            Type otherType = other.GetType();

            if (otherType.IsSubclassOf(thisType))
                result = -1;    // other is subclass of this class
            else if (thisType.IsSubclassOf(otherType))
                result = 1;     // this is subclass of other class
            else if (thisType != otherType)
                result = thisType.FullName.CompareTo(otherType.FullName);
            // cut the tie with a test that returns
            // the same value for all objects

            return result;

        }


        // The object specific Equals
        public bool Equals(ProfileItem other)
        {
            // Check references
            if (ReferenceEquals(null, other)) return false;
            if (ReferenceEquals(this, other)) return true;

            if (!NVIDIADisplayConfig.Equals(other.NVIDIADisplayConfig) || !AMDDisplayConfig.Equals(other.AMDDisplayConfig)
                || !IntelDisplayConfig.Equals(other.IntelDisplayConfig))
                return false;

            if (IntelDisplayConfig.CombinedDisplayIsInUse && WindowsDisplayConfig.MatchesIntelCombinedLayout(
                other.WindowsDisplayConfig, IntelDisplayConfig.PhysicalAdapters.Values))
                return true;

            // The public getter can populate an empty list from live hardware. Compare only captured data.
            return WindowsDisplayConfig.Equals(other.WindowsDisplayConfig)
                && (_profileDisplayIdentifiers.SequenceEqual(other._profileDisplayIdentifiers)
                    || WindowsDisplayConfig.MonitorTargetsMatch(other.WindowsDisplayConfig, requireExactDevicePaths: true));
        }

        internal bool MatchesAppliedLayout(ProfileItem actual, out string validationError)
        {
            validationError = null;
            if (MatchesCurrentLayout(actual))
                return true;
            if (!WindowsDisplayConfig.MatchesVerifiedLayout(actual.WindowsDisplayConfig))
            {
                validationError = "The verified Windows display layout does not match the saved profile.";
                return false;
            }

            List<WindowsMonitorTarget> targets = WindowsDisplayConfig.GetMonitorTargets();
            bool nvidiaMatched = VendorReadbackMatches(NVIDIADisplayConfig, actual.NVIDIADisplayConfig, targets.Count(target => target.IsOnVendor("VEN_10DE")));
            bool amdMatched = VendorReadbackMatches(AMDDisplayConfig, actual.AMDDisplayConfig, targets.Count(target => target.IsOnVendor("VEN_1002")));
            bool intelMatched = VendorReadbackMatches(IntelDisplayConfig, actual.IntelDisplayConfig, targets.Count(target => target.IsOnVendor("VEN_8086")));
            if (!nvidiaMatched || !amdMatched || !intelMatched)
            {
                validationError = $"Graphics driver settings did not match the saved profile (NVIDIA={nvidiaMatched}, AMD={amdMatched}, Intel={intelMatched}).";
                return false;
            }

            SharedLogger.logger.Info($"ProfileItem/MatchesAppliedLayout: Verified {Name} using Windows targets for monitors with incomplete vendor readback.");
            return true;
        }

        public bool MatchesCurrentLayout(ProfileItem actual) => MatchesCurrentLayout(actual, out _);

        internal bool MatchesCurrentLayout(ProfileItem actual, out bool unverified)
        {
            unverified = false;
            if (actual == null)
                return false;
            if (actual._intelDisplayConfig.ReadFailures == null && actual._amdDisplayConfig.ReadFailures == null
                && actual._nvidiaDisplayConfig.ReadFailures == null && Equals(actual))
                return true;

            unverified = CompareDriverSettings(actual, out ProfileItem saved, out ProfileItem live).Unverified;
            ProjectLegacyIntelReadback(ref saved._intelDisplayConfig, ref live._intelDisplayConfig);
            return saved.Equals(live);
        }

        internal DriverSettingsComparison CompareDriverSettings(ProfileItem actual, out ProfileItem saved, out ProfileItem live)
        {
            saved = (ProfileItem)MemberwiseClone();
            live = (ProfileItem)actual.MemberwiseClone();
            DriverSettingsComparison comparison = new();
            comparison.Compare(ref saved._intelDisplayConfig, ref live._intelDisplayConfig);
            comparison.Compare(ref saved._nvidiaDisplayConfig, ref live._nvidiaDisplayConfig);
            comparison.Compare(ref saved._amdDisplayConfig, ref live._amdDisplayConfig);
            return comparison;
        }

        private static void ProjectLegacyIntelReadback(ref INTEL_DISPLAY_CONFIG expected, ref INTEL_DISPLAY_CONFIG actual)
        {
            if (!expected.IsInUse || expected.SettingsCaptureVersion != 0 || !actual.IsInUse ||
                expected.PhysicalAdapters == null || actual.PhysicalAdapters == null ||
                expected.Displays == null || actual.Displays == null)
                return;

            expected.PhysicalAdapters = new Dictionary<string, INTEL_ADAPTER>(expected.PhysicalAdapters);
            actual.PhysicalAdapters = new Dictionary<string, INTEL_ADAPTER>(actual.PhysicalAdapters);
            foreach (string key in expected.PhysicalAdapters.Keys.ToArray())
            {
                if (!actual.PhysicalAdapters.TryGetValue(key, out INTEL_ADAPTER observed))
                    continue;
                INTEL_ADAPTER saved = expected.PhysicalAdapters[key];
                var savedFeatures = saved.ThreeDSettings ?? new List<ThreeDFeatureGetSetDto>();
                var observedFeatures = observed.ThreeDSettings ?? new List<ThreeDFeatureGetSetDto>();
                saved.ThreeDSettings = savedFeatures.Where(feature =>
                {
                    return !IsLegacyIntel3DValueType(feature) || observedFeatures.Any(item =>
                        item.FeatureType == feature.FeatureType && item.ValueType == feature.ValueType);
                }).ToList();
                observed.ThreeDSettings = observedFeatures.Where(feature => saved.ThreeDSettings.Any(item =>
                    item.FeatureType == feature.FeatureType && item.ValueType == feature.ValueType)).ToList();
                if (!saved.IsSupportedThreeDSettings)
                    observed.IsSupportedThreeDSettings = false;
                expected.PhysicalAdapters[key] = saved;
                actual.PhysicalAdapters[key] = observed;
            }

            actual.Displays = new Dictionary<string, INTEL_DISPLAY_WITH_SETTINGS>(actual.Displays);
            foreach (var item in expected.Displays)
            {
                if (!actual.Displays.TryGetValue(item.Key, out INTEL_DISPLAY_WITH_SETTINGS observed))
                    continue;
                INTEL_DISPLAY_WITH_SETTINGS saved = item.Value;
                var savedPower = saved.PowerOptimizationSettingsByFeature ?? new List<PowerOptimizationSettingsDto>();
                var observedPower = observed.PowerOptimizationSettingsByFeature ?? new List<PowerOptimizationSettingsDto>();
                observed.PowerOptimizationSettingsByFeature = observedPower.Where(current => savedPower.Any(desired =>
                    current.PowerOptimizationFeature == desired.PowerOptimizationFeature &&
                    current.PowerOptimizationPlan == desired.PowerOptimizationPlan &&
                    current.PowerSource == desired.PowerSource)).ToList();
                if (saved.PowerOptimizationSettings.PowerOptimizationFeature == 0)
                {
                    observed.PowerOptimizationSettings = saved.PowerOptimizationSettings;
                    observed.IsEnabledPowerOptimization = saved.IsEnabledPowerOptimization;
                }
                else
                {
                    var matchingLegacyPower = observedPower.Where(current =>
                        current.PowerOptimizationFeature == saved.PowerOptimizationSettings.PowerOptimizationFeature &&
                        current.PowerOptimizationPlan == saved.PowerOptimizationSettings.PowerOptimizationPlan &&
                        current.PowerSource == saved.PowerOptimizationSettings.PowerSource).ToList();
                    if (matchingLegacyPower.Count == 1)
                    {
                        observed.PowerOptimizationSettings = matchingLegacyPower[0];
                        observed.IsEnabledPowerOptimization = matchingLegacyPower[0].Enable;
                    }
                }

                if (!saved.CustomModesCaptured)
                {
                    var remaining = new List<CustomSourceModeDto>(observed.CustomModes ?? new List<CustomSourceModeDto>());
                    observed.CustomModes = new List<CustomSourceModeDto>();
                    foreach (var mode in saved.CustomModes ?? new List<CustomSourceModeDto>())
                        if (remaining.Remove(mode))
                            observed.CustomModes.Add(mode);
                    observed.CustomModeArgs = saved.CustomModeArgs;
                }
                actual.Displays[item.Key] = observed;
            }
        }

        private static bool IsLegacyIntel3DValueType(ThreeDFeatureGetSetDto feature)
        {
            return (feature.FeatureType == ctl_3d_feature_t.CTL_3D_FEATURE_FRAME_PACING && feature.ValueType == ctl_property_value_type_t.CTL_PROPERTY_VALUE_TYPE_BOOL) ||
                (feature.FeatureType == ctl_3d_feature_t.CTL_3D_FEATURE_ENDURANCE_GAMING && feature.ValueType == ctl_property_value_type_t.CTL_PROPERTY_VALUE_TYPE_ENUM) ||
                (feature.FeatureType == ctl_3d_feature_t.CTL_3D_FEATURE_ADAPTIVE_TESSELLATION && feature.ValueType == ctl_property_value_type_t.CTL_PROPERTY_VALUE_TYPE_BOOL) ||
                (feature.FeatureType == ctl_3d_feature_t.CTL_3D_FEATURE_SHARPENING_FILTER && feature.ValueType == ctl_property_value_type_t.CTL_PROPERTY_VALUE_TYPE_FLOAT) ||
                (feature.FeatureType == ctl_3d_feature_t.CTL_3D_FEATURE_ADAPTIVE_SYNC_PLUS && feature.ValueType == ctl_property_value_type_t.CTL_PROPERTY_VALUE_TYPE_BOOL);
        }

        internal bool MatchesRemappedLayout(ProfileItem actual, out bool vendorVerified, out string validationError)
        {
            vendorVerified = false;
            validationError = null;
            if (!WindowsDisplayConfig.MatchesRemappedLayout(actual.WindowsDisplayConfig))
            {
                validationError = "The remapped Windows display layout does not match the saved profile.";
                return false;
            }

            List<WindowsMonitorTarget> targets = WindowsDisplayConfig.GetMonitorTargets();
            bool nvidiaExpected = NVIDIADisplayConfig.IsInUse;
            bool amdExpected = AMDDisplayConfig.IsInUse;
            bool intelExpected = IntelDisplayConfig.IsInUse;
            bool nvidiaMatched = !nvidiaExpected || !actual.NVIDIADisplayConfig.IsInUse
                || VendorReadbackMatches(NVIDIADisplayConfig, actual.NVIDIADisplayConfig, targets.Count(target => target.IsOnVendor("VEN_10DE")));
            bool amdMatched = !amdExpected || !actual.AMDDisplayConfig.IsInUse
                || VendorReadbackMatches(AMDDisplayConfig, actual.AMDDisplayConfig, targets.Count(target => target.IsOnVendor("VEN_1002")));
            bool intelMatched = !intelExpected || !actual.IntelDisplayConfig.IsInUse
                || VendorReadbackMatches(IntelDisplayConfig, actual.IntelDisplayConfig, targets.Count(target => target.IsOnVendor("VEN_8086")));
            if (!nvidiaMatched || !amdMatched || !intelMatched)
            {
                validationError = $"Remapped graphics driver settings did not match the saved profile (NVIDIA={nvidiaMatched}, AMD={amdMatched}, Intel={intelMatched}).";
                return false;
            }

            vendorVerified = (!nvidiaExpected || NVIDIADisplayConfig.Equals(actual.NVIDIADisplayConfig))
                && (!amdExpected || AMDDisplayConfig.Equals(actual.AMDDisplayConfig))
                && (!intelExpected || IntelDisplayConfig.Equals(actual.IntelDisplayConfig));
            return true;
        }

        private static bool VendorReadbackMatches(NVIDIA_DISPLAY_CONFIG expected, NVIDIA_DISPLAY_CONFIG actual, int windowsTargets)
        {
            if (expected.Equals(actual))
                return true;
            if (windowsTargets == 0 || expected.MosaicConfig.IsMosaicEnabled || actual.MosaicConfig.IsMosaicEnabled
                || expected.DisplayIdentifiers.Count > windowsTargets || actual.DisplayIdentifiers.Count > windowsTargets)
                return false;
            if (!expected.IsInUse || !actual.IsInUse)
                return true;

            if (actual.PhysicalAdapters.Keys.Any(key => !expected.PhysicalAdapters.ContainsKey(key)))
                return false;
            var adapters = new Dictionary<string, NVIDIA_PER_ADAPTER_CONFIG>();
            foreach (var adapter in expected.PhysicalAdapters)
            {
                if (!actual.PhysicalAdapters.TryGetValue(adapter.Key, out NVIDIA_PER_ADAPTER_CONFIG observed))
                    continue;
                NVIDIA_PER_ADAPTER_CONFIG saved = adapter.Value;
                if (observed.Displays.Keys.Any(key => !saved.Displays.ContainsKey(key)))
                    return false;
                saved.Displays = saved.Displays.Where(display => observed.Displays.ContainsKey(display.Key)).ToDictionary();
                saved.DisplayCount = saved.Displays.Count;
                adapters.Add(adapter.Key, saved);
            }
            expected.PhysicalAdapters = adapters;
            expected.DisplayIdentifiers = actual.DisplayIdentifiers;
            expected.DisplayCount = adapters.Values.Sum(adapter => adapter.DisplayCount);
            return expected.Equals(actual);
        }

        private static bool VendorReadbackMatches(AMD_DISPLAY_CONFIG expected, AMD_DISPLAY_CONFIG actual, int windowsTargets)
        {
            if (expected.Equals(actual))
                return true;
            if (windowsTargets == 0 || expected.IsEyefinity || actual.IsEyefinity || expected.Adl2SlsConfig.IsSlsEnabled || actual.Adl2SlsConfig.IsSlsEnabled
                || expected.DisplayIdentifiers.Count > windowsTargets || actual.DisplayIdentifiers.Count > windowsTargets)
                return false;
            if (!expected.IsInUse || !actual.IsInUse)
                return true;

            if (actual.Displays.Keys.Any(key => !expected.Displays.ContainsKey(key)))
                return false;
            bool missingDisplays = expected.Displays.Count > actual.Displays.Count;
            expected.Displays = expected.Displays.Where(display => actual.Displays.ContainsKey(display.Key)).ToDictionary();
            expected.DisplayIdentifiers = actual.DisplayIdentifiers;
            // Windows has verified the desktop geometry for the missing, non-Eyefinity displays.
            if (missingDisplays)
                expected.Desktops = actual.Desktops;
            return expected.Equals(actual);
        }

        private static bool VendorReadbackMatches(INTEL_DISPLAY_CONFIG expected, INTEL_DISPLAY_CONFIG actual, int windowsTargets)
        {
            ProjectLegacyIntelReadback(ref expected, ref actual);
            if (expected.Equals(actual))
                return true;
            if (windowsTargets == 0 || expected.CombinedDisplayIsInUse || actual.CombinedDisplayIsInUse
                || expected.DisplayIdentifiers.Count > windowsTargets || actual.DisplayIdentifiers.Count > windowsTargets)
                return false;
            if (!expected.IsInUse || !actual.IsInUse)
                return true;

            if (actual.Displays.Keys.Any(key => !expected.Displays.ContainsKey(key)))
                return false;
            expected.Displays = expected.Displays.Where(display => actual.Displays.ContainsKey(display.Key)).ToDictionary();
            expected.DisplayIdentifiers = actual.DisplayIdentifiers;
            return expected.Equals(actual);
        }

        // The public override for the Object.Equals
        public override bool Equals(Object obj)
        {
            // Check references
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            // If different types then can't be true
            if (obj.GetType() != this.GetType()) return false;
            if (!(obj is ProfileItem)) return false;
            // Check the object fields as this must the same object as obj, and we need to test in more detail
            return Equals((ProfileItem) obj);
        }

        // If Equals() returns true for this object compared to  another
        // then GetHashCode() must return the same value for these objects.
        public override int GetHashCode()
        {
            // ProfileDisplayIdentifiers can differ when the Windows targets match. Only
            // the four configuration comparisons are required on every successful path.
            return HashCode.Combine(NVIDIADisplayConfig, AMDDisplayConfig, IntelDisplayConfig, WindowsDisplayConfig);

        }

        public static bool operator ==(ProfileItem lhs, ProfileItem rhs)
        {
            return Equals(lhs, rhs);
        }

        public static bool operator !=(ProfileItem lhs, ProfileItem rhs)
        {
            return !Equals(lhs, rhs);
        }

        // IMPORTANT - This ProfileItem ToString function is required to make the Profile ImageListView work properly! DO NOT DELETE!
        public override string ToString()
        {
            return (Name ?? "Untitled Profile");
        }

        public string CreateCommand()
        {
            return $"{Application.ExecutablePath} {DisplayMagicianStartupAction.ChangeProfile} \"{UUID}\"";
        }

    }
}


