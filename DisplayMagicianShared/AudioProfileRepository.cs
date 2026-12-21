using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Runtime.Serialization;
using Newtonsoft.Json.Linq;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel;
using NLog;
using WindowsAudioWrapper;
using AudioProfile = WindowsAudioWrapper.Models.AudioProfile;

namespace DisplayMagicianShared
{
    
    public enum ApplyAudioProfileResult
    {
        Successful,
        Cancelled,
        Error
    }

    public enum AudioAccessStatus
    {
        Available,
        PromptRequired,
        Denied,
        Unknown
    }


    public struct AudioProfileFile
    {
        public string AudioProfileFileVersion;
        public DateTime LastUpdated;
        public List<AudioProfileItem> AudioProfiles;

        public override bool Equals(object obj) => obj is AudioProfileFile other && this.Equals(other);
        public bool Equals(AudioProfileFile other)
        => AudioProfileFileVersion.Equals(other.AudioProfileFileVersion) &&
           LastUpdated.Equals(other.LastUpdated) &&
           AudioProfiles.SequenceEqual(other.AudioProfiles);
        public override int GetHashCode()
        {
            return (AudioProfileFileVersion, LastUpdated, AudioProfiles).GetHashCode();
        }

        public static bool operator ==(AudioProfileFile lhs, AudioProfileFile rhs) => lhs.Equals(rhs);

        public static bool operator !=(AudioProfileFile lhs, AudioProfileFile rhs) => !(lhs == rhs);
    }

    public static class AudioProfileRepository
    {
        #region Class Variables
        // Common items to the class
        private static List<AudioProfileItem> _allAudioProfiles = new List<AudioProfileItem>();
        private static bool _audioProfilesLoaded = false;
        private static bool _audioProfilesLoadFailed;
        private static AudioProfileItem _currentAudioProfile;
        private static WindowsAudioController _audioController = new WindowsAudioController();
        private static AudioAccessStatus _audioAccessStatus = AudioAccessStatus.Unknown;


        private static volatile bool _userChangingAudioProfiles = false;

        // Other constants that are useful
        public static string AppDataPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayMagician");
        public static string AppIconPath = System.IO.Path.Combine(AppDataPath, $"Icons");
        public static string AppDisplayMagicianIconFilename = System.IO.Path.Combine(AppIconPath, @"DisplayMagician.ico");
        private static readonly string AppAudioProfileStoragePath = System.IO.Path.Combine(AppDataPath, $"AudioProfiles");
        private static string _audioProfileFileVersion = "1";
        private static readonly string _audioProfileStorageJsonFileName = "AudioProfiles.json";
        private static readonly string _audioProfileStorageJsonFullFileName = System.IO.Path.Combine(AppAudioProfileStoragePath, _audioProfileStorageJsonFileName);

        #endregion

        #region Class Constructors
        static AudioProfileRepository()
        {

            try
            {
                // Create the AudioProfile Storage Path if it doesn't exist so that it's avilable for all the program
                if (!Directory.Exists(AppAudioProfileStoragePath))
                {
                    SharedLogger.logger.Debug($"AudioProfileRepository/AudioProfileRepository: Creating the AudioProfiles storage folder {AppAudioProfileStoragePath}.");
                    Directory.CreateDirectory(AppAudioProfileStoragePath);
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                SharedLogger.logger.Fatal(ex, $"AudioProfileRepository/AudioProfileRepository: DisplayMagician doesn't have permissions to create the AudioProfiles storage folder {AppAudioProfileStoragePath}.");
            }
            catch (ArgumentException ex)
            {
                SharedLogger.logger.Fatal(ex, $"AudioProfileRepository/AudioProfileRepository: DisplayMagician can't create the AudioProfiles storage folder {AppAudioProfileStoragePath} due to an invalid argument.");
            }
            catch (PathTooLongException ex)
            {
                SharedLogger.logger.Fatal(ex, $"AudioProfileRepository/AudioProfileRepository: DisplayMagician can't create the AudioProfiles storage folder {AppAudioProfileStoragePath} as the path is too long.");
            }
            catch (DirectoryNotFoundException ex)
            {
                SharedLogger.logger.Fatal(ex, $"AudioProfileRepository/AudioProfileRepository: DisplayMagician can't create the AudioProfiles storage folder {AppAudioProfileStoragePath} as the parent folder isn't there.");
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, $"AudioProfileRepository/AudioProfileRepository: Exception creating the AudioProfiles storage folder.");
            }

        }
        #endregion

