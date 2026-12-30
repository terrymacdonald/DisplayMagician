using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text.RegularExpressions;
using NLog.Targets;
using System.Threading;
using System.Threading.Tasks;
using DisplayMagicianShared;
using System.Diagnostics;

namespace DisplayMagicianShared.Windows
{

    public class DisplayMonitorInfo
    {
        public string FriendlyName { get; set; }
        public ushort ManufacturerId { get; set; }
        public ushort ProductCodeId { get; set; }
        public string DevicePath { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ADVANCED_HDR_INFO_PER_PATH : IEquatable<ADVANCED_HDR_INFO_PER_PATH>
    {
        public LUID AdapterId;
        public uint Id;
        public DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO AdvancedColorInfo;
        public DISPLAYCONFIG_SDR_WHITE_LEVEL SDRWhiteLevel;

        public ADVANCED_HDR_INFO_PER_PATH()
        {
            AdapterId = new LUID();
            Id = 0;
            AdvancedColorInfo = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
            SDRWhiteLevel = new DISPLAYCONFIG_SDR_WHITE_LEVEL();
        }

        public override bool Equals(object obj) => obj is ADVANCED_HDR_INFO_PER_PATH other && this.Equals(other);
        public bool Equals(ADVANCED_HDR_INFO_PER_PATH other)
        {
            // AdapterId.Equals(other.AdapterId) && // Removed the AdapterId from the Equals, as it changes after reboot.
           //Id == other.Id && // Removed the ID too, as that changes if the user has a Clone!
           if(!AdvancedColorInfo.Equals(other.AdvancedColorInfo))
           {
                SharedLogger.logger.Trace($"ADVANCED_HDR_INFO_PER_PATH/Equals: Advanced Color Info is not equal.");
                return false;
           }
            if (!SDRWhiteLevel.Equals(other.SDRWhiteLevel))
            {
                SharedLogger.logger.Trace($"ADVANCED_HDR_INFO_PER_PATH/Equals: SDR White Level is not equal.");
                return false;
            }
            return true;
        }
        
        public override int GetHashCode()
        {
            return HashCode.Combine(AdvancedColorInfo, SDRWhiteLevel);
        }

        public static bool operator ==(ADVANCED_HDR_INFO_PER_PATH lhs, ADVANCED_HDR_INFO_PER_PATH rhs) => lhs.Equals(rhs);

        public static bool operator !=(ADVANCED_HDR_INFO_PER_PATH lhs, ADVANCED_HDR_INFO_PER_PATH rhs) => !(lhs == rhs);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAY_SOURCE : IEquatable<DISPLAY_SOURCE>
    {
        public LUID AdapterId;
        public UInt32 SourceId;
        public UInt32 TargetId;
        public string DevicePath;
        public DPIScalingInfo SourceDPIScalingInfo;

        public DISPLAY_SOURCE()
        {
            AdapterId = new LUID();
            SourceId = 0;
            TargetId = 0;
            DevicePath = string.Empty;
            SourceDPIScalingInfo = new DPIScalingInfo();
        }

        public override bool Equals(object obj) => obj is DISPLAY_SOURCE other && this.Equals(other);
        public bool Equals(DISPLAY_SOURCE other)
        {
            //SourceId.Equals(other.SourceId) &&  // Source ID needs to be ignored in this case, as windows moves the source ids around :(
            if (!TargetId.Equals(other.TargetId))
            {
                SharedLogger.logger.Trace($"DISPLAY_SOURCE/Equals: Target ID is not equal.");
                return false;
            }
            if (!string.Equals(DevicePath, other.DevicePath, StringComparison.OrdinalIgnoreCase))
            {
                string[] left = (DevicePath ?? string.Empty).Split('#');
                string[] right = (other.DevicePath ?? string.Empty).Split('#');
                // The instance can change. Keep the monitor model and device interface class in the comparison.
                if (left.Length != 4 || right.Length != 4 || !string.Equals(left[0], @"\\?\DISPLAY", StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(left[0], right[0], StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(left[1], right[1], StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(left[3], right[3], StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            if (!SourceDPIScalingInfo.Equals(other.SourceDPIScalingInfo)){
                SharedLogger.logger.Trace($"DISPLAY_SOURCE/Equals: Source DPI Scaling Info is not equal.");
                return false;
            }
            return true;
        }
        public override int GetHashCode()
        {
            string[] fields = DevicePath?.Split('#');
            string path = fields?.Length == 4 && string.Equals(fields[0], @"\\?\DISPLAY", StringComparison.OrdinalIgnoreCase)
                ? $"{fields[0]}#{fields[1]}#{fields[3]}" : DevicePath;
            return HashCode.Combine(TargetId, StringComparer.OrdinalIgnoreCase.GetHashCode(path ?? string.Empty), SourceDPIScalingInfo);
        }

        public static bool operator ==(DISPLAY_SOURCE lhs, DISPLAY_SOURCE rhs) => lhs.Equals(rhs);

        public static bool operator !=(DISPLAY_SOURCE lhs, DISPLAY_SOURCE rhs) => !(lhs == rhs);
    }

    internal readonly record struct WindowsMonitorTarget(DISPLAYCONFIG_PATH_INFO Path, string SourceName, DISPLAY_SOURCE Source, string AdapterPath, string SourceAdapterPath)
    {
        internal string DevicePath => Source.DevicePath ?? string.Empty;

        internal bool IsOnVendor(string vendor) => AdapterPath?.Split('#').ElementAtOrDefault(1)?.Split('&')
            .Contains(vendor, StringComparer.OrdinalIgnoreCase) == true;

        internal bool IsOnPciDevice(uint vendorId, uint deviceId, uint revision)
        {
            string[] parts = AdapterPath?.Split('#').ElementAtOrDefault(1)?.Split('&');
            return parts != null && parts.Contains($"VEN_{vendorId:X4}", StringComparer.OrdinalIgnoreCase)
                && parts.Contains($"DEV_{deviceId:X4}", StringComparer.OrdinalIgnoreCase)
                && parts.Contains($"REV_{revision:X2}", StringComparer.OrdinalIgnoreCase);
        }

        internal bool MatchesIdentifier(string identifier)
        {
            return string.Equals(AdapterPath, GetIdentifierAdapter(identifier), StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(AdapterPath);
        }

        internal string GetIdentifierAdapter(string identifier)
        {
            if (string.IsNullOrWhiteSpace(identifier))
                return null;

            string[] parts = identifier.Split('|', 6);
            if (parts.Length != 6 || parts[0] != "WINAPI" || string.IsNullOrWhiteSpace(DevicePath) || string.IsNullOrWhiteSpace(parts[1])
                || !uint.TryParse(parts[3], out uint id) || id != Path.TargetInfo.Id)
                return null;

            if (string.Equals(parts[4], DevicePath, StringComparison.OrdinalIgnoreCase))
                return parts[1];

            // Windows identifiers for external DisplayPort retain the device instance but mask the model.
            const string maskedModel = @"\\?\DISPLAY#_#";
            string[] pathParts = DevicePath.Split('#');
            return parts[4].StartsWith(maskedModel, StringComparison.OrdinalIgnoreCase) && pathParts.Length == 4
                && string.Equals(parts[4], $"{maskedModel}{pathParts[2]}#{pathParts[3]}", StringComparison.OrdinalIgnoreCase) ? parts[1] : null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWS_DISPLAY_CONFIG : IEquatable<WINDOWS_DISPLAY_CONFIG>
    {
        public Dictionary<ulong, string> DisplayAdapters;
        public DISPLAYCONFIG_PATH_INFO[] DisplayConfigPaths;
        public DISPLAYCONFIG_MODE_INFO[] DisplayConfigModes;
        public List<ADVANCED_HDR_INFO_PER_PATH> DisplayHDRStates;
        public Dictionary<string, GDI_DISPLAY_SETTING> GdiDisplaySettings;
        public Dictionary<Rect, TaskbarPosition> TaskbarPositions;
        public bool IsCloned;
        // Windows source names are used for live lookups. Compare the underlying monitor targets.
        public Dictionary<string, List<DISPLAY_SOURCE>> DisplaySources;
        public List<string> DisplayIdentifiers;

        public WINDOWS_DISPLAY_CONFIG()
        {
            DisplayAdapters = new Dictionary<ulong, string>();
            DisplayConfigPaths = Array.Empty<DISPLAYCONFIG_PATH_INFO>();
            DisplayConfigModes = Array.Empty<DISPLAYCONFIG_MODE_INFO>();
            DisplayHDRStates = new List<ADVANCED_HDR_INFO_PER_PATH>();
            GdiDisplaySettings = new Dictionary<string, GDI_DISPLAY_SETTING>();
            TaskbarPositions = new Dictionary<Rect, TaskbarPosition>();
            IsCloned = false;
            DisplaySources = new Dictionary<string, List<DISPLAY_SOURCE>>();
            DisplayIdentifiers = new List<string>();
        }

        // Windows can mirror the same desktop rectangle through separate sources, even across adapters.
        internal Dictionary<(ulong Adapter, uint Target), int> GetCloneGroupSizes()
        {
            var sizes = new Dictionary<(ulong, uint), int>();
            if (DisplayConfigPaths == null)
                return sizes;

            var sources = (DisplayConfigModes ?? Array.Empty<DISPLAYCONFIG_MODE_INFO>())
                .Where(mode => mode.InfoType == DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE)
                .ToLookup(mode => (mode.AdapterId.Value, mode.Id), mode => mode.SourceMode);

            var groups = DisplayConfigPaths
                .Where(path => (path.Flags & DISPLAYCONFIG_PATH_FLAGS.DISPLAYCONFIG_PATH_ACTIVE) != 0)
                .GroupBy(path =>
                {
                    var source = path.SourceInfo;
                    var mode = sources[(source.AdapterId.Value, source.Id)].FirstOrDefault();
                    if (mode.Width > 0 && mode.Height > 0)
                        return (Bounds: (mode.Position.X, mode.Position.Y, mode.Width, mode.Height), Adapter: 0UL, Id: 0U, Explicit: false);

                    // Topology-only paths may have a clone group or just an adapter-local source ID.
                    bool explicitGroup = (path.Flags & DISPLAYCONFIG_PATH_FLAGS.DISPLAYCONFIG_PATH_SUPPORT_VIRTUAL_MODE) != 0
                        && source.sourceModeInfoIdx == ushort.MaxValue && source.cloneGroupId != ushort.MaxValue;
                    return (Bounds: (0, 0, 0U, 0U), Adapter: explicitGroup ? 0UL : source.AdapterId.Value,
                        Id: explicitGroup ? (uint)source.cloneGroupId : source.Id, Explicit: explicitGroup);
                });

            foreach (var group in groups)
            {
                var targets = group.Select(path => (path.TargetInfo.AdapterId.Value, path.TargetInfo.Id)).Distinct().ToList();
                if (targets.Count > 1)
                    foreach (var target in targets)
                        sizes[target] = targets.Count;
            }
            return sizes;
        }

        public override bool Equals(object obj) => obj is WINDOWS_DISPLAY_CONFIG other && this.Equals(other);
        public bool Equals(WINDOWS_DISPLAY_CONFIG other) => Equals(other, remapped: false);

        private bool Equals(WINDOWS_DISPLAY_CONFIG other, bool remapped, bool verifiedTargets = false)
        {
            if (IsCloned != other.IsCloned)
            {
                SharedLogger.logger.Trace($"WINDOWS_DISPLAY_CONFIG/Equals: IsCloned is not equal.");
                return false;
            }
            if(!DisplayConfigPaths.SequenceEqual(other.DisplayConfigPaths))
            {
                SharedLogger.logger.Trace($"WINDOWS_DISPLAY_CONFIG/Equals: DisplayConfigPaths is not equal.");
                return false;
            }
            if (!DisplayConfigModes.SequenceEqual(other.DisplayConfigModes))
            {
                SharedLogger.logger.Trace($"WINDOWS_DISPLAY_CONFIG/Equals: DisplayConfigModes is not equal.");
                return false;
            }
           // The dictionary keys sometimes change after returning from NVIDIA Surround, so we need to only focus on comparing the values of the GDISettings.
           // Additionally, we had to disable the DEviceKey from the equality testing within the GDI library itself as that waould also change after changing back from NVIDIA surround
           // This still allows us to detect when refresh rates change, which will allow DisplayMagician to detect profile differences.
            bool gdiSettingsMatch = remapped
                ? CollectionComparer.EqualButDifferentOrder(GdiDisplaySettings.Values.Select(setting => (setting.IsEnabled, setting.IsPrimary, setting.DeviceMode)).ToList(),
                    other.GdiDisplaySettings.Values.Select(setting => (setting.IsEnabled, setting.IsPrimary, setting.DeviceMode)).ToList())
                : GdiSettingsMatchByTarget(other) || (!verifiedTargets && SourcesMatchByName(other)
                    && GdiDisplaySettings.Values.Select(setting => (setting.IsPrimary, setting))
                        .SequenceEqual(other.GdiDisplaySettings.Values.Select(setting => (setting.IsPrimary, setting))));
            if (!gdiSettingsMatch)
            {
                SharedLogger.logger.Trace($"WINDOWS_DISPLAY_CONFIG/Equals: GdiDisplaySettings is not equal.");
                return false;
            }
            // Compare display identifiers as an unordered set, normalizing them to ignore the
            // instance ID component that changes across reboots and topology transitions.
            if (!remapped && !verifiedTargets && !DisplayIdentifierSetsEqual(DisplayIdentifiers, other.DisplayIdentifiers))
            {
                SharedLogger.logger.Trace($"WINDOWS_DISPLAY_CONFIG/Equals: DisplayIdentifiers are not equal.");
                return false;
            }
            // Compare the setting we apply, on the target we apply it to. SDR white level is captured for diagnostics.
            if (!CollectionComparer.EqualButDifferentOrder(GetHdrSettingKeys(), other.GetHdrSettingKeys()))
            {
                SharedLogger.logger.Trace($"WINDOWS_DISPLAY_CONFIG/Equals: DisplayHDRStates is not equal.");
                return false;
            }

            if (remapped)
            {
                // The ephemeral Windows display names can change on a different adapter.
                var sources = DisplaySources.Values.SelectMany(group => group).ToLookup(source => (source.AdapterId, source.TargetId));
                var otherSources = other.DisplaySources.Values.SelectMany(group => group).ToLookup(source => (source.AdapterId, source.TargetId));
                return sources.Count == otherSources.Count && sources.All(group => group.SequenceEqual(otherSources[group.Key]));
            }

            if (GetMonitorTargets().Count == DisplayConfigPaths.Length && other.GetMonitorTargets().Count == other.DisplayConfigPaths.Length
                && DisplayConfigPaths.Length > 0)
                return MonitorTargetsMatch(other, requireExactDevicePaths: false);

            // Keep the exact source comparison for paths without enough target metadata.
            return SourcesMatchByName(other);
        }

        private bool SourcesMatchByName(WINDOWS_DISPLAY_CONFIG other) => DisplaySources.Count == other.DisplaySources.Count && DisplaySources.All(entry =>
                other.DisplaySources.TryGetValue(entry.Key, out List<DISPLAY_SOURCE> otherSources) && entry.Value.SequenceEqual(otherSources));

        // Older hybrid GPU captures can have a complete WINAPI identifier but no adapter
        // dictionary entry. Resolve each snapshot independently, without consulting live hardware.
        private Dictionary<ulong, string> GetComparisonAdapters()
        {
            var adapters = DisplayAdapters;
            if (DisplayIdentifiers == null || DisplayIdentifiers.Count == 0
                || DisplayConfigPaths.All(path => !string.IsNullOrWhiteSpace(adapters.GetValueOrDefault(path.TargetInfo.AdapterId.Value))))
                return adapters;

            var resolved = new Dictionary<ulong, string>(adapters);
            foreach (var target in GetMonitorTargets(adapters))
            {
                if (!string.IsNullOrWhiteSpace(target.AdapterPath))
                    continue;

                var matches = DisplayIdentifiers.Select(target.GetIdentifierAdapter).Where(path => path != null)
                    .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (matches.Length != 1)
                    return adapters;

                // All targets on one adapter must agree, and separate adapters cannot share an identity.
                ulong id = target.Path.TargetInfo.AdapterId.Value;
                string previous = resolved.GetValueOrDefault(id);
                if (string.IsNullOrWhiteSpace(previous))
                {
                    if (resolved.Values.Contains(matches[0], StringComparer.OrdinalIgnoreCase))
                        return adapters;
                    resolved[id] = matches[0];
                }
                else if (!string.Equals(previous, matches[0], StringComparison.OrdinalIgnoreCase))
                    return adapters;
            }
            return resolved;
        }

        internal List<WindowsMonitorTarget> GetMonitorTargets() => GetMonitorTargets(GetComparisonAdapters());

        private List<WindowsMonitorTarget> GetMonitorTargets(Dictionary<ulong, string> adapters)
        {
            var sources = DisplaySources.SelectMany(entry => entry.Value.Select(source => (Name: entry.Key, Source: source)))
                .ToLookup(entry => (entry.Source.AdapterId.Value, entry.Source.SourceId, entry.Source.TargetId));
            List<WindowsMonitorTarget> targets = new List<WindowsMonitorTarget>();
            foreach (DISPLAYCONFIG_PATH_INFO path in DisplayConfigPaths)
            {
                if ((path.Flags & DISPLAYCONFIG_PATH_FLAGS.DISPLAYCONFIG_PATH_ACTIVE) == 0)
                    continue;
                var matches = sources[(path.SourceInfo.AdapterId.Value, path.SourceInfo.Id, path.TargetInfo.Id)].ToList();
                if (matches.Count != 1)
                    continue;
                adapters.TryGetValue(path.TargetInfo.AdapterId.Value, out string adapterPath);
                adapters.TryGetValue(path.SourceInfo.AdapterId.Value, out string sourceAdapterPath);
                targets.Add(new WindowsMonitorTarget(path, matches[0].Name, matches[0].Source, adapterPath, sourceAdapterPath));
            }
            return targets;
        }

        internal bool MonitorTargetsMatch(WINDOWS_DISPLAY_CONFIG other, bool requireExactDevicePaths)
        {
            List<WindowsMonitorTarget> targets = GetMonitorTargets();
            List<WindowsMonitorTarget> others = other.GetMonitorTargets();
            if (targets.Count == 0 || targets.Count != DisplayConfigPaths.Length || others.Count != other.DisplayConfigPaths.Length
                || targets.Count != others.Count)
                return false;

            foreach (WindowsMonitorTarget target in targets)
            {
                int index = others.FindIndex(candidate => target.Path.TargetInfo.Id == candidate.Path.TargetInfo.Id
                    && !string.IsNullOrWhiteSpace(target.AdapterPath) && !string.IsNullOrWhiteSpace(target.SourceAdapterPath)
                    && string.Equals(target.AdapterPath, candidate.AdapterPath, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(target.SourceAdapterPath, candidate.SourceAdapterPath, StringComparison.OrdinalIgnoreCase));
                if (index < 0 || others.Count(candidate => candidate.Path.TargetInfo.Id == target.Path.TargetInfo.Id
                    && string.Equals(target.AdapterPath, candidate.AdapterPath, StringComparison.OrdinalIgnoreCase)) != 1
                    || !target.Source.Equals(others[index].Source)
                    || (requireExactDevicePaths && (string.IsNullOrWhiteSpace(target.DevicePath)
                        || !string.Equals(target.DevicePath, others[index].DevicePath, StringComparison.OrdinalIgnoreCase))))
                    return false;
                others.RemoveAt(index);
            }
            return true;
        }

        private bool GdiSettingsMatchByTarget(WINDOWS_DISPLAY_CONFIG other)
        {
            if (GdiDisplaySettings.Count != other.GdiDisplaySettings.Count || !MonitorTargetsMatch(other, requireExactDevicePaths: true))
                return false;
            if (GdiDisplaySettings.Count == 0)
                return true;
            var ownModes = GdiDisplaySettings.Values.ToLookup(mode => mode.Device.DeviceName, StringComparer.OrdinalIgnoreCase);
            var otherModes = other.GdiDisplaySettings.Values.ToLookup(mode => mode.Device.DeviceName, StringComparer.OrdinalIgnoreCase);
            List<WindowsMonitorTarget> targets = GetMonitorTargets();
            List<WindowsMonitorTarget> others = other.GetMonitorTargets();
            if (targets.Select(target => target.SourceName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != GdiDisplaySettings.Count
                || others.Select(target => target.SourceName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != other.GdiDisplaySettings.Count)
                return false;

            foreach (WindowsMonitorTarget target in targets)
            {
                var matchedTargets = others.Where(candidate => target.Path.TargetInfo.Id == candidate.Path.TargetInfo.Id
                    && string.Equals(target.AdapterPath, candidate.AdapterPath, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matchedTargets.Count != 1)
                    return false;
                WindowsMonitorTarget matched = matchedTargets[0];
                var expectedModes = ownModes[target.SourceName].ToList();
                var actualModes = otherModes[matched.SourceName].ToList();
                if (expectedModes.Count != 1 || actualModes.Count != 1 || expectedModes[0].IsPrimary != actualModes[0].IsPrimary
                    || !expectedModes[0].Equals(actualModes[0]))
                    return false;
            }
            return true;
        }

        internal bool MatchesIntelCombinedLayout(WINDOWS_DISPLAY_CONFIG actual, IEnumerable<DisplayMagicianShared.Intel.INTEL_ADAPTER> combinedAdapters)
        {
            var actualTargets = actual.GetMonitorTargets();
            var sources = actual.DisplaySources.ToDictionary(entry => entry.Key, entry => entry.Value.ToList(), StringComparer.Ordinal);
            bool normalized = false;
            foreach (WindowsMonitorTarget expected in GetMonitorTargets())
            {
                if (!combinedAdapters.Any(adapter => adapter.IsCombinedDisplay
                    && adapter.CombinedDisplay.CombinedDisplayOutputWindowsDisplayEncoderId == expected.Path.TargetInfo.Id
                    && expected.IsOnPciDevice(adapter.AdapterProperties.PciVendorId, adapter.AdapterProperties.PciDeviceId, adapter.AdapterProperties.RevId)))
                    continue;

                var matches = actualTargets.Where(target => target.Path.TargetInfo.Id == expected.Path.TargetInfo.Id
                    && string.Equals(target.AdapterPath, expected.AdapterPath, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count != 1)
                    continue;

                WindowsMonitorTarget observed = matches[0];
                string[] leftPath = expected.DevicePath.Split('#');
                string[] rightPath = observed.DevicePath.Split('#');
                // IGCL can recreate the synthetic monitor model when the same combined output is enabled again.
                if (leftPath.Length != 4 || rightPath.Length != 4 || !string.Equals(leftPath[0], @"\\?\DISPLAY", StringComparison.OrdinalIgnoreCase)
                    || leftPath[1].Equals(rightPath[1], StringComparison.OrdinalIgnoreCase)
                    || !new[] { leftPath[0], leftPath[2], leftPath[3] }.SequenceEqual(new[] { rightPath[0], rightPath[2], rightPath[3] }, StringComparer.OrdinalIgnoreCase))
                    continue;

                List<DISPLAY_SOURCE> group = sources[observed.SourceName];
                int index = group.FindIndex(source => source.AdapterId == observed.Source.AdapterId && source.SourceId == observed.Source.SourceId
                    && source.TargetId == observed.Source.TargetId && string.Equals(source.DevicePath, observed.DevicePath, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    DISPLAY_SOURCE source = group[index];
                    source.DevicePath = expected.DevicePath;
                    group[index] = source;
                    normalized = true;
                }
            }
            actual.DisplaySources = sources;
            return normalized && Equals(actual);
        }

        private List<(string AdapterPath, ulong AdapterId, uint TargetId, bool Enabled)> GetHdrSettingKeys()
        {
            Dictionary<ulong, string> adapters = GetComparisonAdapters();
            return DisplayHDRStates.Select(state =>
            {
                string adapterPath = adapters?.GetValueOrDefault(state.AdapterId.Value);
                return string.IsNullOrWhiteSpace(adapterPath)
                    ? (string.Empty, state.AdapterId.Value, state.Id, state.AdvancedColorInfo.AdvancedColorEnabled)
                    : (adapterPath.ToUpperInvariant(), 0UL, state.Id, state.AdvancedColorInfo.AdvancedColorEnabled);
            }).ToList();
        }

        internal bool MatchesVerifiedLayout(WINDOWS_DISPLAY_CONFIG actual)
        {
            return MonitorTargetsMatch(actual, requireExactDevicePaths: true) && Equals(actual, remapped: false, verifiedTargets: true);
        }

        internal bool MatchesRemappedLayout(WINDOWS_DISPLAY_CONFIG actual)
        {
            var expectedTargets = DisplayConfigPaths.Select(path => (path.SourceInfo.AdapterId.Value, path.TargetInfo.AdapterId.Value, path.TargetInfo.Id)).ToHashSet();
            var actualTargets = actual.DisplayConfigPaths.Select(path => (path.SourceInfo.AdapterId.Value, path.TargetInfo.AdapterId.Value, path.TargetInfo.Id));
            if (!expectedTargets.SetEquals(actualTargets))
                return false;

            // The live endpoints identify the displays after remapping. Saved identifiers embed the old hardware path.
            return Equals(actual, remapped: true);
        }

        public override int GetHashCode()
        {
            HashCode hash = new HashCode();
            hash.Add(IsCloned);
            hash.Add(CollectionComparer.SequenceHash(DisplayConfigPaths));
            hash.Add(CollectionComparer.SequenceHash(DisplayConfigModes));

            // GDI settings can match by target even when the source names and order differ.
            foreach (int mode in GdiDisplaySettings.Values.Select(setting => HashCode.Combine(setting.IsPrimary, setting)).Order())
                hash.Add(mode);

            // EqualButDifferentOrder checks the count and membership, ignoring duplicate distribution.
            // Use the same HDR keys as equality, excluding the temporary adapter ID.
            hash.Add(DisplayHDRStates.Count);
            foreach (var key in GetHdrSettingKeys().Select(key => (key.AdapterPath, key.TargetId, key.Enabled)).Distinct()
                .OrderBy(key => key.AdapterPath, StringComparer.Ordinal).ThenBy(key => key.TargetId).ThenBy(key => key.Enabled))
                hash.Add(key);

            foreach (string id in DisplayIdentifiers.Select(NormalizeDisplayIdentifierForEquality).OrderBy(id => id, StringComparer.Ordinal))
                hash.Add(id);
            return hash.ToHashCode();
        }

        private static string NormalizeDisplayIdentifierForEquality(string displayIdentifier)
        {
            if (string.IsNullOrWhiteSpace(displayIdentifier))
                return string.Empty;

            string[] fields = displayIdentifier.Split('|', 6);
            if (fields.Length == 6 && string.Equals(fields[0], "WINAPI", StringComparison.OrdinalIgnoreCase))
            {
                string[] path = fields[4].Split('#');
                if (path.Length == 4 && string.Equals(path[0], @"\\?\DISPLAY", StringComparison.OrdinalIgnoreCase))
                    fields[4] = $"{path[0]}#{path[1]}#{path[3]}";
                return string.Join("|", fields).ToUpperInvariant();
            }
            return displayIdentifier.ToUpperInvariant();
        }

        private static bool DisplayIdentifierSetsEqual(List<string> left, List<string> right)
        {
            if (ReferenceEquals(left, right))
                return true;
            if (left == null || right == null)
                return false;
            if (left.Count != right.Count)
                return false;

            return left.Select(NormalizeDisplayIdentifierForEquality).OrderBy(id => id, StringComparer.Ordinal)
                .SequenceEqual(right.Select(NormalizeDisplayIdentifierForEquality).OrderBy(id => id, StringComparer.Ordinal));
        }
        public static bool operator ==(WINDOWS_DISPLAY_CONFIG lhs, WINDOWS_DISPLAY_CONFIG rhs) => lhs.Equals(rhs);

        public static bool operator !=(WINDOWS_DISPLAY_CONFIG lhs, WINDOWS_DISPLAY_CONFIG rhs) => !(lhs == rhs);
    }

    public class WinLibrary : IDisposable
    {

        // Static members are 'eagerly initialized', that is, 
        // immediately when class is loaded for the first time.
        // .NET guarantees thread safety for static initialization
        private static readonly object PciVendorCacheLock = new object();
        private static List<string> _cachedPciVideoCardVendors;
        private static WinLibrary _instance = new WinLibrary();

        private bool _initialised = false;
        private WINDOWS_DISPLAY_CONFIG? _activeDisplayConfig;
        public List<string> _allConnectedDisplayIdentifiers = new List<string>();

        // To detect redundant calls
        private bool _disposed = false;

        // Instantiate a SafeHandle instance.
        private SafeHandle _safeHandle = new SafeFileHandle(IntPtr.Zero, true);

        public WinLibrary()
        {
            SharedLogger.logger.Trace("WinLibrary/WinLibrary: Intialising Windows CCD library interface");
            _initialised = true;

        }

        ~WinLibrary()
        {
            // The WinLibrary was initialised, but doesn't need to be freed.
            SharedLogger.logger.Trace("WinLibrary/~WinLibrary: Destroying Windows CCD library interface");
            Dispose(false);
        }

        // Public implementation of Dispose pattern callable by consumers.
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        // Protected implementation of Dispose pattern.
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            if (disposing)
            {
                // Dispose managed state (managed objects).
                _safeHandle?.Dispose();
            }

            _disposed = true;
        }


        public bool IsInstalled
        {
            get
            {
                return _initialised;
            }
        }

        public WINDOWS_DISPLAY_CONFIG ActiveDisplayConfig
        {
            get
            {
                if (!_activeDisplayConfig.HasValue)
                    UpdateActiveConfig();
                return _activeDisplayConfig ?? CreateDefaultConfig();
            }
        }

        public List<string> CurrentDisplayIdentifiers
        {
            get
            {
                return ActiveDisplayConfig.DisplayIdentifiers;
            }
        }

        public static WinLibrary GetLibrary()
        {
            return _instance;
        }

        public WINDOWS_DISPLAY_CONFIG CreateDefaultConfig()
        {
            WINDOWS_DISPLAY_CONFIG myDefaultConfig = new WINDOWS_DISPLAY_CONFIG();

            // Fill in the minimal amount we need to avoid null references
            // so that we won't break json.net when we save a default config

            // THIS IS ALL TAKEN CARE OF IN THE STRUCT CONSTRUCTORS NOW \o/ yay!
            /*myDefaultConfig.DisplayAdapters = new Dictionary<ulong, string>();
            myDefaultConfig.DisplayConfigModes = new DISPLAYCONFIG_MODE_INFO[0];
            myDefaultConfig.DisplayConfigPaths = new DISPLAYCONFIG_PATH_INFO[0];
            myDefaultConfig.DisplayHDRStates = new List<ADVANCED_HDR_INFO_PER_PATH>();
            myDefaultConfig.DisplayIdentifiers = new List<string>();
            myDefaultConfig.DisplaySources = new Dictionary<string, List<DISPLAY_SOURCE>>();
            myDefaultConfig.GdiDisplaySettings = new Dictionary<string, GDI_DISPLAY_SETTING>();
            myDefaultConfig.IsCloned = false;*/

            return myDefaultConfig;
        }

        public Dictionary<ulong, ulong> GetAdapterIdMap(WINDOWS_DISPLAY_CONFIG savedDisplayConfig)
        {
            TryPrepareDisplayConfig(savedDisplayConfig, out _, out Dictionary<ulong, ulong> adapterMap, out _);
            return adapterMap;
        }

        public void PatchWindowsDisplayConfig(ref WINDOWS_DISPLAY_CONFIG savedDisplayConfig)
        {
            if (TryPrepareDisplayConfig(savedDisplayConfig, out WINDOWS_DISPLAY_CONFIG prepared, out _, out _))
                savedDisplayConfig = prepared;
        }

        public void PatchWindowsDisplayConfig(ref WINDOWS_DISPLAY_CONFIG savedDisplayConfig, Dictionary<ulong, ulong> adapterOldToNewMap)
        {
            if (TryPrepareDisplayConfig(savedDisplayConfig, out WINDOWS_DISPLAY_CONFIG prepared, out Dictionary<ulong, ulong> resolvedMap, out _)
                && resolvedMap.All(entry => adapterOldToNewMap.TryGetValue(entry.Key, out ulong adapter) && adapter == entry.Value))
                savedDisplayConfig = prepared;
        }

        internal bool TryPrepareDisplayConfig(WINDOWS_DISPLAY_CONFIG saved, out WINDOWS_DISPLAY_CONFIG prepared,
            out Dictionary<ulong, ulong> adapterMap, out bool usedFallback)
        {
            prepared = saved;
            adapterMap = new Dictionary<ulong, ulong>();
            Dictionary<ulong, string> currentAdapters = GetAllAdapterIDs(out DISPLAYCONFIG_PATH_INFO[] currentPaths);
            var savedSources = saved.DisplaySources.Values.Where(sources => sources != null).SelectMany(sources => sources).ToArray();
            var requiredAdapters = saved.DisplayConfigPaths.SelectMany(path => new[] { path.SourceInfo.AdapterId.Value, path.TargetInfo.AdapterId.Value })
                .Concat(saved.DisplayConfigModes.Select(mode => mode.AdapterId.Value))
                .Concat(saved.DisplayHDRStates.Select(hdr => hdr.AdapterId.Value))
                .Concat(saved.DisplayHDRStates.Where(hdr => hdr.AdvancedColorInfo.Header.Size != 0).Select(hdr => hdr.AdvancedColorInfo.Header.AdapterId.Value))
                .Concat(saved.DisplayHDRStates.Where(hdr => hdr.SDRWhiteLevel.Header.Size != 0).Select(hdr => hdr.SDRWhiteLevel.Header.AdapterId.Value))
                .Concat(savedSources.Select(source => source.AdapterId.Value)).ToHashSet();

            var monitorPaths = new Dictionary<(ulong Adapter, uint Target), string>();
            usedFallback = requiredAdapters.Any(id => !saved.DisplayAdapters.TryGetValue(id, out string name) || string.IsNullOrWhiteSpace(name)
                || currentAdapters.Values.Count(current => string.Equals(current, name, StringComparison.OrdinalIgnoreCase)) != 1);
            if (usedFallback)
            {
                foreach (var path in currentPaths)
                {
                    var target = (path.TargetInfo.AdapterId.Value, path.TargetInfo.Id);
                    if (monitorPaths.ContainsKey(target))
                        continue;

                    var deviceName = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    deviceName.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                    deviceName.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
                    deviceName.Header.AdapterId = path.TargetInfo.AdapterId;
                    deviceName.Header.Id = path.TargetInfo.Id;
                    var status = CCDImport.DisplayConfigGetDeviceInfo(ref deviceName);
                    monitorPaths[target] = status == WIN32STATUS.ERROR_SUCCESS ? deviceName.MonitorDevicePath : null;
                }
            }

            if (!TryResolveAdapterIds(saved, requiredAdapters, savedSources, currentAdapters, currentPaths, monitorPaths, out var resolved))
                return false;

            WINDOWS_DISPLAY_CONFIG candidate = RemapDisplayConfig(saved, currentAdapters, resolved, monitorPaths);
            if (usedFallback)
            {
                // Vendor topology changes can create new paths. Validate inferred paths before calling any vendor setters.
                const SDC baseFlags = SDC.SDC_VALIDATE | SDC.SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC.SDC_ALLOW_CHANGES;
                SDC flags = baseFlags;
                if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
                    flags |= SDC.SDC_VIRTUAL_MODE_AWARE | SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE;
                uint pathCount = (uint)candidate.DisplayConfigPaths.Length;
                uint modeCount = (uint)candidate.DisplayConfigModes.Length;
                var status = CCDImport.SetDisplayConfig(pathCount, candidate.DisplayConfigPaths, modeCount, candidate.DisplayConfigModes, flags);
                if (flags != baseFlags && (status == WIN32STATUS.ERROR_INVALID_PARAMETER || status == WIN32STATUS.ERROR_NOT_SUPPORTED))
                    status = CCDImport.SetDisplayConfig(pathCount, candidate.DisplayConfigPaths, modeCount, candidate.DisplayConfigModes, baseFlags);
                if (status != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Warn($"WinLibrary/TryPrepareDisplayConfig: Windows rejected the remapped layout during validation ({status}).");
                    return false;
                }
            }

            prepared = candidate;
            adapterMap = resolved;
            return true;
        }

        private static WINDOWS_DISPLAY_CONFIG RemapDisplayConfig(WINDOWS_DISPLAY_CONFIG saved, Dictionary<ulong, string> currentAdapters,
            Dictionary<ulong, ulong> resolved, Dictionary<(ulong Adapter, uint Target), string> monitorPaths)
        {
            WINDOWS_DISPLAY_CONFIG candidate = saved;
            candidate.DisplayAdapters = currentAdapters;
            candidate.DisplayConfigPaths = saved.DisplayConfigPaths.Select(path =>
            {
                path.SourceInfo.AdapterId = AdapterValueToLUID(resolved[path.SourceInfo.AdapterId.Value]);
                path.TargetInfo.AdapterId = AdapterValueToLUID(resolved[path.TargetInfo.AdapterId.Value]);
                return path;
            }).ToArray();
            candidate.DisplayConfigModes = saved.DisplayConfigModes.Select(mode =>
            {
                mode.AdapterId = AdapterValueToLUID(resolved[mode.AdapterId.Value]);
                return mode;
            }).ToArray();
            candidate.DisplayHDRStates = saved.DisplayHDRStates.Select(hdr =>
            {
                hdr.AdapterId = AdapterValueToLUID(resolved[hdr.AdapterId.Value]);
                if (resolved.TryGetValue(hdr.AdvancedColorInfo.Header.AdapterId.Value, out ulong colorAdapter))
                    hdr.AdvancedColorInfo.Header.AdapterId = AdapterValueToLUID(colorAdapter);
                if (resolved.TryGetValue(hdr.SDRWhiteLevel.Header.AdapterId.Value, out ulong whiteLevelAdapter))
                    hdr.SDRWhiteLevel.Header.AdapterId = AdapterValueToLUID(whiteLevelAdapter);
                return hdr;
            }).ToList();
            candidate.DisplaySources = saved.DisplaySources.Where(entry => entry.Value?.Count > 0).ToDictionary(entry => entry.Key, entry => entry.Value.Select(source =>
            {
                ulong sourceAdapter = resolved[source.AdapterId.Value];
                var sourceId = source.SourceId;
                var targetId = source.TargetId;
                var targets = candidate.DisplayConfigPaths.Where(path => path.SourceInfo.AdapterId.Value == sourceAdapter
                    && path.SourceInfo.Id == sourceId && path.TargetInfo.Id == targetId).Select(path => path.TargetInfo.AdapterId.Value).Distinct().ToArray();
                if (targets.Length == 1 && monitorPaths.TryGetValue((targets[0], targetId), out string devicePath) && !string.IsNullOrEmpty(devicePath))
                    source.DevicePath = devicePath;
                source.AdapterId = AdapterValueToLUID(sourceAdapter);
                return source;
            }).ToList());
            return candidate;
        }

        internal static bool TryResolveAdapterIds(WINDOWS_DISPLAY_CONFIG saved, HashSet<ulong> requiredAdapters, DISPLAY_SOURCE[] savedSources,
            Dictionary<ulong, string> currentAdapters, DISPLAYCONFIG_PATH_INFO[] currentPaths,
            Dictionary<(ulong Adapter, uint Target), string> monitorPaths, out Dictionary<ulong, ulong> resolved)
        {
            resolved = new Dictionary<ulong, ulong>();
            var inferred = new HashSet<ulong>();
            bool singleAdapter = requiredAdapters.Count == 1 && currentAdapters.Count == 1;
            foreach (ulong savedId in requiredAdapters)
            {
                if (!saved.DisplayAdapters.TryGetValue(savedId, out string identity) || string.IsNullOrWhiteSpace(identity))
                    continue;
                var matches = currentAdapters.Where(adapter => string.Equals(adapter.Value, identity, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length == 1)
                    resolved[savedId] = matches[0].Key;
            }

            inferred.UnionWith(requiredAdapters);
            inferred.ExceptWith(resolved.Keys);
            if (singleAdapter && inferred.Count == 1)
                resolved[inferred.Single()] = currentAdapters.Keys.Single();

            foreach (var savedPath in saved.DisplayConfigPaths)
            {
                ulong sourceAdapter = savedPath.SourceInfo.AdapterId.Value;
                ulong targetAdapter = savedPath.TargetInfo.AdapterId.Value;
                if (!inferred.Contains(sourceAdapter) && !inferred.Contains(targetAdapter))
                    continue;

                string[] savedMonitors = savedSources.Where(source => source.AdapterId.Value == sourceAdapter
                    && source.SourceId == savedPath.SourceInfo.Id && source.TargetId == savedPath.TargetInfo.Id
                    && !string.IsNullOrWhiteSpace(source.DevicePath))
                    .Select(source => source.DevicePath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var liveMonitors = monitorPaths.Where(monitor => savedMonitors.Contains(monitor.Value, StringComparer.OrdinalIgnoreCase)).Select(monitor => monitor.Key).ToArray();
                if (savedMonitors.Length > 1 || liveMonitors.Length > 1 || (!singleAdapter && liveMonitors.Length != 1))
                {
                    SharedLogger.logger.Warn($"WinLibrary/TryResolveAdapterIds: No unique monitor match for saved adapter {targetAdapter}, target {savedPath.TargetInfo.Id}.");
                    return false;
                }

                bool sourceKnown = resolved.TryGetValue(sourceAdapter, out ulong currentSource);
                bool targetKnown = resolved.TryGetValue(targetAdapter, out ulong currentTarget);
                var matches = currentPaths.Where(path => path.SourceInfo.Id == savedPath.SourceInfo.Id && path.TargetInfo.Id == savedPath.TargetInfo.Id
                    && (!sourceKnown || path.SourceInfo.AdapterId.Value == currentSource)
                    && (!targetKnown || path.TargetInfo.AdapterId.Value == currentTarget)
                    && (sourceAdapter != targetAdapter || path.SourceInfo.AdapterId == path.TargetInfo.AdapterId)
                    && (liveMonitors.Length == 0 || (path.TargetInfo.AdapterId.Value, path.TargetInfo.Id) == liveMonitors[0]))
                    .Select(path => (Source: path.SourceInfo.AdapterId.Value, Target: path.TargetInfo.AdapterId.Value)).Distinct().ToArray();
                if (matches.Length != 1)
                {
                    SharedLogger.logger.Warn($"WinLibrary/TryResolveAdapterIds: No compatible path for saved source {sourceAdapter}/{savedPath.SourceInfo.Id} and target {targetAdapter}/{savedPath.TargetInfo.Id}.");
                    return false;
                }
                resolved[sourceAdapter] = matches[0].Source;
                resolved[targetAdapter] = matches[0].Target;
            }

            if (resolved.Count == requiredAdapters.Count && resolved.Values.Distinct().Count() == resolved.Count)
                return true;

            SharedLogger.logger.Warn($"WinLibrary/TryResolveAdapterIds: Could not uniquely map all saved adapters ({string.Join(", ", requiredAdapters)}) to current adapters ({string.Join(", ", currentAdapters.Keys)}).");
            return false;
        }

        public DPIScalingInfo GetDPISettings(LUID pathSourceAdapterId, uint pathSourceId,  uint pathTargetId)
        {

            DPIScalingInfo sourceDPIScalingInfo = new DPIScalingInfo();
            DISPLAYCONFIG_SOURCE_DPI_SCALE_GET displayScalingInfo = new DISPLAYCONFIG_SOURCE_DPI_SCALE_GET();
            displayScalingInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_DPI_SCALE;
            displayScalingInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>(); ;
            displayScalingInfo.Header.AdapterId = pathSourceAdapterId;
            displayScalingInfo.Header.Id = pathSourceId;
            WIN32STATUS err = CCDImport.DisplayConfigGetDeviceInfo(ref displayScalingInfo);
            if (Marshal.SizeOf(displayScalingInfo)!= 0x20)
            {
                SharedLogger.logger.Warn($"WinLibrary/GetDPISettings: The size of the DPI structure returned from windows API is not 32 (0x20). It looks like windows has updated it's API, so this needs checking!");
            }

            if (err == WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Trace($"WinLibrary/GetDPISettings: Found Windows DPI scaling value for source {pathSourceId} is {displayScalingInfo.CurrrentScaleRel}.");
                // We just got a relative identifier for the scaling, but we need to derive the absolute value from it n order to be able to store it.
                // First up we make sure the value is within the limits of what the OS can show
                if (displayScalingInfo.CurrrentScaleRel < displayScalingInfo.MinScaleRel)
                {
                    displayScalingInfo.CurrrentScaleRel = displayScalingInfo.MinScaleRel;
                }
                else if (displayScalingInfo.CurrrentScaleRel > displayScalingInfo.MaxScaleRel)
                {
                    displayScalingInfo.CurrrentScaleRel = displayScalingInfo.MaxScaleRel;
                }

                Int32 minAbs = Math.Abs((int)displayScalingInfo.MinScaleRel);
                if (CCDImport.DPI_VALUE_LIST.Length >= (minAbs + displayScalingInfo.MaxScaleRel + 1))
                {//all ok
                    sourceDPIScalingInfo.Minimum = CCDImport.DPI_VALUE_LIST[minAbs + displayScalingInfo.MinScaleRel];
                    sourceDPIScalingInfo.Current = CCDImport.DPI_VALUE_LIST[minAbs + displayScalingInfo.CurrrentScaleRel];
                    sourceDPIScalingInfo.Recommended = CCDImport.DPI_VALUE_LIST[minAbs];
                    sourceDPIScalingInfo.Maximum = CCDImport.DPI_VALUE_LIST[minAbs + displayScalingInfo.MaxScaleRel];
                    SharedLogger.logger.Trace($"WinLibrary/GetDPISettings: Display {pathTargetId} is currently set to DPI value {sourceDPIScalingInfo.Current} and the DPI value recommended is {sourceDPIScalingInfo.Recommended}. The current DPI value offset is {displayScalingInfo.CurrrentScaleRel}");
                }
                else
                {
                    // Warning! The information returned from windows is different to what we were expecting.
                    SharedLogger.logger.Warn($"WinLibrary/GetDPISettings: WARNING - Windows DPI Scaling info returned from windows is different from its expected values for display {pathTargetId}.");
                }
            }
            else
            {
                SharedLogger.logger.Warn($"WinLibrary/GetDPISettings: WARNING - Unable to get Windows DPI Scaling value for display {pathTargetId}.");
            }
            return sourceDPIScalingInfo;
        }

        public bool SetDPISettings(LUID pathSourceAdapterId, uint pathSourceId, uint pathTargetId, DPIScalingInfo suppliedDPIScalingInfo)
        {
            // Get the current settigns as we stand so we know how much we need to adjust by
            DPIScalingInfo currentDPIScalingInfo = GetDPISettings(pathSourceAdapterId, pathSourceId, pathTargetId);

            // Skip doing anything if we're the same DPI!
            if (suppliedDPIScalingInfo.Current == 0)
            {
                SharedLogger.logger.Trace($"WinLibrary/SetDPISettings: DPI setting is not supported for display {pathTargetId}.");
                return true;
            }

            // Skip doing anything if we're the same DPI!
            if (suppliedDPIScalingInfo.Current == currentDPIScalingInfo.Current)
            {
                return true;
            }

            // Otherwise we need to figure out how how much relative scaling we need to do

            if (suppliedDPIScalingInfo.Current < currentDPIScalingInfo.Minimum)
            {
                suppliedDPIScalingInfo.Current = currentDPIScalingInfo.Minimum;
            }
            else if (suppliedDPIScalingInfo.Current > currentDPIScalingInfo.Maximum)
            {
                suppliedDPIScalingInfo.Current = currentDPIScalingInfo.Maximum;
            }

            // Get the indexes of the array items that we want  - the location of the value we want to set, and location of the recommended value
            int idxDPIValueWeWant = -1;
            int idxDPIRecommendedValue = -1;

            for (int i=0; i < CCDImport.DPI_VALUE_LIST.Length; i++)
            {
                if (CCDImport.DPI_VALUE_LIST[i] == suppliedDPIScalingInfo.Current)
                {
                    idxDPIValueWeWant = i;
                }
                if (CCDImport.DPI_VALUE_LIST[i] == currentDPIScalingInfo.Recommended)
                {
                    idxDPIRecommendedValue = i;
                }
            }

            if ((idxDPIValueWeWant == -1) || (idxDPIRecommendedValue == -1))
            {
                // Didn't manage to find the entries in the list, so there is something wrong!
                SharedLogger.logger.Warn($"WinLibrary/SetDPISettings: WARNING - Cannot find the DPI settings supplied in our known list of DPI settings for display {pathTargetId}. We were looking for {suppliedDPIScalingInfo.Current} in the following list {String.Join(",",CCDImport.DPI_VALUE_LIST)}");
                return false;
            }

            // Now calculate the all important relative scaling value we need to actually make the change
            int dpiRelativeVal = idxDPIValueWeWant - idxDPIRecommendedValue;
            SharedLogger.logger.Trace($"WinLibrary/SetDPISettings: Found the DPI value we want ({suppliedDPIScalingInfo.Current}) is at index {idxDPIValueWeWant}, and the value of the current recommended ({currentDPIScalingInfo.Recommended}) is at index {idxDPIRecommendedValue} for display {pathTargetId}. The DPI relative value we need is therefore {dpiRelativeVal}.");

            // We only need to set the source on the first display source
            // Set the Windows Scaling DPI per source
            DISPLAYCONFIG_SOURCE_DPI_SCALE_SET displayScalingInfo = new DISPLAYCONFIG_SOURCE_DPI_SCALE_SET();
            displayScalingInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_SET_DPI_SCALE;
            displayScalingInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DPI_SCALE_SET>(); ;
            displayScalingInfo.Header.AdapterId = pathSourceAdapterId;
            displayScalingInfo.Header.Id = pathSourceId;
            displayScalingInfo.ScaleRel = dpiRelativeVal;
            WIN32STATUS err = CCDImport.DisplayConfigSetDeviceInfo(ref displayScalingInfo);
            if (err == WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Trace($"WinLibrary/SetDPISettings: Successfully set the DPI relative value for source {pathSourceId} to {displayScalingInfo.ScaleRel} ({suppliedDPIScalingInfo.Current}).");
                return true;
            }
            else
            {
                SharedLogger.logger.Warn($"WinLibrary/SetDPISettings: WARNING - Unable to set DPI relative value for source {pathSourceId} to {displayScalingInfo.ScaleRel} ({suppliedDPIScalingInfo.Current}).");
                return false;

            }

        }

        public bool UpdateActiveConfig() => UpdateActiveConfig(out _, collectConnectedIdentifiers: false);

        internal bool UpdateActiveConfig(out List<string> connectedIdentifiers, bool collectConnectedIdentifiers)
        {
            connectedIdentifiers = null;
            SharedLogger.logger.Trace($"WinLibrary/UpdateActiveConfig: Updating the currently active config");
            try
            {
                if (!_activeDisplayConfig.HasValue)
                    CCDImport.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_UNAWARE_GDISCALED);
                WINDOWS_DISPLAY_CONFIG activeConfig = GetActiveConfig();
                List<string> connected = GetAllConnectedDisplayIdentifiers();
                _activeDisplayConfig = activeConfig;
                if (collectConnectedIdentifiers)
                    connectedIdentifiers = new List<string>(connected);
            }
            catch (Exception ex)
            {
                SharedLogger.logger.Trace(ex, $"WinLibrary/UpdateActiveConfig: Exception updating the currently active config");
                return false;
            }

            return true;
        }

        internal void InvalidateActiveConfig() => _activeDisplayConfig = null;

        public WINDOWS_DISPLAY_CONFIG GetActiveConfig()
        {
            SharedLogger.logger.Trace($"WinLibrary/GetActiveConfig: Getting the currently active config");
            return GetWindowsDisplayConfig(DisplayPathSelector(QDC.QDC_ONLY_ACTIVE_PATHS));
        }

        private static QDC DisplayPathSelector(QDC selector)
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                selector |= QDC.QDC_VIRTUAL_MODE_AWARE | QDC.QDC_VIRTUAL_REFRESH_RATE_AWARE;
            }

            return selector;
        }

        private WINDOWS_DISPLAY_CONFIG GetWindowsDisplayConfig(QDC selector = QDC.QDC_ONLY_ACTIVE_PATHS)
        {

            // Prepare the empty windows display config
            WINDOWS_DISPLAY_CONFIG windowsDisplayConfig = CreateDefaultConfig();

            // Get the size of the largest Active Paths and Modes arrays
            SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Getting the size of the largest Active Paths and Modes arrays");
            int pathCount = 0;
            int modeCount = 0;
            WIN32STATUS err = CCDImport.GetDisplayConfigBufferSizes(selector, out pathCount, out modeCount);
            if ((selector & QDC.QDC_VIRTUAL_REFRESH_RATE_AWARE) == QDC.QDC_VIRTUAL_REFRESH_RATE_AWARE &&
                (err == WIN32STATUS.ERROR_INVALID_PARAMETER || err == WIN32STATUS.ERROR_NOT_SUPPORTED))
            {
                SharedLogger.logger.Warn($"WinLibrary/GetWindowsDisplayConfig: DRR-aware GetDisplayConfigBufferSizes returned WIN32STATUS {err}. Retrying without DRR-aware flags.");
                selector &= ~(QDC.QDC_VIRTUAL_MODE_AWARE | QDC.QDC_VIRTUAL_REFRESH_RATE_AWARE);
                err = CCDImport.GetDisplayConfigBufferSizes(selector, out pathCount, out modeCount);
            }

            if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetWindowsDisplayConfig: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
                throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
            }

            SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Getting the current Display Config path and mode arrays");
            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            err = CCDImport.QueryDisplayConfig(selector, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if ((selector & QDC.QDC_VIRTUAL_REFRESH_RATE_AWARE) == QDC.QDC_VIRTUAL_REFRESH_RATE_AWARE &&
                (err == WIN32STATUS.ERROR_INVALID_PARAMETER || err == WIN32STATUS.ERROR_NOT_SUPPORTED))
            {
                SharedLogger.logger.Warn($"WinLibrary/GetWindowsDisplayConfig: DRR-aware QueryDisplayConfig returned WIN32STATUS {err}. Retrying without DRR-aware flags.");
                selector &= ~(QDC.QDC_VIRTUAL_MODE_AWARE | QDC.QDC_VIRTUAL_REFRESH_RATE_AWARE);
                err = CCDImport.GetDisplayConfigBufferSizes(selector, out pathCount, out modeCount);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetWindowsDisplayConfig: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when retrying without DRR-aware flags");
                    throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when retrying without DRR-aware flags");
                }

                paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                err = CCDImport.QueryDisplayConfig(selector, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            }

            if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
            {
                SharedLogger.logger.Warn($"WinLibrary/GetWindowsDisplayConfig: The displays were modified between GetDisplayConfigBufferSizes and QueryDisplayConfig so we need to get the buffer sizes again.");
                SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Getting the size of the largest Active Paths and Modes arrays");
                // Screen changed in between GetDisplayConfigBufferSizes and QueryDisplayConfig, so we need to get buffer sizes again
                // as per https://docs.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig 
                err = CCDImport.GetDisplayConfigBufferSizes(selector, out pathCount, out modeCount);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetWindowsDisplayConfig: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                    throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                }
                SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Getting the current Display Config path and mode arrays");
                paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                err = CCDImport.QueryDisplayConfig(selector, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetWindowsDisplayConfig: ERROR - The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                    throw new WinLibraryException($"The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                }
                else if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetWindowsDisplayConfig: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again");
                    throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again.");
                }
            }
            else if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetWindowsDisplayConfig: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays");
                throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays.");
            }


            // First of all generate the current displayIdentifiers
            windowsDisplayConfig.DisplayIdentifiers = GetCurrentDisplayIdentifiers();

            Array.Resize(ref paths, (int)pathCount);
            Array.Resize(ref modes, (int)modeCount);
            windowsDisplayConfig.DisplayAdapters = GetAllAdapterIDs(out DISPLAYCONFIG_PATH_INFO[] availablePaths);

            bool activeOnly = (selector & QDC.QDC_ONLY_ACTIVE_PATHS) != 0;
            bool allPaths = (selector & QDC.QDC_ALL_PATHS) != 0;
            if (activeOnly)
                RepairCloneTargetIds(paths, modes, availablePaths);

            // Set the DPI awareness for the process this thread is running within so that the DPI calls return the right values
            CCDImport.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

            HashSet<(ulong AdapterId, uint SourceId)> activeSources = new HashSet<(ulong, uint)>();
            for (int i = 0; i < paths.Length; i++)
            {

                if (activeOnly && !paths[i].TargetInfo.TargetInUse)
                {
                    SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Skipping display target {paths[i].TargetInfo.Id} as we only want displays currently in use");
                    continue;
                }

                if (allPaths && !paths[i].TargetInfo.TargetAvailable)
                {
                    SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Skipping display target {paths[i].TargetInfo.Id} as we want all available displays and this one isn't available");
                    continue;
                }

                //bool gotSourceDeviceName = false;
                //bool gotAdapterName = false;
                bool gotAdvancedColorInfo = false;
                bool gotSdrWhiteLevel = false;

                bool isClonedPath = (paths[i].Flags & DISPLAYCONFIG_PATH_FLAGS.DISPLAYCONFIG_PATH_ACTIVE) != 0
                    && !activeSources.Add((paths[i].SourceInfo.AdapterId.Value, paths[i].SourceInfo.Id));

                // Get the Windows Scaling DPI per display
                DPIScalingInfo sourceDPIScalingInfo = GetDPISettings(paths[i].SourceInfo.AdapterId, paths[i].SourceInfo.Id, paths[i].TargetInfo.Id);

                // Derive connector type gating booleans using a block-list of analogue/legacy connectors.
                // DisplayConfigGetDeviceInfo(GET_ADVANCED_COLOR_INFO) works on any digital path including
                // internal/eDP panels (DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL), embedded DisplayPort,
                // HDMI, DVI, UDI, Miracast, and indirect virtual displays.
                // We only skip the query for connectors that are inherently analogue and have never
                // supported colour-space communication: VGA/HD15, S-Video, composite, component, D-JPN, SDI,
                // SDTV dongle, and LVDS (old analogue flat-panel signalling).
                bool isAnalogueConnector = paths[i].TargetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_HD15 ||
                                           paths[i].TargetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_SVIDEO ||
                                           paths[i].TargetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_COMPOSITE_VIDEO ||
                                           paths[i].TargetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_COMPONENT_VIDEO ||
                                           paths[i].TargetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_D_JPN ||
                                           paths[i].TargetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_SDI ||
                                           paths[i].TargetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_SDTVDONGLE ||
                                           paths[i].TargetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS;
                bool isDigitalWithProtocol = !isAnalogueConnector;

                // get display source name
                var sourceInfo = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                sourceInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                sourceInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                sourceInfo.Header.AdapterId = paths[i].SourceInfo.AdapterId;
                sourceInfo.Header.Id = paths[i].SourceInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref sourceInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {

                    if (!windowsDisplayConfig.DisplaySources.TryGetValue(sourceInfo.ViewGdiDeviceName, out List<DISPLAY_SOURCE> sources))
                    {
                        sources = new List<DISPLAY_SOURCE>();
                        windowsDisplayConfig.DisplaySources.Add(sourceInfo.ViewGdiDeviceName, sources);
                    }

                    sources.Add(new DISPLAY_SOURCE
                    {
                        AdapterId = paths[i].SourceInfo.AdapterId,
                        SourceId = paths[i].SourceInfo.Id,
                        TargetId = paths[i].TargetInfo.Id,
                        SourceDPIScalingInfo = sourceDPIScalingInfo,
                        DevicePath = GetTargetDevicePath(paths[i].TargetInfo)
                    });

                    SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Found Display Source {sourceInfo.ViewGdiDeviceName} for source {paths[i].SourceInfo.Id}.");
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/GetWindowsDisplayConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get the source info for source adapter #{paths[i].SourceInfo.AdapterId}");
                }

                // Check if this path is a cloned display path, and if so make some changes
                // so that the cloned display will be applied properly
                if (isClonedPath)
                {
                    // We need to make some modifications to this path so that we store as ready for being applied
                    // https://docs.microsoft.com/en-us/windows-hardware/drivers/display/ccd-example-code
                    paths[i].Flags |= DISPLAYCONFIG_PATH_FLAGS.DISPLAYCONFIG_PATH_ACTIVE;
                    paths[i].SourceInfo.ModeInfoIdx = CCDImport.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                    paths[i].TargetInfo.ModeInfoIdx = CCDImport.DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                }

                /*// Get adapter ID for later
                SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Attempting to get adapter name for adapter {paths[i].TargetInfo.AdapterId.Value}.");
                if (!windowsDisplayConfig.DisplayAdapters.ContainsKey(paths[i].TargetInfo.AdapterId.Value))
                {
                    var adapterInfo = new DISPLAYCONFIG_ADAPTER_NAME();
                    adapterInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME;
                    adapterInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_ADAPTER_NAME>();
                    adapterInfo.Header.AdapterId = paths[i].TargetInfo.AdapterId;
                    adapterInfo.Header.Id = paths[i].TargetInfo.Id;
                    err = CCDImport.DisplayConfigGetDeviceInfo(ref adapterInfo);
                    if (err == WIN32STATUS.ERROR_SUCCESS)
                    {
                        //gotAdapterName = true;
                        // Store it for later
                        windowsDisplayConfig.DisplayAdapters.Add(paths[i].TargetInfo.AdapterId.Value, adapterInfo.AdapterDevicePath);
                        SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Found adapter name {adapterInfo.AdapterDevicePath} for adapter {paths[i].TargetInfo.AdapterId.Value}.");
                    }
                    else
                    {
                        SharedLogger.logger.Error($"WinLibrary/GetWindowsDisplayConfig: ERROR - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to query the adapter name for adapter {paths[i].TargetInfo.AdapterId.Value}.");
                    }
                }
                else
                {
                    // We already have the adapter name
                    SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: We already have the adapter name {windowsDisplayConfig.DisplayAdapters[paths[i].TargetInfo.AdapterId.Value]} for adapter {paths[i].TargetInfo.AdapterId.Value} so skipping storing it.");
                    //gotAdapterName = true;
                }*/


                // Get advanced color info
                SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Attempting to get advanced color info for display {paths[i].TargetInfo.Id}.");

                // We need to skip recording anything from a connection that doesn't support color communication
                if (isDigitalWithProtocol)
                {
                    var colorInfo = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                    colorInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
                    colorInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
                    colorInfo.Header.AdapterId = paths[i].TargetInfo.AdapterId;
                    colorInfo.Header.Id = paths[i].TargetInfo.Id;
                    err = CCDImport.DisplayConfigGetDeviceInfo(ref colorInfo);
                    if (err == WIN32STATUS.ERROR_SUCCESS)
                    {
                        gotAdvancedColorInfo = true;
                        SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Found color info for display {paths[i].TargetInfo.Id}.");
                        if (colorInfo.AdvancedColorSupported)
                        {
                            SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: HDR is supported for display {paths[i].TargetInfo.Id}.");
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: HDR is NOT supported for display {paths[i].TargetInfo.Id}.");
                        }
                        if (colorInfo.AdvancedColorEnabled)
                        {
                            SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: HDR is enabled for display {paths[i].TargetInfo.Id}.");
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: HDR is NOT enabled for display {paths[i].TargetInfo.Id}.");
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Warn($"WinLibrary/GetWindowsDisplayConfig: WARNING - Unabled to get advanced color settings for display {paths[i].TargetInfo.Id}.");
                    }

                    // get SDR white levels
                    SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Attempting to get SDR white levels for display {paths[i].TargetInfo.Id}.");
                    var whiteLevelInfo = new DISPLAYCONFIG_SDR_WHITE_LEVEL();
                    whiteLevelInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL;
                    whiteLevelInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SDR_WHITE_LEVEL>();
                    whiteLevelInfo.Header.AdapterId = paths[i].TargetInfo.AdapterId;
                    whiteLevelInfo.Header.Id = paths[i].TargetInfo.Id;
                    err = CCDImport.DisplayConfigGetDeviceInfo(ref whiteLevelInfo);
                    if (err == WIN32STATUS.ERROR_SUCCESS)
                    {
                        gotSdrWhiteLevel = true;
                        SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Found SDR White levels for display {paths[i].TargetInfo.Id}.");
                    }
                    else
                    {
                        SharedLogger.logger.Warn($"WinLibrary/GetWindowsDisplayConfig: WARNING - Unabled to get SDR White levels for display {paths[i].TargetInfo.Id}.");
                    }

                    // Only create and add the ADVANCED_HDR_INFO_PER_PATH if the info is there
                    if (gotAdvancedColorInfo)
                    {
                        ADVANCED_HDR_INFO_PER_PATH hdrInfo = new ADVANCED_HDR_INFO_PER_PATH();
                        hdrInfo.AdapterId = paths[i].TargetInfo.AdapterId;
                        hdrInfo.Id = paths[i].TargetInfo.Id;
                        hdrInfo.AdvancedColorInfo = colorInfo;
                        if (gotSdrWhiteLevel)
                        {
                            hdrInfo.SDRWhiteLevel = whiteLevelInfo;
                        }
                        windowsDisplayConfig.DisplayHDRStates.Add(hdrInfo);
                    }
                }
                else
                {
                    SharedLogger.logger.Trace($"WinLibrary/GetWindowsDisplayConfig: Skipping getting HDR and SDR White levels information as display {paths[i].TargetInfo.Id} uses a {paths[i].TargetInfo.OutputTechnology} connector that doesn't support HDR.");
                }
            }

            // Set the DPI awareness for the process this thread is running within so that the DPI calls return the right values
            CCDImport.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_UNAWARE_GDISCALED);

            // Record the taskbar locations for each display
            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Recording the taskbar locations for each display");
            windowsDisplayConfig.TaskbarPositions = TaskbarHelper.GetTaskbarPositions();

            // Store the active paths and modes in our display config object
            windowsDisplayConfig.DisplayConfigPaths = paths;
            windowsDisplayConfig.DisplayConfigModes = modes;
            windowsDisplayConfig.IsCloned = windowsDisplayConfig.GetCloneGroupSizes().Count > 0;
            windowsDisplayConfig.GdiDisplaySettings = GetGdiDisplaySettings();

            return windowsDisplayConfig;
        }

        private static string GetTargetDevicePath(DISPLAYCONFIG_PATH_TARGET_INFO target)
        {
            DISPLAYCONFIG_TARGET_DEVICE_NAME targetName = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
            targetName.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
            targetName.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
            targetName.Header.AdapterId = target.AdapterId;
            targetName.Header.Id = target.Id;

            WIN32STATUS result = CCDImport.DisplayConfigGetDeviceInfo(ref targetName);
            if (result == WIN32STATUS.ERROR_SUCCESS)
                return targetName.MonitorDevicePath ?? string.Empty;

            SharedLogger.logger.Warn($"WinLibrary/GetTargetDevicePath: Could not get the device path for adapter {target.AdapterId.Value}, target {target.Id} ({result}).");
            return string.Empty;
        }

        private static void RepairCloneTargetIds(DISPLAYCONFIG_PATH_INFO[] paths, DISPLAYCONFIG_MODE_INFO[] modes, DISPLAYCONFIG_PATH_INFO[] availablePaths)
        {
            var cloneGroups = paths.Where(path => path.TargetInfo.TargetInUse)
                .GroupBy(path => (path.SourceInfo.AdapterId.Value, path.SourceInfo.Id))
                .Where(group => group.Count() > 1);
            var occupied = paths.GroupBy(path => (path.TargetInfo.AdapterId.Value, path.TargetInfo.Id))
                .ToDictionary(group => group.Key, group => group.Count());
            var available = availablePaths.Where(path => path.TargetInfo.TargetAvailable)
                .GroupBy(path => (path.TargetInfo.AdapterId.Value, path.TargetInfo.Id))
                .ToDictionary(group => group.Key, group => group.First().TargetInfo);
            var candidates = new Dictionary<(ulong Adapter, uint Id), (ulong Adapter, uint Id)>();

            foreach (DISPLAYCONFIG_PATH_INFO path in cloneGroups.SelectMany(group => group))
            {
                var original = (path.TargetInfo.AdapterId.Value, path.TargetInfo.Id);
                if (occupied[original] != 1)
                    continue;

                string devicePath = GetTargetDevicePath(path.TargetInfo);
                Match uid = Regex.Match(devicePath, @"UID(?<uid>\d+)#", RegexOptions.IgnoreCase);
                if (!uid.Success || !uint.TryParse(uid.Groups["uid"].Value, out uint physicalId) || physicalId == path.TargetInfo.Id)
                    continue;

                var physical = (path.TargetInfo.AdapterId.Value, physicalId);
                if (!occupied.ContainsKey(physical) && available.TryGetValue(physical, out DISPLAYCONFIG_PATH_TARGET_INFO target)
                    && string.Equals(devicePath, GetTargetDevicePath(target), StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add(original, physical);
                }
                else
                {
                    SharedLogger.logger.Debug($"WinLibrary/RepairCloneTargetIds: Keeping target {original.Id} on adapter {original.Value}; reported monitor UID {physicalId} could not be matched to an unused target.");
                }
            }

            var replacements = candidates.GroupBy(candidate => candidate.Value).Where(group => group.Count() == 1)
                .Select(group => group.Single()).ToDictionary(candidate => candidate.Key, candidate => candidate.Value.Id);
            for (int i = 0; i < paths.Length; i++)
            {
                if (replacements.TryGetValue((paths[i].TargetInfo.AdapterId.Value, paths[i].TargetInfo.Id), out uint id))
                    paths[i].TargetInfo.Id = id;
            }
            for (int i = 0; i < modes.Length; i++)
            {
                if (modes[i].InfoType == DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_TARGET
                    && replacements.TryGetValue((modes[i].AdapterId.Value, modes[i].Id), out uint id))
                    modes[i].Id = id;
            }
        }

        public Dictionary<string, GDI_DISPLAY_SETTING> GetGdiDisplaySettings()
        {
            // Get the list of all display adapters in this machine through GDI
            Dictionary<string, GDI_DISPLAY_SETTING> gdiDeviceSettings = new Dictionary<string, GDI_DISPLAY_SETTING>();
            Dictionary<string, string> gdiDeviceSources = new Dictionary<string, string>();
            UInt32 displayDeviceNum = 0;
            DISPLAY_DEVICE displayDevice = new DISPLAY_DEVICE();
            displayDevice.Size = (UInt32)Marshal.SizeOf<DISPLAY_DEVICE>();
            while (GDIImport.EnumDisplayDevices(null, displayDeviceNum, ref displayDevice, 0))
            {
                // Now we try and grab the GDI Device Settings for each display device
                SharedLogger.logger.Trace($"WinLibrary/GetGdiDisplaySettings: Getting the current Display Settings for {displayDevice.DeviceName}");
                if (displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.AttachedToDesktop) || displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.MultiDriver))
                {
                    // If the display device is attached to the Desktop, or a type of display that is represented by a psudeo mirroring application, then skip this display
                    // e.g. some sort of software interfaced display that doesn't have a physical plug, or maybe uses USB for communication
                    SharedLogger.logger.Trace($"WinLibrary/GetGdiDisplaySettings: Getting the current Display Settings for {displayDevice.DeviceName}");
                    DEVICE_MODE currentMode = new DEVICE_MODE();
                    currentMode.Size = (UInt16)Marshal.SizeOf<DEVICE_MODE>();
                    bool gdiWorked = GDIImport.EnumDisplaySettings(displayDevice.DeviceName, DISPLAY_SETTINGS_MODE.CurrentSettings, ref currentMode);
                    if (gdiWorked)
                    {
                        SharedLogger.logger.Trace($"WinLibrary/GetGdiDisplaySettings: Got the current Display Settings from display {displayDevice.DeviceName}.");
                        GDI_DISPLAY_SETTING myDisplaySetting = new GDI_DISPLAY_SETTING();
                        myDisplaySetting.IsEnabled = true; // Always true if we get here
                        myDisplaySetting.Device = displayDevice;
                        myDisplaySetting.DeviceMode = currentMode;
                        if (displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.PrimaryDevice))
                        {
                            // This is a primary device, so we'll set that too.
                            myDisplaySetting.IsPrimary = true;
                        }
                        gdiDeviceSettings[displayDevice.DeviceKey] = myDisplaySetting;
                        gdiDeviceSources[displayDevice.DeviceName] = displayDevice.DeviceKey;
                    }
                    else
                    {
                        SharedLogger.logger.Warn($"WinLibrary/GetGdiDisplaySettings: WARNING - Unabled to get current display mode settings from display {displayDevice.DeviceName}.");
                    }
                }
                else
                {
                    SharedLogger.logger.Trace($"WinLibrary/GetGdiDisplaySettings: The display {displayDevice.DeviceName} is either not attached to the desktop, or is not a mirroring driver. Skipping this display device as we cannot use it.");
                }

                displayDeviceNum++;
            }
            return gdiDeviceSettings;
        }

        public static Dictionary<string, List<uint>> GetDisplaySourceNames()
        {
            // Get the size of the largest Active Paths and Modes arrays
            SharedLogger.logger.Trace($"WinLibrary/GetDisplaySourceNames: Getting the size of the largest Active Paths and Modes arrays");
            int pathCount = 0;
            int modeCount = 0;
            WIN32STATUS err = CCDImport.GetDisplayConfigBufferSizes(QDC.QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
            if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetDisplaySourceNames: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
                throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
            }

            SharedLogger.logger.Trace($"WinLibrary/GetDisplaySourceNames: Getting the current Display Config path and mode arrays");
            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            err = CCDImport.QueryDisplayConfig(QDC.QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
            {
                SharedLogger.logger.Warn($"WinLibrary/GetDisplaySourceNames: The displays were modified between GetDisplayConfigBufferSizes and QueryDisplayConfig so we need to get the buffer sizes again.");
                SharedLogger.logger.Trace($"WinLibrary/GetDisplaySourceNames: Getting the size of the largest Active Paths and Modes arrays");
                // Screen changed in between GetDisplayConfigBufferSizes and QueryDisplayConfig, so we need to get buffer sizes again
                // as per https://docs.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig 
                err = CCDImport.GetDisplayConfigBufferSizes(QDC.QDC_ONLY_ACTIVE_PATHS, out pathCount, out modeCount);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetDisplaySourceNames: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                    throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                }
                SharedLogger.logger.Trace($"WinLibrary/GetDisplaySourceNames: Getting the current Display Config path and mode arrays");
                paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                err = CCDImport.QueryDisplayConfig(QDC.QDC_ONLY_ACTIVE_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetDisplaySourceNames: ERROR - The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                    throw new WinLibraryException($"The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                }
                else if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetDisplaySourceNames: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again");
                    throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again.");
                }
            }
            else if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetDisplaySourceNames: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays");
                throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays.");
            }

            // Prepare the empty DisplaySources dictionary
            Dictionary<string, List<uint>> DisplaySources = new Dictionary<string, List<uint>>();

            // Now cycle through the paths and grab the HDR state information
            // and map the adapter name to adapter id
            //var hdrInfos = new ADVANCED_HDR_INFO_PER_PATH[pathCount];
            //int hdrInfoCount = 0;
            for (int pathIndex = 0; pathIndex < pathCount; pathIndex++)
            {
                DISPLAYCONFIG_PATH_INFO path = paths[pathIndex];
                // get display source name
                var sourceInfo = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                sourceInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                sourceInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                sourceInfo.Header.AdapterId = path.SourceInfo.AdapterId;
                sourceInfo.Header.Id = path.SourceInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref sourceInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    // Store it for later
                    //DisplaySources.Add(sourceInfo.ViewGdiDeviceName, path.SourceInfo.Id);
                    if (DisplaySources.ContainsKey(sourceInfo.ViewGdiDeviceName))
                    {
                        // We want to add another cloned display
                        DisplaySources[sourceInfo.ViewGdiDeviceName].Add(path.SourceInfo.Id);
                    }
                    else
                    {
                        // We want to create a new list entry if there isn't one already there.
                        DisplaySources.Add(sourceInfo.ViewGdiDeviceName, new List<uint> { path.SourceInfo.Id });
                    }

                    SharedLogger.logger.Trace($"WinLibrary/GetDisplaySourceNames: Found Display Source {sourceInfo.ViewGdiDeviceName} for source {path.SourceInfo.Id}.");
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/GetDisplaySourceNames: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get the source info for source adapter #{path.SourceInfo.AdapterId}");
                }

            }

            return DisplaySources;
        }

        private static LUID AdapterValueToLUID(ulong adapterValue)
        {
            LUID luid = new LUID();
            luid.LowPart = (uint)(adapterValue & uint.MaxValue);
            luid.HighPart = (uint)(adapterValue >> 32);
            return luid;
        }

        public string PrintActiveConfig()
        {
            string stringToReturn = "";

            // Get the current config
            WINDOWS_DISPLAY_CONFIG displayConfig = ActiveDisplayConfig;

            WIN32STATUS err = WIN32STATUS.ERROR_GEN_FAILURE;
            stringToReturn += $"****** WINDOWS CCD CONFIGURATION *******\n";
            var cloneSizes = displayConfig.GetCloneGroupSizes();
            stringToReturn += $"Display profile contains cloned screens: {displayConfig.IsCloned}\n";
            stringToReturn += $"\n";

            // Get the size of the largest Active Paths and Modes arrays
            foreach (var path in displayConfig.DisplayConfigPaths)
            {
                stringToReturn += $"----++++==== Path ====++++----\n";
                bool isDynamicRefreshRateEnabled = path.Flags.HasFlag(DISPLAYCONFIG_PATH_FLAGS.DISPLAYCONFIG_PATH_BOOST_REFRESH_RATE);
                SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Dynamic Refresh Rate enabled: {isDynamicRefreshRateEnabled} for target {path.TargetInfo.Id}.");

                // get display source name
                var sourceInfo = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                sourceInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                sourceInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                sourceInfo.Header.AdapterId = path.SourceInfo.AdapterId;
                sourceInfo.Header.Id = path.SourceInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref sourceInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Display Source {sourceInfo.ViewGdiDeviceName} for source {path.SourceInfo.Id}.");
                    stringToReturn += $"****** Interrogating Display Source {path.SourceInfo.Id} *******\n";
                    stringToReturn += $"Found Display Source {sourceInfo.ViewGdiDeviceName}\n";
                    if (cloneSizes.TryGetValue((path.TargetInfo.AdapterId.Value, path.TargetInfo.Id), out int groupSize))
                    {
                        stringToReturn += $"Display Source is Cloned: true\n";
                        stringToReturn += $"Number of Display Source clones: {groupSize - 1}\n";
                    }
                    else
                    {
                        stringToReturn += $"Display Source is Cloned: false\n";
                        stringToReturn += $"Number of Display Source clones: 0\n";

                    }
                    stringToReturn += $"\n";
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get the source info for source adapter #{path.SourceInfo.AdapterId}");
                }


                // get display target name
                var targetInfo = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                targetInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                targetInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
                targetInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                targetInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref targetInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Connector Instance: {targetInfo.ConnectorInstance} for source {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: EDID Manufacturer ID: {targetInfo.EdidManufactureId} for source {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: EDID Product Code ID: {targetInfo.EdidProductCodeId} for source {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Flags Friendly Name from EDID: {targetInfo.Flags.FriendlyNameFromEdid} for source {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Flags Friendly Name Forced: {targetInfo.Flags.FriendlyNameForced} for source {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Flags EDID ID is Valid: {targetInfo.Flags.EdidIdsValid} for source {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Monitor Device Path: {targetInfo.MonitorDevicePath} for source {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Monitor Friendly Device Name: {targetInfo.MonitorFriendlyDeviceName} for source {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Output Technology: {targetInfo.OutputTechnology} for source {path.TargetInfo.Id}.");

                    stringToReturn += $"****** Interrogating Display Target {targetInfo.MonitorFriendlyDeviceName} *******\n";
                    stringToReturn += $" Connector Instance: {targetInfo.ConnectorInstance}\n";
                    stringToReturn += $" EDID Manufacturer ID: {targetInfo.EdidManufactureId}\n";
                    stringToReturn += $" EDID Product Code ID: {targetInfo.EdidProductCodeId}\n";
                    stringToReturn += $" Flags Friendly Name from EDID: {targetInfo.Flags.FriendlyNameFromEdid}\n";
                    stringToReturn += $" Flags Friendly Name Forced: {targetInfo.Flags.FriendlyNameForced}\n";
                    stringToReturn += $" Flags EDID ID is Valid: {targetInfo.Flags.EdidIdsValid}\n";
                    stringToReturn += $" Monitor Device Path: {targetInfo.MonitorDevicePath}\n";
                    stringToReturn += $" Monitor Friendly Device Name: {targetInfo.MonitorFriendlyDeviceName}\n";
                    stringToReturn += $" Output Technology: {targetInfo.OutputTechnology}\n";
                    stringToReturn += $" Dynamic Refresh Rate Enabled: {isDynamicRefreshRateEnabled}\n";
                    stringToReturn += $"\n";
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get the target info for display #{path.TargetInfo.Id}");
                }


                // get display adapter name
                var adapterInfo = new DISPLAYCONFIG_ADAPTER_NAME();
                adapterInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME;
                adapterInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_ADAPTER_NAME>();
                adapterInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                adapterInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref adapterInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Adapter Device Path {adapterInfo.AdapterDevicePath} for source {path.TargetInfo.AdapterId}.");
                    stringToReturn += $"****** Interrogating Display Adapter {adapterInfo.AdapterDevicePath} *******\n";
                    stringToReturn += $" Display Adapter {adapterInfo.AdapterDevicePath}\n";
                    stringToReturn += $"\n";
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get the adapter device path for target #{path.TargetInfo.AdapterId}");
                }

                // show the 

                // get display target preferred mode
                var targetPreferredInfo = new DISPLAYCONFIG_TARGET_PREFERRED_MODE();
                targetPreferredInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_PREFERRED_MODE;
                targetPreferredInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_PREFERRED_MODE>();
                targetPreferredInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                targetPreferredInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref targetPreferredInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Preferred Width {targetPreferredInfo.Width} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Preferred Height {targetPreferredInfo.Height} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Video Signal Info Active Size: ({targetPreferredInfo.TargetMode.TargetVideoSignalInfo.ActiveSize.Cx}x{targetPreferredInfo.TargetMode.TargetVideoSignalInfo.ActiveSize.Cy} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Video Signal Info Total Size: ({targetPreferredInfo.TargetMode.TargetVideoSignalInfo.TotalSize.Cx}x{targetPreferredInfo.TargetMode.TargetVideoSignalInfo.TotalSize.Cy} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Video Signal Info HSync Frequency: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.HSyncFreq} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Video Signal Info VSync Frequency: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.VSyncFreq} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Video Signal Info Pixel Rate: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.PixelRate} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Video Signal Info Scan Line Ordering: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.ScanLineOrdering} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Target Video Signal Info Video Standard: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.VideoStandard} for target {path.TargetInfo.Id}.");

                    stringToReturn += $"****** Interrogating Target Preferred Mode for Display {path.TargetInfo.Id} *******\n";
                    stringToReturn += $" Target Preferred Width {targetPreferredInfo.Width} for target {path.TargetInfo.Id}\n";
                    stringToReturn += $" Target Preferred Height {targetPreferredInfo.Height} for target {path.TargetInfo.Id}\n";
                    stringToReturn += $" Target Video Signal Info Active Size: ({targetPreferredInfo.TargetMode.TargetVideoSignalInfo.ActiveSize.Cx}x{targetPreferredInfo.TargetMode.TargetVideoSignalInfo.ActiveSize.Cy}\n";
                    stringToReturn += $" Target Video Signal Info Total Size: ({targetPreferredInfo.TargetMode.TargetVideoSignalInfo.TotalSize.Cx}x{targetPreferredInfo.TargetMode.TargetVideoSignalInfo.TotalSize.Cy}\n";
                    stringToReturn += $" Target Video Signal Info HSync Frequency: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.HSyncFreq}\n";
                    stringToReturn += $" Target Video Signal Info VSync Frequency: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.VSyncFreq}\n";
                    stringToReturn += $" Target Video Signal Info Pixel Rate: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.PixelRate}\n";
                    stringToReturn += $" Target Video Signal Info Scan Line Ordering: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.ScanLineOrdering}\n";
                    stringToReturn += $" Target Video Signal Info Video Standard: {targetPreferredInfo.TargetMode.TargetVideoSignalInfo.VideoStandard}\n";
                    stringToReturn += $"\n";
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get the preferred target name for display #{path.TargetInfo.Id}");
                }

                // get display target base type
                var targetBaseTypeInfo = new DISPLAYCONFIG_TARGET_BASE_TYPE();
                targetBaseTypeInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_BASE_TYPE;
                targetBaseTypeInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_BASE_TYPE>();
                targetBaseTypeInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                targetBaseTypeInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref targetBaseTypeInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Virtual Resolution is Disabled: {targetBaseTypeInfo.BaseOutputTechnology} for target {path.TargetInfo.Id}.");

                    stringToReturn += $"****** Interrogating Target Base Type for Display {path.TargetInfo.Id} *******\n";
                    stringToReturn += $" Base Output Technology: {targetBaseTypeInfo.BaseOutputTechnology}\n";
                    stringToReturn += $"\n";
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get the target base type for display #{path.TargetInfo.Id}");
                }

                // get display support virtual resolution
                var supportVirtResInfo = new DISPLAYCONFIG_SUPPORT_VIRTUAL_RESOLUTION();
                supportVirtResInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SUPPORT_VIRTUAL_RESOLUTION;
                supportVirtResInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SUPPORT_VIRTUAL_RESOLUTION>();
                supportVirtResInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                supportVirtResInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref supportVirtResInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Base Output Technology: {supportVirtResInfo.IsMonitorVirtualResolutionDisabled} for target {path.TargetInfo.Id}.");
                    stringToReturn += $"****** Interrogating Target Supporting virtual resolution for Display {path.TargetInfo.Id} *******\n";
                    stringToReturn += $" Virtual Resolution is Disabled: {supportVirtResInfo.IsMonitorVirtualResolutionDisabled}\n";
                    stringToReturn += $"\n";
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to find out the virtual resolution support for display #{path.TargetInfo.Id}");
                }

                //get advanced color info
                var colorInfo = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                colorInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
                colorInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
                colorInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                colorInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref colorInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Advanced Color Supported: {colorInfo.AdvancedColorSupported} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Advanced Color Enabled: {colorInfo.AdvancedColorEnabled} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Advanced Color Force Disabled: {colorInfo.AdvancedColorForceDisabled} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Bits per Color Channel: {colorInfo.BitsPerColorChannel} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Color Encoding: {colorInfo.ColorEncoding} for target {path.TargetInfo.Id}.");
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found Wide Color Enforced: {colorInfo.WideColorEnforced} for target {path.TargetInfo.Id}.");

                    stringToReturn += $"****** Interrogating Advanced Color Info for Display {path.TargetInfo.Id} *******\n";
                    stringToReturn += $" Advanced Color Supported: {colorInfo.AdvancedColorSupported}\n";
                    stringToReturn += $" Advanced Color Enabled: {colorInfo.AdvancedColorEnabled}\n";
                    stringToReturn += $" Advanced Color Force Disabled: {colorInfo.AdvancedColorForceDisabled}\n";
                    stringToReturn += $" Bits per Color Channel: {colorInfo.BitsPerColorChannel}\n";
                    stringToReturn += $" Color Encoding: {colorInfo.ColorEncoding}\n";
                    stringToReturn += $" Wide Color Enforced: {colorInfo.WideColorEnforced}\n";
                    stringToReturn += $"\n";
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to find out the virtual resolution support for display #{path.TargetInfo.Id}");
                }

                // get SDR white levels
                var whiteLevelInfo = new DISPLAYCONFIG_SDR_WHITE_LEVEL();
                whiteLevelInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL;
                whiteLevelInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SDR_WHITE_LEVEL>();
                whiteLevelInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                whiteLevelInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref whiteLevelInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Found SDR White Level: {whiteLevelInfo.SDRWhiteLevel} for target {path.TargetInfo.Id}.");

                    stringToReturn += $"****** Interrogating SDR White Level for Display {path.TargetInfo.Id} *******\n";
                    stringToReturn += $" SDR White Level: {whiteLevelInfo.SDRWhiteLevel}\n";
                    stringToReturn += $"\n";
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to find out the SDL white level for display #{path.TargetInfo.Id}");
                }
            }

            // Get the list of all display adapters in this machine through GDI
            Dictionary<string, GDI_DISPLAY_SETTING> gdiDeviceSettings = new Dictionary<string, GDI_DISPLAY_SETTING>();
            UInt32 displayDeviceNum = 0;
            DISPLAY_DEVICE displayDevice = new DISPLAY_DEVICE();
            displayDevice.Size = (UInt32)Marshal.SizeOf<DISPLAY_DEVICE>();
            stringToReturn += $"----++++==== GDI Device Information ====++++----\n";
            while (GDIImport.EnumDisplayDevices(null, displayDeviceNum, ref displayDevice, 0))
            {
                // Now we try and grab the GDI Device Info for each display device
                stringToReturn += $"****** Display Device Info for Display {displayDevice.DeviceName} *******\n";
                stringToReturn += $" Display Device ID: {displayDevice.DeviceId}\n";
                stringToReturn += $" Display Device Key: {displayDevice.DeviceKey}\n";
                stringToReturn += $" Display Device Name: {displayDevice.DeviceName}\n";
                stringToReturn += $" Display Device String: {displayDevice.DeviceString}\n";
                stringToReturn += $" Is Attached to Desktop: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.AttachedToDesktop)}\n";
                stringToReturn += $" Is Disconnected: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.Disconnect)}\n";
                stringToReturn += $" Is a Mirroing Device: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.MirroringDriver)}\n";
                stringToReturn += $" Has Modes Pruned: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.ModesPruned)}\n";
                stringToReturn += $" Is Multi-driver: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.MultiDriver)}\n";
                stringToReturn += $" Is Primary Display Device: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.PrimaryDevice)}\n";
                stringToReturn += $" Is Remote Display Device: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.Remote)}\n";
                stringToReturn += $" Is Removable Display Device: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.Removable)}\n";
                stringToReturn += $" Is VGA Compatible Display Device: {displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.VGACompatible)}\n";
                stringToReturn += $"\n";


                SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Getting the current Display Settings for {displayDevice.DeviceName}");
                if (displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.AttachedToDesktop) || displayDevice.StateFlags.HasFlag(DISPLAY_DEVICE_STATE_FLAGS.MultiDriver))
                {
                    // If the display device is attached to the Desktop, or a type of display that is represented by a psudeo mirroring application, then skip this display
                    // e.g. some sort of software interfaced display that doesn't have a physical plug, or maybe uses USB for communication
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Getting the current Display Settings for {displayDevice.DeviceName}");
                    stringToReturn += $" Display Device Settings for attached Display {displayDevice.DeviceName} :\n";
                    DEVICE_MODE currentMode = new DEVICE_MODE();
                    currentMode.Size = (UInt16)Marshal.SizeOf<DEVICE_MODE>();
                    bool gdiWorked = GDIImport.EnumDisplaySettings(displayDevice.DeviceName, DISPLAY_SETTINGS_MODE.CurrentSettings, ref currentMode);
                    if (gdiWorked)
                    {
                        SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: Got the current Display Settings from display {displayDevice.DeviceName}.");
                        // Now we try and grab the GDI Device Settings for each display device
                        stringToReturn += $" Bits Per Pixel: {currentMode.BitsPerPixel}\n";
                        stringToReturn += $" Device Name: {currentMode.DeviceName}\n";
                        stringToReturn += $" Display Fixed Output: {currentMode.DisplayFixedOutput}\n";
                        stringToReturn += $" Grayscale Display: {currentMode.DisplayFlags.HasFlag(DISPLAY_FLAGS.Grayscale)}\n";
                        stringToReturn += $" Interlaced Display: {currentMode.DisplayFlags.HasFlag(DISPLAY_FLAGS.Interlaced)}\n";
                        stringToReturn += $" Refresh Rate: {currentMode.DisplayFrequency}Hz\n";
                        stringToReturn += $" Display Rotation: {currentMode.DisplayOrientation.ToString("G")}\n";
                        stringToReturn += $" Driver Extra: {currentMode.DriverExtra}\n";
                        stringToReturn += $" Driver Version: {currentMode.DriverVersion}\n";
                        stringToReturn += $" All Display Fields populated by driver: {currentMode.Fields.HasFlag(DEVICE_MODE_FIELDS.AllDisplay)}\n";
                        stringToReturn += $" Display Width and Height in Pixels: {currentMode.PixelsWidth} x {currentMode.PixelsHeight}\n";
                        stringToReturn += $" Display Position: X:{currentMode.Position.X}, Y:{currentMode.Position.Y}\n";
                        stringToReturn += $" Specification Version: {currentMode.SpecificationVersion}\n";
                        stringToReturn += $"\n";
                    }
                    else
                    {
                        SharedLogger.logger.Warn($"WinLibrary/PrintActiveConfig: WARNING - Unabled to get current display mode settings from display {displayDevice.DeviceName}.");
                        stringToReturn += $" No display settings found.\n\n";
                    }
                }
                else
                {
                    SharedLogger.logger.Trace($"WinLibrary/PrintActiveConfig: The display {displayDevice.DeviceName} is either not attached to the desktop, or is not a mirroring driver. Skipping this display device as we cannot use it.");
                }

                displayDeviceNum++;
            }

            return stringToReturn;
        }

        public static bool WakeUpAllDisplays(int delayInMs)
        {
            SharedLogger.logger.Info($"WinLibrary/WakeUpAllDisplays: Attempting to wake all displays ready for display layout change.");

            SharedLogger.logger.Trace($"WinLibrary/WakeUpAllDisplays: Attempting to wake all displays using DDC/CI low level power commands.");
            // Poke all monitors using DDC/CI to wake them up
            Stopwatch timer = Stopwatch.StartNew();
            DdcCiHelper.WakeAllMonitors();
            SharedLogger.logger.Debug($"WinLibrary/WakeUpAllDisplays: DDC/CI wake-up took {timer.ElapsedMilliseconds} ms.");
            Thread.Sleep(delayInMs);

            // Attempt to wake any displays that are asleep by emulaing a Ctrl + Shift + Windows key + B keypress to reset the windows graphic display driver.
            // This is a workaround for a bug in Windows 10 where the display driver can sometimes go to sleep and not wake up. Here's what it does:
            // - It calls DxgkDdiResetFromTimeout() internally.
            // - Resets the GPU driver stack(WDDM).
            // - Reinitialises the display pipeline.
            // - Can "wake" sleeping or non - responding displays, including those with bad EDID or DP handshake issues.
            SharedLogger.logger.Trace($"WinLibrary/WakeUpAllDisplays: Attempting to wake all displays using emulated Ctrl + Shift + Windows key + B keypress.");
            timer.Restart();
            GDIImport.ResetGraphicsStack();
            SharedLogger.logger.Debug($"WinLibrary/WakeUpAllDisplays: Windows monitor-on broadcast took {timer.ElapsedMilliseconds} ms.");
            Thread.Sleep(delayInMs);

            /*SharedLogger.logger.Trace($"WinLibrary/WakeUpAllDisplays: Attempting to wake all displays using EnableAllConnectedDisplays");
            EnableAllConnectedDisplays();
            Thread.Sleep(delayInMs);*/

            return true;
        }

        // Force a full restart of the Windows Explorer process to redraw the taskbars
        public bool ForceRestartExplorer()
        {
            SharedLogger.logger.Trace($"WinLibrary/ForceRestartExplorer: Restarting Windows Explorer to redraw the taskbars");
            try
            {
                using Process shell = ShellHelper.GetShellProcess();
                if (shell == null || !string.Equals(shell.ProcessName, "explorer", StringComparison.OrdinalIgnoreCase))
                {
                    SharedLogger.logger.Warn("WinLibrary/ForceRestartExplorer: Windows Explorer is not the current desktop shell.");
                    return false;
                }

                shell.Kill();
                if (!shell.WaitForExit(5000))
                {
                    SharedLogger.logger.Warn("WinLibrary/ForceRestartExplorer: Windows Explorer did not exit within five seconds.");
                    return false;
                }

                using Process restartedShell = ShellHelper.GetShellProcess();
                if (restartedShell != null)
                    return true;

                string explorerPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                using Process started = Process.Start(explorerPath);
                return started != null;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                SharedLogger.logger.Warn(ex, "WinLibrary/ForceRestartExplorer: Could not restart the Windows Explorer shell.");
                return false;
            }
        }

        public static bool EnableAllConnectedDisplays()
        {

            SharedLogger.logger.Trace("WinLibraryEnableAllConnectedDisplays: The temporary display configuration is valid, so we are going to apply it to enable all connected displays.");
            // Set the display configuration to enable all connected displays.
            // - We use the topology supplied flag, where we specify the order of the displays, but SetDisplayCConfig is free to find the modes that work best.
            // - We also use the SDC_NO_OPTIMIZATION flag to prevent Windows from trying to optimize the display configuration.
            // - We use the SDC_ALLOW_CHANGES flag to allow Windows to make changes to the display configuration to just make something work.
            // - We use the SDC_ALLOW_PATH_ORDER_CHANGES flag to allow Windows to change the order of the display paths we supplied.
            // The outcome of this process should be a configuration that enables all connected displays.
            WIN32STATUS err = CCDImport.SetDisplayConfig(0, null, 0, null, SDC.SDC_APPLY | SDC.SDC_USE_DATABASE_CURRENT );

            if (err == WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Trace("WinLibraryEnableAllConnectedDisplays: Successfully applied configuration to enable all connected displays.");
                return true;
            }
            else
            {
                SharedLogger.logger.Warn($"WinLibraryEnableAllConnectedDisplays: Failed to set display config: {err}");
                return false;
            }
        }

        private bool TryApplyTopologyOnly(DISPLAYCONFIG_PATH_INFO[] paths, SDC awarenessFlags, int delayInMs)
        {
            const SDC topologyFlags = SDC.SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC.SDC_ALLOW_CHANGES;
            DISPLAYCONFIG_PATH_INFO[] topology = BuildTopologyOnlyPaths(paths, awarenessFlags.HasFlag(SDC.SDC_VIRTUAL_MODE_AWARE));
            uint count = (uint)topology.Length;
            WIN32STATUS status = CCDImport.SetDisplayConfig(count, topology, 0, null, topologyFlags | awarenessFlags | SDC.SDC_VALIDATE);
            if (awarenessFlags != 0 && (status == WIN32STATUS.ERROR_INVALID_PARAMETER || status == WIN32STATUS.ERROR_NOT_SUPPORTED))
            {
                awarenessFlags = 0;
                topology = BuildTopologyOnlyPaths(paths, virtualModes: false);
                status = CCDImport.SetDisplayConfig(count, topology, 0, null, topologyFlags | SDC.SDC_VALIDATE);
            }
            if (status != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Warn($"WinLibrary/TryApplyTopologyOnly: Windows rejected the layout during topology validation ({status}).");
                return false;
            }

            status = CCDImport.SetDisplayConfig(count, topology, 0, null, topologyFlags | awarenessFlags | SDC.SDC_APPLY);
            if (status != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Warn($"WinLibrary/TryApplyTopologyOnly: Windows could not apply the validated topology ({status}).");
                return false;
            }

            Thread.Sleep(delayInMs);
            var expected = paths.Select(path => (path.SourceInfo.AdapterId, path.TargetInfo.AdapterId, path.TargetInfo.Id)).ToHashSet();
            var active = GetActiveConfig().DisplayConfigPaths.Select(path => (path.SourceInfo.AdapterId, path.TargetInfo.AdapterId, path.TargetInfo.Id));
            bool matched = expected.SetEquals(active);
            if (!matched)
                SharedLogger.logger.Warn("WinLibrary/TryApplyTopologyOnly: The active display targets differ from the requested topology.");
            return matched;
        }

        private static DISPLAYCONFIG_PATH_INFO[] BuildTopologyOnlyPaths(DISPLAYCONFIG_PATH_INFO[] paths, bool virtualModes)
        {
            DISPLAYCONFIG_PATH_INFO[] topology = paths.ToArray();
            for (int index = 0; index < topology.Length; index++)
            {
                topology[index].SourceInfo.ModeInfoIdx = uint.MaxValue;
                topology[index].TargetInfo.ModeInfoIdx = uint.MaxValue;
            }

            if (virtualModes)
            {
                var groups = paths.Select((path, index) => (Path: path, Index: index))
                    .Where(entry => entry.Path.Flags.HasFlag(DISPLAYCONFIG_PATH_FLAGS.DISPLAYCONFIG_PATH_SUPPORT_VIRTUAL_MODE))
                    .GroupBy(entry =>
                    {
                        DISPLAYCONFIG_PATH_SOURCE_INFO source = entry.Path.SourceInfo;
                        bool hasCloneGroup = source.sourceModeInfoIdx == ushort.MaxValue && source.cloneGroupId != ushort.MaxValue;
                        return hasCloneGroup ? (ExplicitClone: true, Adapter: 0UL, Id: (uint)source.cloneGroupId)
                            : (ExplicitClone: false, Adapter: source.AdapterId.Value, Id: source.Id);
                    });

                // Windows uses clone group IDs when virtual paths omit their source modes.
                ushort cloneGroup = 0;
                foreach (var group in groups.Where(group => group.Count() > 1))
                {
                    foreach (var entry in group)
                        topology[entry.Index].SourceInfo.cloneGroupId = cloneGroup;
                    cloneGroup++;
                }
            }
            return topology;
        }

        public bool SetActiveConfig(WINDOWS_DISPLAY_CONFIG displayConfig, int delayInMs)
        {

            bool displayConfigPassedValidation = false;
            bool displayConfigAppliedSuccessfully = false;

            // Preserve the DPI-awareness transitions previously performed by the all-paths read.
            CCDImport.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            CCDImport.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_UNAWARE_GDISCALED);

            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Checking whether the display configuration contains a cloned display.");
            if (displayConfig.IsCloned)
            {
                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: We have a cloned display in this display profile");
            }
            else
            {
                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: We have no cloned displays in thus display profile");
            }

            uint myPathsCount = (uint)displayConfig.DisplayConfigPaths.Length;
            uint myModesCount = (uint)displayConfig.DisplayConfigModes.Length;
            SDC validateFlags = SDC.DISPLAYMAGICIAN_VALIDATE;
            SDC setFlags = SDC.DISPLAYMAGICIAN_SET;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                validateFlags |= SDC.SDC_VIRTUAL_MODE_AWARE | SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE;
                setFlags |= SDC.SDC_VIRTUAL_MODE_AWARE | SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE;
            }

            // First we need to validate the display config            
            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Attempting to validate the supplied display configuration with {myPathsCount} display config paths and {myModesCount} modes.");
            // Now set the specified display configuration for this computer                    
            WIN32STATUS err = CCDImport.SetDisplayConfig(myPathsCount, displayConfig.DisplayConfigPaths, myModesCount, displayConfig.DisplayConfigModes, validateFlags);
            if ((validateFlags & SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE) == SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE &&
                (err == WIN32STATUS.ERROR_INVALID_PARAMETER || err == WIN32STATUS.ERROR_NOT_SUPPORTED))
            {
                SharedLogger.logger.Warn($"WinLibrary/SetActiveConfig: DRR-aware SetDisplayConfig validation returned WIN32STATUS {err}. Retrying without DRR-aware flags.");
                validateFlags = SDC.DISPLAYMAGICIAN_VALIDATE;
                setFlags = SDC.DISPLAYMAGICIAN_SET;
                err = CCDImport.SetDisplayConfig(myPathsCount, displayConfig.DisplayConfigPaths, myModesCount, displayConfig.DisplayConfigModes, validateFlags);
            }

            if (err == WIN32STATUS.ERROR_SUCCESS)
            {
                displayConfigPassedValidation = true;
                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Successfully validated that the display configuration would work if applied!");
            }
            else if (err == WIN32STATUS.ERROR_INVALID_PARAMETER)
            {
                SharedLogger.logger.Warn($"WinLibrary/SetActiveConfig: The combination of parameters and flags specified is invalid. Display configuration not valid.");
            }
            else if (err == WIN32STATUS.ERROR_NOT_SUPPORTED)
            {
                SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The system is not running a graphics driver that was written according to the Windows Display Driver Model (WDDM). The function is only supported on a system with a WDDM driver running. Display configuration not validated.");
                return false;
            }
            else if (err == WIN32STATUS.ERROR_ACCESS_DENIED)
            {
                SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The caller does not have access to the console session. This error occurs if the calling process does not have access to the current desktop or is running on a remote session. Display configuration not validated.");
                return false;
            }
            else if (err == WIN32STATUS.ERROR_GEN_FAILURE)
            {
                SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: An unspecified error occurred. Display configuration not validated.");
                return false;
            }
            else if (err == WIN32STATUS.ERROR_BAD_CONFIGURATION)
            {
                SharedLogger.logger.Warn($"WinLibrary/SetActiveConfig: Windows rejected the supplied display modes during validation ({err}).");
            }
            else
            {
                SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: SetDisplayConfig couldn't set the display configuration using the settings supplied. Display configuration not validated.");
                return false;
            }

            // If the display config passed validation, then we can try and apply it
            if (displayConfigPassedValidation)
            {
                // Try and apply the validated display config
                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Attempting to set the display configuration with {myPathsCount} display config paths and {myModesCount} modes.");
                // Now set the specified display configuration for this computer                    
                err = CCDImport.SetDisplayConfig(myPathsCount, displayConfig.DisplayConfigPaths, myModesCount, displayConfig.DisplayConfigModes, setFlags);
                if ((setFlags & SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE) == SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE &&
                    (err == WIN32STATUS.ERROR_INVALID_PARAMETER || err == WIN32STATUS.ERROR_NOT_SUPPORTED))
                {
                    SharedLogger.logger.Warn($"WinLibrary/SetActiveConfig: DRR-aware SetDisplayConfig apply returned WIN32STATUS {err}. Retrying without DRR-aware flags.");
                    setFlags = SDC.DISPLAYMAGICIAN_SET;
                    err = CCDImport.SetDisplayConfig(myPathsCount, displayConfig.DisplayConfigPaths, myModesCount, displayConfig.DisplayConfigModes, setFlags);
                }

                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    displayConfigAppliedSuccessfully = true;
                    SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Successfully set the display configuration to the settings supplied on attempt #1!");
                    SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Waiting {delayInMs} milliseconds after a successful attempt #1 to continue.");
                    Thread.Sleep(delayInMs);
                }
                else if (err == WIN32STATUS.ERROR_INVALID_PARAMETER)
                {
                    SharedLogger.logger.Warn($"WinLibrary/SetActiveConfig: The combination of parameters and flags specified is invalid. Display configuration not applied. So trying again without SDC_FORCE_MODE_ENUMERATION as that works on some computers.");
                }
                else if (err == WIN32STATUS.ERROR_NOT_SUPPORTED)
                {
                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The system is not running a graphics driver that was written according to the Windows Display Driver Model (WDDM). The function is only supported on a system with a WDDM driver running. Display configuration not applied.");
                }
                else if (err == WIN32STATUS.ERROR_ACCESS_DENIED)
                {
                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The caller does not have access to the console session. This error occurs if the calling process does not have access to the current desktop or is running on a remote session. Display configuration not applied.");
                }
                else if (err == WIN32STATUS.ERROR_GEN_FAILURE)
                {
                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: An unspecified error occurred. Display configuration not applied.");
                }
                else if (err == WIN32STATUS.ERROR_BAD_CONFIGURATION)
                {
                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The function could not find a workable solution for the source and target modes that the caller did not specify. Display configuration not applied.");
                }
                else
                {
                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: SetDisplayConfig couldn't set the display configuration using the settings supplied. Display configuration not applied.");
                }
            }

            if (!displayConfigAppliedSuccessfully && (displayConfigPassedValidation
                || err == WIN32STATUS.ERROR_INVALID_PARAMETER || err == WIN32STATUS.ERROR_BAD_CONFIGURATION))
            {
                Thread.Sleep(delayInMs * 3);
                SDC awarenessFlags = setFlags & (SDC.SDC_VIRTUAL_MODE_AWARE | SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE);
                displayConfigAppliedSuccessfully = TryApplyTopologyOnly(displayConfig.DisplayConfigPaths, awarenessFlags, delayInMs);
            }

            // If the display config was applied successfully, we can move on to applying the other windows settings
            if (displayConfigAppliedSuccessfully)
            {
                SharedLogger.logger.Info($"WinLibrary/SetActiveConfig: SUCCESS! The display configuration has been successfully applied");
                
                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Attempting to set Windows DPI Scaling setting for display sources.");
                CCDImport.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
                foreach (var displaySourceEntry in displayConfig.DisplaySources)
                {
                    // We only need to set the source on the first display source
                    // Set the Windows Scaling DPI per source
                    if (SetDPISettings(displaySourceEntry.Value[0].AdapterId, displaySourceEntry.Value[0].SourceId, displaySourceEntry.Value[0].TargetId, displaySourceEntry.Value[0].SourceDPIScalingInfo))
                    {
                        SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Set the DPI scaling settings for display source {displaySourceEntry.Value[0].SourceId}");
                    }
                    else
                    {
                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: ERROR - Unable to set the DPI scaling settings for display source {displaySourceEntry.Value[0].SourceId}");
                        return false;
                    }

                }
                CCDImport.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_UNAWARE_GDISCALED);


                // NOTE: There is currently no way within Windows CCD API to set the HDR settings to any particular setting
                // This code will only turn on the HDR setting.
                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Turning on Windows HDR.");
                foreach (ADVANCED_HDR_INFO_PER_PATH myHDRstate in displayConfig.DisplayHDRStates)
                {
                    SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Trying to get information whether HDR color is in use now on Display {myHDRstate.Id}.");
                    // Get advanced HDR info
                    var colorInfo = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                    colorInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
                    colorInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>();
                    colorInfo.Header.AdapterId = myHDRstate.AdapterId;
                    colorInfo.Header.Id = myHDRstate.Id;
                    err = CCDImport.DisplayConfigGetDeviceInfo(ref colorInfo);
                    if (err == WIN32STATUS.ERROR_SUCCESS)
                    {
                        SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Advanced Color Info gathered from Display {myHDRstate.Id}");

                        if (myHDRstate.AdvancedColorInfo.AdvancedColorEnabled != colorInfo.AdvancedColorEnabled)
                        {
                            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: HDR is available for use on Display {myHDRstate.Id}, and we want it set to {myHDRstate.AdvancedColorInfo.BitsPerColorChannel} but is currently {colorInfo.AdvancedColorEnabled}.");


                            var setColorState = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE();
                            setColorState.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE;
                            setColorState.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>();
                            setColorState.Header.AdapterId = myHDRstate.AdapterId;
                            setColorState.Header.Id = myHDRstate.Id;
                            setColorState.EnableAdvancedColor = myHDRstate.AdvancedColorInfo.AdvancedColorEnabled;
                            err = CCDImport.DisplayConfigSetDeviceInfo(ref setColorState);
                            if (err == WIN32STATUS.ERROR_SUCCESS)
                            {
                                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: SUCCESS! Set HDR successfully to {myHDRstate.AdvancedColorInfo.AdvancedColorEnabled} on Display {myHDRstate.Id}");
                            }
                            else
                            {
                                SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: ERROR - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to set the HDR settings for display #{myHDRstate.Id}");
                                return false;
                            }
                        }
                        else
                        {
                            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Skipping setting HDR on Display {myHDRstate.Id} as it is already in the correct HDR mode: {colorInfo.AdvancedColorEnabled}");
                        }
                    }
                    else
                    {
                        SharedLogger.logger.Warn($"WinLibrary/SetActiveConfig: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to find out if HDR is supported for display #{myHDRstate.Id}");
                    }

                }
                return true;
            }
            else
            {
                SharedLogger.logger.Info($"WinLibrary/SetActiveConfig: UH OH! The display configuration has NOT applied correctly. There was an error.");
                return false;
            }

                /*
                            // Get the existing displays config
                            Dictionary<string, GDI_DISPLAY_SETTING> currentGdiDisplaySettings = GetGdiDisplaySettings();

                            // Apply the previously saved display settings to the new displays (match them up)
                            // NOTE: This may be the only mode needed once it's completed.
                            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Attempting to change Display Device settings through GDI API using ChangeDisplaySettingsEx");
                            bool appliedGdiDisplaySettings = false;
                            foreach (var gdiDisplay in displayConfig.GdiDisplaySettings)
                            {

                                string displayDeviceKey = gdiDisplay.Key;
                                GDI_DISPLAY_SETTING displayDeviceSettings = displayConfig.GdiDisplaySettings[displayDeviceKey];

                                if (currentGdiDisplaySettings.ContainsKey(displayDeviceKey))
                                {
                                    SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Trying to change Device Mode for Display {displayDeviceKey}.");
                                    GDI_DISPLAY_SETTING currentDeviceSetting = currentGdiDisplaySettings[displayDeviceKey];

                                    // Use the current device as a base, but set some of the various settings we stored as part of the profile 
                                    currentDeviceSetting.DeviceMode.BitsPerPixel = displayDeviceSettings.DeviceMode.BitsPerPixel;
                                    currentDeviceSetting.DeviceMode.DisplayOrientation = displayDeviceSettings.DeviceMode.DisplayOrientation;
                                    currentDeviceSetting.DeviceMode.DisplayFrequency = displayDeviceSettings.DeviceMode.DisplayFrequency;
                                    // Sets the greyscale and interlaced settings
                                    currentDeviceSetting.DeviceMode.DisplayFlags = displayDeviceSettings.DeviceMode.DisplayFlags;

                                    SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Testing whether the GDI Device Mode will work for display {displayDeviceKey}.");
                                    // First of all check that setting the GDI mode will work
                                    CHANGE_DISPLAY_RESULTS result = GDIImport.ChangeDisplaySettingsEx(currentDeviceSetting.Device.DeviceName, ref currentDeviceSetting.DeviceMode, IntPtr.Zero, CHANGE_DISPLAY_SETTINGS_FLAGS.CDS_TEST, IntPtr.Zero);
                                    if (result == CHANGE_DISPLAY_RESULTS.Successful)
                                    {
                                        SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Success. The GDI Device Mode will work for display {displayDeviceKey}.");
                                        // Set the 
                                        if (currentDeviceSetting.IsPrimary)
                                        {
                                            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Actually going to try to set the GDI Device Mode for display {displayDeviceKey} now (primary display).");
                                            result = GDIImport.ChangeDisplaySettingsEx(currentDeviceSetting.Device.DeviceName, ref currentDeviceSetting.DeviceMode, IntPtr.Zero, (CHANGE_DISPLAY_SETTINGS_FLAGS.CDS_SET_PRIMARY | CHANGE_DISPLAY_SETTINGS_FLAGS.CDS_UPDATEREGISTRY | CHANGE_DISPLAY_SETTINGS_FLAGS.CDS_NORESET), IntPtr.Zero);
                                        }
                                        else
                                        {
                                            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Actually going to try to set the GDI Device Mode for display {displayDeviceKey} now (secondary display).");
                                            result = GDIImport.ChangeDisplaySettingsEx(currentDeviceSetting.Device.DeviceName, ref currentDeviceSetting.DeviceMode, IntPtr.Zero, (CHANGE_DISPLAY_SETTINGS_FLAGS.CDS_UPDATEREGISTRY | CHANGE_DISPLAY_SETTINGS_FLAGS.CDS_NORESET), IntPtr.Zero);

                                        }
                                        if (result == CHANGE_DISPLAY_RESULTS.Successful)
                                        {
                                            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Successfully changed display {displayDeviceKey} to use the new mode!");
                                            appliedGdiDisplaySettings = true;
                                        }
                                        else if (result == CHANGE_DISPLAY_RESULTS.BadDualView)
                                        {
                                            SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The settings change was unsuccessful because the system is DualView capable. Display {displayDeviceKey} not updated to new mode.");
                                            //return false;
                                        }
                                        else if (result == CHANGE_DISPLAY_RESULTS.BadFlags)
                                        {
                                            SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: An invalid set of flags was passed in. Display {displayDeviceKey} not updated to use the new mode.");
                                            //return false;
                                        }
                                        else if (result == CHANGE_DISPLAY_RESULTS.BadMode)
                                        {
                                            SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The graphics mode is not supported. Display {displayDeviceKey} not updated to use the new mode.");
                                            //return false;
                                        }
                                        else if (result == CHANGE_DISPLAY_RESULTS.BadParam)
                                        {
                                            SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: An invalid parameter was passed in. This can include an invalid flag or combination of flags. Display {displayDeviceKey} not updated to use the new mode.");
                                            //return false;
                                        }
                                        else if (result == CHANGE_DISPLAY_RESULTS.Failed)
                                        {
                                            SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The display driver failed to apply the specified graphics mode. Display {displayDeviceKey} not updated to use the new mode.");
                                            //return false;
                                        }
                                        else if (result == CHANGE_DISPLAY_RESULTS.NotUpdated)
                                        {
                                            SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Unable to write new settings to the registry. Display {displayDeviceKey} not updated to use the new mode.");
                                            //return false;
                                        }
                                        else if (result == CHANGE_DISPLAY_RESULTS.Restart)
                                        {
                                            SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The computer must be restarted for the graphics mode to work. Display {displayDeviceKey} not updated to use the new mode.");
                                            //return false;
                                        }
                                        else
                                        {
                                            SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Unknown error while trying to change Display {displayDeviceKey} to use the new mode.");
                                            return false;
                                        }
                                    }
                                    else if (result == CHANGE_DISPLAY_RESULTS.BadDualView)
                                    {
                                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The GDI mode change would be unsuccessful because the system is DualView capable. Skipping setting Display {displayDeviceKey}.");
                                    }
                                    else if (result == CHANGE_DISPLAY_RESULTS.BadFlags)
                                    {
                                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The GDI mode change would be unsuccessful because an invalid set of flags was passed in. Display {displayDeviceKey} not updated to use the new mode.");
                                    }
                                    else if (result == CHANGE_DISPLAY_RESULTS.BadMode)
                                    {
                                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The GDI mode change would be unsuccessful because the graphics mode is not supported. Display {displayDeviceKey} not updated to use the new mode.");
                                    }
                                    else if (result == CHANGE_DISPLAY_RESULTS.BadParam)
                                    {
                                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The GDI mode change would be unsuccessful because an invalid parameter was passed in. This can include an invalid flag or combination of flags. Display {displayDeviceKey} not updated to use the new mode.");
                                    }
                                    else if (result == CHANGE_DISPLAY_RESULTS.Failed)
                                    {
                                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The GDI mode change would be unsuccessful because the display driver failed to apply the specified graphics mode. Display {displayDeviceKey} not updated to use the new mode.");
                                    }
                                    else if (result == CHANGE_DISPLAY_RESULTS.NotUpdated)
                                    {
                                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The GDI mode change would be unsuccessful because we're unable to write new settings to the registry. Display {displayDeviceKey} not updated to use the new mode.");
                                    }
                                    else if (result == CHANGE_DISPLAY_RESULTS.Restart)
                                    {
                                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The GDI mode change would be unsuccessful because the computer must be restarted for the graphics mode to work. Display {displayDeviceKey} not updated to use the new mode.");
                                    }
                                    else
                                    {
                                        SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: The GDI mode change would be unsuccessful because there was an unknown error testing if Display {displayDeviceKey} could use the new mode.");
                                    }
                                }
                                else
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Display {displayDeviceKey} is not currently in use, so cannot set it!");
                                }

                            }

                            // If we have applied GDI settings for multiple displays, then we need to run ChangeDisplaySettingsEx one more time
                            // see https://docs.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-changedisplaysettingsexa
                            if (appliedGdiDisplaySettings)
                            {
                                SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Other display settings were changed, so applying all the changes now.");
                                CHANGE_DISPLAY_RESULTS result = GDIImport.ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, CHANGE_DISPLAY_SETTINGS_FLAGS.CDS_NONE, IntPtr.Zero);
                                if (result == CHANGE_DISPLAY_RESULTS.Successful)
                                {
                                    SharedLogger.logger.Trace($"WinLibrary/SetActiveConfig: Successfully applied the new GDI modes!");
                                }
                                else if (result == CHANGE_DISPLAY_RESULTS.BadDualView)
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Couldn't apply the new GDI modes because the system is DualView capable.");
                                    return false;
                                }
                                else if (result == CHANGE_DISPLAY_RESULTS.BadFlags)
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Couldn't apply the new GDI modes because an invalid set of flags was passed in.");
                                    return false;
                                }
                                else if (result == CHANGE_DISPLAY_RESULTS.BadMode)
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Couldn't apply the new GDI modes because the graphics mode is not supported.");
                                    return false;
                                }
                                else if (result == CHANGE_DISPLAY_RESULTS.BadParam)
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Couldn't apply the new GDI modes because an invalid parameter was passed in. This can include an invalid flag or combination of flags.");
                                    return false;
                                }
                                else if (result == CHANGE_DISPLAY_RESULTS.Failed)
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Couldn't apply the new GDI modes because the display driver failed to apply the specified graphics mode.");
                                    return false;
                                }
                                else if (result == CHANGE_DISPLAY_RESULTS.NotUpdated)
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Couldn't apply the new GDI modes because unable to write new settings to the registry.");
                                    return false;
                                }
                                else if (result == CHANGE_DISPLAY_RESULTS.Restart)
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Couldn't apply the new GDI modes because the computer must be restarted for the graphics mode to work.");
                                    return false;
                                }
                                else
                                {
                                    SharedLogger.logger.Error($"WinLibrary/SetActiveConfig: Unknown error while trying to apply the new GDI modes.");
                                    return false;
                                }
                            }*/

        }

        public bool IsActiveConfig(WINDOWS_DISPLAY_CONFIG displayConfig)
        {
            // Check whether the display config is in use now
            SharedLogger.logger.Trace($"WinLibrary/IsActiveConfig: Checking whether the display configuration is already being used.");
            if (displayConfig.Equals(ActiveDisplayConfig))
            {
                SharedLogger.logger.Trace($"WinLibrary/IsActiveConfig: The display configuration is already being used (supplied displayConfig Equals currentWindowsDisplayConfig");
                return true;
            }
            else
            {
                SharedLogger.logger.Trace($"WinLibrary/IsActiveConfig: The display configuration is NOT currently in use (supplied displayConfig Equals currentWindowsDisplayConfig");
                return false;
            }

        }

        public bool IsValidConfig(WINDOWS_DISPLAY_CONFIG displayConfig)
        {
            // Get the current windows display configs
            WINDOWS_DISPLAY_CONFIG allWindowsDisplayConfig = GetWindowsDisplayConfig(QDC.QDC_ALL_PATHS);

            SharedLogger.logger.Trace("WinLibrary/PatchAdapterIDs: Going through the list of adapters we stored in the config to make sure they still exist");
            // Firstly check that the Adapter Names are still currently available (i.e. the adapter hasn't been replaced).
            foreach (string savedAdapterName in displayConfig.DisplayAdapters.Values)
            {
                // If there is even one of the saved adapters that has changed, then it's no longer possible
                // to use this display config!
                if (!allWindowsDisplayConfig.DisplayAdapters.Values.Contains(savedAdapterName))
                {
                    SharedLogger.logger.Error($"WinLibrary/PatchAdapterIDs: ERROR - Saved adapter {savedAdapterName} is not available right now! This display configuration won't work!");
                    return false;
                }
            }
            SharedLogger.logger.Trace($"WinLibrary/PatchAdapterIDs: All teh adapters that the display configuration uses are still avilable to use now!");

            SharedLogger.logger.Trace($"WinLibrary/IsPossibleConfig: Testing whether the display configuration is valid ");
            // Test whether a specified display configuration is supported on the computer                    
            uint myPathsCount = (uint)displayConfig.DisplayConfigPaths.Length;
            uint myModesCount = (uint)displayConfig.DisplayConfigModes.Length;
            SDC validateFlags = SDC.DISPLAYMAGICIAN_VALIDATE;
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            {
                validateFlags |= SDC.SDC_VIRTUAL_MODE_AWARE | SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE;
            }

            WIN32STATUS err = CCDImport.SetDisplayConfig(myPathsCount, displayConfig.DisplayConfigPaths, myModesCount, displayConfig.DisplayConfigModes, validateFlags);
            if ((validateFlags & SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE) == SDC.SDC_VIRTUAL_REFRESH_RATE_AWARE &&
                (err == WIN32STATUS.ERROR_INVALID_PARAMETER || err == WIN32STATUS.ERROR_NOT_SUPPORTED))
            {
                SharedLogger.logger.Warn($"WinLibrary/IsPossibleConfig: DRR-aware SetDisplayConfig validation returned WIN32STATUS {err}. Retrying without DRR-aware flags.");
                validateFlags = SDC.DISPLAYMAGICIAN_VALIDATE;
                err = CCDImport.SetDisplayConfig(myPathsCount, displayConfig.DisplayConfigPaths, myModesCount, displayConfig.DisplayConfigModes, validateFlags);
            }

            if (err == WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Trace($"WinLibrary/IsPossibleConfig: SetDisplayConfig validated that the display configuration is valid and can be used!");
                return true;
            }
            else
            {
                SharedLogger.logger.Trace($"WinLibrary/IsPossibleConfig: SetDisplayConfig confirmed that the display configuration is invalid and cannot be used!");
                return false;
            }

        }

        public bool IsPossibleConfig(WINDOWS_DISPLAY_CONFIG displayConfig)
        {
            // We want to check the Windows Display profile can be used now
            SharedLogger.logger.Trace($"WinLibrary/IsPossibleConfig: Testing whether the Windows display configuration is possible to be used now");

            // CHeck that we have all the displayConfig DisplayIdentifiers we need available now
            //if (currentAllIds.Intersect(displayConfig.DisplayIdentifiers).Count() == displayConfig.DisplayIdentifiers.Count)
            if (!_activeDisplayConfig.HasValue && !UpdateActiveConfig())
                return false;

            if (displayConfig.DisplayIdentifiers.All(_allConnectedDisplayIdentifiers.Contains))
            {
                SharedLogger.logger.Trace($"WinLibrary/IsPossibleConfig: Success! THe Windows display configuration is possible to be used now");
                return true;
            }
            else
            {
                SharedLogger.logger.Trace($"WinLibrary/IsPossibleConfig: Uh oh! THe Windows display configuration is possible cannot be used now");
                return false;
            }

        }

        public List<string> GetCurrentDisplayIdentifiers()
        {
            SharedLogger.logger.Trace($"WinLibrary/GetCurrentDisplayIdentifiers: Getting the current display identifiers for the displays in use now");
            return GetSomeDisplayIdentifiers(QDC.QDC_ONLY_ACTIVE_PATHS);
        }

        public List<string> GetAllConnectedDisplayIdentifiers()
        {
            SharedLogger.logger.Trace($"WinLibrary/GetAllConnectedDisplayIdentifiers: Getting all the display identifiers that can possibly be used");
            List<string> connected = GetSomeDisplayIdentifiers(QDC.QDC_ALL_PATHS);
            _allConnectedDisplayIdentifiers = connected;

            return connected;
        }

        private List<string> GetSomeDisplayIdentifiers(QDC selector = QDC.QDC_ONLY_ACTIVE_PATHS)
        {
            SharedLogger.logger.Debug($"WinLibrary/GetCurrentDisplayIdentifiers: Generating the unique Display Identifiers for the currently active configuration");

            List<string> displayIdentifiers = new List<string>();

            SharedLogger.logger.Trace($"WinLibrary/GetCurrentDisplayIdentifiers: Testing whether the display configuration is valid (allowing tweaks).");
            // Get the size of the largest Active Paths and Modes arrays
            int pathCount = 0;
            int modeCount = 0;
            WIN32STATUS err = CCDImport.GetDisplayConfigBufferSizes(selector, out pathCount, out modeCount);
            if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/PrintActiveConfig: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
                throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
            }

            SharedLogger.logger.Trace($"WinLibrary/GetSomeDisplayIdentifiers: Getting the current Display Config path and mode arrays");
            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            err = CCDImport.QueryDisplayConfig(selector, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
            {
                SharedLogger.logger.Warn($"WinLibrary/GetSomeDisplayIdentifiers: The displays were modified between GetDisplayConfigBufferSizes and QueryDisplayConfig so we need to get the buffer sizes again.");
                SharedLogger.logger.Trace($"WinLibrary/GetSomeDisplayIdentifiers: Getting the size of the largest Active Paths and Modes arrays");
                // Screen changed in between GetDisplayConfigBufferSizes and QueryDisplayConfig, so we need to get buffer sizes again
                // as per https://docs.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig 
                err = CCDImport.GetDisplayConfigBufferSizes(selector, out pathCount, out modeCount);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetSomeDisplayIdentifiers: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                    throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                }
                SharedLogger.logger.Trace($"WinLibrary/GetSomeDisplayIdentifiers: Getting the current Display Config path and mode arrays");
                paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                err = CCDImport.QueryDisplayConfig(selector, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetSomeDisplayIdentifiers: ERROR - The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                    throw new WinLibraryException($"The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                }
                else if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetSomeDisplayIdentifiers: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again");
                    throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again.");
                }
            }
            else if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetSomeDisplayIdentifiers: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays");
                throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays.");
            }

            for (int pathIndex = 0; pathIndex < pathCount; pathIndex++)
            {
                DISPLAYCONFIG_PATH_INFO path = paths[pathIndex];
                if (path.TargetInfo.TargetAvailable == false)
                {
                    // We want to skip this one cause it's not valid
                    continue;
                }

                // get display source name
                var sourceInfo = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                sourceInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                sourceInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>();
                sourceInfo.Header.AdapterId = path.SourceInfo.AdapterId;
                sourceInfo.Header.Id = path.SourceInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref sourceInfo);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Warn($"WinLibrary/GetSomeDisplayIdentifiers: DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get source info for display #{path.SourceInfo.Id}.");
                }

                // get display target name
                var targetInfo = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                targetInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                targetInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
                targetInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                targetInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref targetInfo);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Warn($"WinLibrary/GetSomeDisplayIdentifiers: DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get target info for display #{path.TargetInfo.Id}.");
                }

                // get display adapter name
                var adapterInfo = new DISPLAYCONFIG_ADAPTER_NAME();
                adapterInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME;
                adapterInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_ADAPTER_NAME>();
                adapterInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                adapterInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref adapterInfo);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Warn($"WinLibrary/GetSomeDisplayIdentifiers: DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get adapter info for display #{path.TargetInfo.Id}.");
                }

