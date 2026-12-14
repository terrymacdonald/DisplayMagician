using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using IconLib;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Text.RegularExpressions;
using DisplayMagicianShared.AMD;
using DisplayMagicianShared.Intel;
using DisplayMagicianShared.NVIDIA;
using DisplayMagicianShared.Windows;
using System.Runtime.Serialization;
using Newtonsoft.Json.Linq;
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
        WallpaperUnavailable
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

    public static class ProfileRepository
    {
        #region Class Variables
        // Common items to the class
        private static List<ProfileItem> _allProfiles = new List<ProfileItem>();
        private static bool _profilesLoaded = false;
        private static bool _profilesLoadFailed;
        private static ProfileItem _currentProfile;
        private static List<string> _connectedDisplayIdentifiers = new List<string>();

        private static volatile bool _userChangingProfiles = false;

        // Other constants that are useful
        public static string AppDataPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayMagician");
        public static string AppIconPath = System.IO.Path.Combine(AppDataPath, $"Icons");
        public static string AppDisplayMagicianIconFilename = System.IO.Path.Combine(AppIconPath, @"DisplayMagician.ico");
        private static readonly string AppProfileStoragePath = System.IO.Path.Combine(AppDataPath, $"Profiles");
        private static string _profileFileVersion = "4";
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
        public static bool InitialiseRepository() => InitialiseRepository(interactiveRecovery: true);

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


        public static bool AddProfile(ProfileItem profile)
        {
            if (!(profile is ProfileItem) || !InitialiseRepository() || !profile.PreSave())
                return false;

            SharedLogger.logger.Debug($"ProfileRepository/AddProfile: Adding profile {profile.Name} to our profile repository");

            // Doublecheck if it already exists
            // Because then we just update the one that already exists
            if (!ContainsProfile(profile))
            {
                // Add the Profile to the list of Profiles
                _allProfiles.Add(profile);

                // Generate the Profile Icon ready to be used
                SaveProfileIconToCache(profile);

                // Save the Profiles JSON as it's different
                if (!SaveProfiles())
                {
                    _allProfiles.RemoveAll(saved => ReferenceEquals(saved, profile));
                    return false;
                }
            }

            // Refresh the profiles to see whats valid
            RefreshDisplayDetectionState();


            //Doublecheck it's been added
            if (ContainsProfile(profile))
            {
                return true;
            }
            else
                return false;

        }


        public static bool ReplaceProfile(ProfileItem existing, ProfileItem replacement)
        {
            if (existing == null || replacement == null || !InitialiseRepository() || !replacement.PreSave())
                return false;

            int index = _allProfiles.FindIndex(profile => string.Equals(profile.UUID, existing.UUID, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return false;

            ProfileItem original = _allProfiles[index];
            replacement.UUID = original.UUID;
            replacement.ApplyProfileCount = original.ApplyProfileCount;
            replacement.ApplyProfileDelay = original.ApplyProfileDelay;
            replacement.ForceExplorerRestart = original.ForceExplorerRestart;
            if (replacement.WallpaperConfiguration.WallpaperSettings == null)
                replacement.WallpaperConfiguration = Wallpaper.Copy(original.WallpaperConfiguration);
            replacement.WallpaperConfiguration.WallpaperMode = original.WallpaperConfiguration.WallpaperMode;
            replacement.SavedProfileIconCacheFilename = Path.Combine(AppProfileStoragePath, $"profile-{original.UUID}.ico");
            _allProfiles[index] = replacement;
            if (!SaveProfiles())
            {
                _allProfiles.RemoveAll(profile => ReferenceEquals(profile, replacement));
                _allProfiles.Add(original);
                _allProfiles.Sort();
                return false;
            }

            try
            {
                SaveProfileIconToCache(replacement);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                SharedLogger.logger.Warn(ex, $"ProfileRepository/ReplaceProfile: The profile {replacement.Name} was saved, but its icon could not be refreshed.");
            }
            RefreshDisplayDetectionState();
            UpdateActiveProfile();
            return true;
        }

        public static bool RemoveProfile(ProfileItem profile)
        {
            if (!InitialiseRepository())
                return false;
            if (!(profile is ProfileItem))
                return false;

            SharedLogger.logger.Debug($"ProfileRepository/RemoveProfile: Removing profile {profile.Name} if it exists in our profile repository");

            // Remove the Profile Icons from the Cache
            List<ProfileItem> ProfilesToRemove = _allProfiles.FindAll(item => item.UUID.Equals(profile.UUID));
            if (ProfilesToRemove.Count != 1)
                return false;
            _allProfiles.RemoveAll(item => item.UUID.Equals(profile.UUID));
            if (!SaveProfiles())
            {
                _allProfiles.AddRange(ProfilesToRemove);
                _allProfiles.Sort();
                return false;
            }

            foreach (ProfileItem ProfileToRemove in ProfilesToRemove)
            {
                // Attempt to delete the icon

                try
                {
                    if (File.Exists(ProfileToRemove.SavedProfileIconCacheFilename))
                    {
                        File.Delete(ProfileToRemove.SavedProfileIconCacheFilename);
                    }

                }
                catch (UnauthorizedAccessException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician doesn't have permissions to delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename}.");
                }
                catch (ArgumentException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} due to an invalid argument.");
                }
                catch (PathTooLongException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} as the path is too long.");
                }
                catch (DirectoryNotFoundException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} as the parent folder isn't there.");
                }



            }

            RefreshDisplayDetectionState();
            UpdateActiveProfile();
            return true;
        }


        public static bool RemoveProfile(string profileName)
        {
            if (!InitialiseRepository())
                return false;

            if (String.IsNullOrWhiteSpace(profileName))
                return false;

            SharedLogger.logger.Debug($"ProfileRepository/RemoveProfile2: Removing profile {profileName} if it exists in our profile repository");

            // Remove the Profile Icons from the Cache
            List<ProfileItem> ProfilesToRemove = _allProfiles.FindAll(item => item.Name.Equals(profileName));
            if (ProfilesToRemove.Count != 1)
                return false;
            _allProfiles.RemoveAll(item => item.Name.Equals(profileName));
            if (!SaveProfiles())
            {
                _allProfiles.AddRange(ProfilesToRemove);
                _allProfiles.Sort();
                return false;
            }

            foreach (ProfileItem ProfileToRemove in ProfilesToRemove)
            {
                // Attempt to delete the icon

                try
                {
                    if (File.Exists(ProfileToRemove.SavedProfileIconCacheFilename))
                    {
                        File.Delete(ProfileToRemove.SavedProfileIconCacheFilename);
                    }

                }
                catch (UnauthorizedAccessException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician doesn't have permissions to delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename}.");
                }
                catch (ArgumentException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} due to an invalid argument.");
                }
                catch (PathTooLongException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} as the path is too long.");
                }
                catch (DirectoryNotFoundException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} as the parent folder isn't there.");
                }



            }

            RefreshDisplayDetectionState();
            UpdateActiveProfile();
            return true;

        }

        public static bool RemoveProfile(uint profileId)
        {
            if (!InitialiseRepository())
                return false;
            if (profileId == 0)
                return false;

            SharedLogger.logger.Debug($"ProfileRepository/RemoveProfile3: Removing profile wih profileId {profileId} if it exists in our profile repository");

            string profileIdStr = profileId.ToString();

            // Remove the Profile Icons from the Cache
            List<ProfileItem> ProfilesToRemove = _allProfiles.FindAll(item => item.UUID.Equals(profileIdStr));
            if (ProfilesToRemove.Count != 1)
                return false;
            _allProfiles.RemoveAll(item => item.UUID.Equals(profileIdStr));
            if (!SaveProfiles())
            {
                _allProfiles.AddRange(ProfilesToRemove);
                _allProfiles.Sort();
                return false;
            }

            foreach (ProfileItem ProfileToRemove in ProfilesToRemove)
            {
                // Attempt to delete the icon

                try
                {
                    if (File.Exists(ProfileToRemove.SavedProfileIconCacheFilename))
                    {
                        File.Delete(ProfileToRemove.SavedProfileIconCacheFilename);
                    }

                }
                catch (UnauthorizedAccessException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician doesn't have permissions to delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename}.");
                }
                catch (ArgumentException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} due to an invalid argument.");
                }
                catch (PathTooLongException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} as the path is too long.");
                }
                catch (DirectoryNotFoundException ex)
                {
                    SharedLogger.logger.Error(ex, $"ProfileRepository/RemoveProfile: DisplayMagician can't delete the cached Profile Icon {ProfileToRemove.SavedProfileIconCacheFilename} as the parent folder isn't there.");
                }



            }

            RefreshDisplayDetectionState();
            UpdateActiveProfile();
            return true;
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
                    if (testProfile.UUID.Equals(ProfileNameOrId))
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
                if (testProfile.Equals(_currentProfile))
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
            if (!(profile is ProfileItem))
            {
                SharedLogger.logger.Error($"ProfileRepository/RenameProfile: Profile to rename was empty or only whitespace");
                return false;
            }


            SharedLogger.logger.Debug($"ProfileRepository/RenameProfile: Attempting to rename profile {profile.Name} to {renamedName}");

            if (!IsValidFilename(renamedName))
            {
                SharedLogger.logger.Error($"ProfileRepository/RenameProfile: The name the user wanted to renamed to profile to is not a valid filename");
                return false;
            }

            string oldProfileName = profile.Name;
            profile.Name = GetValidFilename(renamedName);

            RefreshDisplayDetectionState();

            // If it's been added to the list of AllProfiles
            // then we also need to reproduce the Icons
            if (ContainsProfile(profile))
            {
                // Save the Profiles JSON as it's different now
                if (!SaveProfiles())
                {
                    profile.Name = oldProfileName;
                    _allProfiles.Sort();
                    return false;
                }
                SharedLogger.logger.Debug($"ProfileRepository/RenameProfile: The profile was successfully renamed from {oldProfileName} to {renamedName}");
                return true;
            }
            else
            {
                profile.Name = oldProfileName;
                SharedLogger.logger.Debug($"ProfileRepository/RenameProfile: The profile was not renamed from {oldProfileName} to {renamedName}");
                return false;
            }
        }

        public static void UpdateActiveProfile() => TryUpdateActiveProfile();

        private static bool TryUpdateActiveProfile()
        {
            ProfileItem profile = new ProfileItem();
            if (!profile.CreateProfileFromCurrentDisplaySettings(captureWallpaper: false))
            {
                _currentProfile ??= profile;
                return false;
            }

            if (_profilesLoaded)
            {
                ProfileItem saved = AllProfiles.FirstOrDefault(loaded => loaded.Equals(profile));
                if (saved != null)
                {
                    _currentProfile = saved;
                    SharedLogger.logger.Debug($"ProfileRepository/UpdateActiveProfile: The profile '{saved.Name}' is currently active.");
                    return true;
                }
            }

            _currentProfile = profile;
            return true;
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

            if (profile.Equals(_currentProfile))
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
            return TryUpdateActiveProfile() && IsActiveProfile(profile)
                && (profile.WallpaperConfiguration?.WallpaperMode != Wallpaper.Mode.Apply
                    || Wallpaper.Matches(profile.WallpaperConfiguration, Wallpaper.CaptureCurrentWallpaperConfig()));
        }


        private static bool LoadProfiles(bool interactiveRecovery = true)
        {
            SharedLogger.logger.Debug($"ProfileRepository/LoadProfiles: Loading profiles from {_profileStorageJsonFullFileName} into the Profile Repository");

            _profilesLoaded = false;

            // Figure out if we need to upgrade the shortcuts file
            if (!File.Exists(_profileStorageJsonFullFileName) && !File.Exists(_profileStorageJsonFullFileName + ".bak")
                && Utils.OldFileVersionsExist(AppProfileStoragePath, "DisplayProfiles_*.json"))
            {
                SharedLogger.logger.Debug($"ProfileRepository/LoadProfiles: Upgrading the older profiles file to the latest version.");
                if (!Utils.UpgradeOldFileVersions(AppProfileStoragePath, "DisplayProfiles_*.json", _profileStorageJsonFileName))
                {
                    SharedLogger.logger.Error($"ProfileRepository/LoadProfiles: Error upgrading the older profiles file to the latest version.");
                }
                else
                {
                    SharedLogger.logger.Trace($"ProfileRepository/LoadProfiles: Upgraded the older profiles file to the latest version.");
                }
            }
            else
            {
                SharedLogger.logger.Debug($"ProfileRepository/LoadProfiles: No need to upgrade the older profiles file to the latest version.");
            }


            try
            {
                List<ProfileItem> profiles = AtomicFile.ReadWithBackup(_profileStorageJsonFullFileName, Encoding.Unicode, ReadProfiles,
                    backup => interactiveRecovery && MessageBox.Show(Form.ActiveForm, $"The Display Profiles file could not be loaded. Restore the validated backup at\n\n{backup}?",
                        "Display Profiles Recovery", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes);
                if (profiles != null)
                {
                    foreach (ProfileItem profile in profiles)
                        DisplayConfigurationNormalizer.Normalize(profile);
                }
                _allProfiles = profiles ?? new List<ProfileItem>();
                _allProfiles.Sort();
                _profilesLoadFailed = false;
                return true;
            }
            catch (Exception ex)
            {
                _profilesLoadFailed = true;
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
                _profilesLoaded = true;
                RefreshDisplayDetectionState();
            }
        }

        private static List<ProfileItem> ReadProfiles(string json)
        {
            JsonSerializerSettings settings = new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Populate,
                TypeNameHandling = TypeNameHandling.Auto,
                SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                ObjectCreationHandling = ObjectCreationHandling.Replace
            };
            List<ProfileItem> profiles = json.TrimStart().StartsWith("[", StringComparison.Ordinal)
                ? JsonConvert.DeserializeObject<List<ProfileItem>>(json, settings)
                : JsonConvert.DeserializeObject<ProfileFile>(json, settings).Profiles;
            if (profiles == null || profiles.Any(profile => profile == null))
                throw new InvalidDataException("The Display Profiles file did not contain a valid profile collection.");
            return profiles;
        }

        public static bool CopyCurrentLayoutToProfile(ProfileItem profile)
        {

            SharedLogger.logger.Debug($"ProfileRepository/CopyCurrentLayoutToProfile: Updating the profile {profile.Name} with the layout that is currently active (in use now).");

            // Actually do the updating of the display settings
            ProfileItem updated = new ProfileItem();
            profile.CopyTo(updated);
            if (!updated.CreateProfileFromCurrentDisplaySettings() || !updated.HasUsableSavedConfiguration(out _))
                return false;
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

        public static bool SaveProfiles()
        {
            if ((!_profilesLoaded && !LoadProfiles()) || _profilesLoadFailed)
                return false;

            try
            {
                _allProfiles.Sort();
                List<ProfileItem> previous = null;
                if (File.Exists(_profileStorageJsonFullFileName))
                {
                    try
                    {
                        previous = ReadProfiles(File.ReadAllText(_profileStorageJsonFullFileName, Encoding.Unicode));
                    }
                    catch (Exception ex) when (ex is JsonException || ex is InvalidDataException)
                    {
                        SharedLogger.logger.Warn(ex, $"ProfileRepository/SaveProfiles: Could not compare the wallpaper settings in {_profileStorageJsonFullFileName}.");
                    }
                }
                List<ProfileItem> staged = new List<ProfileItem>(_allProfiles.Count);
                foreach (ProfileItem profile in _allProfiles)
                {
                    WallpaperConfig wallpaper = Wallpaper.Copy(profile.WallpaperConfiguration);
                    if (wallpaper?.WallpaperMode == Wallpaper.Mode.Apply && !(previous?.Any(saved =>
                        string.Equals(saved.UUID, profile.UUID, StringComparison.OrdinalIgnoreCase) && saved.WallpaperConfiguration == wallpaper) ?? false))
                    {
                        Wallpaper.SaveWallpaperFiles(wallpaper, ProfileItem.AppWallpaperPath, profile.UUID);
                    }
                    staged.Add(profile.WithWallpaper(wallpaper));
                }

                ProfileFile file = new ProfileFile
                {
                    ProfileFileVersion = _profileFileVersion,
                    LastUpdated = DateTime.Now,
                    Profiles = staged
                };
                JsonSerializerSettings settings = new JsonSerializerSettings
                {
                    NullValueHandling = NullValueHandling.Include,
                    DefaultValueHandling = DefaultValueHandling.Include,
                    TypeNameHandling = TypeNameHandling.Auto,
                    SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                    ObjectCreationHandling = ObjectCreationHandling.Replace
                };
                string json = JsonConvert.SerializeObject(file, Formatting.Indented, settings);
                AtomicFile.WriteAllText(_profileStorageJsonFullFileName, json, Encoding.Unicode, candidate => ReadProfiles(candidate));
                for (int i = 0; i < staged.Count; i++)
                    _allProfiles[i].WallpaperConfiguration = staged[i].WallpaperConfiguration;
                PruneWallpaperFiles(staged);
                return true;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileRepository/SaveProfiles: Could not save {_profileStorageJsonFullFileName}.");
                return false;
            }
        }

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
                foreach (string backup in Directory.EnumerateFiles(AppProfileStoragePath, _profileStorageJsonFileName + "*.bak"))
                    CollectReferences(ReadProfiles(File.ReadAllText(backup, Encoding.Unicode)));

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

        private static void SaveProfileIconToCache(ProfileItem profile)
        {
            // Work out the name of the Profile we'll save.
            profile.SavedProfileIconCacheFilename = System.IO.Path.Combine(AppProfileStoragePath, string.Concat(@"profile-", profile.UUID, @".ico"));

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


        public static List<string> GetCurrentDisplayIdentifiers()
        {
            List<string> currentDisplayIdentifiers = new List<string>();           

            try
            {
                // Now we need to figure out the tricky part of grabbing the display identifiers to be able to check whetehr this profile can be used
                // To do this, we need to handle NVIDIA Surround, or AMD Eyefinity, and ignore those screens. This is actually pretty hard to do!
                // Firstly take the NVIDIA display identifiers as we know they always list each attached screen (even in Surround mode)
                if (NVIDIALibrary.GetLibrary().IsInstalled)
                    currentDisplayIdentifiers.AddRange(NVIDIALibrary.GetLibrary().CurrentDisplayIdentifiers);

                // Next, we grab the AMD display identifiers as we know they also always list each attached screen (even in Eyefinity mode)
                if (AMDLibrary.GetLibrary().IsInstalled)
                    currentDisplayIdentifiers.AddRange(AMDLibrary.GetLibrary().CurrentDisplayIdentifiers);

                // Next, we grab the Intel display identifiers as we know they also always list each attached screen
                if (IntelLibrary.GetLibrary().IsInstalled)
                    currentDisplayIdentifiers.AddRange(IntelLibrary.GetLibrary().CurrentDisplayIdentifiers);

                // The tricky part is finding any other screens, ignoring any NVIDIA surround or AMD Eyefinity screens
                //NVIDIA_DISPLAY_CONFIG nvidiaDisplayConfig = NVIDIALibrary.GetLibrary().GetActiveConfig();
                //AMD_DISPLAY_CONFIG amdDisplayConfig = AMDLibrary.GetLibrary().GetActiveConfig();
                //INTEL_DISPLAY_CONFIG intelDisplayConfig = IntelLibrary.GetLibrary().GetActiveConfig();
                //WINDOWS_DISPLAY_CONFIG windowsDisplayConfig = WinLibrary.GetLibrary().GetActiveConfig();
                NVIDIA_DISPLAY_CONFIG nvidiaDisplayConfig = NVIDIALibrary.GetLibrary().ActiveDisplayConfig;
                AMD_DISPLAY_CONFIG amdDisplayConfig = AMDLibrary.GetLibrary().ActiveDisplayConfig;
                INTEL_DISPLAY_CONFIG intelDisplayConfig = IntelLibrary.GetLibrary().ActiveDisplayConfig;
                WINDOWS_DISPLAY_CONFIG windowsDisplayConfig = WinLibrary.GetLibrary().ActiveDisplayConfig;
                //

                List<string> displayNamesToIgnore = new List<string>();
                // Find all the Windows Display Names that NVIDIA has already provided a display identifier for
                foreach (var i in nvidiaDisplayConfig.DisplayNames)
                {
                    displayNamesToIgnore.Add(i.Value);
                }
                // Find all the Windows Display Names that AMD has already provided a display identifier for
                foreach (var i in amdDisplayConfig.Displays)
                {
                    displayNamesToIgnore.Add(i.Value.Name);
                }
                // Find all the Windows Display Names that Intel has already provided a display identifier for
                // TODO - Fix this as I'm not sure this is correct!
                foreach (var i in intelDisplayConfig.Displays) 
                {
                    displayNamesToIgnore.Add(i.Value.Name);
                }

                // Find the Windows DevicePaths to ignore, based on the DisplayNames we want to ignore
                List<string> devicePathsToIgnore = new List<string>();
                foreach (var displayName in windowsDisplayConfig.DisplaySources)
                {
                    // If we should ignore this path, then we need to add the device Path to the devicePaths to ignore
                    if (displayNamesToIgnore.Contains(displayName.Key))
                    {
                        foreach (var item in displayName.Value)
                        {
                            devicePathsToIgnore.Add(item.DevicePath);
                        }
                        continue;
                    }
                }


                foreach (string displayId in windowsDisplayConfig.DisplayIdentifiers)
                {
                    // Skip any display identifiers with 'NV Surround' display name as that is a display that is a surround display (a cominbation of other displays acting as one big one)
                    // so we want to ignore that one.
                    if (displayId.Contains("NV Surround"))
                    {
                        SharedLogger.logger.Trace($"ProfileRepository/GetCurrentDisplayIdentifiers: Skipping display id {displayId} as it contains NV Surround, so is not needed");
                        continue;
                    }
                    // Skip any display identifiers with 'AMD' or 'Eyefinity' display name as that is a display that is an Eyefinity display (a cominbation of other displays acting as one big one)
                    // so we want to ignore that one.
                    if (displayId.Contains("AMD") || displayId.Contains("Eyefinity"))
                    {
                        SharedLogger.logger.Trace($"ProfileRepository/GetCurrentDisplayIdentifiers: Skipping display id {displayId} as it contains either AMD or Eyefinity, so is not needed");
                        continue;
                    }

                    // Skip any display identifiers already listed in the NVIDIA, AMD or other video library list
                    bool oneToIgnore = false;
                    foreach (string devicePathToIgnore in devicePathsToIgnore)
                    {
                        if (displayId.Contains(devicePathToIgnore))
                        {
                            SharedLogger.logger.Trace($"ProfileRepository/GetCurrentDisplayIdentifiers: Skipping display id {displayId} as it is a display already handled by other video libraries, so is not needed");
                            oneToIgnore = true;
                            break;
                        }
                    }
                    if (oneToIgnore)
                        continue;

                    currentDisplayIdentifiers.Add(displayId);
                }

                currentDisplayIdentifiers.Sort();

            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"ProfileRepository/GetCurrentDisplayIdentifiers: Exception within GetCurrentDisplayIdentifiers function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
            }
            
            return currentDisplayIdentifiers;

        }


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
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return ApplyProfileCore(profile, cancellationToken, applyLayout, applyWallpaper);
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
            result == ApplyProfileResult.Successful || result == ApplyProfileResult.WallpaperUnavailable;

        public static ApplyProfileResult ApplyProfile(ProfileItem profile) => ApplyProfile(profile, CancellationToken.None);


        public static ApplyProfileResult ApplyProfile(ProfileItem profile, CancellationToken cancellationToken)
        {
            using DisplayOperation operation = TryBeginDisplayOperation();
            if (operation == null)
                return ApplyProfileResult.Busy;
            if (profile == null || !profile.HasUsableSavedConfiguration(out _))
                return ApplyProfileResult.Error;

            bool captureWallpaper = profile.WallpaperConfiguration?.WallpaperMode == Wallpaper.Mode.Apply;
            ProfileItem original = new ProfileItem();
            if (!original.CreateProfileFromCurrentDisplaySettings(captureWallpaper)
                || !original.HasUsableSavedConfiguration(out _))
            {
                SharedLogger.logger.Warn($"ProfileRepository/ApplyProfile: Could not capture the starting state for {profile.Name}.");
                return ApplyProfileResult.Error;
            }

            if (captureWallpaper && original.WallpaperConfiguration?.WallpaperSettings == null)
                original.WallpaperConfiguration = new WallpaperConfig { WallpaperMode = Wallpaper.Mode.DoNothing };

            bool changeLayout = !profile.Equals(original);
            bool changeWallpaper = !Wallpaper.Matches(profile.WallpaperConfiguration, original.WallpaperConfiguration);
            if (!changeLayout && !changeWallpaper)
                return ApplyProfileResult.Successful;
            if (cancellationToken.IsCancellationRequested)
                return ApplyProfileResult.Cancelled;

            ApplyProfileResult result = operation.Apply(profile, cancellationToken, changeLayout);
            if (IsLayoutApplied(result) || result == ApplyProfileResult.AdapterUnavailable)
                return result;

            SharedLogger.logger.Warn($"ProfileRepository/ApplyProfile: Restoring the starting configuration after applying {profile.Name} returned {result}.");
            return IsLayoutApplied(operation.Apply(original, CancellationToken.None, changeLayout))
                ? result
                : ApplyProfileResult.RestoreFailed;
        }

        private static ApplyProfileResult ApplyProfileCore(ProfileItem profile, CancellationToken cancellationToken, bool applyLayout, bool applyWallpaper)
        {
            if (profile == null || !profile.HasUsableSavedConfiguration(out _))
                return ApplyProfileResult.Error;

            bool usedAdapterFallback = false;
            if (applyLayout && !cancellationToken.IsCancellationRequested)
            {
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
            }

            Stopwatch timer = Stopwatch.StartNew();
            _userChangingProfiles = true;
            try
            {
                if (applyLayout)
                {
                    bool applied = false;
                    for (int attempt = Math.Max(1, profile.ApplyProfileCount); attempt > 0; attempt--)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        applied = profile.SetActive();
                        if (attempt > 1 && profile.ApplyProfileDelay > 0 && profile.ApplyProfileDelay <= 1000
                            && cancellationToken.WaitHandle.WaitOne(profile.ApplyProfileDelay * 1000))
                            cancellationToken.ThrowIfCancellationRequested();
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    if (!applied)
                        return ApplyProfileResult.Error;

                    bool verified = false;
                    for (int check = 0; check < 3 && !verified; check++)
                    {
                        if (check > 0 && cancellationToken.WaitHandle.WaitOne(250))
                            cancellationToken.ThrowIfCancellationRequested();
                        ProfileItem actual = new ProfileItem();
                        verified = actual.CreateProfileFromCurrentDisplaySettings(captureWallpaper: false)
                            && (usedAdapterFallback
                                ? profile.WindowsDisplayConfig.MatchesRemappedLayout(actual.WindowsDisplayConfig)
                                : profile.Equals(actual));
                    }
                    if (!verified)
                    {
                        SharedLogger.logger.Warn($"ProfileRepository/ApplyProfileCore: The active display layout could not be verified for {profile.Name}.");
                        return ApplyProfileResult.Error;
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                bool wallpaperApplied = profile.WallpaperConfiguration?.WallpaperMode != Wallpaper.Mode.Apply
                    || (applyWallpaper && (Wallpaper.Matches(profile.WallpaperConfiguration, Wallpaper.CaptureCurrentWallpaperConfig())
                        || Wallpaper.Apply(profile.WallpaperConfiguration)));
                if (!wallpaperApplied)
                    SharedLogger.logger.Warn($"ProfileRepository/ApplyProfileCore: The requested wallpaper for {profile.Name} could not be applied.");

                cancellationToken.ThrowIfCancellationRequested();
                UpdateActiveProfile();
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

