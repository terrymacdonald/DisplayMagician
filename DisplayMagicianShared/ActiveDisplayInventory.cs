using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using DisplayMagicianShared.AMD;
using DisplayMagicianShared.Intel;
using DisplayMagicianShared.NVIDIA;
using DisplayMagicianShared.Windows;
using EDIDParser;
using Microsoft.Win32;

namespace DisplayMagicianShared
{
    internal static class ActiveDisplayInventory
    {
        private const string NvidiaVendor = "VEN_10DE";
        private const string AmdVendor = "VEN_1002";
        private const string IntelVendor = "VEN_8086";

        private readonly record struct MonitorEdid(string Manufacturer, uint Product, uint Serial);
        private readonly record struct VendorMonitor(string Identifier, string Vendor, ulong Id, string SourceName, MonitorEdid Edid);

        internal static List<string> GetIdentifiers(WINDOWS_DISPLAY_CONFIG windows, NVIDIA_DISPLAY_CONFIG nvidia,
            AMD_DISPLAY_CONFIG amd, INTEL_DISPLAY_CONFIG intel, Func<string, byte[]> readEdid = null)
        {
            readEdid ??= ReadMonitorEdid;
            List<VendorMonitor> vendorMonitors = GetVendorMonitors(nvidia, amd, intel);
            HashSet<string> identifiers = new HashSet<string>(vendorMonitors.Select(monitor => monitor.Identifier), StringComparer.OrdinalIgnoreCase);
            var targets = windows.GetMonitorTargets().Select(target => new
            {
                Target = target,
                NvidiaAggregate = target.IsOnVendor(NvidiaVendor) && windows.DisplayIdentifiers.Any(identifier => target.MatchesIdentifier(identifier)
                    && identifier.Split('|', 6)[5].StartsWith("NV Surround", StringComparison.OrdinalIgnoreCase)),
                AmdAggregate = target.IsOnVendor(AmdVendor) && windows.DisplayIdentifiers.Any(identifier => target.MatchesIdentifier(identifier)
                    && identifier.Split('|', 6)[5].Contains("Eyefinity", StringComparison.OrdinalIgnoreCase)),
                Edid = !string.IsNullOrEmpty(target.DevicePath) ? ParseEdid(readEdid(target.DevicePath)) : default
            }).ToList();

            HashSet<WindowsMonitorTarget> coveredTargets = new HashSet<WindowsMonitorTarget>();
            foreach (var group in vendorMonitors.Where(monitor => monitor.Edid.Serial != 0).GroupBy(monitor => (monitor.Vendor, monitor.Edid)))
            {
                var matchingTargets = targets.Where(row => row.Edid == group.Key.Edid && row.Target.IsOnVendor(group.Key.Vendor)).ToList();
                if (group.Count() == 1 && matchingTargets.Count == 1 && !matchingTargets[0].NvidiaAggregate && !matchingTargets[0].AmdAggregate)
                {
                    VendorMonitor monitor = group.Single();
                    WindowsMonitorTarget target = matchingTargets[0].Target;
                    if (string.IsNullOrEmpty(monitor.SourceName) || string.Equals(monitor.SourceName, target.SourceName, StringComparison.OrdinalIgnoreCase))
                        coveredTargets.Add(target);
                }
                else if (matchingTargets.Count != 0)
                {
                    SharedLogger.logger.Debug("ActiveDisplayInventory/GetIdentifiers: Keeping Windows targets with an ambiguous vendor monitor match.");
                }
            }

            // NVAPI can identify a live source even when EDID is unavailable. A source with multiple targets
            // needs the individual EDID match above, otherwise the source does not identify a monitor.
            foreach (var group in vendorMonitors.Where(monitor => !nvidia.MosaicConfig.IsMosaicEnabled && monitor.Vendor == NvidiaVendor && !string.IsNullOrEmpty(monitor.SourceName))
                .GroupBy(monitor => monitor.SourceName, StringComparer.OrdinalIgnoreCase))
            {
                var matchingTargets = targets.Where(row => string.Equals(row.Target.SourceName, group.Key, StringComparison.OrdinalIgnoreCase)).ToList();
                if (group.Count() != 1 || matchingTargets.Count != 1 || matchingTargets[0].NvidiaAggregate || !matchingTargets[0].Target.IsOnVendor(NvidiaVendor))
                    continue;
                if (group.Single().Edid.Serial == 0 || matchingTargets[0].Edid.Serial == 0 || group.Single().Edid == matchingTargets[0].Edid)
                    coveredTargets.Add(matchingTargets[0].Target);
            }

            // Mosaic grids identify the physical members and NVAPI links the grid to its current Windows source.
            if (nvidia.MosaicConfig.IsMosaicEnabled)
            {
                foreach (var grid in nvidia.MosaicConfig.MosaicGridTopologies.Grids)
                {
                    var memberIds = grid.Displays.Select(display => (ulong)display.DisplayId).ToHashSet();
                    var members = vendorMonitors.Where(monitor => monitor.Vendor == NvidiaVendor && memberIds.Contains(monitor.Id)).ToList();
                    if (memberIds.Count <= 1 || memberIds.Count != grid.Displays.Length || members.Count != memberIds.Count)
                        continue;

                    string[] names = members.Select(monitor => monitor.SourceName).Where(name => !string.IsNullOrEmpty(name))
                        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    if (names.Length == 1)
                    {
                        var candidates = targets.Where(row => row.Target.IsOnVendor(NvidiaVendor)
                            && string.Equals(row.Target.SourceName, names[0], StringComparison.OrdinalIgnoreCase)).ToList();
                        if (candidates.Count == 1 && candidates[0].NvidiaAggregate)
                            coveredTargets.Add(candidates[0].Target);
                    }
                }
            }

            // ADLX gives the grid's members and desktop geometry. Require a single active aggregate with that geometry.
            if (amd.IsEyefinity && amd.EyefinityDesktop.Grid is { Count: > 1 } gridNodes)
            {
                var memberIds = gridNodes.Select(node => node.DisplayUniqueId).ToHashSet();
                if (memberIds.Count == gridNodes.Count && memberIds.All(id => vendorMonitors.Any(monitor => monitor.Vendor == AmdVendor && monitor.Id == id)))
                {
                    var candidates = targets.Where(row => row.AmdAggregate
                        && windows.DisplayConfigModes.Any(mode => mode.InfoType == DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE
                            && mode.AdapterId == row.Target.Path.SourceInfo.AdapterId && mode.Id == row.Target.Path.SourceInfo.Id
                            && mode.SourceMode.Width == amd.EyefinityDesktop.SizeWidth && mode.SourceMode.Height == amd.EyefinityDesktop.SizeHeight
                            && mode.SourceMode.Position.X == amd.EyefinityDesktop.TopLeftX && mode.SourceMode.Position.Y == amd.EyefinityDesktop.TopLeftY)).ToList();
                    if (candidates.Count == 1)
                        coveredTargets.Add(candidates[0].Target);
                }
            }

            foreach (INTEL_ADAPTER adapter in intel.PhysicalAdapters.Values.Where(adapter => adapter.IsCombinedDisplay))
            {
                var children = adapter.CombinedDisplay.ChildInfos;
                if (children == null || children.Count < 2)
                    continue;
                uint output = adapter.CombinedDisplay.CombinedDisplayOutputWindowsDisplayEncoderId;
                var memberIds = children.Select(child => child.DisplayOutputWindowsDisplayEncoderId).ToHashSet();
                if (memberIds.Count != children.Count || memberIds.Contains(output))
                    continue;

                var intelMonitors = vendorMonitors.Where(monitor => monitor.Vendor == IntelVendor && monitor.Identifier.Split('#') is { Length: >= 11 } fields
                    && uint.TryParse(fields[2], out uint pciId) && pciId == adapter.AdapterProperties.PciDeviceId
                    && ushort.TryParse(fields[3], out ushort subsystemId) && subsystemId == adapter.AdapterProperties.PciSubsysId).ToList();
                if (!memberIds.All(member => intelMonitors.Count(monitor => monitor.Id == member) == 1))
                    continue;

                var candidates = targets.Where(row => row.Target.Path.TargetInfo.Id == output
                    && row.Target.IsOnPciDevice(adapter.AdapterProperties.PciVendorId, adapter.AdapterProperties.PciDeviceId, adapter.AdapterProperties.RevId)).ToList();
                if (candidates.Count != 1 || string.IsNullOrWhiteSpace(candidates[0].Target.DevicePath))
                    continue;

                coveredTargets.Add(candidates[0].Target);
                foreach (VendorMonitor monitor in intelMonitors.Where(monitor => monitor.Id == output))
                    identifiers.Remove(monitor.Identifier);
            }

            foreach (string identifier in windows.DisplayIdentifiers)
            {
                // Tie the identifier to a single captured target before suppressing it.
                var matches = targets.Where(row => row.Target.MatchesIdentifier(identifier)).ToList();
                if (matches.Count != 1 || !coveredTargets.Contains(matches[0].Target))
                    identifiers.Add(identifier);
            }

            return identifiers.OrderBy(identifier => identifier, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static List<VendorMonitor> GetVendorMonitors(NVIDIA_DISPLAY_CONFIG nvidia, AMD_DISPLAY_CONFIG amd, INTEL_DISPLAY_CONFIG intel)
        {
            List<VendorMonitor> monitors = new List<VendorMonitor>();
            foreach (string identifier in nvidia.DisplayIdentifiers)
            {
                string[] parts = identifier.Split('|');
                if (parts.Length == 9 && uint.TryParse(parts[8], out uint id) && id != 0)
                {
                    nvidia.DisplayNames.TryGetValue(parts[8], out string sourceName);
                    MonitorEdid edid = uint.TryParse(parts[6], out uint product) && uint.TryParse(parts[7], out uint serial)
                        && serial is > 0 and < uint.MaxValue ? new MonitorEdid(parts[5].ToUpperInvariant(), product, serial) : default;
                    monitors.Add(new VendorMonitor(identifier, NvidiaVendor, id, sourceName, edid));
                }
                else
                    monitors.Add(new VendorMonitor(identifier, NvidiaVendor, 0, null, default));
            }

            foreach (string identifier in amd.DisplayIdentifiers)
            {
                string[] parts = identifier.Split('|');
                MonitorEdid edid = default;
                ulong id = 0;
                if (parts.Length >= 2 && ulong.TryParse(parts[^1], out id) && amd.Displays.TryGetValue(id, out AMD_DISPLAY_WITH_SETTINGS display)
                    && !string.IsNullOrWhiteSpace(display.EDID))
                {
                    try
                    {
                        string hex = string.Concat(display.EDID.Where(character => !char.IsWhiteSpace(character) && character != '-'));
                        edid = ParseEdid(Convert.FromHexString(hex));
                    }
                    catch (FormatException ex)
                    {
                        SharedLogger.logger.Debug(ex, $"ActiveDisplayInventory/GetVendorMonitors: Invalid ADLX EDID for display {id}.");
                    }
                }
                monitors.Add(new VendorMonitor(identifier, AmdVendor, id, null, edid));
            }

            var intelEdids = intel.Displays.Values.ToLookup(display => display.DisplayDeviceID?.Split("-PORT_", StringSplitOptions.None).LastOrDefault());
            foreach (string identifier in intel.DisplayIdentifiers)
            {
                string[] parts = identifier.Split('#');
                MonitorEdid edid = default;
                uint id = 0;
                if (parts.Length >= 2 && uint.TryParse(parts[^1], out id))
                {
                    var displays = intelEdids[parts[^1]].ToList();
                    if (displays.Count == 1)
                        edid = ParseEdid(displays[0].Edid);
                }
                monitors.Add(new VendorMonitor(identifier, IntelVendor, id, null, edid));
            }

            return monitors;
        }

        private static MonitorEdid ParseEdid(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 128 || bytes[0] != 0 || bytes[7] != 0
                || !bytes.AsSpan(1, 6).SequenceEqual(new byte[] { 255, 255, 255, 255, 255, 255 })
                || bytes.Take(128).Sum(value => value) % 256 != 0)
                return default;

            try
            {
                EDID edid = new EDID(bytes[..128]);
                return edid.SerialNumber is > 0 and < uint.MaxValue && !string.IsNullOrEmpty(edid.ManufacturerCode)
                    ? new MonitorEdid(edid.ManufacturerCode.ToUpperInvariant(), edid.ProductCode, edid.SerialNumber)
                    : default;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IndexOutOfRangeException || ex is InvalidDataException)
            {
                SharedLogger.logger.Debug(ex, "ActiveDisplayInventory/ParseEdid: Ignoring invalid monitor identity data.");
                return default;
            }
        }

        private static byte[] ReadMonitorEdid(string devicePath)
        {
            string[] parts = devicePath.Split('#');
            if (parts.Length != 4 || !string.Equals(parts[0], @"\\?\DISPLAY", StringComparison.OrdinalIgnoreCase)
                || parts[1].Length == 0 || parts[2].Length == 0 || parts[1].Contains('\\') || parts[2].Contains('\\'))
                return null;

            try
            {
                // The device interface path identifies the monitor instance which owns this EDID.
                using RegistryKey key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{parts[1]}\{parts[2]}\Device Parameters");
                return key?.GetValue("EDID") as byte[];
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
            {
                SharedLogger.logger.Debug(ex, $"ActiveDisplayInventory/ReadMonitorEdid: Could not read the EDID for {devicePath}.");
                return null;
            }
        }
    }
}