        #region Class Properties
        public static List<AudioProfileItem> AllAudioProfiles
        {
            get
            {
                if (!_audioProfilesLoaded)
                    // Load the AudioProfiles from storage if they need to be
                    LoadAudioProfiles();
                return _allAudioProfiles;
            }
        }

        /// <summary>
        /// The microphone privacy capability protects access to Windows audio endpoints.
        /// Program establishes this state before any audio profile capture or application.
        /// </summary>
        public static AudioAccessStatus AudioAccessStatus
        {
            get => _audioAccessStatus;
            set => _audioAccessStatus = value;
        }

        public static bool CanAccessAudioSettings => _audioAccessStatus != AudioAccessStatus.Denied;

        public static AudioProfileItem CurrentAudioProfile
        {
            get
            {
                if (_currentAudioProfile == null)
                    UpdateActiveAudioProfile();
                return _currentAudioProfile;
            }
            set
            {
                if (value is AudioProfileItem)
                {
                    _currentAudioProfile = value;
                    // And if we have the _originalBitmap we can also save the Bitmap overlay, but only if the AudioProfileToUse is set
                    //if (_originalBitmap is Bitmap)
                    //    _shortcutBitmap = ToBitmapOverlay(_originalBitmap, AudioProfileToUse.AudioProfileTightestBitmap, 256, 256);
                }
            }
        }

        public static int AudioProfileCount
        {
            get
            {
                if (!_audioProfilesLoaded)
                    // Load the AudioProfiles from storage if they need to be
                    LoadAudioProfiles();


                return _allAudioProfiles.Count;
            }
        }

        public static string AudioProfileStorageFileName
        {
            get => _audioProfileStorageJsonFullFileName;
        }

        public static bool AudioProfilesLoaded {
            get
            {
                return _audioProfilesLoaded;
            }
            set
            {
                _audioProfilesLoaded = value;
            }
        }

        public static bool UserChangingAudioProfiles
        {
            get
            {
                return _userChangingAudioProfiles;
            }
        }

        #endregion

        #region Class Methods
        //public static bool InitialiseRepository(FORCED_VIDEO_MODE forcedVideoMode = FORCED_VIDEO_MODE.DETECT)
        public static bool InitialiseRepository()
        {
            if (!_audioProfilesLoaded)
            {
                if (!LoadAudioProfiles())
                {
                    return false;
                }
            }

            return !_audioProfilesLoadFailed;
        }


        public static bool AddAudioProfile(AudioProfileItem audioProfileItem)
        {
            if (!(audioProfileItem is AudioProfileItem) || !InitialiseRepository())
                return false;

            SharedLogger.logger.Debug($"AudioProfileRepository/AddAudioProfile: Adding audioProfile {audioProfileItem.Name} to our audioProfile repository");

            // Doublecheck if it already exists
            // Because then we just update the one that already exists
            if (!ContainsAudioProfile(audioProfileItem))
            {
                // Add the AudioProfile to the list of AudioProfiles
                _allAudioProfiles.Add(audioProfileItem);

                // Save the AudioProfiles JSON as it's different
                if (!SaveAudioProfiles())
                {
                    _allAudioProfiles.RemoveAll(saved => ReferenceEquals(saved, audioProfileItem));
                    return false;
                }
            }

            // Refresh the audioProfiles to see whats valid


            //Doublecheck it's been added
            if (ContainsAudioProfile(audioProfileItem))
            {
                return true;
            }
            else
                return false;

        }


