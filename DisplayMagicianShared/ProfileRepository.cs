using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using IconLib;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.RegularExpressions;
using DisplayMagicianShared.AMD;
using DisplayMagicianShared.Intel;
using DisplayMagicianShared.NVIDIA;
using DisplayMagicianShared.Windows;
using System.Runtime.Serialization;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using System.Reflection;
using WindowsWallpaperWrapper;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using NLog;

namespace DisplayMagicianShared
{
    
    public enum ApplyProfileResult
    {
        Successful,
        Cancelled,
        Error,
        Busy,
        RestoreFailed,
        AdapterUnavailable,
        WallpaperUnavailable,
        VendorVerificationIncomplete,
        VendorVerificationIncompleteAndWallpaperUnavailable
    }


    public struct ProfileFile
    {
        public string ProfileFileVersion;
        public DateTime LastUpdated;
        public List<ProfileItem> Profiles;

        public override bool Equals(object obj) => obj is ProfileFile other && this.Equals(other);
        public bool Equals(ProfileFile other)
        => ProfileFileVersion.Equals(other.ProfileFileVersion) &&
           LastUpdated.Equals(other.LastUpdated) &&
           Profiles.SequenceEqual(other.Profiles);
        public override int GetHashCode()
        {
            return (ProfileFileVersion, LastUpdated, Profiles).GetHashCode();
        }

        public static bool operator ==(ProfileFile lhs, ProfileFile rhs) => lhs.Equals(rhs);

        public static bool operator !=(ProfileFile lhs, ProfileFile rhs) => !(lhs == rhs);
    }

    public enum CreateDisplayProfileResult
    {
        Saved,
        DuplicateLayout,
        DuplicateName,
        Failed
    }

    public static class ProfileRepository
    {
        #region Class Variables
        public const int DefaultDisplayProfileStepDelayMs = 300;
        public const int MaxDisplayProfileStepDelayMs = 5000;
        // Common items to the class
        private static List<ProfileItem> _allProfiles = new List<ProfileItem>();
        private static bool _profilesLoaded = false;
        private static bool _profilesLoadFailed;
        private static string _loadedProfileJson;
        private static (DateTime LastWriteUtc, long Length)? _loadedProfileFileStamp;
        private static ProfileItem _currentProfile;
        // The active profile can be a saved item. Preserve the readback for capability advisories.
        private static ProfileItem _liveProfile;

        public static List<string> GetDriverSettingsAdvisories(ProfileItem saved)
        {
            ProfileItem live = _liveProfile;
            if (saved == null || live == null)
                return new List<string>();
            return saved.CompareDriverSettings(live, out _, out _).Describe();
        }
        private static List<string> _connectedDisplayIdentifiers = new List<string>();

        private static volatile bool _userChangingProfiles = false;

        // Raised on the applying thread for both profile changes and shortcut restores.
        public static event EventHandler DisplayLayoutChangeCompleted;

        // Other constants that are useful
        public static string AppDataPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayMagician");
        public static string AppIconPath = System.IO.Path.Combine(AppDataPath, $"Icons");
        public static string AppDisplayMagicianIconFilename = System.IO.Path.Combine(AppIconPath, @"DisplayMagician.ico");
        private static readonly string AppProfileStoragePath = System.IO.Path.Combine(AppDataPath, $"Profiles");
        private const string PreviousProfileFileVersion = "5";
        private const string CurrentProfileFileVersion = "6";
        private static readonly string _profileStorageJsonFileName = "DisplayProfiles.json";
        private static readonly string _profileStorageJsonFullFileName = System.IO.Path.Combine(AppProfileStoragePath, _profileStorageJsonFileName);

        #endregion

        #region Class Constructors
        static ProfileRepository()
        {

            try
            {
                // Create the Profile Storage Path if it doesn't exist so that it's avilable for all the program
                if (!Directory.Exists(AppProfileStoragePath))
                {
                    SharedLogger.logger.Debug($"ProfileRepository/ProfileRepository: Creating the Profiles storage folder {AppProfileStoragePath}.");
                    Directory.CreateDirectory(AppProfileStoragePath);
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                SharedLogger.logger.Fatal(ex, $"ProfileRepository/ProfileRepository: DisplayMagician doesn't have permissions to create the Profiles storage folder {AppProfileStoragePath}.");
            }
            catch (ArgumentException ex)
            {
                SharedLogger.logger.Fatal(ex, $"ProfileRepository/ProfileRepository: DisplayMagician can't create the Profiles storage folder {AppProfileStoragePath} due to an invalid argument.");
            }
            catch (PathTooLongException ex)
            {
                SharedLogger.logger.Fatal(ex, $"ProfileRepository/ProfileRepository: DisplayMagician can't create the Profiles storage folder {AppProfileStoragePath} as the path is too long.");
            }
            catch (DirectoryNotFoundException ex)
            {
                SharedLogger.logger.Fatal(ex, $"ProfileRepository/ProfileRepository: DisplayMagician can't create the Profiles storage folder {AppProfileStoragePath} as the parent folder isn't there.");
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, $"ProfileRepository/ProfileRepository: Exception creating the Profiles storage folder.");
            }

        }
        #endregion

        #region Class Properties
        public static List<ProfileItem> AllProfiles
        {
            get
            {
                if (!_profilesLoaded)
                    // Load the Profiles from storage if they need to be
                    LoadProfiles();
                return _allProfiles;
            }
        }

        public static ProfileItem CurrentProfile
        {
            get
            {
                if (_currentProfile == null)
                    UpdateActiveProfile();
                return _currentProfile;
            }
            set
            {
                if (value is ProfileItem)
                {
                    _liveProfile = value;
                    _currentProfile = value;
                    // And if we have the _originalBitmap we can also save the Bitmap overlay, but only if the ProfileToUse is set
                    //if (_originalBitmap is Bitmap)
                    //    _shortcutBitmap = ToBitmapOverlay(_originalBitmap, ProfileToUse.ProfileTightestBitmap, 256, 256);
                }
            }
        }

        public static int ProfileCount
        {
            get
            {
                if (!_profilesLoaded)
                    // Load the Profiles from storage if they need to be
                    LoadProfiles();


                return _allProfiles.Count;
            }
        }

        public static string ProfileStorageFileName
        {
            get => _profileStorageJsonFullFileName;
        }

        public static List<string> ConnectedDisplayIdentifiers
        {
            get
            {
                if (_connectedDisplayIdentifiers.Count == 0)
                    // Load the Profiles from storage if they need to be
                    _connectedDisplayIdentifiers = GetAllConnectedDisplayIdentifiers();


                return _connectedDisplayIdentifiers;
            }
            set
            {
                _connectedDisplayIdentifiers = value;
            }
        }


        public static bool ProfilesLoaded {
            get
            {
                return _profilesLoaded;
            }
            set
            {
                _profilesLoaded = value;
            }
        }

        public static bool UserChangingProfiles
        {
            get
            {
                return _userChangingProfiles;
            }
        }

        #endregion

        #region Class Methods
        //public static bool InitialiseRepository(FORCED_VIDEO_MODE forcedVideoMode = FORCED_VIDEO_MODE.DETECT)
        public static string ProfileLoadError { get; private set; }

        public static bool InitialiseRepository() => InitialiseRepository(interactiveRecovery: true);

        public static bool RefreshSavedProfiles() => LoadProfiles(interactiveRecovery: false, onlyIfChanged: true);

        public static bool InitialiseRepository(bool interactiveRecovery)
        {
            /*if (!SetVideoCardMode(forcedVideoMode))
            {
                return false;
            }*/

            if (!_profilesLoaded)
            {
                if (!LoadProfiles(interactiveRecovery))
                {
                    return false;
                }
            }

            return !_profilesLoadFailed;
        }


        public static bool AddProfile(ProfileItem profile) =>
            CreateProfile(profile, replaceExistingName: false, out _) == CreateDisplayProfileResult.Saved;

