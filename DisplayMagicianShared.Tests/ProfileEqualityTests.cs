using System.Collections.Generic;
using DisplayMagicianShared.AMD;
using DisplayMagicianShared.Intel;
using DisplayMagicianShared.NVIDIA;
using DisplayMagicianShared.Windows;
using Xunit;

namespace DisplayMagicianShared.Tests;

public class ProfileEqualityTests
{
    private static ProfileItem Clone(uint session = 1, bool missingAdapter = false, string instance = "A")
    {
        var config = new WINDOWS_DISPLAY_CONFIG
        {
            IsCloned = true,
            DisplayConfigPaths = new DISPLAYCONFIG_PATH_INFO[2],
            DisplayConfigModes = new DISPLAYCONFIG_MODE_INFO[2]
        };
        for (int i = 0; i < 2; i++)
        {
            var adapter = new LUID { LowPart = session * 10 + (uint)i };
            uint target = i == 0 ? 256U : 4352U;
            string pci = i == 0 ? @"\\?\PCI#VEN_1002#Internal" : @"\\?\PCI#VEN_10DE#External";
            string monitor = $@"\\?\DISPLAY#Panel{i}#{instance}&UID{target}#Interface";
            if (i == 0 || !missingAdapter)
                config.DisplayAdapters.Add(adapter.Value, pci);
            config.DisplayIdentifiers.Add($"WINAPI|{pci}|Output|{target}|{monitor}|Panel");
            config.DisplayConfigPaths[i] = new DISPLAYCONFIG_PATH_INFO
            {
                Flags = DISPLAYCONFIG_PATH_FLAGS.DISPLAYCONFIG_PATH_ACTIVE,
                SourceInfo = new DISPLAYCONFIG_PATH_SOURCE_INFO { AdapterId = adapter, Id = session },
                TargetInfo = new DISPLAYCONFIG_PATH_TARGET_INFO
                {
                    AdapterId = adapter, Id = target,
                    RefreshRate = new DISPLAYCONFIG_RATIONAL { Numerator = 60, Denominator = 1 }
                }
            };
            config.DisplayConfigModes[i] = new DISPLAYCONFIG_MODE_INFO
            {
                AdapterId = adapter, Id = session,
                InfoType = DISPLAYCONFIG_MODE_INFO_TYPE.DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE,
                SourceMode = new DISPLAYCONFIG_SOURCE_MODE { Width = 1920, Height = 1080 }
            };
            config.DisplaySources.Add($"DISPLAY{i}", new List<DISPLAY_SOURCE>
            {
                new DISPLAY_SOURCE { AdapterId = adapter, SourceId = session, TargetId = target, DevicePath = monitor }
            });
            config.DisplayHDRStates.Add(new ADVANCED_HDR_INFO_PER_PATH { AdapterId = adapter, Id = target });
        }
        return new ProfileItem { WindowsDisplayConfig = config, ProfileDisplayIdentifiers = new List<string> { "clone" } };
    }

    [Fact]
    public void MissingNvidiaBoardNumberMatchesZeroFilledBufferAfterReboot()
    {
        var saved = Clone();
        var reboot = Clone(2);
        var before = new NVIDIA_PER_ADAPTER_CONFIG();
        before.BoardInfo.BoardNumber = string.Empty;
        before.BoardInfo.BoardNumberRaw = System.Array.Empty<byte>();
        var after = before;
        after.BoardInfo.BoardNumberRaw = new byte[16];
        saved.NVIDIADisplayConfig.PhysicalAdapters.Add("gpu", before);
        reboot.NVIDIADisplayConfig.PhysicalAdapters.Add("gpu", after);

        Assert.Equal(saved, reboot);
        Assert.Equal(reboot, saved);
        Assert.Equal(saved.GetHashCode(), reboot.GetHashCode());
        Assert.Single(new HashSet<ProfileItem> { saved, reboot });
        Assert.Equal(16, reboot.NVIDIADisplayConfig.PhysicalAdapters["gpu"].BoardInfo.BoardNumberRaw.Length);
    }

    [Fact]
    public void NvidiaBoardNumbersWithDataRemainDistinct()
    {
        var first = new NVIDIA_PER_ADAPTER_CONFIG();
        first.BoardInfo.BoardNumber = string.Empty;
        first.BoardInfo.BoardNumberRaw = new byte[16];
        var second = first;
        second.BoardInfo.BoardNumberRaw = new byte[16];
        second.BoardInfo.BoardNumberRaw[15] = 1;
        Assert.NotEqual(first, second);

        first.BoardInfo.BoardNumberRaw[15] = 2;
        Assert.NotEqual(first, second);
        first.BoardInfo.BoardNumberRaw[15] = 1;
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());

        second.BoardInfo.BoardNumber = "different";
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void LegacyCloneMatchesAcrossRebootsWithoutModifyingSavedData()
    {
        var saved = Clone(missingAdapter: true);
        var current = Clone(2);
        var reboot = Clone(3, instance: "B");
        current.Name = "Renamed";
        current.NVIDIADisplayConfig.DisplayNames.Add("temporary", "display");
        current.WindowsDisplayConfig.DisplayHDRStates.Reverse();
        current.WindowsDisplayConfig.DisplayIdentifiers.Reverse();
        var profiles = new[] { saved, current, reboot };
        foreach (var left in profiles)
        foreach (var right in profiles)
        {
            Assert.True(left.Equals(right));
            Assert.True(left == right);
            Assert.Equal(left.GetHashCode(), right.GetHashCode());
        }
        Assert.Single(new HashSet<ProfileItem>(profiles));
        Assert.Single(saved.WindowsDisplayConfig.DisplayAdapters);
    }