        public static bool RemoveAudioProfile(AudioProfileItem audioProfileItem)
        {
            if (!InitialiseRepository())
                return false;
            if (!(audioProfileItem is AudioProfileItem))
                return false;

            SharedLogger.logger.Debug($"AudioProfileRepository/RemoveAudioProfile: Removing audioProfile {audioProfileItem.Name} if it exists in our audioProfile repository");

            // Remove the AudioProfile from the list.
            AudioProfileItem removed = _allAudioProfiles.Find(item => item.UUID.Equals(audioProfileItem.UUID));
            if (removed == null)
                return false;
            _allAudioProfiles.RemoveAll(item => ReferenceEquals(item, removed));
            if (!SaveAudioProfiles())
            {
                _allAudioProfiles.Add(removed);
                _allAudioProfiles.Sort();
                return false;
            }
            UpdateActiveAudioProfile();
            return true;
        }


        public static bool RemoveAudioProfile(string audioProfileName)
        {
            if (!InitialiseRepository())
                return false;

            if (String.IsNullOrWhiteSpace(audioProfileName))
                return false;

            SharedLogger.logger.Debug($"AudioProfileRepository/RemoveAudioProfile2: Removing audioProfile {audioProfileName} if it exists in our audioProfile repository");

            // Remove the AudioProfile from the list.
            AudioProfileItem removed = _allAudioProfiles.Find(item => item.Name.Equals(audioProfileName));
            if (removed == null)
                return false;
            _allAudioProfiles.RemoveAll(item => ReferenceEquals(item, removed));
            if (!SaveAudioProfiles())
            {
                _allAudioProfiles.Add(removed);
                _allAudioProfiles.Sort();
                return false;
            }
            UpdateActiveAudioProfile();
            return true;

        }

        public static bool RemoveAudioProfile(uint audioProfileId)
        {
            if (!InitialiseRepository())
                return false;
            if (audioProfileId == 0)
                return false;

            SharedLogger.logger.Debug($"AudioProfileRepository/RemoveAudioProfile3: Removing audioProfile wih audioProfileId {audioProfileId} if it exists in our audioProfile repository");

            string audioProfileIdStr = audioProfileId.ToString();

            // Remove the AudioProfile from the list.
            AudioProfileItem removed = _allAudioProfiles.Find(item => item.UUID.Equals(audioProfileIdStr));
            if (removed == null)
                return false;
            _allAudioProfiles.RemoveAll(item => ReferenceEquals(item, removed));
            if (!SaveAudioProfiles())
            {
                _allAudioProfiles.Add(removed);
                _allAudioProfiles.Sort();
                return false;
            }
            UpdateActiveAudioProfile();
            return true;
        }


        public static bool ContainsAudioProfile(AudioProfileItem audioProfileItem)
        {
            if (!(audioProfileItem is AudioProfileItem))
                return false;

            SharedLogger.logger.Debug($"AudioProfileRepository/ContainsAudioProfile: Checking if our audioProfile repository contains a audioProfile called {audioProfileItem.Name}");

            foreach (AudioProfileItem testAudioProfile in _allAudioProfiles)
            {
                if (testAudioProfile.Equals(audioProfileItem))
                {
                    SharedLogger.logger.Debug($"AudioProfileRepository/ContainsAudioProfile: Our audioProfile repository does contain a audioProfile called {audioProfileItem.Name}");
                    return true;
                }
            }
            SharedLogger.logger.Debug($"AudioProfileRepository/ContainsAudioProfile: Our audioProfile repository doesn't contain a audioProfile called {audioProfileItem.Name}");
            return false;
        }

