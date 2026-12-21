using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using WindowsWallpaperWrapper;
using WwwRect = WindowsWallpaperWrapper.Interop.RECT;

namespace DisplayMagicianShared
{
    // ---------------------------------------------------------------------------
    // Full wallpaper configuration stored on a display profile.
    // WallpaperSettings holds the wrapper's polymorphic config object; the
    // WallpaperMode flag is DisplayMagician-specific (Apply vs DoNothing).
    // ---------------------------------------------------------------------------
    public class WallpaperConfig : IEquatable<WallpaperConfig>
    {
        private WindowsWallpaperConfig _wallpaperSettings;

        /// <summary>What to do with wallpapers when this profile is applied.</summary>
        public Wallpaper.Mode WallpaperMode { get; set; } = Wallpaper.Mode.Apply;

        /// <summary>
        /// The wrapper library's polymorphic wallpaper configuration.
        /// Stored as the concrete subtype using Newtonsoft.Json TypeNameHandling.Auto,
        /// which is already enabled in ProfileRepository.
        /// </summary>
        public WindowsWallpaperConfig WallpaperSettings
        {
            get => _wallpaperSettings;
            set
            {
                if (value is PictureWallpaperConfig picture)
                {
                    picture.MonitorWallpapers ??= new List<MonitorWallpaperConfig>();
                    if (picture.MonitorWallpapers.RemoveAll(monitor => monitor == null) > 0)
                        SharedLogger.logger.Warn("WallpaperConfig/WallpaperSettings: Ignored null per-monitor wallpaper entries.");
                }
                _wallpaperSettings = value;
            }
        }

        // Convenience accessor — returns the per-monitor list when in Picture mode,
        // or an empty list for all other modes. Allows callers (DisplayView,
        // ProfileRepository cleanup) to iterate monitors without casting.
        [JsonIgnore]
        public List<MonitorWallpaperConfig> MonitorWallpapers =>
            (WallpaperSettings as PictureWallpaperConfig)?.MonitorWallpapers
            ?? new List<MonitorWallpaperConfig>();

        public WallpaperConfig() { }

        public override bool Equals(object obj) => obj is WallpaperConfig other && Equals(other);
        public bool Equals(WallpaperConfig other)
        {
            if (other is null) return false;
            if (WallpaperMode != other.WallpaperMode) return false;
            if (WallpaperSettings is null != other.WallpaperSettings is null) return false;
            if (WallpaperSettings is null) return true;
            if (WallpaperSettings.GetType() != other.WallpaperSettings.GetType()) return false;
            // Deep equality via JSON round-trip – good enough for profile comparison.
            return JsonConvert.SerializeObject(WallpaperSettings) ==
                   JsonConvert.SerializeObject(other.WallpaperSettings);
        }
        public override int GetHashCode() => (WallpaperMode, WallpaperSettings?.GetType()?.Name, MonitorWallpapers.Count).GetHashCode();
        public static bool operator ==(WallpaperConfig lhs, WallpaperConfig rhs)
            => lhs is null ? rhs is null : lhs.Equals(rhs);
        public static bool operator !=(WallpaperConfig lhs, WallpaperConfig rhs)
            => !(lhs == rhs);
    }

    // ---------------------------------------------------------------------------
    // Static wallpaper management: capture current state, apply, persist files.
    // Delegates capture and apply to the WindowsWallpaperWrapper library.
    // ---------------------------------------------------------------------------
    public static class Wallpaper
    {
        // -----------------------------------------------------------------------
        // Enumerations
        // -----------------------------------------------------------------------

        public enum Mode : int
        {
            Apply = 0,
            DoNothing = 1,
        }

        // -----------------------------------------------------------------------
        // Private helpers
        // -----------------------------------------------------------------------