                // Create an array of all the important display info we need to record
                List<string> displayInfo = new List<string>();
                displayInfo.Add("WINAPI");
                try
                {
                    displayInfo.Add(adapterInfo.AdapterDevicePath.ToString());
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Warn(ex, $"WinLibrary/GetSomeDisplayIdentifiers: Exception getting Windows Display Adapter Device Path from video card. Substituting with a # instead");
                    displayInfo.Add("#");
                }
                try
                {
                    displayInfo.Add(targetInfo.OutputTechnology.ToString());
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Warn(ex, $"WinLibrary/GetSomeDisplayIdentifiers: Exception getting Windows Display Connector Instance from video card. Substituting with a # instead");
                    displayInfo.Add("#");
                }
                // try
                // {
                //     //displayInfo.Add(targetInfo.EdidManufactureId.ToString());
                //     displayInfo.Add(targetInfo.EdidManufactureId.ToString());
                // }
                // catch (Exception ex)
                // {
                //     SharedLogger.logger.Warn(ex, $"WinLibrary/GetSomeDisplayIdentifiers: Exception getting Windows Display EDID Manufacturer Code from video card. Substituting with a # instead");
                //     displayInfo.Add("#");
                // }
                // try
                // {
                //     displayInfo.Add(targetInfo.EdidProductCodeId.ToString());
                // }
                // catch (Exception ex)
                // {
                //     SharedLogger.logger.Warn(ex, $"WinLibrary/GetSomeDisplayIdentifiers: Exception getting Windows Display EDID Product Code from video card. Substituting with a # instead");
                //     displayInfo.Add("#");
                //}
                try
                {
                    displayInfo.Add(targetInfo.Header.Id.ToString());
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Warn(ex, $"WinLibrary/GetSomeDisplayIdentifiers: Exception getting Windows Display Target ID from video card. Substituting with a # instead");
                    displayInfo.Add("#");
                }
                try
                {
                    string monitorDevicePath = targetInfo.MonitorDevicePath.ToString();

                    // Intel Combined Display recreates this Windows monitor instance after a
                    // mode change (for example DISPLAY#ESJ3E3E becomes DISPLAY#UZRA7CE).
                    // The adapter path, output technology, target ID and friendly monitor name
                    // below remain in the identifier, so replace only the volatile segment.
                    if (targetInfo.OutputTechnology == DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EXTERNAL)
                        monitorDevicePath = Regex.Replace(monitorDevicePath, @"^(\\\\\?\\DISPLAY#)[^#]+", "$1_");

                    displayInfo.Add(monitorDevicePath);
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Warn(ex, $"WinLibrary/GetSomeDisplayIdentifiers: Exception getting Windows Path Target Info Id from video card. Substituting with a # instead");
                    displayInfo.Add("#");
                }
                try
                {
                    displayInfo.Add(targetInfo.MonitorFriendlyDeviceName.ToString());
                }
                catch (Exception ex)
                {
                    SharedLogger.logger.Warn(ex, $"WinLibrary/GetSomeDisplayIdentifiers: Exception getting Windows Display Target Friendly name from video card. Substituting with a # instead");
                    displayInfo.Add("#");
                }