        public static bool ContainsAudioProfile(string AudioProfileNameOrId)
        {
            if (String.IsNullOrWhiteSpace(AudioProfileNameOrId))
                return false;

            SharedLogger.logger.Debug($"AudioProfileRepository/ContainsAudioProfile2: Checking if our audioProfile repository contains a audioProfile with UUID or Name {AudioProfileNameOrId}");

            if (AudioProfileItem.IsValidUUID(AudioProfileNameOrId))
                foreach (AudioProfileItem testAudioProfile in _allAudioProfiles)
                {
                    if (testAudioProfile.UUID.Equals(AudioProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"AudioProfileRepository/ContainsAudioProfile2: Our audioProfile repository does contain a audioProfile with UUID {AudioProfileNameOrId}");
                        return true;
                    }

                }
            else
                foreach (AudioProfileItem testAudioProfile in _allAudioProfiles)
                {
                    if (testAudioProfile.Name.Equals(AudioProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"AudioProfileRepository/ContainsAudioProfile2: Our audioProfile repository does contain a audioProfile with Name {AudioProfileNameOrId}");
                        return true;
                    }

                }

            SharedLogger.logger.Debug($"AudioProfileRepository/ContainsAudioProfile2: Our audioProfile repository doesn't contain a audioProfile with a UUID or Name {AudioProfileNameOrId}");
            return false;

        }

        public static bool ContainsCurrentAudioProfile(out string savedAudioProfileName)
        {
            savedAudioProfileName = "";

            if (!(_currentAudioProfile is AudioProfileItem))
            {
                return false;
            }


            SharedLogger.logger.Debug($"AudioProfileRepository/ContainsCurrentAudioProfile: Checking if our audioProfile repository contains the display audioProfile currently in use");

            foreach (AudioProfileItem testAudioProfile in _allAudioProfiles)
            {
                if (testAudioProfile.Equals(_currentAudioProfile))
                {
                    SharedLogger.logger.Debug($"AudioProfileRepository/ContainsAudioProfile: Our audioProfile repository does contain a audioProfile called {testAudioProfile.Name}");
                    savedAudioProfileName = testAudioProfile.Name;
                    return true;
                }
            }

            SharedLogger.logger.Debug($"AudioProfileRepository/ContainsCurrentAudioProfile: Our audioProfile repository doesn't contain the display audioProfile currently in use");
            return false;
        }

        public static AudioProfileItem GetAudioProfile(string AudioProfileNameOrId)
        {

            SharedLogger.logger.Debug($"AudioProfileRepository/GetAudioProfile: Finding and returning {AudioProfileNameOrId} if it exists in our audioProfile repository");

            if (String.IsNullOrWhiteSpace(AudioProfileNameOrId))
            {
                SharedLogger.logger.Error($"AudioProfileRepository/GetAudioProfile: AudioProfile to get was empty or only whitespace");
                return null;
            }


            if (AudioProfileItem.IsValidUUID(AudioProfileNameOrId))
                foreach (AudioProfileItem testAudioProfile in _allAudioProfiles)
                {
                    if (testAudioProfile.UUID.Equals(AudioProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"AudioProfileRepository/GetAudioProfile: Returning audioProfile with UUID {AudioProfileNameOrId}");
                        return testAudioProfile;
                    }

                }
            else
                foreach (AudioProfileItem testAudioProfile in _allAudioProfiles)
                {
                    if (testAudioProfile.Name.Equals(AudioProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"AudioProfileRepository/GetAudioProfile: Returning audioProfile with Name {AudioProfileNameOrId}");
                        return testAudioProfile;
                    }

                }

            SharedLogger.logger.Debug($"AudioProfileRepository/GetAudioProfile: Didn't match any audioProfiles with UUD or Name {AudioProfileNameOrId}");
            return null;
        }