        /// <summary>
        /// FNV-1a hash of a monitor's position and size, used to derive deterministic
        /// filenames for stored wallpaper images.
        /// </summary>
        private static string MonitorBoundsHash(WwwRect r)
        {
            unchecked
            {
                uint h = 2166136261u;
                h = (h ^ (uint)r.left)  * 16777619u;
                h = (h ^ (uint)r.top)   * 16777619u;
                h = (h ^ (uint)(r.right  - r.left)) * 16777619u;
                h = (h ^ (uint)(r.bottom - r.top))  * 16777619u;
                return h.ToString("x8");
            }
        }

        // -----------------------------------------------------------------------
        // Public API
        // -----------------------------------------------------------------------

        /// <summary>
        /// Snapshots the current wallpaper configuration by calling
        /// <see cref="WallpaperWrapper.GetCurrentWallpaperConfig"/>.
        /// Captures metadata and live image paths only — no files are copied at
        /// this stage. Call <see cref="SaveWallpaperFiles"/> (e.g. from
        /// <c>PreSave</c>) to copy images into permanent storage.
        /// Returns a <see cref="WallpaperConfig"/> ready to be stored on a
        /// <see cref="ProfileItem"/>.
        /// </summary>
        public static WallpaperConfig CaptureCurrentWallpaperConfig()
        {
            var config = new WallpaperConfig { WallpaperMode = Mode.Apply };
            try
            {
                config.WallpaperSettings = WallpaperWrapper.GetCurrentWallpaperConfig();
                SharedLogger.logger.Trace($"Wallpaper/CaptureCurrentWallpaperConfig: Captured BackgroundType={config.WallpaperSettings?.BackgroundType}, MonitorWallpapers={config.MonitorWallpapers.Count}.");
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"Wallpaper/CaptureCurrentWallpaperConfig: Exception capturing wallpaper configuration: {ex.Message}");
                config.WallpaperMode = Mode.Apply;
            }
            return config;
        }


        internal static WallpaperConfig Copy(WallpaperConfig config)
        {
            if (config == null)
                return null;

            JsonSerializerSettings settings = new JsonSerializerSettings
            {
                TypeNameHandling = TypeNameHandling.Auto,
                SerializationBinder = DisplayMagicianSerializationBinder.Instance,
            };
            return JsonConvert.DeserializeObject<WallpaperConfig>(JsonConvert.SerializeObject(config, settings), settings);
        }

        public static bool Matches(WallpaperConfig requested, WallpaperConfig current)
        {
            try
            {
                return MatchesCore(requested, current);
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Warn(ex, "Wallpaper/Matches: Could not compare the requested and current wallpaper settings.");
                return false;
            }
        }

        private static bool MatchesCore(WallpaperConfig requested, WallpaperConfig current)
        {
            if (requested?.WallpaperMode != Mode.Apply)
                return true;

            if (requested.WallpaperSettings == null || current?.WallpaperSettings == null)
                return false;

            if (requested.WallpaperSettings is not PictureWallpaperConfig wanted
                || current.WallpaperSettings is not PictureWallpaperConfig active)
                return requested.Equals(current);

            JObject wantedProperties = JObject.FromObject(wanted);
            JObject activeProperties = JObject.FromObject(active);
            wantedProperties.Remove(nameof(PictureWallpaperConfig.MonitorWallpapers));
            activeProperties.Remove(nameof(PictureWallpaperConfig.MonitorWallpapers));
            if (!JToken.DeepEquals(wantedProperties, activeProperties) || wanted.MonitorWallpapers.Count != active.MonitorWallpapers.Count)
                return false;

            List<MonitorWallpaperConfig> remaining = new List<MonitorWallpaperConfig>(active.MonitorWallpapers);
            foreach (MonitorWallpaperConfig monitor in wanted.MonitorWallpapers)
            {
                int match = remaining.FindIndex(candidate => MonitorMatches(monitor, candidate));
                if (match < 0 || !ImageMatches(monitor.WallpaperFilePath, remaining[match].WallpaperFilePath))
                    return false;
                remaining.RemoveAt(match);
            }
            return true;
        }