    [Fact]
    public void CapturedTargetsCanMatchWithoutReadingLiveIdentifiers()
    {
        var saved = Clone(missingAdapter: true);
        var current = new OfflineProfile { WindowsDisplayConfig = Clone(2).WindowsDisplayConfig };
        var snapshot = new OfflineProfile
        {
            WindowsDisplayConfig = saved.WindowsDisplayConfig,
            NVIDIADisplayConfig = saved.NVIDIADisplayConfig,
            AMDDisplayConfig = saved.AMDDisplayConfig,
            IntelDisplayConfig = saved.IntelDisplayConfig
        };
        current.ProfileDisplayIdentifiers = new List<string> { "changed identifier" };
        Assert.True(snapshot.Equals(current));
        Assert.True(current.Equals(snapshot));
        Assert.Equal(snapshot.GetHashCode(), current.GetHashCode());
    }

    private sealed class OfflineProfile : ProfileItem
    {
        public override List<string> ProfileDisplayIdentifiers
        {
            get => throw new System.InvalidOperationException("Comparison requested live identifiers.");
            set => base.ProfileDisplayIdentifiers = value;
        }
    }

    [Fact]
    public void DiagnosticHdrValuesAndEquivalentRefreshRatesAreIgnored()
    {
        var saved = Clone();
        var current = Clone();
        var windows = current.WindowsDisplayConfig;
        var hdr = windows.DisplayHDRStates[0];
        hdr.SDRWhiteLevel.SDRWhiteLevel = 2000;
        hdr.AdvancedColorInfo.BitsPerColorChannel = 10;
        windows.DisplayHDRStates[0] = hdr;
        windows.DisplayConfigPaths[0].TargetInfo.RefreshRate = new DISPLAYCONFIG_RATIONAL { Numerator = 60000, Denominator = 1000 };
        Assert.Equal(saved, current);
        Assert.Equal(saved.GetHashCode(), current.GetHashCode());
    }

    [Fact]
    public void SourceHashIgnoresSessionIdsAndMonitorInstance()
    {
        var a = Clone().WindowsDisplayConfig.DisplaySources["DISPLAY1"][0];
        var b = Clone(2, instance: "B").WindowsDisplayConfig.DisplaySources["DISPLAY1"][0];
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Theory]
    [InlineData("resolution")]
    [InlineData("refresh")]
    [InlineData("hdr")]
    [InlineData("scaling")]
    [InlineData("topology")]
    [InlineData("monitor")]
    [InlineData("vendor")]
    public void DifferentSettingsRemainDistinct(string change)
    {
        var saved = Clone(missingAdapter: true);
        var current = Clone();
        var config = current.WindowsDisplayConfig;
        switch (change)
        {
            case "resolution": config.DisplayConfigModes[1].SourceMode.Width++; break;
            case "refresh": config.DisplayConfigPaths[1].TargetInfo.RefreshRate.Numerator++; break;
            case "hdr":
                var hdr = config.DisplayHDRStates[1];
                hdr.AdvancedColorInfo.Value = 2;
                config.DisplayHDRStates[1] = hdr;
                break;
            case "scaling":
            case "monitor":
                var source = config.DisplaySources["DISPLAY1"][0];
                if (change == "monitor")
                    source.DevicePath = source.DevicePath.Replace("Panel1", "Other");
                else
                    source.SourceDPIScalingInfo.Current++;
                config.DisplaySources["DISPLAY1"][0] = source;
                break;
            case "topology": config.IsCloned = false; break;
            case "vendor":
                var amd = current.AMDDisplayConfig;
                amd.IsEyefinity = !amd.IsEyefinity;
                current.AMDDisplayConfig = amd;
                break;
        }
        current.WindowsDisplayConfig = config;
        Assert.False(saved.Equals(current));
        Assert.False(current.Equals(saved));
    }

    [Fact]
    public void AmbiguousIdentifierCannotSupplyMissingAdapter()
    {
        var saved = Clone(missingAdapter: true);
        var current = Clone();
        foreach (var profile in new[] { saved, current })
        {
            var ids = profile.WindowsDisplayConfig.DisplayIdentifiers;
            ids.Add(ids[1].Replace("External", "Another"));
        }
        Assert.False(saved.Equals(current));
        Assert.False(current.Equals(saved));
    }

    [Fact]
    public void ExistingAdapterIdentityTakesPrecedenceOverAnIdentifier()
    {
        var saved = Clone();
        var current = Clone();
        current.WindowsDisplayConfig.DisplayAdapters[11] = "different adapter";
        Assert.False(saved.Equals(current));
        Assert.False(current.Equals(saved));
    }

    [Fact]
    public void IndependentCollectionsAndIgnoredIdsHashEqually()
    {
        var left = new AMD_GAMMA_RAMP { Gamma = new List<ushort> { 0, 123, 456 } };
        var right = new AMD_GAMMA_RAMP { Gamma = new List<ushort> { 0, 123, 456 } };
        Assert.Equal(left, right);
        Assert.Equal(left.GetHashCode(), right.GetHashCode());
        var a = new INTEL_DISPLAY_CONFIG();
        var b = new INTEL_DISPLAY_CONFIG();
        a.PhysicalAdapters.Add("a", new INTEL_ADAPTER());
        a.PhysicalAdapters.Add("b", new INTEL_ADAPTER());
        b.PhysicalAdapters.Add("b", new INTEL_ADAPTER());
        b.PhysicalAdapters.Add("a", new INTEL_ADAPTER());
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        var path = new DISPLAYCONFIG_PATH_TARGET_INFO { Id = 1 };
        var other = new DISPLAYCONFIG_PATH_TARGET_INFO { Id = 2 };
        Assert.Equal(path, other);
        Assert.Equal(path.GetHashCode(), other.GetHashCode());
    }
}