        public static string GetAudioProfileName(string AudioProfileNameOrId)
        {

            SharedLogger.logger.Debug($"AudioProfileRepository/GetAudioProfileName: Finding and returning {AudioProfileNameOrId} if it exists in our audioProfile repository");

            if (String.IsNullOrWhiteSpace(AudioProfileNameOrId))
            {
                SharedLogger.logger.Error($"AudioProfileRepository/GetAudioProfileName: AudioProfile to get was empty or only whitespace");
                return string.Empty;
            }


            if (AudioProfileItem.IsValidUUID(AudioProfileNameOrId))
                foreach (AudioProfileItem testAudioProfile in _allAudioProfiles)
                {
                    if (testAudioProfile.UUID.Equals(AudioProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"AudioProfileRepository/GetAudioProfileName: Returning audioProfile name '{testAudioProfile.Name}' with UUID {AudioProfileNameOrId}");
                        return testAudioProfile.Name;
                    }

                }
            else
                foreach (AudioProfileItem testAudioProfile in _allAudioProfiles)
                {
                    if (testAudioProfile.Name.Equals(AudioProfileNameOrId))
                    {
                        SharedLogger.logger.Debug($"AudioProfileRepository/GetAudioProfileName: Returning audioProfile name '{testAudioProfile.Name}' with Name {AudioProfileNameOrId}");
                        return testAudioProfile.Name;
                    }

                }

            SharedLogger.logger.Debug($"AudioProfileRepository/GetAudioProfileName: Didn't match any audioProfiles with UUD or Name {AudioProfileNameOrId}");
            return string.Empty;
        }

        public static bool RenameAudioProfile(AudioProfileItem audioProfile, string renamedName)
        {
            if (!(audioProfile is AudioProfileItem))
            {
                SharedLogger.logger.Error($"AudioProfileRepository/RenameAudioProfile: AudioProfile to rename was empty or only whitespace");
                return false;
            }


            SharedLogger.logger.Debug($"AudioProfileRepository/RenameAudioProfile: Attempting to rename audioProfile {audioProfile.Name} to {renamedName}");

            if (!IsValidFilename(renamedName))
            {
                SharedLogger.logger.Error($"AudioProfileRepository/RenameAudioProfile: The name the user wanted to renamed to audioProfile to is not a valid filename");
                return false;
            }

            string oldAudioProfileName = audioProfile.Name;
            audioProfile.Name = GetValidFilename(renamedName);


            // If it's been added to the list of AllAudioProfiles
            // then we also need to reproduce the Icons
            if (ContainsAudioProfile(audioProfile))
            {
                // Save the AudioProfiles JSON as it's different now
                if (!SaveAudioProfiles())
                {
                    audioProfile.Name = oldAudioProfileName;
                    _allAudioProfiles.Sort();
                    return false;
                }
                SharedLogger.logger.Debug($"AudioProfileRepository/RenameAudioProfile: The audioProfile was successfully renamed from {oldAudioProfileName} to {renamedName}");
                return true;
            }
            else
            {
                audioProfile.Name = oldAudioProfileName;
                SharedLogger.logger.Debug($"AudioProfileRepository/RenameAudioProfile: The audioProfile was not renamed from {oldAudioProfileName} to {renamedName}");
                return false;
            }
        }

        public static AudioProfileItem FindMatchingCurrentAudioProfile()
        {
            return FindMatchingCurrentAudioProfile(false, out _);
        }

        public static AudioProfileItem FindMatchingCurrentAudioProfile(bool allowModified, out bool modified)
        {
            modified = false;
            List<AudioProfileItem> savedProfiles = AllAudioProfiles;
            if (savedProfiles.Count == 0 || !CanAccessAudioSettings)
                return null;

            AudioProfileItem current = new AudioProfileItem();
            if (!current.CreateProfileFromCurrentAudioSettings())
                return null;

            AudioProfile settings = current.WindowsAudioConfig;
            if (!allowModified)
                return savedProfiles.Find(profile => profile.MatchesCurrentAudioSettings(settings));

            // Only the management window can infer a modified profile from the default devices.
            List<AudioProfileItem> candidates = savedProfiles.FindAll(profile => profile.MatchesCurrentAudioDevices(settings));
            List<AudioProfileItem> exact = candidates.FindAll(profile => profile.MatchesCurrentAudioSettings(settings));
            if (exact.Count > 0)
                return exact.Count == 1 ? exact[0] : null;

            modified = candidates.Count == 1;
            return modified ? candidates[0] : null;
        }

