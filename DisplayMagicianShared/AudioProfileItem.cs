using Newtonsoft.Json;
using NLog.Targets;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Forms;
using WindowsAudioWrapper;
using WindowsAudioWrapper.Models;
using AudioProfile = WindowsAudioWrapper.Models.AudioProfile;

namespace DisplayMagicianShared
{

    public class AudioProfileItem : IComparable<AudioProfileItem>, IEquatable<AudioProfileItem>
    {
        private AudioProfile _windowsAudioConfig;

        private int _applyProfileDelay = 0;

        internal static string AppDataPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DisplayMagician");
        private static readonly string uuidV4Regex = @"(?im)^[{(]?[0-9A-F]{8}[-]?(?:[0-9A-F]{4}[-]?){3}[0-9A-F]{12}[)}]?$";

        public static string SkipAudioProfilesChangeName = "No Change";
        public static string SkipAudioProfilesChangeUUID = "00000000-0000-4000-8000-000000000000";


        private string _uuid = "";

        public AudioProfileItem()
        {
            // Create a default audioProfile Name to avoid null exceptions
            Name = "Current Windows Audio Profile";
        }

        public static Version Version = new Version(1, 1);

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
                
                if (this.Equals(ProfileRepository.CurrentProfile))
                    return true;
                else
                    return false;

            }
        }


        [DefaultValue("")]
        public virtual string Name { get; set; }

        [JsonRequired]
        public AudioProfile WindowsAudioConfig
        {
            get
            {
                return _windowsAudioConfig;
            }
            set
            {
                _windowsAudioConfig = value;
            }
        }
        // The delay in seconds between audioProfile attempts. Is only used if there is more than one attempt set in ApplyProfileCount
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

        #endregion

        public static bool IsValidName(string testName)
        {
            foreach (AudioProfileItem loadedProfile in AudioProfileRepository.AllAudioProfiles)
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

        public bool IsValid()
        {
            return true;
        }

        public virtual bool CopyTo(AudioProfileItem audioProfile, bool overwriteId = true)
        {
            if (overwriteId == true)
                audioProfile.UUID = UUID;

            // Copy all our audioProfile data over to the other audioProfile
            audioProfile.Name = Name;
            audioProfile.ApplyProfileDelay = ApplyProfileDelay;
            audioProfile.WindowsAudioConfig = WindowsAudioConfig; 
            return true;
        }

        public bool CreateProfileFromCurrentAudioSettings()
        {
            if (!AudioProfileRepository.CanAccessAudioSettings)
            {
                SharedLogger.logger.Warn("AudioProfileItem/CreateProfileFromCurrentAudioSettings: Windows microphone privacy access is denied, so audio settings cannot be read.");
                return false;
            }

            try
            {
                using (WindowsAudioController controller = new WindowsAudioController())
                {
                 _windowsAudioConfig =  controller.GetCurrentProfile();   
                }                                
                _applyProfileDelay = 0;

                return true;
                
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"AudioProfileItem/CreateProfileFromCurrentAudioSettings: Exception within CreateProfileFromCurrentAudioSettings function - {ex.Message}: {ex.StackTrace} - {ex.InnerException}");
                return false;
            }
        }

        public AudioProfileItem WithVolumeOverrides(int? speakerPercent, int? microphonePercent)
        {
            if (WindowsAudioConfig == null || (!speakerPercent.HasValue && !microphonePercent.HasValue))
                return this;

            AudioProfileItem copy = (AudioProfileItem)MemberwiseClone();
            copy.WindowsAudioConfig = JsonConvert.DeserializeObject<AudioProfile>(JsonConvert.SerializeObject(WindowsAudioConfig));
            if (speakerPercent.HasValue && copy.WindowsAudioConfig.Playback != null)
            {
                copy.WindowsAudioConfig.Playback.VolumePercent = Math.Clamp(speakerPercent.Value, 0, 100);
                copy.WindowsAudioConfig.Playback.IsVolumeEnabled = true;
                copy.WindowsAudioConfig.Playback.IsChannelVolumeEnabled = false;
                copy.WindowsAudioConfig.Playback.VolumeLeft = 0;
                copy.WindowsAudioConfig.Playback.VolumeRight = 0;
            }
            if (microphonePercent.HasValue && copy.WindowsAudioConfig.Recording != null)
            {
                copy.WindowsAudioConfig.Recording.VolumePercent = Math.Clamp(microphonePercent.Value, 0, 100);
                copy.WindowsAudioConfig.Recording.IsVolumeEnabled = true;
                copy.WindowsAudioConfig.Recording.IsChannelVolumeEnabled = false;
                copy.WindowsAudioConfig.Recording.VolumeLeft = 0;
                copy.WindowsAudioConfig.Recording.VolumeRight = 0;
            }
            return copy;
        }

        // Actually set this audioProfile active
        public bool SetActive(int delayInMs = 500) => TrySetActive(0, delayInMs, out _);

        public int CompareTo(AudioProfileItem other)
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

        protected virtual int CompareToValues(AudioProfileItem other)
        {

            if (object.ReferenceEquals(other, null))
                return 1;   // All instances are greater than null

            // Base class simply compares Mark properties
            return Name.CompareTo(other.Name);

        }

        protected int CompareTypes(AudioProfileItem other)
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


        public bool Equals(AudioProfileItem other)
        {
            return ReferenceEquals(this, other) || (other is not null && ApplyProfileDelay == other.ApplyProfileDelay
                && (ReferenceEquals(WindowsAudioConfig, other.WindowsAudioConfig)
                    || (AudioSettingsMatch(WindowsAudioConfig, other.WindowsAudioConfig, compareSavedProfiles: true)
                        && AudioSettingsMatch(other.WindowsAudioConfig, WindowsAudioConfig, compareSavedProfiles: true))));
        }

        // A current snapshot can include additional endpoints and settings outside the saved profile.
        public bool MatchesCurrentAudioSettings(AudioProfile current)
        {
            return AudioSettingsMatch(WindowsAudioConfig, current, compareSavedProfiles: false);
        }

        internal bool MatchesCurrentAudioDevices(AudioProfile current)
        {
            AudioProfile saved = WindowsAudioConfig;
            if (saved == null || current == null ||
                (string.IsNullOrWhiteSpace(saved.Playback?.MultimediaDevice?.DeviceId) &&
                 string.IsNullOrWhiteSpace(saved.Recording?.MultimediaDevice?.DeviceId)))
                return false;

            static bool SameDevice(AudioEndpointReference left, AudioEndpointReference right) =>
                string.Equals(left?.DeviceId ?? "", right?.DeviceId ?? "", StringComparison.OrdinalIgnoreCase);

            return SameDevice(saved.Playback?.MultimediaDevice, current.Playback?.MultimediaDevice)
                && SameDevice(saved.Playback?.ConsoleDevice, current.Playback?.ConsoleDevice)
                && SameDevice(saved.Playback?.CommunicationsDevice, current.Playback?.CommunicationsDevice)
                && SameDevice(saved.Recording?.MultimediaDevice, current.Recording?.MultimediaDevice)
                && SameDevice(saved.Recording?.ConsoleDevice, current.Recording?.ConsoleDevice)
                && SameDevice(saved.Recording?.CommunicationsDevice, current.Recording?.CommunicationsDevice);
        }

        private static bool AudioSettingsMatch(AudioProfile expected, AudioProfile actual, bool compareSavedProfiles)
        {
            if (expected == null || actual == null)
                return false;

            PlaybackAudioProfile playback = expected.Playback;
            PlaybackAudioProfile currentPlayback = actual.Playback;
            if (playback != null)
            {
                bool hasMainDevice = !string.IsNullOrWhiteSpace(playback.MultimediaDevice?.DeviceId);
                bool hasSpeakerConfiguration = playback.SpeakerConfiguration?.IsConfigured == true;
                if (!EndpointSettingsMatch(playback.MultimediaDevice, currentPlayback?.MultimediaDevice)
                    || !EndpointSettingsMatch(playback.ConsoleDevice, currentPlayback?.ConsoleDevice)
                    || !EndpointSettingsMatch(playback.CommunicationsDevice, currentPlayback?.CommunicationsDevice))
                    return false;

                // The wrapper enables these settings when it prepares a saved profile with a device ID.
                if (hasMainDevice && (
                    (!compareSavedProfiles && (!currentPlayback.IsVolumeEnabled || !currentPlayback.IsMuteEnabled))
                    || Math.Round(playback.VolumePercent, 2) != Math.Round(currentPlayback.VolumePercent, 2)
                    || playback.IsMuted != currentPlayback.IsMuted
                    || (playback.StreamFormat?.SampleRate > 0 && !FormatsMatch(playback.StreamFormat, currentPlayback.StreamFormat,
                        hasSpeakerConfiguration ? playback.SpeakerConfiguration.ChannelMask : playback.StreamFormat.ChannelMask))
                    || (hasSpeakerConfiguration && (currentPlayback.SpeakerConfiguration == null
                        || playback.SpeakerConfiguration.ChannelMask != currentPlayback.SpeakerConfiguration.ChannelMask
                        || playback.SpeakerConfiguration.FullRangeSpeakersMask != currentPlayback.SpeakerConfiguration.FullRangeSpeakersMask))
                    || (playback.AudioEnhancements?.AreEnhancementsSupported == true
                        && !EnhancementsMatch(playback.AudioEnhancements, currentPlayback.AudioEnhancements))
                    || ((playback.VolumeLeft > 0 || playback.VolumeRight > 0) &&
                        (Math.Round(playback.VolumeLeft, 2) != Math.Round(currentPlayback.VolumeLeft, 2)
                            || Math.Round(playback.VolumeRight, 2) != Math.Round(currentPlayback.VolumeRight, 2)))))
                    return false;
            }

            RecordingAudioProfile recording = expected.Recording;
            RecordingAudioProfile currentRecording = actual.Recording;
            if (recording != null)
            {
                bool hasMainDevice = !string.IsNullOrWhiteSpace(recording.MultimediaDevice?.DeviceId);
                if (!EndpointSettingsMatch(recording.MultimediaDevice, currentRecording?.MultimediaDevice)
                    || !EndpointSettingsMatch(recording.ConsoleDevice, currentRecording?.ConsoleDevice)
                    || !EndpointSettingsMatch(recording.CommunicationsDevice, currentRecording?.CommunicationsDevice))
                    return false;

                if (hasMainDevice && (
                    (!compareSavedProfiles && (!currentRecording.IsVolumeEnabled || !currentRecording.IsMuteEnabled))
                    || Math.Round(recording.VolumePercent, 2) != Math.Round(currentRecording.VolumePercent, 2)
                    || recording.IsMuted != currentRecording.IsMuted
                    || (recording.StreamFormat?.SampleRate > 0 && !FormatsMatch(recording.StreamFormat, currentRecording.StreamFormat, recording.StreamFormat.ChannelMask))
                    || (recording.AudioEnhancements?.AreEnhancementsSupported == true
                        && !EnhancementsMatch(recording.AudioEnhancements, currentRecording.AudioEnhancements))
                    || ((recording.VolumeLeft > 0 || recording.VolumeRight > 0) &&
                        (Math.Round(recording.VolumeLeft, 2) != Math.Round(currentRecording.VolumeLeft, 2)
                            || Math.Round(recording.VolumeRight, 2) != Math.Round(currentRecording.VolumeRight, 2)))))
                    return false;
            }

            var currentVisibility = (actual.EndpointVisibilities ?? new List<AudioEndpointVisibility>())
                .Where(endpoint => endpoint != null && !string.IsNullOrWhiteSpace(endpoint.DeviceId))
                .ToLookup(endpoint => (endpoint.DeviceId.ToUpperInvariant(), endpoint.Flow));
            return expected.EndpointVisibilities == null || expected.EndpointVisibilities.All(endpoint =>
                endpoint != null && !string.IsNullOrWhiteSpace(endpoint.DeviceId)
                && currentVisibility[(endpoint.DeviceId.ToUpperInvariant(), endpoint.Flow)].Select(candidate => candidate.IsDisabled)
                    .Distinct().SequenceEqual(new[] { endpoint.IsDisabled }));
        }

        private static bool EndpointSettingsMatch(AudioEndpointReference expected, AudioEndpointReference actual)
        {
            if (string.IsNullOrWhiteSpace(expected?.DeviceId))
                return string.IsNullOrWhiteSpace(expected?.ContainerId) && string.IsNullOrWhiteSpace(expected?.FullName)
                    && string.IsNullOrWhiteSpace(expected?.FriendlyName)
                    && (expected?.ApoFxProperties?.Count ?? 0) == 0;

            return actual != null && string.Equals(expected.DeviceId, actual.DeviceId, StringComparison.OrdinalIgnoreCase)
                && (expected.ApoFxProperties == null || expected.ApoFxProperties.All(property =>
                    actual.ApoFxProperties != null && actual.ApoFxProperties.TryGetValue(property.Key, out string value) && value == property.Value));
        }

        private static bool FormatsMatch(AudioFormatProfile expected, AudioFormatProfile actual, uint expectedChannelMask)
        {
            return actual != null && expected.SampleRate == actual.SampleRate && expected.BitsPerSample == actual.BitsPerSample
                && expected.Channels == actual.Channels && expectedChannelMask == actual.ChannelMask
                && expected.SampleFormat == actual.SampleFormat && expected.Mode == actual.Mode;
        }

        private static bool EnhancementsMatch(AudioEnhancementProfile expected, AudioEnhancementProfile actual)
        {
            return actual?.AreEnhancementsSupported == true && expected.DisableAllEnhancements == actual.DisableAllEnhancements
                && new HashSet<string>(expected.ActiveEffectsGuidsList ?? new List<string>(), StringComparer.OrdinalIgnoreCase)
                    .SetEquals(actual.ActiveEffectsGuidsList ?? new List<string>());
        }

        // The public override for the Object.Equals
        public override bool Equals(Object obj)
        {
            // Check references
            if (ReferenceEquals(null, obj)) return false;
            if (ReferenceEquals(this, obj)) return true;
            // If different types then can't be true
            if (obj.GetType() != this.GetType()) return false;
            if (!(obj is AudioProfileItem)) return false;
            // Check the object fields as this must the same object as obj, and we need to test in more detail
            return Equals((AudioProfileItem) obj);
        }

        // If Equals() returns true for this object compared to  another
        // then GetHashCode() must return the same value for these objects.
        public override int GetHashCode()
        {
            return ApplyProfileDelay.GetHashCode();

        }

        public static bool operator ==(AudioProfileItem lhs, AudioProfileItem rhs)
        {
            return Equals(lhs, rhs);
        }

        public static bool operator !=(AudioProfileItem lhs, AudioProfileItem rhs)
        {
            return !Equals(lhs, rhs);
        }

        public override string ToString()
        {
            return (Name ?? "No Audio Profile Available");
        }

        public string GenerateSettingsText()
        {
            if (WindowsAudioConfig == null)
                return ("No Settings Available");

            string settings = "Audio Profile Name: " + Name + Environment.NewLine;
            settings += Environment.NewLine + "Speaker Settings:" + Environment.NewLine;
            settings += "\tPlayback Multimedia Device: " + WindowsAudioConfig.Playback.MultimediaDevice.FriendlyName + Environment.NewLine;
            settings += "\tPlayback Communication Device: " + WindowsAudioConfig.Playback.CommunicationsDevice.FriendlyName + Environment.NewLine;
            settings += "\tPlayback Console Device: " + WindowsAudioConfig.Playback.ConsoleDevice.FriendlyName + Environment.NewLine;
            settings += "\tPlayback Volume: " + WindowsAudioConfig.Playback.VolumePercent + Environment.NewLine;
            settings += "\tPlayback Mute: " + WindowsAudioConfig.Playback.IsMuted + Environment.NewLine;
            if (WindowsAudioConfig.Playback.SpeakerConfiguration?.IsConfigured == true)
            {
                settings += "\tPlayback Speaker Channel Mask: 0x" + WindowsAudioConfig.Playback.SpeakerConfiguration.ChannelMask.ToString("X") + Environment.NewLine;
                settings += "\tPlayback Full-Range Speaker Mask: 0x" + WindowsAudioConfig.Playback.SpeakerConfiguration.FullRangeSpeakersMask.ToString("X") + Environment.NewLine;
            }
            settings += Environment.NewLine + "Microphone Settings:" + Environment.NewLine;
            settings += "\tRecording Multimedia Device: " + WindowsAudioConfig.Recording.MultimediaDevice.FriendlyName + Environment.NewLine;
            settings += "\tRecording Communication Device: " + WindowsAudioConfig.Recording.CommunicationsDevice.FriendlyName + Environment.NewLine;
            settings += "\tRecording Console Device: " + WindowsAudioConfig.Recording.ConsoleDevice.FriendlyName + Environment.NewLine;
            settings += "\tRecording Volume: " + WindowsAudioConfig.Recording.VolumePercent + Environment.NewLine;
            settings += "\tRecording Mute: " + WindowsAudioConfig.Recording.IsMuted + Environment.NewLine;
            return settings;
        }

        /// <summary>
        /// Waits for the audio devices listed in the Audio Profile to become available (up to a supplied timeout period) and then applies the audio profile settings to the system. Returns true if successful, false if not.
        /// Is designed to handle HDMI, Display Port and USB display audio devices that may not be available immediately after a display profile change.
        /// </summary>
        /// <param name="timeoutInMs">Maximum time in milliseconds to wait in total for required audio devices to become available. Defaults to 20000ms (20 seconds).</param>
        /// <param name="delayInMs">Delay in milliseconds to wait after successfully applying the profile. Defaults to 500ms.</param>
        /// <returns>true if successful, false if not.</returns>
        public bool TrySetActive(int timeoutInMs = 20000, int delayInMs = 500)
        {
            List<string> ignoredMissingDeviceNames;
            return TrySetActive(timeoutInMs, delayInMs, out ignoredMissingDeviceNames);
        }

        /// <summary>
        /// Checks whether the audio devices saved in this profile are currently available without changing any audio settings.
        /// </summary>
        /// <param name="deviceCheckTimeoutInMs">Maximum time to wait for each endpoint to respond.</param>
        /// <returns>The friendly names of audio devices that could not be confirmed.</returns>
        public List<string> GetUnavailableAudioDeviceNames(int deviceCheckTimeoutInMs = 100)
        {
            List<string> unavailableAudioDeviceNames = new List<string>();

            try
            {
                if (WindowsAudioConfig == null)
                    return unavailableAudioDeviceNames;

                using WindowsAudioController controller = new WindowsAudioController();
                var unavailable = GetRequiredAudioEndpoints(WindowsAudioConfig)
                    .Where(target => !controller.WaitForAudioDeviceToAppear(target.Reference, Math.Max(1, deviceCheckTimeoutInMs))).ToList();
                var allowed = GetEndpointsAllowedToEnable(WindowsAudioConfig, unavailable);
                var canEnable = allowed.Count > 0
                    ? GetAudioEndpointStates(controller, AudioDeviceState.Disabled)
                        .Where(endpoint => endpoint.State == AudioDeviceState.Disabled && allowed.TryGetValue(endpoint.DeviceId, out AudioFlow flow)
                            && endpoint.Flow == flow)
                        .Select(endpoint => endpoint.DeviceId)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                unavailableAudioDeviceNames.AddRange(unavailable
                    .Where(target => !canEnable.Contains(target.Reference.DeviceId))
                    .Select(target => string.IsNullOrWhiteSpace(target.Reference.FriendlyName) ? target.Reference.DeviceId : target.Reference.FriendlyName));
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, $"AudioProfileItem/GetUnavailableAudioDeviceNames: Exception checking the availability of audio devices in '{Name}'.");
            }

            return unavailableAudioDeviceNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Waits for the audio devices listed in the Audio Profile to become available using short round-robin polling slices,
        /// then applies the profile. Returns missing devices in out parameter if timeout expires before all devices appear.
        /// </summary>
        /// <param name="timeoutInMs">Maximum time in milliseconds to wait in total for required audio devices to become available.</param>
        /// <param name="delayInMs">Delay in milliseconds to wait after applying the profile.</param>
        /// <param name="missingDeviceNames">Any audio device names that did not become available before timeout.</param>
        /// <returns>true if profile applied and all devices became available; false if devices were still missing at timeout or if an exception occurs.</returns>
        public bool TrySetActive(int timeoutInMs, int delayInMs, out List<string> missingDeviceNames) =>
            TrySetActive(timeoutInMs, delayInMs, out missingDeviceNames, out _);

        public bool TrySetActive(int timeoutInMs, int delayInMs, out List<string> missingDeviceNames, out Func<bool> restoreEndpointSettings) =>
            TrySetActive(timeoutInMs, delayInMs, out missingDeviceNames, out restoreEndpointSettings, CancellationToken.None);

        public bool TrySetActive(int timeoutInMs, int delayInMs, out List<string> missingDeviceNames,
            out Func<bool> restoreEndpointSettings, CancellationToken cancellationToken)
        {
            restoreEndpointSettings = null;
            missingDeviceNames = new List<string>();
            if (cancellationToken.IsCancellationRequested)
                return false;

            if (!AudioProfileRepository.CanAccessAudioSettings || WindowsAudioConfig == null)
            {
                SharedLogger.logger.Warn($"AudioProfileItem/TrySetActive: Audio settings are unavailable or the profile {Name} has no audio settings.");
                return false;
            }

            try
            {
                using WindowsAudioController controller = new WindowsAudioController();
                return TryApplyAudioProfile(controller, WindowsAudioConfig, Name, timeoutInMs, delayInMs, cancellationToken,
                    out missingDeviceNames, out restoreEndpointSettings);
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"AudioProfileItem/TrySetActive: Could not prepare the audio profile {Name}.");
                return false;
            }
        }

        private static bool TryApplyAudioProfile(IWindowsAudioController controller, AudioProfile settings, string name,
            int timeoutInMs, int delayInMs, CancellationToken cancellationToken, out List<string> missingDeviceNames, out Func<bool> restoreEndpointSettings)
        {
            restoreEndpointSettings = null;
            missingDeviceNames = new List<string>();
            settings.EnsureDefaults();
            var pending = GetRequiredAudioEndpoints(settings)
                .Where(target => !controller.WaitForAudioDeviceToAppear(target.Reference, 0)).ToList();
            var pendingEnable = GetEndpointsAllowedToEnable(settings, pending);

            List<AudioEndpointVisibility> changedVisibility = new List<AudioEndpointVisibility>();
            AudioProfile original = null;
            AudioEndpointRollback endpointRollback = null;
            bool applying = false;
            bool applied = false;

            bool RestoreFailedAttempt(IWindowsAudioController restoreController)
            {
                bool settingsRestored = endpointRollback?.Restore() ?? true;
                bool visibilityRestored = true;
                if (applying)
                {
                    // Apply the original visibility by exact ID. Playback and recording settings are restored separately.
                    var present = GetAudioEndpointStates(restoreController).ToDictionary(endpoint => endpoint.DeviceId, StringComparer.OrdinalIgnoreCase);
                    var visibilityToRestore = original.EndpointVisibilities.Where(endpoint =>
                        present.TryGetValue(endpoint.DeviceId, out AudioEndpointInfo current) && current.Flow == endpoint.Flow
                        && current.State is AudioDeviceState.Active or AudioDeviceState.Disabled
                        && (current.State == AudioDeviceState.Disabled) != endpoint.IsDisabled);
                    var changed = visibilityToRestore.ToList();
                    ApplyAudioVisibility(restoreController, changed, name);
                    var live = GetAudioEndpointStates(restoreController).ToDictionary(endpoint => endpoint.DeviceId, StringComparer.OrdinalIgnoreCase);
                    visibilityRestored = changed.All(endpoint => live.TryGetValue(endpoint.DeviceId, out AudioEndpointInfo current)
                        && current.Flow == endpoint.Flow && current.State == (endpoint.IsDisabled ? AudioDeviceState.Disabled : AudioDeviceState.Active));
                }

                bool preparedEndpointsRestored = RestorePreparedEndpoints(restoreController, changedVisibility, name);
                bool routingRestored = AudioEndpointRollback.RestoreDefaultDevices(restoreController, original, name);
                return settingsRestored && visibilityRestored && preparedEndpointsRestored && routingRestored;
            }

            try
            {
                Stopwatch wait = Stopwatch.StartNew();
                int index = 0;
                while (pending.Count > 0 && !cancellationToken.IsCancellationRequested)
                {
                    if (pendingEnable.Count > 0)
                    {
                        var disabled = GetAudioEndpointStates(controller, AudioDeviceState.Disabled).Where(endpoint =>
                            endpoint.State == AudioDeviceState.Disabled && pendingEnable.TryGetValue(endpoint.DeviceId, out AudioFlow flow)
                            && endpoint.Flow == flow).ToList();
                        if (disabled.Count > 0)
                        {
                            original ??= controller.GetCurrentProfile();
                            if (original == null || cancellationToken.IsCancellationRequested)
                                return false;

                            foreach (AudioEndpointInfo endpoint in disabled)
                            {
                                // Record the old state before any write, including a partial failure from Windows.
                                changedVisibility.Add(AudioEndpointVisibility.FromEndpointInfo(endpoint));
                                pendingEnable.Remove(endpoint.DeviceId);
                            }
                            if (!ApplyAudioVisibility(controller, disabled.Select(endpoint => new AudioEndpointVisibility
                                { DeviceId = endpoint.DeviceId, Flow = endpoint.Flow, IsDisabled = false }), name))
                                return false;
                        }
                    }

                    int remaining = (int)Math.Max(0, timeoutInMs - wait.ElapsedMilliseconds);
                    var target = pending[index];
                    if (controller.WaitForAudioDeviceToAppear(target.Reference, Math.Min(250, remaining)))
                    {
                        pending.RemoveAt(index);
                        pendingEnable.Remove(target.Reference.DeviceId);
                    }
                    else
                    {
                        index++;
                    }
                    if (index >= pending.Count)
                        index = 0;
                    if (remaining == 0)
                        break;
                }

                missingDeviceNames = pending.Where(target => !controller.WaitForAudioDeviceToAppear(target.Reference, 0))
                    .Select(target => string.IsNullOrWhiteSpace(target.Reference.FriendlyName) ? target.Reference.DeviceId : target.Reference.FriendlyName)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (cancellationToken.IsCancellationRequested)
                    return false;
                if (missingDeviceNames.Count > 0)
                {
                    SharedLogger.logger.Warn($"AudioProfileItem/TrySetActive: Required devices for {name} are unavailable ({string.Join(", ", missingDeviceNames)}).");
                    return false;
                }

                if (controller.ValidateProfile(settings)?.Successful != true)
                {
                    SharedLogger.logger.Warn($"AudioProfileItem/TrySetActive: Windows rejected the settings in {name} before applying them.");
                    return false;
                }

                original ??= controller.GetCurrentProfile();
                if (original == null)
                {
                    SharedLogger.logger.Warn($"AudioProfileItem/TrySetActive: Could not capture audio settings before applying {name}.");
                    return false;
                }

                endpointRollback = AudioEndpointRollback.Capture(controller, settings);
                if (cancellationToken.IsCancellationRequested)
                    return false;

                applying = true;
                if (controller.ApplyProfile(settings)?.Successful != true)
                {
                    SharedLogger.logger.Warn($"AudioProfileItem/TrySetActive: Windows reported a failure applying {name}.");
                    return false;
                }

                applied = true;
                restoreEndpointSettings = () =>
                {
                    if (!endpointRollback.Restore())
                        return false;
                    if (changedVisibility.Count == 0)
                        return true;

                    return WithAudioRestoreController(controller => RestorePreparedEndpoints(controller, changedVisibility, name), name);
                };

                int delay = Math.Max(0, delayInMs);
                if (cancellationToken.CanBeCanceled)
                    cancellationToken.WaitHandle.WaitOne(delay);
                else
                    Thread.Sleep(delay);
                return true;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, $"AudioProfileItem/TrySetActive: An error interrupted the application of {name}.");
                return false;
            }
            finally
            {
                if (!applied && (applying || changedVisibility.Count > 0))
                {
                    bool restored = false;
                    try
                    {
                        restored = RestoreFailedAttempt(controller);
                    }
                    catch (Exception ex)
                    {
                        SharedLogger.logger.Warn(ex, $"AudioProfileItem/TrySetActive: Could not restore audio settings after applying {name}.");
                    }

                    if (!restored)
                    {
                        restoreEndpointSettings = () => WithAudioRestoreController(RestoreFailedAttempt, name);
                        SharedLogger.logger.Warn($"AudioProfileItem/TrySetActive: Audio rollback is incomplete for {name}.");
                    }
                }
            }
        }

        private static IEnumerable<(AudioEndpointReference Reference, AudioFlow Flow)> GetRequiredAudioEndpoints(AudioProfile settings)
        {
            var targets = new List<(AudioEndpointReference Reference, AudioFlow Flow)>();
            if (settings.Playback?.IsPlaybackEnabled == true)
                targets.AddRange(new[] { settings.Playback.MultimediaDevice, settings.Playback.ConsoleDevice, settings.Playback.CommunicationsDevice }
                    .Select(reference => (reference, AudioFlow.Render)));
            if (settings.Recording?.IsRecordingEnabled == true)
                targets.AddRange(new[] { settings.Recording.MultimediaDevice, settings.Recording.ConsoleDevice, settings.Recording.CommunicationsDevice }
                    .Select(reference => (reference, AudioFlow.Capture)));
            return targets.Where(target => !string.IsNullOrWhiteSpace(target.Reference?.DeviceId))
                .DistinctBy(target => target.Reference.DeviceId, StringComparer.OrdinalIgnoreCase);
        }

        private static Dictionary<string, AudioFlow> GetEndpointsAllowedToEnable(AudioProfile settings,
            IEnumerable<(AudioEndpointReference Reference, AudioFlow Flow)> targets)
        {
            var allowed = new Dictionary<string, AudioFlow>(StringComparer.OrdinalIgnoreCase);
            if (settings.EndpointVisibilities == null || settings.EndpointVisibilities.Count == 0)
                return allowed;

            var savedVisibility = settings.EndpointVisibilities.Where(endpoint => !string.IsNullOrWhiteSpace(endpoint?.DeviceId))
                .ToLookup(endpoint => endpoint.DeviceId, StringComparer.OrdinalIgnoreCase);
            foreach (var target in targets)
            {
                if (target.Reference.Flow != AudioFlow.Unknown && target.Reference.Flow != target.Flow)
                    continue;

                var saved = savedVisibility[target.Reference.DeviceId]
                    .Where(endpoint => endpoint.Flow == target.Flow || endpoint.Flow == AudioFlow.Unknown).ToList();
                if (saved.Count > 0 && saved.All(endpoint => !endpoint.IsDisabled))
                    allowed.Add(target.Reference.DeviceId, target.Flow);
            }
            return allowed;
        }

        private static bool WithAudioRestoreController(Func<IWindowsAudioController, bool> restore, string name)
        {
            try
            {
                using WindowsAudioController controller = new WindowsAudioController();
                return restore(controller);
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, $"AudioProfileItem/WithAudioRestoreController: Could not restore audio settings for {name}.");
                return false;
            }
        }

        private static IEnumerable<AudioEndpointInfo> GetAudioEndpointStates(IWindowsAudioController controller, AudioDeviceState states = AudioDeviceState.All) =>
            controller.GetPlaybackDevices(states).Concat(controller.GetRecordingDevices(states))
                .Where(endpoint => !string.IsNullOrWhiteSpace(endpoint.DeviceId));

        private static bool ApplyAudioVisibility(IWindowsAudioController controller, IEnumerable<AudioEndpointVisibility> visibility, string name)
        {
            var profile = new AudioProfile
            {
                // Only the captured Windows endpoint ID and direction may resolve these writes.
                EndpointVisibilities = visibility.Select(endpoint => new AudioEndpointVisibility
                    { DeviceId = endpoint.DeviceId, Flow = endpoint.Flow, IsDisabled = endpoint.IsDisabled }).ToList()
            };
            if (profile.EndpointVisibilities.Count == 0)
                return true;

            var result = controller.ApplyProfile(profile);
            if (result?.Successful == true)
                return true;

            SharedLogger.logger.Warn($"AudioProfileItem/ApplyAudioVisibility: Windows could not apply endpoint visibility for {name}.");
            return false;
        }

        private static bool RestorePreparedEndpoints(IWindowsAudioController controller, List<AudioEndpointVisibility> changedVisibility, string name)
        {
            if (changedVisibility.Count == 0)
                return true;

            ApplyAudioVisibility(controller, changedVisibility, name);
            var disabled = GetAudioEndpointStates(controller, AudioDeviceState.Disabled)
                .Where(endpoint => endpoint.State == AudioDeviceState.Disabled)
                .ToDictionary(endpoint => endpoint.DeviceId, StringComparer.OrdinalIgnoreCase);
            changedVisibility.RemoveAll(endpoint => disabled.TryGetValue(endpoint.DeviceId, out AudioEndpointInfo current)
                && current.Flow == endpoint.Flow);
            return changedVisibility.Count == 0;
        }

        public string CreateCommand()
        {
            return $"{Application.ExecutablePath} {DisplayMagicianStartupAction.ChangeProfile} \"{UUID}\"";
        }

    }
}