        private static bool MonitorMatches(MonitorWallpaperConfig wanted, MonitorWallpaperConfig active)
        {
            if (!string.IsNullOrEmpty(wanted.MonitorHardwareId) && !string.IsNullOrEmpty(active.MonitorHardwareId))
                return string.Equals(wanted.MonitorHardwareId, active.MonitorHardwareId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(wanted.MonitorConnectorId, active.MonitorConnectorId, StringComparison.OrdinalIgnoreCase);
            return wanted.MonitorBounds.Equals(active.MonitorBounds);
        }

        private static bool ImageMatches(string wanted, string current)
        {
            if (string.IsNullOrEmpty(wanted) || string.IsNullOrEmpty(current))
                return string.IsNullOrEmpty(wanted) && string.IsNullOrEmpty(current);

            try
            {
                using FileStream wantedFile = File.OpenRead(wanted);
                if (string.Equals(Path.GetFullPath(wanted), Path.GetFullPath(current), StringComparison.OrdinalIgnoreCase))
                    return true;
                using FileStream currentFile = File.OpenRead(current);
                return currentFile.Length == wantedFile.Length
                    && SHA256.HashData(wantedFile).AsSpan().SequenceEqual(SHA256.HashData(currentFile));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                SharedLogger.logger.Warn(ex, $"Wallpaper/ImageMatches: Could not compare {wanted} with {current}.");
                return false;
            }
        }

        /// <summary>Stages immutable wallpaper copies before the profile JSON is committed.</summary>
        public static void SaveWallpaperFiles(WallpaperConfig config, string storePath, string profileUUID)
        {
            if (config?.WallpaperSettings is not PictureWallpaperConfig picture)
                return;
            if (!Guid.TryParse(profileUUID, out Guid profileId))
                throw new InvalidDataException($"Invalid profile UUID {profileUUID}.");

            foreach (MonitorWallpaperConfig monitor in picture.MonitorWallpapers)
            {
                string source = monitor.WallpaperFilePath;
                if (string.IsNullOrEmpty(source))
                    continue;
                if (IsManagedFile(storePath, source) && File.Exists(source))
                    continue;

                Directory.CreateDirectory(storePath);
                string extension = Path.GetExtension(source);
                if (string.IsNullOrEmpty(extension))
                    extension = ".png";
                string destination = Path.Combine(storePath, $"wallpaper-{profileId:D}-{MonitorBoundsHash(monitor.MonitorBounds)}-{Guid.NewGuid():N}{extension}");
                File.Copy(source, destination, overwrite: false);
                monitor.WallpaperFilePath = destination;
            }
        }

        internal static bool IsManagedFile(string storePath, string fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName) || !Path.IsPathFullyQualified(fileName))
                return false;

            string fullPath = Path.GetFullPath(fileName);
            return string.Equals(Path.GetDirectoryName(fullPath), Path.GetFullPath(storePath), StringComparison.OrdinalIgnoreCase)
                && Regex.IsMatch(Path.GetFileName(fullPath), @"^wallpaper-[a-f0-9-]{32,36}-[a-f0-9]{8}(-[a-f0-9]{32})?\.[a-z0-9]+$", RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// Applies a previously captured <see cref="WallpaperConfig"/> to the
        /// desktop by calling
        /// <see cref="WallpaperWrapper.SetCurrentWallpaperConfig"/>.
        /// </summary>
        public static bool Apply(WallpaperConfig config)
        {
            if (config?.WallpaperSettings == null)
            {
                SharedLogger.logger.Warn("Wallpaper/Apply: Null WallpaperConfig or WallpaperSettings supplied, nothing to apply.");
                return false;
            }

            try
            {
                bool applied = WallpaperWrapper.SetCurrentWallpaperConfig(config.WallpaperSettings);
                if (!applied)
                    SharedLogger.logger.Warn($"Wallpaper/Apply: Windows could not fully apply BackgroundType={config.WallpaperSettings.BackgroundType}.");
                return applied;
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Error(ex, $"Wallpaper/Apply: Exception applying wallpaper configuration: {ex.Message}");
                return false;
            }
        }
    }
}