        public static void UpdateActiveAudioProfile()
        {

            SharedLogger.logger.Debug($"AudioProfileRepository/UpdateActiveAudioProfile: Updating the audioProfile currently active (in use now).");

            if (!CanAccessAudioSettings)
            {
                SharedLogger.logger.Warn("AudioProfileRepository/UpdateActiveAudioProfile: Windows microphone privacy access is denied, so the current audio profile cannot be read.");
                _currentAudioProfile = null;
                return;
            }

            AudioProfileItem audioProfile;
            SharedLogger.logger.Debug($"AudioProfileRepository/UpdateActiveAudioProfile: Attempting to access configuration through NVIDIA, then AMD, then Windows CCD interfaces, in that order.");
            audioProfile = new AudioProfileItem();
            if (!audioProfile.CreateProfileFromCurrentAudioSettings())
            {
                SharedLogger.logger.Warn("AudioProfileRepository/UpdateActiveAudioProfile: Windows audio settings could not be read.");
                _currentAudioProfile = null;
                return;
            }

            if (_audioProfilesLoaded && _allAudioProfiles.Count > 0)
            {

                foreach (AudioProfileItem loadedAudioProfile in AudioProfileRepository.AllAudioProfiles)
                {
                    if (loadedAudioProfile.Equals(audioProfile))
                    {
                        _currentAudioProfile = loadedAudioProfile;
                        SharedLogger.logger.Debug($"AudioProfileRepository/UpdateActiveAudioProfile: The Audio Profile '{loadedAudioProfile.Name}' is currently active (in use now).");
                        return;
                    }
                }
            }
            SharedLogger.logger.Debug($"AudioProfileRepository/UpdateActiveAudioProfile: The current Audio Profile is a new Audio Profile that doesn't already exist in the Audio Profile Repository.");
            _currentAudioProfile = audioProfile;
        }

        public static AudioProfileItem GetActiveAudioProfile()
        {
            if (!(_currentAudioProfile is AudioProfileItem))
                return null;

            SharedLogger.logger.Debug($"AudioProfileRepository/GetActiveAudioProfile: Retrieving the currently active Audio Profile.");

            return _currentAudioProfile;
        }

        public static bool IsActiveAudioProfile(AudioProfileItem audioProfile)
        {
            if (audioProfile == null)
            {
                SharedLogger.logger.Error($"AudioProfileRepository/IsActiveAudioProfile: The requested Audio Profile is null. Not changing anything, and reporting an error");
                return false;
            }

            SharedLogger.logger.Trace($"AudioProfileRepository/IsActiveAudioProfile: Checking whether the Audio Profile {audioProfile.Name} is the currently active Audio Profile.");
            if (_currentAudioProfile == null)
            {
                SharedLogger.logger.Error($"AudioProfileRepository/IsActiveAudioProfile: The current Audio Profile is null, so can't test it against anything.");
                return false;
            }

            if (audioProfile.Equals(_currentAudioProfile))
            {
                SharedLogger.logger.Debug($"AudioProfileRepository/IsActiveAudioProfile: The Audio Profile {audioProfile.Name} is the currently active Audio Profile.");
                return true;
            }
            else
            {
                SharedLogger.logger.Debug($"AudioProfileRepository/IsActiveAudioProfile: The Audio Profile {audioProfile.Name} is not the currently active Audio Profile.");
                return false;
            }
        }