                // Create a display identifier out of it
                string displayIdentifier = String.Join("|", displayInfo);
                // Add it to the list of display identifiers so we can return it
                // but only add it if it doesn't already exist. Otherwise we get duplicates :/
                if (!displayIdentifiers.Contains(displayIdentifier))
                {
                    displayIdentifiers.Add(displayIdentifier);
                    SharedLogger.logger.Debug($"ProfileRepository/GenerateProfileDisplayIdentifiers: DisplayIdentifier: {displayIdentifier}");
                }

            }

            // Sort the display identifiers
            displayIdentifiers.Sort();
            SharedLogger.logger.Trace($"WinLibrary/GetSomeDisplayIdentifiers: Generated {displayIdentifiers.Count} unique display identifiers from {pathCount} returned display paths using selector {selector}.");

            return displayIdentifiers;
        }

        public static List<string> GetAllPCIVideoCardVendors() => GetAllPCIVideoCardVendors(out _);

        public static List<string> GetAllPCIVideoCardVendors(out bool detectionComplete)
        {
            lock (PciVendorCacheLock)
            {
                if (_cachedPciVideoCardVendors != null)
                {
                    detectionComplete = true;
                    return new List<string>(_cachedPciVideoCardVendors);
                }

                bool adaptersComplete = true;
                bool detectedPciVendor = false;
                SharedLogger.logger.Debug($"WinLibrary/GetCurrentPCIVideoCardVendors: Querying Windows display paths for video adapter vendor IDs.");
                List<string> videoCardVendorIds = new List<string>();
                HashSet<string> adapterDevicePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                // Get the size of the largest Active Paths and Modes arrays
                int pathCount = 0;
                int modeCount = 0;
                WIN32STATUS err = CCDImport.GetDisplayConfigBufferSizes(QDC.QDC_ALL_PATHS, out pathCount, out modeCount);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetCurrentPCIVideoCardVendors: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
                    throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
                }

            SharedLogger.logger.Trace($"WinLibrary/GetCurrentPCIVideoCardVendors: Getting the current Display Config path and mode arrays");
            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            err = CCDImport.QueryDisplayConfig(QDC.QDC_ALL_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
            {
                SharedLogger.logger.Warn($"WinLibrary/GetCurrentPCIVideoCardVendors: The displays were modified between GetDisplayConfigBufferSizes and QueryDisplayConfig so we need to get the buffer sizes again.");
                SharedLogger.logger.Trace($"WinLibrary/GetCurrentPCIVideoCardVendors: Getting the size of the largest Active Paths and Modes arrays");
                // Screen changed in between GetDisplayConfigBufferSizes and QueryDisplayConfig, so we need to get buffer sizes again
                // as per https://docs.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig 
                err = CCDImport.GetDisplayConfigBufferSizes(QDC.QDC_ALL_PATHS, out pathCount, out modeCount);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetCurrentPCIVideoCardVendors: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                    throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                }
                SharedLogger.logger.Trace($"WinLibrary/GetCurrentPCIVideoCardVendors: Getting the current Display Config path and mode arrays");
                paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                err = CCDImport.QueryDisplayConfig(QDC.QDC_ALL_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetCurrentPCIVideoCardVendors: ERROR - The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                    throw new WinLibraryException($"The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                }
                else if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetCurrentPCIVideoCardVendors: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again");
                    throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again.");
                }
            }
            else if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetCurrentPCIVideoCardVendors: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays");
                throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays.");
            }

                for (int pathIndex = 0; pathIndex < pathCount; pathIndex++)
                {
                    DISPLAYCONFIG_PATH_TARGET_INFO target = paths[pathIndex].TargetInfo;
                    var adapterInfo = new DISPLAYCONFIG_ADAPTER_NAME();
                    adapterInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME;
                    adapterInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_ADAPTER_NAME>();
                    adapterInfo.Header.AdapterId = target.AdapterId;
                    adapterInfo.Header.Id = target.Id;
                    err = CCDImport.DisplayConfigGetDeviceInfo(ref adapterInfo);
                    if (err != WIN32STATUS.ERROR_SUCCESS || string.IsNullOrWhiteSpace(adapterInfo.AdapterDevicePath))
                    {
                        adaptersComplete = false;
                        SharedLogger.logger.Warn($"WinLibrary/GetAllPCIVideoCardVendors: No adapter name for display {target.Id} (Windows status {err}).");
                        continue;
                    }

                    string adapterPath = adapterInfo.AdapterDevicePath;
                    if (!adapterDevicePaths.Add(adapterPath))
                        continue;

                    // Windows paths can describe PCI, USB, or software display adapters.
                    Match match = Regex.Match(adapterPath, @"(PCI|USB)#(?:VEN|VID)_([0-9A-F]{4})(?:&|#|$)", RegexOptions.IgnoreCase);
                    string vendor;
                    if (match.Success)
                    {
                        vendor = match.Groups[2].Value;
                        detectedPciVendor |= string.Equals(match.Groups[1].Value, "PCI", StringComparison.OrdinalIgnoreCase);
                    }
                    else if (adapterPath.Contains("SuperDisplay#", StringComparison.OrdinalIgnoreCase))
                        vendor = "SuperDisplay";
                    else if (adapterPath.Contains("SWD#", StringComparison.OrdinalIgnoreCase))
                        vendor = "SWD";
                    else
                    {
                        adaptersComplete = false;
                        SharedLogger.logger.Debug($"WinLibrary/GetAllPCIVideoCardVendors: Could not identify a vendor from {adapterPath}.");
                        continue;
                    }

                    if (!videoCardVendorIds.Contains(vendor, StringComparer.OrdinalIgnoreCase))
                        videoCardVendorIds.Add(vendor);
                }

                videoCardVendorIds.Sort(StringComparer.OrdinalIgnoreCase);
                // A session that only exposes virtual or USB displays cannot rule out an installed PCI GPU.
                detectionComplete = adaptersComplete && detectedPciVendor;
                if (detectionComplete)
                    _cachedPciVideoCardVendors = new List<string>(videoCardVendorIds);

                SharedLogger.logger.Trace($"WinLibrary/GetCurrentPCIVideoCardVendors: Detected vendor IDs [{string.Join(", ", videoCardVendorIds)}] from {adapterDevicePaths.Count} unique adapter paths across {pathCount} returned display paths.");
                SharedLogger.logger.Debug($"WinLibrary/GetCurrentPCIVideoCardVendors: Unique adapter paths: {string.Join("; ", adapterDevicePaths)}");
                return videoCardVendorIds;
            }

        }

        // Takes a list of PCI Vendor IDs and checks if any of them are installed
        public static bool IsPCIVideoCardVendorInstalled(List<string> vendorPciIds)
        {
            List<string> currentPCIVideoCardVendors = GetAllPCIVideoCardVendors();
            foreach (string vendorPciId in vendorPciIds)
            {
                if (currentPCIVideoCardVendors.Contains(vendorPciId))
                {
                    SharedLogger.logger.Trace($"WinLibrary/IsPCIVideoCardVendorInstalled: Found PCI Vendor ID {vendorPciId} installed!");
                    return true;
                }
            }
            return false;
        }

        /*public List<DisplayMonitorInfo> GetAllConnectedMonitors()
        {
            var monitorInfos = new List<DisplayMonitorInfo>();

            int pathCount = 0;
            int modeCount = 0;
            WIN32STATUS err = CCDImport.GetDisplayConfigBufferSizes(QDC.QDC_ALL_PATHS, out pathCount, out modeCount);
            if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
                throw new WinLibraryException($"GetAllAdapterIDs returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
            }

            SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Getting the current Display Config path and mode arrays");
            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            err = CCDImport.QueryDisplayConfig(QDC.QDC_ALL_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
            {
                SharedLogger.logger.Warn($"WinLibrary/GetAllAdapterIDs: The displays were modified between GetDisplayConfigBufferSizes and QueryDisplayConfig so we need to get the buffer sizes again.");
                SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Getting the size of the largest Active Paths and Modes arrays");
                // Screen changed in between GetDisplayConfigBufferSizes and QueryDisplayConfig, so we need to get buffer sizes again
                // as per https://docs.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig 
                err = CCDImport.GetDisplayConfigBufferSizes(QDC.QDC_ALL_PATHS, out pathCount, out modeCount);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                    throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                }
                SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Getting the current Display Config path and mode arrays");
                paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                err = CCDImport.QueryDisplayConfig(QDC.QDC_ALL_PATHS, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                    throw new WinLibraryException($"The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                }
                else if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again");
                    throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again.");
                }
            }
            else if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays");
                throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays.");
            }

            foreach (var path in paths)
            {
                // get display adapter name
                var adapterInfo = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                adapterInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                adapterInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>();
                adapterInfo.Header.AdapterId = path.TargetInfo.AdapterId;
                adapterInfo.Header.Id = path.TargetInfo.Id;
                err = CCDImport.DisplayConfigGetDeviceInfo(ref adapterInfo);
                if (err == WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Successfully got the display name info from {path.TargetInfo.Id}.");
                    monitorInfos.Add(new DisplayMonitorInfo
                    {
                        FriendlyName = adapterInfo.MonitorFriendlyDeviceName,
                        ManufacturerId = adapterInfo.EdidManufactureId,
                        ProductCodeId = adapterInfo.EdidProductCodeId,
                        DevicePath = adapterInfo.MonitorDevicePath
                    });
                }
                else
                {
                    SharedLogger.logger.Warn($"WinLibrary/GetAllAdapterIDs: WARNING - DisplayConfigGetDeviceInfo returned WIN32STATUS {err} when trying to get the target info for display #{path.TargetInfo.Id}");
                }

            }

            return monitorInfos;
        }*/

        public Dictionary<ulong, string> GetAllAdapterIDs() => GetAllAdapterIDs(out _);

        private Dictionary<ulong, string> GetAllAdapterIDs(out DISPLAYCONFIG_PATH_INFO[] availablePaths)
        {
            SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Getting the current adapter ids for the videocards Windows knows about");
            Dictionary<ulong, string> currentAdapterMap = new Dictionary<ulong, string>();

            SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Testing whether the display configuration is valid (allowing tweaks).");
            // Match GetActiveConfig's view of hybrid GPU clones. Without virtual mode awareness,
            // Windows can report the external monitor under a different adapter and target ID.
            QDC selector = DisplayPathSelector(QDC.QDC_ALL_PATHS);
            int pathCount = 0;
            int modeCount = 0;
            WIN32STATUS err = CCDImport.GetDisplayConfigBufferSizes(selector, out pathCount, out modeCount);
            if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
                throw new WinLibraryException($"GetAllAdapterIDs returned WIN32STATUS {err} when trying to get the maximum path and mode sizes");
            }

            SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Getting the current Display Config path and mode arrays");
            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            err = CCDImport.QueryDisplayConfig(selector, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
            {
                SharedLogger.logger.Warn($"WinLibrary/GetAllAdapterIDs: The displays were modified between GetDisplayConfigBufferSizes and QueryDisplayConfig so we need to get the buffer sizes again.");
                SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Getting the size of the largest Active Paths and Modes arrays");
                // Screen changed in between GetDisplayConfigBufferSizes and QueryDisplayConfig, so we need to get buffer sizes again
                // as per https://docs.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-querydisplayconfig 
                err = CCDImport.GetDisplayConfigBufferSizes(selector, out pathCount, out modeCount);
                if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                    throw new WinLibraryException($"GetDisplayConfigBufferSizes returned WIN32STATUS {err} when trying to get the maximum path and mode sizes again");
                }
                SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Getting the current Display Config path and mode arrays");
                paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                err = CCDImport.QueryDisplayConfig(selector, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
                if (err == WIN32STATUS.ERROR_INSUFFICIENT_BUFFER)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                    throw new WinLibraryException($"The displays were still modified between GetDisplayConfigBufferSizes and QueryDisplayConfig, even though we tried twice. Something is wrong.");
                }
                else if (err != WIN32STATUS.ERROR_SUCCESS)
                {
                    SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again");
                    throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays again.");
                }
            }
            else if (err != WIN32STATUS.ERROR_SUCCESS)
            {
                SharedLogger.logger.Error($"WinLibrary/GetAllAdapterIDs: ERROR - QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays");
                throw new WinLibraryException($"QueryDisplayConfig returned WIN32STATUS {err} when trying to query all available displays.");
            }

            availablePaths = paths.Take(pathCount).Where(path => path.TargetInfo.TargetAvailable).ToArray();
            foreach (var path in availablePaths)
            {
                foreach (var (adapter, endpointId) in new[] { (path.TargetInfo.AdapterId, path.TargetInfo.Id), (path.SourceInfo.AdapterId, path.SourceInfo.Id) })
                {
                    if (currentAdapterMap.ContainsKey(adapter.Value))
                        continue;
                    var adapterInfo = new DISPLAYCONFIG_ADAPTER_NAME();
                    adapterInfo.Header.Type = DISPLAYCONFIG_DEVICE_INFO_TYPE.DISPLAYCONFIG_DEVICE_INFO_GET_ADAPTER_NAME;
                    adapterInfo.Header.Size = (uint)Marshal.SizeOf<DISPLAYCONFIG_ADAPTER_NAME>();
                    adapterInfo.Header.AdapterId = adapter;
                    adapterInfo.Header.Id = endpointId;
                    err = CCDImport.DisplayConfigGetDeviceInfo(ref adapterInfo);
                    currentAdapterMap[adapter.Value] = err == WIN32STATUS.ERROR_SUCCESS ? adapterInfo.AdapterDevicePath : string.Empty;
                    if (err != WIN32STATUS.ERROR_SUCCESS)
                        SharedLogger.logger.Warn($"WinLibrary/GetAllAdapterIDs: Could not query adapter {adapter.Value} ({err}).");
                }
            }

            SharedLogger.logger.Trace($"WinLibrary/GetAllAdapterIDs: Found {currentAdapterMap.Count} unique display adapters across {pathCount} returned display paths.");

            return currentAdapterMap;

        }

        public static bool GDISettingsEqual(Dictionary<string, GDI_DISPLAY_SETTING> gdi1, Dictionary<string, GDI_DISPLAY_SETTING> gdi2)
        {
            if (ReferenceEquals(gdi1, gdi2))
                return true;
            if (gdi1 == null || gdi2 == null)
                return false;
            if (gdi1.Count != gdi2.Count)
                return false;

            foreach (var kvp in gdi1)
            {
                if (!gdi2.TryGetValue(kvp.Key, out var value2) || kvp.Value != value2)
                {
                    return false;
                }
            }
            return true;
        }

        public static void RefreshTrayArea()
        {
            // Finds the Shell_TrayWnd -> TrayNotifyWnd -> SysPager -> "Notification Area" containing the visible notification area icons (windows 7 version)
            IntPtr systemTrayContainerHandle = Utils.FindWindow("Shell_TrayWnd", null);
            IntPtr systemTrayHandle = Utils.FindWindowEx(systemTrayContainerHandle, IntPtr.Zero, "TrayNotifyWnd", null);
            IntPtr sysPagerHandle = Utils.FindWindowEx(systemTrayHandle, IntPtr.Zero, "SysPager", null);
            IntPtr notificationAreaHandle = Utils.FindWindowEx(sysPagerHandle, IntPtr.Zero, "ToolbarWindow32", "Notification Area");
            // If the visible notification area icons (Windows 7 aren't found, then we're on a later version of windows, and we need to look for different window names
            if (notificationAreaHandle == IntPtr.Zero)
            {
                // Finds the Shell_TrayWnd -> TrayNotifyWnd -> SysPager -> "User Promoted Notification Area" containing the visible notification area icons (windows 10+ version)
                notificationAreaHandle = Utils.FindWindowEx(sysPagerHandle, IntPtr.Zero, "ToolbarWindow32", "User Promoted Notification Area");
                // Also attempt to find the NotifyIconOverflowWindow -> "Overflow Notification Area' window which is the hidden windoww that notification icons live when they are 
                // too numberous or are hidden by the user.
                IntPtr notifyIconOverflowWindowHandle = Utils.FindWindow("NotifyIconOverflowWindow", null);
                IntPtr overflowNotificationAreaHandle = Utils.FindWindowEx(notifyIconOverflowWindowHandle, IntPtr.Zero, "ToolbarWindow32", "Overflow Notification Area");
                // Fool the "Overflow Notification Area' window into thinking the mouse is moving over it
                // which will force windows to refresh the "Overflow Notification Area' window and remove old icons.
                RefreshTrayArea(overflowNotificationAreaHandle);
                notifyIconOverflowWindowHandle = IntPtr.Zero;
                overflowNotificationAreaHandle = IntPtr.Zero;
            }
            // Fool the "Notification Area" or "User Promoted Notification Area" window (depends on the version of windows) into thinking the mouse is moving over it
            // which will force windows to refresh the "Notification Area" or "User Promoted Notification Area" window and remove old icons.
            RefreshTrayArea(notificationAreaHandle);
            systemTrayContainerHandle = IntPtr.Zero;
            systemTrayHandle = IntPtr.Zero;
            sysPagerHandle = IntPtr.Zero;
            notificationAreaHandle = IntPtr.Zero;

        }

        private static void RefreshTrayArea(IntPtr windowHandle)
        {
            // Moves the mouse around within the window area of the supplied window
            RECT rect;
            Utils.GetClientRect(windowHandle, out rect);
            for (var x = 0; x < rect.right; x += 5)
                for (var y = 0; y < rect.bottom; y += 5)
                    Utils.SendMessage(windowHandle, Utils.WM_MOUSEMOVE, 0, (y << 16) + x);
        }

        public static bool EqualButDifferentOrder<T>(IList<T> list1, IList<T> list2)
        {

            if (list1.Count != list2.Count)
            {
                return false;
            }

            // Now we need to go through the list1, checking that all it's items are in list2
            foreach (T item1 in list1)
            {
                bool foundIt = false;
                foreach (T item2 in list2)
                {
                    if (item1.Equals(item2))
                    {
                        foundIt = true;
                        break;
                    }
                }
                if (!foundIt)
                {
                    return false;
                }
            }

            // Now we need to go through the list2, checking that all it's items are in list1
            foreach (T item2 in list2)
            {
                bool foundIt = false;
                foreach (T item1 in list1)
                {
                    if (item1.Equals(item2))
                    {
                        foundIt = true;
                        break;
                    }
                }
                if (!foundIt)
                {
                    return false;
                }
            }

            return true;
        }

    }

    [global::System.Serializable]
    public class WinLibraryException : Exception
    {
        public WinLibraryException() { }
        public WinLibraryException(string message) : base(message) { }
        public WinLibraryException(string message, Exception inner) : base(message, inner) { }
    }
}