        public static CreateDisplayProfileResult CreateProfile(ProfileItem profile, bool replaceExistingName, out ProfileItem conflictingProfile)
        {
            ProfileItem conflict = null;
            CreateDisplayProfileResult result = CreateDisplayProfileResult.Failed;
            conflictingProfile = null;
            if (profile == null || string.IsNullOrWhiteSpace(profile.Name) || !profile.PreSave())
                return result;

            bool saved = CommitProfiles(profiles =>
            {
                conflict = profiles.FirstOrDefault(existing => existing.Equals(profile));
                if (conflict != null)
                {
                    result = CreateDisplayProfileResult.DuplicateLayout;
                    return false;
                }

                List<ProfileItem> nameMatches = profiles.Where(existing => string.Equals(existing.Name, profile.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (nameMatches.Count > 1 || (nameMatches.Count == 1 && !replaceExistingName))
                {
                    conflict = nameMatches[0];
                    result = CreateDisplayProfileResult.DuplicateName;
                    return false;
                }

                if (nameMatches.Count == 1)
                    return ReplaceProfileInList(profiles, nameMatches[0].UUID, profile);

                if (profiles.Any(existing => string.Equals(existing.UUID, profile.UUID, StringComparison.OrdinalIgnoreCase)))
                    return false;
                profiles.Add(profile);
                return true;
            }, () => SaveProfileIconToCache(profile));

            conflictingProfile = conflict;
            return saved ? CreateDisplayProfileResult.Saved : result;
        }

        public static bool ReplaceProfile(ProfileItem existing, ProfileItem replacement)
        {
            if (existing == null || replacement == null || !replacement.PreSave())
                return false;

            if (!CommitProfiles(profiles => ReplaceProfileInList(profiles, existing.UUID, replacement), () => SaveProfileIconToCache(replacement)))
                return false;

            UpdateActiveProfile();
            return true;
        }

        private static bool ReplaceProfileInList(List<ProfileItem> profiles, string uuid, ProfileItem replacement)
        {
            List<ProfileItem> matches = profiles.Where(profile => string.Equals(profile.UUID, uuid, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count != 1 || profiles.Any(profile => !ReferenceEquals(profile, matches[0])
                && string.Equals(profile.Name, replacement.Name, StringComparison.OrdinalIgnoreCase)))
                return false;

            ProfileItem original = matches[0];
            replacement.UUID = original.UUID;
            replacement.ApplyProfileCount = original.ApplyProfileCount;
            replacement.ApplyProfileDelay = original.ApplyProfileDelay;
            replacement.ForceExplorerRestart = original.ForceExplorerRestart;
            if (replacement.WallpaperConfiguration.WallpaperSettings == null)
                replacement.WallpaperConfiguration = Wallpaper.Copy(original.WallpaperConfiguration);
            replacement.WallpaperConfiguration.WallpaperMode = original.WallpaperConfiguration.WallpaperMode;
            replacement.SavedProfileIconCacheFilename = GetProfileIconCacheFilename(original.UUID);
            profiles[profiles.FindIndex(profile => ReferenceEquals(profile, original))] = replacement;
            return true;
        }

        public static bool RemoveProfile(ProfileItem profile) => profile != null
            && RemoveProfileWhere(item => string.Equals(item.UUID, profile.UUID, StringComparison.OrdinalIgnoreCase));

        public static bool RemoveProfile(string profileName) => !string.IsNullOrWhiteSpace(profileName)
            && RemoveProfileWhere(item => string.Equals(item.Name, profileName, StringComparison.Ordinal));

        public static bool RemoveProfile(uint profileId) => profileId != 0
            && RemoveProfileWhere(item => string.Equals(item.UUID, profileId.ToString(), StringComparison.Ordinal));

        private static bool RemoveProfileWhere(Predicate<ProfileItem> matches)
        {
            ProfileItem removed = null;
            bool saved = CommitProfiles(profiles =>
            {
                List<ProfileItem> found = profiles.FindAll(matches);
                if (found.Count != 1)
                    return false;
                removed = found[0];
                profiles.RemoveAll(matches);
                return true;
            }, () =>
            {
                if (File.Exists(removed.SavedProfileIconCacheFilename))
                    File.Delete(removed.SavedProfileIconCacheFilename);
            });
            if (saved)
                UpdateActiveProfile();
            return saved;
        }

        public static bool ContainsProfile(ProfileItem profile)
        {
            if (!(profile is ProfileItem))
                return false;

            SharedLogger.logger.Debug($"ProfileRepository/ContainsProfile: Checking if our profile repository contains a profile called {profile.Name}");

            foreach (ProfileItem testProfile in _allProfiles)
            {
                if (testProfile.Equals(profile))
                {
                    SharedLogger.logger.Debug($"ProfileRepository/ContainsProfile: Our profile repository does contain a profile called {profile.Name}");
                    return true;
                }
            }
            SharedLogger.logger.Debug($"ProfileRepository/ContainsProfile: Our profile repository doesn't contain a profile called {profile.Name}");
            return false;
        }

        public static bool ContainsProfile(string ProfileNameOrId)
        {
            if (String.IsNullOrWhiteSpace(ProfileNameOrId))
                return false;

            SharedLogger.logger.Debug($"ProfileRepository/ContainsProfile2: Checking if our profile repository contains a profile with UUID or Name {ProfileNameOrId}");

            if (ProfileItem.IsValidUUID(ProfileNameOrId))
                foreach (ProfileItem testProfile in _allProfiles)
                {
                    if (testProfile.UUID.Equals(ProfileNameOrId, StringComparison.OrdinalIgnoreCase))
                    {
                        SharedLogger.logger.Debug($"ProfileRepository/ContainsProfile2: Our profile repository does contain a profile with UUID {ProfileNameOrId}");
                        return true;
                    }

                }
            else
                foreach (ProfileItem testProfile in _allProfiles)
                {
                    if (testProfile.Name.Equals(ProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"ProfileRepository/ContainsProfile2: Our profile repository does contain a profile with Name {ProfileNameOrId}");
                        return true;
                    }

                }

            SharedLogger.logger.Debug($"ProfileRepository/ContainsProfile2: Our profile repository doesn't contain a profile with a UUID or Name {ProfileNameOrId}");
            return false;

        }

        public static bool ContainsCurrentProfile(out string savedProfileName)
        {
            savedProfileName = "";

            if (!(_currentProfile is ProfileItem))
            {
                return false;
            }


            SharedLogger.logger.Debug($"ProfileRepository/ContainsCurrentProfile: Checking if our profile repository contains the display profile currently in use");

            foreach (ProfileItem testProfile in _allProfiles)
            {
                if (testProfile.MatchesCurrentLayout(_liveProfile ?? _currentProfile))
                {
                    SharedLogger.logger.Debug($"ProfileRepository/ContainsProfile: Our profile repository does contain a profile called {testProfile.Name}");
                    savedProfileName = testProfile.Name;
                    return true;
                }
            }

            SharedLogger.logger.Debug($"ProfileRepository/ContainsCurrentProfile: Our profile repository doesn't contain the display profile currently in use");
            return false;
        }

        public static ProfileItem GetProfile(string ProfileNameOrId)
        {

            SharedLogger.logger.Debug($"ProfileRepository/GetProfile: Finding and returning {ProfileNameOrId} if it exists in our profile repository");

            if (String.IsNullOrWhiteSpace(ProfileNameOrId))
            {
                SharedLogger.logger.Error($"ProfileRepository/GetProfile: Profile to get was empty or only whitespace");
                return null;
            }


            if (ProfileItem.IsValidUUID(ProfileNameOrId))
                foreach (ProfileItem testProfile in _allProfiles)
                {
                    if (testProfile.UUID.Equals(ProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"ProfileRepository/GetProfile: Returning profile with UUID {ProfileNameOrId}");
                        return testProfile;
                    }

                }
            else
                foreach (ProfileItem testProfile in _allProfiles)
                {
                    if (testProfile.Name.Equals(ProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"ProfileRepository/GetProfile: Returning profile with Name {ProfileNameOrId}");
                        return testProfile;
                    }

                }

            SharedLogger.logger.Debug($"ProfileRepository/GetProfile: Didn't match any profiles with UUD or Name {ProfileNameOrId}");
            return null;
        }

        public static bool TryResolveShortcutProfile(string profileId, bool refreshFromStorage, out ProfileItem profile, out string error)
        {
            profile = null;
            error = null;
            bool loaded = refreshFromStorage
                ? RefreshSavedProfiles()
                : InitialiseRepository(interactiveRecovery: false);
            if (!loaded)
            {
                error = $"The display profile library could not be read. {ProfileLoadError}";
                return false;
            }

            if (ProfileItem.IsValidUUID(profileId ?? string.Empty))
            {
                List<ProfileItem> matches = _allProfiles.Where(item => string.Equals(item.UUID, profileId, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count > 1)
                {
                    error = "More than one saved display profile has the ID assigned to this shortcut.";
                    return false;
                }

                profile = matches.SingleOrDefault();
            }

            if (profile == null)
            {
                error = "The display profile assigned to this shortcut no longer exists.";
                return false;
            }

            if (!profile.HasUsableSavedConfiguration(out string configurationError))
            {
                error = $"The display profile '{profile.Name}' cannot be applied. {configurationError}";
                profile = null;
                return false;
            }

            if (refreshFromStorage)
                profile = profile.WithWallpaper(Wallpaper.Copy(profile.WallpaperConfiguration));

            return true;
        }

        public static string GetProfileName(string ProfileNameOrId)
        {

            SharedLogger.logger.Debug($"ProfileRepository/GetProfileName: Finding and returning {ProfileNameOrId} if it exists in our profile repository");

            if (String.IsNullOrWhiteSpace(ProfileNameOrId))
            {
                SharedLogger.logger.Error($"ProfileRepository/GetProfileName: Profile to get was empty or only whitespace");
                return string.Empty;
            }


            if (ProfileItem.IsValidUUID(ProfileNameOrId))
                foreach (ProfileItem testProfile in _allProfiles)
                {
                    if (testProfile.UUID.Equals(ProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"ProfileRepository/GetProfileName: Returning profile name '{testProfile.Name}' with UUID {ProfileNameOrId}");
                        return testProfile.Name;
                    }

                }
            else
                foreach (ProfileItem testProfile in _allProfiles)
                {
                    if (testProfile.Name.Equals(ProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"ProfileRepository/GetProfileName: Returning profile name '{testProfile.Name}' with Name {ProfileNameOrId}");
                        return testProfile.Name;
                    }

                }

            SharedLogger.logger.Debug($"ProfileRepository/GetProfileName: Didn't match any profiles with UUD or Name {ProfileNameOrId}");
            return string.Empty;
        }

        public static bool RenameProfile(ProfileItem profile, string renamedName)
        {
            if (profile == null || !IsValidFilename(renamedName))
                return false;

            string name = GetValidFilename(renamedName);
            ProfileItem renamed = null;
            bool saved = CommitProfiles(profiles =>
            {
                List<ProfileItem> matches = profiles.Where(item => string.Equals(item.UUID, profile.UUID, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count != 1 || profiles.Any(item => !ReferenceEquals(item, matches[0])
                    && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase)))
                    return false;

                renamed = matches[0];
                renamed.Name = name;
                return true;
            });
            if (saved)
                renamed.CopyTo(profile);
            return saved;
        }

        public static bool UpdateSavedProfile(ProfileItem original, ProfileItem updated)
        {
            if (original == null || updated == null || !string.Equals(original.UUID, updated.UUID, StringComparison.OrdinalIgnoreCase) || !updated.PreSave())
                return false;

            return CommitProfiles(profiles =>
            {
                List<int> matches = Enumerable.Range(0, profiles.Count)
                    .Where(index => string.Equals(profiles[index].UUID, original.UUID, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count != 1)
                    return false;

                if (original.SavedProfileRevision == null || profiles[matches[0]].SavedProfileRevision != original.SavedProfileRevision)
                {
                    SharedLogger.logger.Warn($"ProfileRepository/UpdateSavedProfile: {original.Name} ({original.UUID}) changed on disk before the edit was saved.");
                    return false;
                }

                profiles[matches[0]] = updated;
                return true;
            });
        }

        public static void UpdateActiveProfile() => TryUpdateActiveProfile();

        public static bool TryUpdateActiveProfile() => TryUpdateActiveProfile(out _);

        public static bool TryUpdateActiveProfile(out ProfileItem refreshedProfile) =>
            TryUpdateActiveProfile(out refreshedProfile, collectConnectedIdentifiers: false, out _);

        private static bool TryUpdateActiveProfile(out ProfileItem refreshedProfile, bool collectConnectedIdentifiers, out List<string> connectedIdentifiers)
        {
            refreshedProfile = null;
            connectedIdentifiers = null;
            ProfileItem profile = new ProfileItem();
            bool captured = collectConnectedIdentifiers
                ? profile.CreateProfileFromCurrentDisplaySettings(captureWallpaper: false, out connectedIdentifiers)
                : profile.CreateProfileFromCurrentDisplaySettings(captureWallpaper: false);
            if (!captured)
            {
                _liveProfile = null;
                _currentProfile ??= profile;
                return false;
            }

            _liveProfile = profile;
            if (_profilesLoaded)
            {
                ProfileItem saved = AllProfiles.FirstOrDefault(loaded => loaded.Equals(profile))
                    ?? AllProfiles.FirstOrDefault(loaded => loaded.MatchesCurrentLayout(profile));
                if (saved != null)
                {
                    _currentProfile = saved;
                    refreshedProfile = saved;
                    SharedLogger.logger.Debug($"ProfileRepository/UpdateActiveProfile: The profile '{saved.Name}' is currently active.");
                    return true;
                }
            }

            _currentProfile = profile;
            refreshedProfile = profile;
            return true;
        }

        public static bool RefreshDisplayState(out ProfileItem refreshedProfile) =>
            RefreshDisplayState(() =>
            {
                bool succeeded = TryUpdateActiveProfile(out ProfileItem profile, collectConnectedIdentifiers: true, out List<string> identifiers);
                return (succeeded, profile, identifiers);
            }, GetAllConnectedDisplayIdentifiers, out refreshedProfile);

        private static bool RefreshDisplayState(Func<(bool Success, ProfileItem Profile, List<string> Identifiers)> refreshProfile,
            Func<List<string>> discoverConnected, out ProfileItem refreshedProfile)
        {
            var result = refreshProfile();
            if (result.Success && result.Identifiers != null)
            {
                ConnectedDisplayIdentifiers = result.Identifiers;
            }
            else
            {
                SharedLogger.logger.Warn("ProfileRepository/RefreshDisplayState: Active profile capture did not provide complete connected display identifiers; discovering them separately.");
                ConnectedDisplayIdentifiers = discoverConnected();
            }
            refreshedProfile = result.Profile;
            return result.Success;
        }

        public static ProfileItem GetActiveProfile()
        {
            if (!(_currentProfile is ProfileItem))
                return null;

            SharedLogger.logger.Debug($"ProfileRepository/GetActiveProfile: Retrieving the currently active profile.");

            return _currentProfile;
        }

        public static bool IsActiveProfile(ProfileItem profile)
        {
            if (profile == null)
            {
                SharedLogger.logger.Error($"ProfileRepository/IsActiveProfile: The requested profile is null. Not changing anything, and reporting an error");
                return false;
            }

            SharedLogger.logger.Trace($"ProfileRepository/IsActiveProfile: Checking whether the profile {profile.Name} is the currently active profile.");
            if (_currentProfile == null)
            {
                SharedLogger.logger.Error($"ProfileRepository/IsActiveProfile: The current profile is null, so can't test it against anything.");
                return false;
            }

            if (profile.MatchesCurrentLayout(_liveProfile ?? _currentProfile))
            {
                SharedLogger.logger.Debug($"ProfileRepository/IsActiveProfile: The profile {profile.Name} is the currently active profile.");
                return true;
            }
            else
            {
                SharedLogger.logger.Debug($"ProfileRepository/IsActiveProfile: The profile {profile.Name} is the not currently active profile.");
                return false;
            }
        }

        public static bool RecheckIsActiveProfile(ProfileItem profile)
        {
            if (profile == null)
            {
                SharedLogger.logger.Error($"ProfileRepository/RecheckIsActiveProfile: The requested profile is null. Not changing anything, and reporting an error");
                return false;
            }

            SharedLogger.logger.Trace($"ProfileRepository/RecheckIsActiveProfile: Refreshing the current display settings before checking whether profile {profile.Name} is active.");
            return TryUpdateActiveProfile() && IsActiveProfileWithWallpaper(profile);
        }

        public static bool IsActiveProfileWithWallpaper(ProfileItem profile)
        {
            return IsActiveProfile(profile)
                && (profile.WallpaperConfiguration?.WallpaperMode != Wallpaper.Mode.Apply
                    || Wallpaper.Matches(profile.WallpaperConfiguration, Wallpaper.CaptureCurrentWallpaperConfig()));
        }


        private static bool LoadProfiles(bool interactiveRecovery = true, bool onlyIfChanged = false)
        {
            SharedLogger.logger.Debug($"ProfileRepository/LoadProfiles: Loading profiles from {_profileStorageJsonFullFileName} into the Profile Repository");

            ProfileLoadError = null;
            bool retryLoad = false;
            bool refreshDisplayDetection = !_profilesLoaded || _profilesLoadFailed || !onlyIfChanged;

            try
            {
                using IDisposable storageLock = AcquireProfileStorageLock();
                if (onlyIfChanged && _profilesLoaded && !_profilesLoadFailed)
                {
                    var stamp = GetProfileFileStamp();
                    if (stamp == _loadedProfileFileStamp && (stamp.HasValue || !File.Exists(_profileStorageJsonFullFileName + ".bak")))
                        return true;
                }

                RetireLegacyDisplayProfilesUnderLock(_profileStorageJsonFullFileName);

                string loadedJson = null;
                List<ProfileItem> profiles = AtomicFile.ReadWithBackup(_profileStorageJsonFullFileName, AtomicFile.JsonEncoding,
                    json =>
                    {
                        List<ProfileItem> parsed = ReadProfiles(json);
                        loadedJson = json;
                        return parsed;
                    },
                    backup => interactiveRecovery && MessageBox.Show(Form.ActiveForm, $"The Display Profiles file could not be loaded. Restore the validated backup at\n\n{backup}?",
                        "Display Profiles Recovery", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes);
                List<ProfileItem> loaded = profiles ?? new List<ProfileItem>();
                loaded.Sort();
                _loadedProfileJson = loadedJson;
                _loadedProfileFileStamp = GetProfileFileStamp();
                _allProfiles = loaded;
                _profilesLoadFailed = false;
                foreach (ProfileItem profile in loaded)
                {
                    if (!profile.HasUsableSavedConfiguration(out string configurationError))
                        SharedLogger.logger.Warn($"ProfileRepository/LoadProfiles: Loaded profile '{profile.Name}' ({profile.UUID}) with an unusable saved configuration: {configurationError}");
                }
                SharedLogger.logger.Info($"ProfileRepository/LoadProfiles: Loaded {loaded.Count} display profiles from {_profileStorageJsonFullFileName}.");
                return true;
            }
            catch (NotSupportedException ex)
            {
                _profilesLoadFailed = true;
                ProfileLoadError = ex.Message;
                SharedLogger.logger.Warn(ex, $"ProfileRepository/LoadProfiles: Unsupported profile data in {_profileStorageJsonFullFileName} or its backup.");
                if (interactiveRecovery)
                    MessageBox.Show(Form.ActiveForm, ex.Message, "Unsupported Display Profiles Version", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            catch (TimeoutException ex)
            {
                retryLoad = true;
                _profilesLoadFailed = true;
                ProfileLoadError = "The profile file is busy. Try again shortly.";
                SharedLogger.logger.Warn(ex, $"ProfileRepository/LoadProfiles: The profile file is busy at {_profileStorageJsonFullFileName}.");
                return false;
            }
            catch (Exception ex)
            {
                _profilesLoadFailed = true;
                ProfileLoadError = ex.Message;
                SharedLogger.logger.Error(ex, $"ProfileRepository/LoadProfiles: Could not load {_profileStorageJsonFullFileName}.");
                if (interactiveRecovery)
                {
                    MessageBox.Show(Form.ActiveForm, $"The Display Profiles could not be loaded from\n\n{_profileStorageJsonFullFileName}\n\nThe file has been preserved. Restore a backup and restart DisplayMagician to edit profiles.",
                        "Error Loading Display Profiles", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                return false;
            }
            finally
            {
                _profilesLoaded = !retryLoad;
                if (refreshDisplayDetection)
                    RefreshDisplayDetectionState();
            }
        }

        public static bool RetireLegacyDisplayProfiles()
        {
            using IDisposable storageLock = AcquireProfileStorageLock();
            return RetireLegacyDisplayProfilesUnderLock(_profileStorageJsonFullFileName);
        }

        public static bool MigrateIntelProfileCaptureVersion()
        {
            try
            {
                using IDisposable storageLock = AcquireProfileStorageLock();
                return MigrateIntelProfileCaptureVersionUnderLock(_profileStorageJsonFullFileName);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or DecoderFallbackException or NotSupportedException or TimeoutException)
            {
                SharedLogger.logger.Warn(ex, $"ProfileRepository/MigrateIntelProfileCaptureVersion: Could not migrate {_profileStorageJsonFullFileName}; the existing profile recovery path remains available.");
                return false;
            }
        }

        private static bool MigrateIntelProfileCaptureVersionUnderLock(string profileFile)
        {
            if (!File.Exists(profileFile))
                return false;

            string json = File.ReadAllText(profileFile, AtomicFile.JsonEncoding);
            JObject root = JObject.Parse(json);
            if (GetProfileFileVersion(root) != PreviousProfileFileVersion)
                return false;

            _ = ReadProfiles(json);
            string backup = $"{profileFile}.v5-{Guid.NewGuid():N}.bak";
            File.Copy(profileFile, backup);
            root[nameof(ProfileFile.ProfileFileVersion)] = CurrentProfileFileVersion;
            AtomicFile.WriteAllText(profileFile, root.ToString(Formatting.None), AtomicFile.JsonEncoding,
                candidate => { _ = ReadProfiles(candidate); }, preserveBackup: true);
            SharedLogger.logger.Info($"ProfileRepository/MigrateIntelProfileCaptureVersion: Migrated display profiles and preserved version 5 at {backup}.");
            return true;
        }

        private static bool RetireLegacyDisplayProfilesUnderLock(string profileFile)
        {
            bool retired = false;
            foreach (string path in new[] { profileFile, profileFile + ".bak" })
            {
                JToken root;
                try
                {
                    root = JToken.Parse(File.ReadAllText(path, AtomicFile.JsonEncoding));
                }
                catch (FileNotFoundException)
                {
                    continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException)
                {
                    // Leave data we cannot read for the normal profile recovery path.
                    SharedLogger.logger.Debug(ex, $"ProfileRepository/RetireLegacyDisplayProfiles: Could not identify the format of {path}.");
                    continue;
                }

                if (root is not JObject wrapped || GetProfileFileVersion(wrapped) != "3")
                    continue;

                JToken entries = wrapped["Profiles"];
                JArray legacyProfiles = entries as JArray ?? (entries as JObject)?["$values"] as JArray;
                if (legacyProfiles == null || legacyProfiles.Any(entry => entry is not JObject))
                    continue;

                string backup = $"{path}.v3-legacy.bak";
                if (File.Exists(backup))
                    backup = $"{path}.v3-legacy.{Guid.NewGuid():N}.bak";
                File.Move(path, backup);
                retired = true;
                SharedLogger.logger.Info($"ProfileRepository/RetireLegacyDisplayProfiles: Preserved legacy display profiles from {path} at {backup}.");
            }

            return retired;
        }

        private sealed class ProfileReadContractResolver : DefaultContractResolver
        {
            internal static readonly ProfileReadContractResolver Instance = new ProfileReadContractResolver();

            protected override JsonProperty CreateProperty(MemberInfo member, MemberSerialization memberSerialization)
            {
                JsonProperty property = base.CreateProperty(member, memberSerialization);
                // The saved bitmap converter replaces these values. Reading an existing value here would
                // render an icon from a profile that Json.NET is still in the middle of populating.
                if (member.DeclaringType == typeof(ProfileItem)
                    && member.Name is nameof(ProfileItem.ProfileBitmap) or nameof(ProfileItem.ProfileTightestBitmap))
                    property.Readable = false;
                return property;
            }
        }

        private static List<ProfileItem> ReadProfiles(string json)
        {
            JToken root = JToken.Parse(json);
            if (root is JArray)
                throw new NotSupportedException("This is a legacy Display Profiles file. DisplayMagician v3 requires newly created display profiles.");

            string fileVersion = GetProfileFileVersion(root);
            if (string.IsNullOrWhiteSpace(fileVersion))
                throw new InvalidDataException("The Display Profiles file is missing a valid profile format version.");

            if (fileVersion != PreviousProfileFileVersion && fileVersion != CurrentProfileFileVersion)
                throw new NotSupportedException($"DisplayMagician expects display profile format {PreviousProfileFileVersion} or {CurrentProfileFileVersion}, but found format {fileVersion}. The file has been preserved.");

            JsonSerializerSettings settings = new JsonSerializerSettings
            {
                ContractResolver = ProfileReadContractResolver.Instance,
                MissingMemberHandling = MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Populate,
                TypeNameHandling = TypeNameHandling.Auto,
                SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                ObjectCreationHandling = ObjectCreationHandling.Replace
            };
            JsonSerializer serializer = JsonSerializer.Create(settings);
            List<ProfileItem> profiles = root.ToObject<ProfileFile>(serializer).Profiles;
            if (profiles == null || profiles.Any(profile => profile == null))
                throw new InvalidDataException("The Display Profiles file did not contain a valid profile collection.");
            // Bitmap and driver data can change when re-encoded. Compare the persisted profile instead.
            if (((JObject)root).GetValue(nameof(ProfileFile.Profiles), StringComparison.OrdinalIgnoreCase) is not JArray entries
                || entries.Count != profiles.Count)
                throw new InvalidDataException("The Display Profiles file did not contain a valid profile array.");
            for (int i = 0; i < profiles.Count; i++)
            {
                string entry = entries[i].ToString(Formatting.None);
                profiles[i].SavedProfileRevision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entry)));
                DisplayConfigurationNormalizer.Normalize(profiles[i]);
                ProfileItem profile = profiles[i];
                if (!File.Exists(profile.SavedProfileIconCacheFilename) && Guid.TryParseExact(profile.UUID, "D", out _))
                {
                    // Older saves could create the icon after writing the profile JSON.
                    string cachedIcon = GetProfileIconCacheFilename(profile.UUID);
                    if (File.Exists(cachedIcon))
                        profile.SavedProfileIconCacheFilename = cachedIcon;
                }
            }
            return profiles;
        }

        private static string GetProfileFileVersion(JToken root)
        {
            JToken version = (root as JObject)?[nameof(ProfileFile.ProfileFileVersion)];
            return version?.Type == JTokenType.String ? version.Value<string>() : null;
        }

        public static bool CopyCurrentLayoutToProfile(ProfileItem profile)
        {
            SharedLogger.logger.Debug($"ProfileRepository/CopyCurrentLayoutToProfile: Updating the profile {profile.Name} with the layout that is currently active (in use now).");

            ProfileItem updated = new ProfileItem();
            profile.CopyTo(updated);
            if (!updated.CreateProfileFromCurrentDisplaySettings(captureWallpaper: false) || !updated.HasUsableSavedConfiguration(out _))
                return false;

            var wallpaperSettings = Wallpaper.CaptureCurrentWallpaperConfig().WallpaperSettings;
            if (wallpaperSettings != null)
                updated.WallpaperConfiguration.WallpaperSettings = wallpaperSettings;
            else
                SharedLogger.logger.Warn($"ProfileRepository/CopyCurrentLayoutToProfile: Could not refresh the wallpaper for {profile.Name}. Keeping the existing wallpaper settings.");

            updated.CopyTo(profile);
            return true;
        }

        // Disabled the migrate to latest version as it's not needed. We will assume that all v2.6.0 profiles are using v2.5.0 formatting at the latest.
        /*public static string MigrateJsonToLatestVersion(string json)
        {

            bool changedJson = false;
            JArray root = new JArray();
            try
            {
                SharedLogger.logger.Trace($"ProfileRepository/MigrateJsonToLatestVersion: Processing the Profiles json data to migrate any older feature to the latest version.");
                root = JArray.Parse(json);
            }
            catch (JsonReaderException ex)
            {
                // If there is a error in the JSON format
                if (ex.HResult == -2146233088)
                {
                    MessageBox.Show("The Display Profiles file contains a syntax error. Please check the file for correctness with a JSON validator.", "Error loading the Display Profiles", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    SharedLogger.logger.Error(ex, $"ProfileRepository/MigrateJsonToLatestVersion: JSONReaderException - The Display Profiles file contains a syntax error. Please check the file for correctness with a JSON validator.");
                }
                else
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/MigrateJsonToLatestVersion: JSONReaderException while trying to process the Profiles json data to migrate any older feature to the latest version.");
                }

            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileRepository/MigrateJsonToLatestVersion: Exception while trying to process the Profiles json data to migrate any older feature to the latest version.");
            }

            // We do the actual change we were trying to do
            try
            {
                // Add in a default Windows DPI information we need
                // This adds a 'SourceDpiScalingRel' with a default of 100% (integer 0) into each DisplaySources entry
                // but only if the existing entry is a 'null'. This only occurs when the SourceDpiScalingRel is unset.
                // This migration will add the default 100% scaling so that the ProfileRepository Load function works as intended.
                SharedLogger.logger.Trace($"ProfileRepository/MigrateJsonToLatestVersion: Looking for missing Windows DPI settings.");
                for (int i = 0; i < root.Count; i++)
                {
                    JObject profile = (JObject)root[i];

                    //JObject WindowsTaskBarSettings = (JObject)profile.SelectToken("WindowsDisplayConfig.TaskBarSettings");                    
                    var dsList = profile["WindowsDisplayConfig"]["DisplaySources"].Children();
                    IList<DISPLAY_SOURCE> displaySources = new List<DISPLAY_SOURCE>();
                    foreach (var dsListItem in dsList)
                    {
                        var displaySourceArray = dsListItem.Values().ToArray();
                        for (int j = 0; j < displaySourceArray.Length; j++)
                        {
                            if (displaySourceArray[j]["SourceDpiScalingRel"] == null)
                            {
                                displaySourceArray[j]["SourceDpiScalingRel"] = 0;
                                changedJson = true;
                            }
                        }
                    }

                }
            }
            catch (JsonReaderException ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileRepository/MigrateJsonToLatestVersion: JSONReaderException while trying to process the Profiles json data to migrate any older feature to the latest version.");
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileRepository/MigrateJsonToLatestVersion: Exception while trying to process the Profiles json data to migrate any older feature to the latest version.");
            }

            // Now write the changed json to the json string but only if we've changed something
            if (changedJson)
            {
                json = root.ToString(Formatting.Indented);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    SharedLogger.logger.Debug($"ProfileRepository/MigrateJsonToLatestVersion: Saving the profile repository to the {_profileStorageJsonFullFileName}.");

                    AtomicFile.WriteAllText(_profileStorageJsonFullFileName, json, Encoding.Unicode);
                }
            }


            return json;
        }*/

        public static IDisposable AcquireProfileStorageLock()
        {
            Directory.CreateDirectory(AppProfileStoragePath);
            string path = _profileStorageJsonFullFileName + ".lock";
            Stopwatch wait = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    // Every session uses the lock next to the same file. Windows releases the handle if a process exits.
                    return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                }
                catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
                {
                    if (wait.Elapsed >= TimeSpan.FromSeconds(5))
                        throw new TimeoutException($"Timed out waiting to access the display profiles at {_profileStorageJsonFullFileName}.", ex);
                    Thread.Sleep(50);
                }
            }
        }

        public static bool SaveProfiles() => CommitProfiles(profiles =>
        {
            profiles.Clear();
            profiles.AddRange(_allProfiles);
            return true;
        }, requireLoadedVersion: true);

        private static bool CommitProfiles(Func<List<ProfileItem>, bool> change, Action updateIcon = null, bool requireLoadedVersion = false)
        {
            if (!InitialiseRepository())
                return false;

            try
            {
                using IDisposable storageLock = AcquireProfileStorageLock();
                string existingJson = ReadPrimaryProfileFile();
                if (requireLoadedVersion && !string.Equals(_loadedProfileJson, existingJson, StringComparison.Ordinal))
                {
                    SharedLogger.logger.Warn("ProfileRepository/CommitProfiles: The profiles changed on disk after they were loaded.");
                    return false;
                }

                List<ProfileItem> latest = existingJson == null ? new List<ProfileItem>() : ReadProfiles(existingJson);

                var previousWallpapers = latest.ToLookup(profile => profile.UUID, profile => Wallpaper.Copy(profile.WallpaperConfiguration),
                    StringComparer.OrdinalIgnoreCase);
                if (!change(latest))
                {
                    latest.Sort();
                    _allProfiles = latest;
                    _loadedProfileJson = existingJson;
                    _loadedProfileFileStamp = GetProfileFileStamp();
                    return false;
                }

                latest.Sort();
                List<ProfileItem> staged = new List<ProfileItem>(latest.Count);
                foreach (ProfileItem profile in latest)
                {
                    string uuid = profile.UUID;
                    WallpaperConfig wallpaper = Wallpaper.Copy(profile.WallpaperConfiguration);
                    if (wallpaper?.WallpaperMode == Wallpaper.Mode.Apply && !previousWallpapers[uuid].Any(previous => previous == wallpaper))
                        Wallpaper.SaveWallpaperFiles(wallpaper, ProfileItem.AppWallpaperPath, uuid);
                    ProfileItem stagedProfile = profile.WithWallpaper(wallpaper);
                    if (string.IsNullOrWhiteSpace(stagedProfile.SavedProfileIconCacheFilename) && Guid.TryParseExact(uuid, "D", out _))
                        stagedProfile.SavedProfileIconCacheFilename = GetProfileIconCacheFilename(uuid);
                    staged.Add(stagedProfile);
                }

                ProfileFile file = new ProfileFile
                {
                    ProfileFileVersion = CurrentProfileFileVersion,
                    LastUpdated = DateTime.Now,
                    Profiles = staged
                };
                string json = JsonConvert.SerializeObject(file, Formatting.None, ProfileWriteSettings());
                List<ProfileItem> written = null;
                AtomicFile.WriteAllText(_profileStorageJsonFullFileName, json, AtomicFile.JsonEncoding,
                    candidate =>
                    {
                        List<ProfileItem> validated = ReadProfiles(candidate);
                        // AtomicFile validates the new file first, then the previous file for backup.
                        written ??= validated;
                    }, preserveBackup: PreserveUnrecognizedProfileBackup());
                for (int i = 0; i < staged.Count; i++)
                {
                    latest[i].WallpaperConfiguration = staged[i].WallpaperConfiguration;
                    latest[i].SavedProfileIconCacheFilename = staged[i].SavedProfileIconCacheFilename;
                    latest[i].SavedProfileRevision = written[i].SavedProfileRevision;
                }
                _allProfiles = latest;
                _loadedProfileJson = json;
                _loadedProfileFileStamp = GetProfileFileStamp();
                PruneWallpaperFiles(staged);

                try
                {
                    updateIcon?.Invoke();
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Warn(ex, "ProfileRepository/CommitProfiles: The profiles were saved, but a cached icon could not be updated.");
                }
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileRepository/CommitProfiles: Could not update {_profileStorageJsonFullFileName}.");
                return false;
            }

            RefreshDisplayDetectionState();
            return true;
        }

        private static (DateTime LastWriteUtc, long Length)? GetProfileFileStamp()
        {
            var file = new FileInfo(_profileStorageJsonFullFileName);
            return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
        }

        private static string ReadPrimaryProfileFile()
        {
            try
            {
                return File.ReadAllText(_profileStorageJsonFullFileName, AtomicFile.JsonEncoding);
            }
            catch (FileNotFoundException) when (!File.Exists(_profileStorageJsonFullFileName + ".bak"))
            {
                return null;
            }
        }

        private static bool PreserveUnrecognizedProfileBackup()
        {
            string path = _profileStorageJsonFullFileName + ".bak";
            try
            {
                return GetProfileFileVersion(JToken.Parse(File.ReadAllText(path, AtomicFile.JsonEncoding))) != CurrentProfileFileVersion;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DecoderFallbackException)
            {
                SharedLogger.logger.Warn(ex, $"ProfileRepository/PreserveUnrecognizedProfileBackup: Could not verify the version of {path}. Keeping the existing backup.");
                return true;
            }
        }

        private static JsonSerializerSettings ProfileWriteSettings() => new JsonSerializerSettings
        {
            NullValueHandling = NullValueHandling.Include,
            DefaultValueHandling = DefaultValueHandling.Include,
            TypeNameHandling = TypeNameHandling.Auto,
            SerializationBinder = DisplayMagicianSerializationBinder.Instance,
            ObjectCreationHandling = ObjectCreationHandling.Replace
        };

        private static void PruneWallpaperFiles(IEnumerable<ProfileItem> profiles)
        {
            string store = ProfileItem.AppWallpaperPath;
            try
            {
                if (!Directory.Exists(store) || (File.GetAttributes(store) & FileAttributes.ReparsePoint) != 0
                    || (File.GetAttributes(Path.GetDirectoryName(store)) & FileAttributes.ReparsePoint) != 0)
                    return;

                HashSet<string> referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void CollectReferences(IEnumerable<ProfileItem> items)
                {
                    foreach (ProfileItem profile in items)
                    {
                        foreach (var monitor in profile.WallpaperConfiguration?.MonitorWallpapers ?? Enumerable.Empty<MonitorWallpaperConfig>())
                        {
                            if (Wallpaper.IsManagedFile(store, monitor.WallpaperFilePath))
                                referenced.Add(Path.GetFullPath(monitor.WallpaperFilePath));
                        }
                    }
                }

                CollectReferences(profiles);
                if (Directory.EnumerateFiles(AppProfileStoragePath, "DisplayProfiles_*.json").Any())
                    return;

                foreach (string backup in Directory.EnumerateFiles(AppProfileStoragePath, _profileStorageJsonFileName + "*.bak"))
                {
                    // Legacy backups can still refer to cached wallpapers.
                    if (Path.GetFileName(backup).Contains(".v3-legacy.", StringComparison.Ordinal))
                        return;
                    CollectReferences(ReadProfiles(File.ReadAllText(backup, AtomicFile.JsonEncoding)));
                }

                foreach (string path in Directory.EnumerateFiles(store, "wallpaper-*"))
                {
                    if (Wallpaper.IsManagedFile(store, path) && !referenced.Contains(path)
                        && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                        File.Delete(path);
                }
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, $"ProfileRepository/PruneWallpaperFiles: Could not safely clean up unused wallpaper files in {store}.");
            }
        }

        private static string GetProfileIconCacheFilename(string uuid) => Path.Combine(AppProfileStoragePath, $"profile-{uuid}.ico");

        private static void SaveProfileIconToCache(ProfileItem profile)
        {
            // Work out the name of the Profile we'll save.
            profile.SavedProfileIconCacheFilename = GetProfileIconCacheFilename(profile.UUID);

            SharedLogger.logger.Debug($"ProfileRepository/SaveProfileIconToCache: Attempting to save the profile icon {profile.SavedProfileIconCacheFilename} to the {AppProfileStoragePath} folder");

            MultiIcon ProfileIcon;
            try
            {
                ProfileIcon = profile.ProfileIcon.ToIcon();
                ProfileIcon.Save(profile.SavedProfileIconCacheFilename);
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, $"ProfileRepository/SaveProfileIconToCache: Exception saving the profile icon {profile.SavedProfileIconCacheFilename} to the {AppProfileStoragePath} folder. Using the default DisplayMagician icon instead");
                // If we fail to create an icon based on the Profile, then we use the standard DisplayMagician profile one.
                // Which is created on program startup.
                File.Copy(AppDisplayMagicianIconFilename, profile.SavedProfileIconCacheFilename, overwrite: true);
            }
        }

        public static void RefreshDisplayDetectionState()
        {
            ConnectedDisplayIdentifiers = GetAllConnectedDisplayIdentifiers();
        }


        public static List<string> GetAllConnectedDisplayIdentifiers()
        {
            List<string> allConnectedDisplayIdentifiers = new List<string>();

            try
            {
                NVIDIALibrary nvidiaLibrary = NVIDIALibrary.GetLibrary();
                AMDLibrary amdLibrary = AMDLibrary.GetLibrary();
                IntelLibrary intelLibrary = IntelLibrary.GetLibrary();
                WinLibrary winLibrary = WinLibrary.GetLibrary();


                if (nvidiaLibrary.IsInstalled)
                {
                    allConnectedDisplayIdentifiers.AddRange(nvidiaLibrary.GetAllConnectedDisplayIdentifiers(out bool failure));
                }

                if (amdLibrary.IsInstalled)
                {
                    allConnectedDisplayIdentifiers.AddRange(amdLibrary.GetAllConnectedDisplayIdentifiers(out bool failure));
                }

                if (intelLibrary.IsInstalled) 
                {
                    allConnectedDisplayIdentifiers.AddRange(intelLibrary.GetAllConnectedDisplayIdentifiers(out bool failure));
                } 

                allConnectedDisplayIdentifiers.AddRange(winLibrary.GetAllConnectedDisplayIdentifiers());

                allConnectedDisplayIdentifiers.Sort();

            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileRepository/GetAllConnectedDisplayIdentifiers: Exception within GetAllConnectedDisplayIdentifiers function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }

            
            return allConnectedDisplayIdentifiers;
        }


        public static List<string> GetCurrentDisplayIdentifiers() => ActiveDisplayInventory.GetIdentifiers(
            WinLibrary.GetLibrary().ActiveDisplayConfig, NVIDIALibrary.GetLibrary().ActiveDisplayConfig,
            AMDLibrary.GetLibrary().ActiveDisplayConfig, IntelLibrary.GetLibrary().ActiveDisplayConfig);


        public static bool IsValidFilename(string testName)
        {
            SharedLogger.logger.Trace($"ProfileRepository/IsValidFilename: Checking whether {testName} is a valid filename");
            string strTheseAreInvalidFileNameChars = new string(System.IO.Path.GetInvalidFileNameChars());
            Regex regInvalidFileName = new Regex("[" + Regex.Escape(strTheseAreInvalidFileNameChars) + "]");

            if (regInvalidFileName.IsMatch(testName)) {
                SharedLogger.logger.Trace($"ProfileRepository/IsValidFilename: {testName} isn't a valid filename as it contains one of these characters [" + Regex.Escape(strTheseAreInvalidFileNameChars) + "]");
                return false;
            }
            else
            {
                SharedLogger.logger.Debug($"ProfileRepository/IsValidFilename: {testName} is a valid filename");
                return true;
            }
        }

        public static string GetValidFilename(string uncheckedFilename)
        {
            SharedLogger.logger.Trace($"ProfileRepository/GetValidFilename: Modifying filename {uncheckedFilename} to be a valid filename for this filesystem");
            string invalid = new string(System.IO.Path.GetInvalidFileNameChars()) + new string(System.IO.Path.GetInvalidPathChars());
            foreach (char c in invalid)
            {
                uncheckedFilename = uncheckedFilename.Replace(c.ToString(), "");
            }
            SharedLogger.logger.Trace($"ProfileRepository/GetValidFilename: Modified filename {uncheckedFilename} so it is a valid filename for this filesystem");
            return uncheckedFilename;
        }

        // ApplyProfile lives here so that the UI works.
        public sealed class DisplayOperation : IDisposable
        {
            private readonly Mutex _mutex;
            private bool _disposed;

            internal DisplayOperation(Mutex mutex) => _mutex = mutex;

            public ApplyProfileResult Apply(ProfileItem profile, CancellationToken cancellationToken = default) => Apply(profile, cancellationToken, true);

            public ApplyProfileResult Apply(ProfileItem profile, CancellationToken cancellationToken, bool applyLayout) =>
                Apply(profile, cancellationToken, applyLayout, applyWallpaper: true);

            public ApplyProfileResult Apply(ProfileItem profile, CancellationToken cancellationToken, bool applyLayout, bool applyWallpaper)
                => Apply(profile, cancellationToken, applyLayout, applyWallpaper, DefaultDisplayProfileStepDelayMs);

            public ApplyProfileResult Apply(ProfileItem profile, CancellationToken cancellationToken, bool applyLayout, bool applyWallpaper, int delayInMs)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                Stopwatch timer = Stopwatch.StartNew();
                ApplyProfileResult? result = null;
                try
                {
                    result = ApplyProfileCore(profile, cancellationToken, applyLayout, applyWallpaper, delayInMs);
                    return result.Value;
                }
                finally
                {
                    SharedLogger.logger.Debug($"ProfileRepository/Apply: Applying '{profile?.Name ?? "<null>"}' took {timer.ElapsedMilliseconds} ms (result={result?.ToString() ?? "exception"}, layout={applyLayout}, wallpaper={applyWallpaper}).");
                }
            }

            // Share the already-active checks without acquiring another display-operation reservation.
            public ApplyProfileResult ApplyRequestedProfile(ProfileItem profile, CancellationToken cancellationToken = default, bool applyWallpaper = true)
                => ApplyRequestedProfile(profile, cancellationToken, applyWallpaper, DefaultDisplayProfileStepDelayMs);

            public ApplyProfileResult ApplyRequestedProfile(ProfileItem profile, CancellationToken cancellationToken, bool applyWallpaper, int delayInMs)
                => ApplyRequestedProfile(profile, cancellationToken, applyWallpaper, delayInMs, false, false, out _, out _, out _);

            public ApplyProfileResult ApplyRequestedProfileWithRollback(ProfileItem profile, CancellationToken cancellationToken,
                bool requireWallpaperRollback, int delayInMs, out ProfileItem rollbackProfile, out bool rollbackCaptureFailed, out bool applicationStarted)
                => ApplyRequestedProfile(profile, cancellationToken, true, delayInMs, true, requireWallpaperRollback,
                    out rollbackProfile, out rollbackCaptureFailed, out applicationStarted);

            private ApplyProfileResult ApplyRequestedProfile(ProfileItem profile, CancellationToken cancellationToken, bool applyWallpaper,
                int delayInMs, bool captureRollback, bool requireWallpaperRollback, out ProfileItem rollbackProfile, out bool rollbackCaptureFailed,
                out bool applicationStarted)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                Stopwatch timer = Stopwatch.StartNew();
                ApplyProfileResult? result = null;
                rollbackProfile = null;
                rollbackCaptureFailed = false;
                applicationStarted = false;
                try
                {
                    result = ApplyRequestedProfileCore(profile, cancellationToken, applyWallpaper, delayInMs,
                        captureRollback, requireWallpaperRollback, CaptureCurrentProfile, Apply,
                        out rollbackProfile, out rollbackCaptureFailed, out applicationStarted);
                    return result.Value;
                }
                finally
                {
                    SharedLogger.logger.Debug($"ProfileRepository/ApplyRequestedProfile: Applying '{profile?.Name ?? "<null>"}' took {timer.ElapsedMilliseconds} ms (result={result?.ToString() ?? "exception"}, stepDelay={delayInMs} ms).");
                }
            }

            // Release on the thread that acquired the reservation, after all native work returns.
            public void Dispose()
            {
                if (_disposed)
                    return;
                _mutex.ReleaseMutex();
                _mutex.Dispose();
                _disposed = true;
            }
        }

        public static DisplayOperation TryBeginDisplayOperation()
        {
            Mutex mutex = null;
            try
            {
                mutex = new Mutex(false, @"Local\DisplayMagician.DisplayOperation");
                if (mutex.WaitOne(0))
                    return new DisplayOperation(mutex);
                SharedLogger.logger.Info("ProfileRepository/TryBeginDisplayOperation: Another process currently owns the display operation.");
            }
            catch (AbandonedMutexException)
            {
                SharedLogger.logger.Warn("ProfileRepository/TryBeginDisplayOperation: The previous display owner exited before releasing the operation.");
                return new DisplayOperation(mutex);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is WaitHandleCannotBeOpenedException || ex is IOException)
            {
                SharedLogger.logger.Warn(ex, "ProfileRepository/TryBeginDisplayOperation: Could not reserve the display operation.");
            }
            mutex?.Dispose();
            return null;
        }

        public const string DisplayAdapterUnavailableMessage = "The saved layout could not be matched to the currently connected display adapters and monitors.";

        public const string WallpaperUnavailableMessage = "The display layout is in place, but DisplayMagician could not apply the requested wallpaper.";

        public static bool IsLayoutApplied(ApplyProfileResult result) =>
            result == ApplyProfileResult.Successful || result == ApplyProfileResult.WallpaperUnavailable || IsVendorVerificationIncomplete(result);

        public static bool IsVendorVerificationIncomplete(ApplyProfileResult result) =>
            result == ApplyProfileResult.VendorVerificationIncomplete || result == ApplyProfileResult.VendorVerificationIncompleteAndWallpaperUnavailable;

        public static string GetApplyWarning(ApplyProfileResult result)
        {
            const string vendorWarning = "The Windows display layout is in place, but DisplayMagician could not verify all requested graphics driver settings.";
            return result switch
            {
                ApplyProfileResult.VendorVerificationIncomplete => vendorWarning,
                ApplyProfileResult.VendorVerificationIncompleteAndWallpaperUnavailable => vendorWarning + " The requested wallpaper could not be applied.",
                ApplyProfileResult.WallpaperUnavailable => WallpaperUnavailableMessage,
                _ => null
            };
        }

        public static ApplyProfileResult ApplyProfile(ProfileItem profile) => ApplyProfile(profile, CancellationToken.None);


        public static ApplyProfileResult ApplyProfile(ProfileItem profile, CancellationToken cancellationToken)
            => ApplyProfile(profile, cancellationToken, DefaultDisplayProfileStepDelayMs);

        public static ApplyProfileResult ApplyProfile(ProfileItem profile, CancellationToken cancellationToken, int delayInMs)
        {
            using DisplayOperation operation = TryBeginDisplayOperation();
            if (operation == null)
                return ApplyProfileResult.Busy;
            return operation.ApplyRequestedProfile(profile, cancellationToken, true, delayInMs);
        }

        private static (ProfileItem Profile, bool Captured) CaptureCurrentProfile(bool captureWallpaper, bool allowVendorFallback)
        {
            ProfileItem current = new ProfileItem();
            return (current, current.CaptureCurrentDisplayConfiguration(captureWallpaper, allowVendorFallback));
        }

        private static ApplyProfileResult ApplyRequestedProfileCore(ProfileItem profile,
            CancellationToken cancellationToken, bool applyWallpaper, int delayInMs, bool captureRollback, bool requireWallpaperRollback,
            Func<bool, bool, (ProfileItem Profile, bool Captured)> captureCurrent,
            Func<ProfileItem, CancellationToken, bool, bool, int, ApplyProfileResult> apply,
            out ProfileItem rollbackProfile, out bool rollbackCaptureFailed, out bool applicationStarted)
        {
            rollbackProfile = null;
            rollbackCaptureFailed = false;
            applicationStarted = false;
            if (delayInMs < 0 || delayInMs > MaxDisplayProfileStepDelayMs)
            {
                SharedLogger.logger.Error($"ProfileRepository/ApplyRequestedProfileCore: Invalid display profile step delay {delayInMs} ms.");
                return ApplyProfileResult.Error;
            }
            if (profile == null)
            {
                SharedLogger.logger.Error("ProfileRepository/ApplyRequestedProfileCore: The requested display profile is null.");
                return ApplyProfileResult.Error;
            }
            if (!profile.HasUsableSavedConfiguration(out string configurationError))
            {
                SharedLogger.logger.Warn($"ProfileRepository/ApplyRequestedProfileCore: Cannot apply profile '{profile.Name}' ({profile.UUID}): {configurationError}");
                return ApplyProfileResult.Error;
            }

            if (cancellationToken.IsCancellationRequested)
                return ApplyProfileResult.Cancelled;

            bool captureWallpaper = profile.WallpaperConfiguration?.WallpaperMode == Wallpaper.Mode.Apply;
            Stopwatch captureTimer = Stopwatch.StartNew();
            (ProfileItem current, bool captured) = captureCurrent(captureWallpaper, !captureRollback);
            captured = captured && current != null && current.HasUsableSavedConfiguration(out _);
            SharedLogger.logger.Debug($"ProfileRepository/ApplyRequestedProfileCore: Initial capture for '{profile.Name}' took {captureTimer.ElapsedMilliseconds} ms (success={captured}).");
            if (!captured)
            {
                if (captureRollback)
                {
                    rollbackCaptureFailed = true;
                    SharedLogger.logger.Warn($"ProfileRepository/ApplyRequestedProfileCore: Could not capture a rollback configuration before applying '{profile.Name}'.");
                    return ApplyProfileResult.Error;
                }
                SharedLogger.logger.Warn($"ProfileRepository/ApplyRequestedProfileCore: Could not capture the current display configuration before applying '{profile.Name}'; continuing with the requested profile.");
            }
            else if (captureRollback)
            {
                if (captureWallpaper && current.WallpaperConfiguration?.WallpaperSettings == null)
                {
                    rollbackProfile = current.WithWallpaper(new WallpaperConfig { WallpaperMode = Wallpaper.Mode.DoNothing });
                    if (requireWallpaperRollback)
                        applyWallpaper = false;
                }
                else
                {
                    rollbackProfile = current;
                }
            }
            bool unverified = false;
            bool changeLayout = !captured || !profile.MatchesCurrentLayout(current, out unverified);
            bool changeWallpaper = !captured || !Wallpaper.Matches(profile.WallpaperConfiguration, current.WallpaperConfiguration);
            if (cancellationToken.IsCancellationRequested)
                return ApplyProfileResult.Cancelled;
            if (!changeLayout && !changeWallpaper)
            {
                SharedLogger.logger.Info($"ProfileRepository/ApplyRequestedProfileCore: Profile '{profile.Name}' is already active.");
                return unverified ? ApplyProfileResult.VendorVerificationIncomplete : ApplyProfileResult.Successful;
            }

            applicationStarted = true;
            ApplyProfileResult result = apply(profile, cancellationToken, changeLayout, applyWallpaper, delayInMs);
            if (!changeLayout && unverified && result == ApplyProfileResult.Successful)
                return ApplyProfileResult.VendorVerificationIncomplete;
            return result;
        }

        private static ApplyProfileResult ApplyProfileCore(ProfileItem profile, CancellationToken cancellationToken, bool applyLayout, bool applyWallpaper, int delayInMs)
        {
            if (delayInMs < 0 || delayInMs > MaxDisplayProfileStepDelayMs)
            {
                SharedLogger.logger.Error($"ProfileRepository/ApplyProfileCore: Invalid display profile step delay {delayInMs} ms.");
                return ApplyProfileResult.Error;
            }
            if (profile == null)
            {
                SharedLogger.logger.Error("ProfileRepository/ApplyProfileCore: The requested display profile is null.");
                return ApplyProfileResult.Error;
            }
            if (!profile.HasUsableSavedConfiguration(out string configurationError))
            {
                SharedLogger.logger.Warn($"ProfileRepository/ApplyProfileCore: Cannot apply profile '{profile.Name}' ({profile.UUID}): {configurationError}");
                return ApplyProfileResult.Error;
            }

            bool usedAdapterFallback = false;
            if (applyLayout && !cancellationToken.IsCancellationRequested)
            {
                Stopwatch preparationTimer = Stopwatch.StartNew();
                try
                {
                    if (!WinLibrary.GetLibrary().TryPrepareDisplayConfig(profile.WindowsDisplayConfig, out WINDOWS_DISPLAY_CONFIG prepared,
                        out Dictionary<ulong, ulong> adapterMap, out usedAdapterFallback))
                    {
                        SharedLogger.logger.Warn($"ProfileRepository/ApplyProfileCore: Could not match or validate the adapters for {profile.Name}.");
                        return ApplyProfileResult.AdapterUnavailable;
                    }
                    profile = profile.WithDisplayConfiguration(prepared, adapterMap);
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Warn(ex, $"ProfileRepository/ApplyProfileCore: Could not prepare the display adapters for {profile.Name}.");
                    return ApplyProfileResult.AdapterUnavailable;
                }
                finally
                {
                    SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Adapter preparation for '{profile.Name}' took {preparationTimer.ElapsedMilliseconds} ms (fallback={usedAdapterFallback}).");
                }
            }

            Stopwatch timer = Stopwatch.StartNew();
            _userChangingProfiles = true;
            try
            {
                bool vendorVerified = true;
                if (applyLayout)
                {
                    bool applied = false;
                    int attemptCount = Math.Max(1, profile.ApplyProfileCount);
                    for (int attempt = attemptCount; attempt > 0; attempt--)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int attemptNumber = attemptCount - attempt + 1;
                        SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Starting application {attemptNumber}/{attemptCount} for '{profile.Name}' (stepDelay={delayInMs} ms).");
                        Stopwatch attemptTimer = Stopwatch.StartNew();
                        applied = profile.SetActive(delayInMs: delayInMs);
                        SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Application {attemptNumber}/{attemptCount} for '{profile.Name}' took {attemptTimer.ElapsedMilliseconds} ms (success={applied}).");
                        if (attempt > 1 && profile.ApplyProfileDelay > 0 && profile.ApplyProfileDelay <= 1000)
                        {
                            Stopwatch delayTimer = Stopwatch.StartNew();
                            bool cancelled = cancellationToken.WaitHandle.WaitOne(profile.ApplyProfileDelay * 1000);
                            SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Delay after application {attemptNumber}/{attemptCount} for '{profile.Name}' took {delayTimer.ElapsedMilliseconds} ms (configured={profile.ApplyProfileDelay} seconds, cancelled={cancelled}).");
                            if (cancelled)
                                cancellationToken.ThrowIfCancellationRequested();
                        }
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    if (!applied)
                        return ApplyProfileResult.Error;

                    bool verified = false;
                    string verificationError = "The active display configuration could not be captured.";
                    Stopwatch verificationTimer = Stopwatch.StartNew();
                    for (int check = 0; check < 3 && !(verified && vendorVerified); check++)
                    {
                        if (check > 0 && cancellationToken.WaitHandle.WaitOne(250))
                            cancellationToken.ThrowIfCancellationRequested();
                        Stopwatch checkTimer = Stopwatch.StartNew();
                        ProfileItem actual = new ProfileItem();
                        if (!actual.CaptureCurrentDisplayConfiguration(captureWallpaper: false, allowVendorFallback: true))
                        {
                            verified = false;
                            SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Verification check {check + 1} for '{profile.Name}' took {checkTimer.ElapsedMilliseconds} ms (capture failed).");
                            continue;
                        }

                        DriverSettingsComparison settings = profile.CompareDriverSettings(actual, out ProfileItem expected, out ProfileItem observed);
                        if (usedAdapterFallback)
                        {
                            verified = expected.MatchesRemappedLayout(observed, out vendorVerified, out string currentValidationError);
                            vendorVerified &= !settings.Unverified;
                            if (!verified)
                                verificationError = currentValidationError;
                        }
                        else
                        {
                            verified = expected.MatchesAppliedLayout(observed, out string currentValidationError);
                            vendorVerified = !settings.Unverified;
                            if (!verified)
                                verificationError = currentValidationError;
                        }
                        SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Verification check {check + 1} for '{profile.Name}' took {checkTimer.ElapsedMilliseconds} ms (layout={verified}, vendor={vendorVerified}).");
                    }
                    SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Final verification for '{profile.Name}' took {verificationTimer.ElapsedMilliseconds} ms (layout={verified}, vendor={vendorVerified}).");
                    if (!verified)
                    {
                        SharedLogger.logger.Error($"ProfileRepository/ApplyProfileCore: The active display layout could not be verified for '{profile.Name}': {verificationError}");
                        return ApplyProfileResult.Error;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    if (profile.ForceExplorerRestart)
                    {
                        Stopwatch explorerTimer = Stopwatch.StartNew();
                        bool explorerRestarted = WinLibrary.GetLibrary().ForceRestartExplorer();
                        SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Explorer restart for '{profile.Name}' took {explorerTimer.ElapsedMilliseconds} ms (success={explorerRestarted}).");
                        if (!explorerRestarted)
                            SharedLogger.logger.Warn($"ProfileRepository/ApplyProfileCore: Could not restart Windows Explorer after applying {profile.Name}.");
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                Stopwatch wallpaperTimer = Stopwatch.StartNew();
                bool wallpaperApplied = profile.WallpaperConfiguration?.WallpaperMode != Wallpaper.Mode.Apply
                    || (applyWallpaper && (Wallpaper.Matches(profile.WallpaperConfiguration, Wallpaper.CaptureCurrentWallpaperConfig())
                        || Wallpaper.Apply(profile.WallpaperConfiguration)));
                SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Wallpaper handling for '{profile.Name}' took {wallpaperTimer.ElapsedMilliseconds} ms (success={wallpaperApplied}).");
                if (!wallpaperApplied)
                    SharedLogger.logger.Warn($"ProfileRepository/ApplyProfileCore: The requested wallpaper for {profile.Name} could not be applied.");

                cancellationToken.ThrowIfCancellationRequested();
                Stopwatch updateTimer = Stopwatch.StartNew();
                UpdateActiveProfile();
                SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Active profile refresh after applying '{profile.Name}' took {updateTimer.ElapsedMilliseconds} ms.");
                if (!vendorVerified)
                {
                    SharedLogger.logger.Warn($"ProfileRepository/ApplyProfileCore: Some graphics driver settings could not be verified for {profile.Name} after remapping its display adapters.");
                    return wallpaperApplied ? ApplyProfileResult.VendorVerificationIncomplete : ApplyProfileResult.VendorVerificationIncompleteAndWallpaperUnavailable;
                }
                SharedLogger.logger.Info($"ProfileRepository/ApplyProfileCore: Completed applying profile '{profile.Name}' (layoutChanged={applyLayout}, wallpaperApplied={wallpaperApplied}).");
                return wallpaperApplied ? ApplyProfileResult.Successful : ApplyProfileResult.WallpaperUnavailable;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return ApplyProfileResult.Cancelled;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileRepository/ApplyProfileCore: Failed to apply {profile.Name}.");
                return ApplyProfileResult.Error;
            }
            finally
            {
                _userChangingProfiles = false;
                // Even a cancelled or unverified apply can have changed the desktop. 
                if (applyLayout)
                {
                    try
                    {
                        DisplayLayoutChangeCompleted?.Invoke(null, EventArgs.Empty);
                    }
                    catch (Exception ex)
                    {
                        SharedLogger.logger.Warn(ex, $"ProfileRepository/ApplyProfileCore: Could not notify listeners after changing the layout for '{profile.Name}'.");
                    }
                }
                SharedLogger.logger.Debug($"ProfileRepository/ApplyProfileCore: Attempt for {profile.Name} took {timer.Elapsed}.");
            }
        }

        #endregion

    }


    [global::System.Serializable]
    public class ProfileRepositoryException : Exception
    {
        public ProfileRepositoryException() { }
        public ProfileRepositoryException(string message) : base(message) { }
        public ProfileRepositoryException(string message, Exception inner) : base(message, inner) { }
    }


    public class ApplyTopologyException : Exception
    {
        public ApplyTopologyException()
        { }

        public ApplyTopologyException(string message) : base(message)
        { }

        public ApplyTopologyException(string message, Exception innerException) : base(message, innerException)
        { }
    }
}