        private static bool LoadAudioProfiles()
        {
            SharedLogger.logger.Debug($"AudioProfileRepository/LoadAudioProfiles: Loading Audio Profiles from {_audioProfileStorageJsonFullFileName} into the Audio Profile Repository");

            _audioProfilesLoaded = false;

            try
            {
                List<AudioProfileItem> profiles = AtomicFile.ReadWithBackup(_audioProfileStorageJsonFullFileName, AtomicFile.JsonEncoding, ReadAudioProfiles,
                    backup => MessageBox.Show(Form.ActiveForm, $"The Audio Profiles file could not be loaded. Restore the validated backup at\n\n{backup}?",
                        "Audio Profiles Recovery", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes);
                _allAudioProfiles = profiles ?? new List<AudioProfileItem>();
                _allAudioProfiles.Sort();
                _audioProfilesLoadFailed = false;
                return true;
            }
            catch (Exception ex)
            {
                _audioProfilesLoadFailed = true;
                SharedLogger.logger.Error(ex, $"AudioProfileRepository/LoadAudioProfiles: Could not load {_audioProfileStorageJsonFullFileName}.");
                MessageBox.Show(Form.ActiveForm, $"The Audio Profiles could not be loaded from\n\n{_audioProfileStorageJsonFullFileName}\n\nThe file has been preserved. Restore a backup and restart DisplayMagician to edit profiles.",
                    "Error Loading Audio Profiles", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                _audioProfilesLoaded = true;
            }
        }

        private static List<AudioProfileItem> ReadAudioProfiles(string json)
        {
            JObject document = JObject.Parse(json);
            string version = document.GetValue(nameof(AudioProfileFile.AudioProfileFileVersion), StringComparison.OrdinalIgnoreCase)?.ToString();
            if (!string.IsNullOrWhiteSpace(version) && version != _audioProfileFileVersion)
                throw new NotSupportedException($"Unsupported audio profile file version {version}.");

            JsonSerializerSettings settings = new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Populate,
                TypeNameHandling = TypeNameHandling.Auto,
                SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                ObjectCreationHandling = ObjectCreationHandling.Replace
            };
            List<AudioProfileItem> profiles = document.ToObject<AudioProfileFile>(JsonSerializer.Create(settings)).AudioProfiles;
            if (profiles == null || profiles.Any(profile => profile == null))
                throw new InvalidDataException("The Audio Profiles file did not contain a valid profile collection.");

            foreach (AudioProfileItem profile in profiles)
            {
                profile.WindowsAudioConfig.EnsureDefaults();
                if (profile.WindowsAudioConfig.EndpointVisibilities.RemoveAll(endpoint => endpoint == null) > 0)
                    SharedLogger.logger.Warn($"AudioProfileRepository/ReadAudioProfiles: Ignored null audio endpoint visibility entries in {profile.Name}.");
            }

            return profiles;
        }

        public static bool SaveAudioProfiles()
        {
            if ((!_audioProfilesLoaded && !LoadAudioProfiles()) || _audioProfilesLoadFailed)
                return false;

            try
            {
                _allAudioProfiles.Sort();
                AudioProfileFile file = new AudioProfileFile
                {
                    AudioProfileFileVersion = _audioProfileFileVersion,
                    LastUpdated = DateTime.Now,
                    AudioProfiles = _allAudioProfiles
                };
                JsonSerializerSettings settings = new JsonSerializerSettings
                {
                    NullValueHandling = NullValueHandling.Include,
                    DefaultValueHandling = DefaultValueHandling.Include,
                    TypeNameHandling = TypeNameHandling.Auto,
                    SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                    ObjectCreationHandling = ObjectCreationHandling.Replace
                };
                string json = JsonConvert.SerializeObject(file, Formatting.None, settings);
                AtomicFile.WriteAllText(_audioProfileStorageJsonFullFileName, json, AtomicFile.JsonEncoding, candidate => ReadAudioProfiles(candidate));
                return true;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"AudioProfileRepository/SaveAudioProfiles: Could not save {_audioProfileStorageJsonFullFileName}.");
                return false;
            }
        }

        public static bool IsValidFilename(string testName)
        {
            SharedLogger.logger.Trace($"AudioProfileRepository/IsValidFilename: Checking whether {testName} is a valid filename");
            string strTheseAreInvalidFileNameChars = new string(System.IO.Path.GetInvalidFileNameChars());
            Regex regInvalidFileName = new Regex("[" + Regex.Escape(strTheseAreInvalidFileNameChars) + "]");

            if (regInvalidFileName.IsMatch(testName)) {
                SharedLogger.logger.Trace($"AudioProfileRepository/IsValidFilename: {testName} isn't a valid filename as it contains one of these characters [" + Regex.Escape(strTheseAreInvalidFileNameChars) + "]");
                return false;
            }
            else
            {
                SharedLogger.logger.Debug($"AudioProfileRepository/IsValidFilename: {testName} is a valid filename");
                return true;
            }
        }

        public static string GetValidFilename(string uncheckedFilename)
        {
            SharedLogger.logger.Trace($"AudioProfileRepository/GetValidFilename: Modifying filename {uncheckedFilename} to be a valid filename for this filesystem");
            string invalid = new string(System.IO.Path.GetInvalidFileNameChars()) + new string(System.IO.Path.GetInvalidPathChars());
            foreach (char c in invalid)
            {
                uncheckedFilename = uncheckedFilename.Replace(c.ToString(), "");
            }
            SharedLogger.logger.Trace($"AudioProfileRepository/GetValidFilename: Modified filename {uncheckedFilename} so it is a valid filename for this filesystem");
            return uncheckedFilename;
        }

        // ApplyAudioProfile lives here so that the UI works.
        public static ApplyAudioProfileResult ApplyAudioProfile(AudioProfileItem audioProfile)
        {
            SharedLogger.logger.Trace($"Program/ApplyAudioProfile: Starting");
            // We try to time the audioProfile display swap
            Stopwatch stopWatch = new Stopwatch();
            ApplyAudioProfileResult result = ApplyAudioProfileResult.Successful;

            if (audioProfile == null)
            {
                SharedLogger.logger.Debug($"AudioProfileRepository/ApplyAudioProfile: The supplied audioProfile is null! Can't be used.");
                return ApplyAudioProfileResult.Error;
            }

            if (!CanAccessAudioSettings)
            {
                SharedLogger.logger.Warn("AudioProfileRepository/ApplyAudioProfile: Windows microphone privacy access is denied, so audio profiles cannot be applied.");
                return ApplyAudioProfileResult.Error;
            }

            try
            {
                // We start the timer just before we attempt the display change
                stopWatch.Start();

                // We also set the variable that the user is changing audioProfiles
                _userChangingAudioProfiles = true;

                if (!(audioProfile.SetActive()))
                {
                    SharedLogger.logger.Error($"AudioProfileRepository/ApplyAudioProfile: Error applying the {audioProfile.Name} AudioProfile!");
                    result = ApplyAudioProfileResult.Error;
                }
                else
                {
                    SharedLogger.logger.Trace($"AudioProfileRepository/ApplyAudioProfile: Successfully applied the  {audioProfile.Name} AudioProfile!");
                    result = ApplyAudioProfileResult.Successful;
                }

                if (audioProfile.ApplyProfileDelay > 0 && audioProfile.ApplyProfileDelay <= 1000)
                {
                    // we have more than one audioProfile attempt to go, so delay the requested amount, converting seconds to milliseconds.
                    // Note - using Thread.Sleep instead of Task.Delay, as this is not a UI thread and we want to delay this thread.
                    Thread.Sleep(audioProfile.ApplyProfileDelay * 1000);
                }
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"AudioProfileRepository/ApplyAudioProfile: Failed to complete changing the Windows Display layout");
                result = ApplyAudioProfileResult.Error;
            }
            finally
            {
                // We stop the stop watch
                stopWatch.Stop();
                // We unset the variable that the user is changing audioProfiles
                _userChangingAudioProfiles = false;
                // Pause for a bit to let things settle
                Thread.Sleep(200);
                // Get the elapsed time as a TimeSpan value.
                TimeSpan ts = stopWatch.Elapsed;
                string resultString = "failed";
                if (result == ApplyAudioProfileResult.Successful)
                {
                    resultString = "was successful";
                    AudioProfileRepository.UpdateActiveAudioProfile();

                }
                // Display the TimeSpan time and result.
                SharedLogger.logger.Debug($"AudioProfileRepository/ApplyAudioProfile: Display change attempt took {ts.Minutes}:{ts.Seconds}.{ts.Milliseconds} and {resultString}.");
            }
            return result;
        }

        #endregion

    }


    [global::System.Serializable]
    public class AudioProfileRepositoryException : Exception
    {
        public AudioProfileRepositoryException() { }
        public AudioProfileRepositoryException(string message) : base(message) { }
        public AudioProfileRepositoryException(string message, Exception inner) : base(message, inner) { }
    }

}

