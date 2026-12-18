using System.Collections.Generic;
using DisplayMagician.UserAgent.Runtime.Windows;
using Xunit;
using AgentWinLibrary = DisplayMagician.UserAgent.Runtime.Windows.WinLibrary;

namespace DisplayMagician.UserAgent.Tests;

public sealed class DisplayAdapterMappingTests
{
    [Fact]
    public void MappingUsesTheMonitorPathWhenAnAdapterIdentityHasChanged()
    {
        WINDOWS_DISPLAY_CONFIG saved = new WINDOWS_DISPLAY_CONFIG
        {
            DisplayAdapters = new Dictionary<ulong, string> { [1] = "old-adapter" },
            DisplayConfigPaths = [CreatePath(1, 3, 4)]
        };
        DISPLAY_SOURCE source = new DISPLAY_SOURCE { AdapterId = new LUID { LowPart = 1 }, SourceId = 3, TargetId = 4, DevicePath = "saved-monitor" };
        var adapters = new Dictionary<ulong, string> { [2] = "different-adapter", [9] = "other-adapter" };
        DISPLAYCONFIG_PATH_INFO[] paths = [CreatePath(2, 3, 4), CreatePath(9, 3, 4)];
        var monitors = new Dictionary<(ulong, uint), string> { [(2, 4)] = "saved-monitor", [(9, 4)] = "other-monitor" };

        Assert.True(AgentWinLibrary.TryResolveAdapterIds(saved, [1], [source], adapters, paths, monitors, out Dictionary<ulong, ulong> resolved));
        Assert.Equal(2UL, resolved[1]);

        monitors[(9, 4)] = "saved-monitor";
        Assert.False(AgentWinLibrary.TryResolveAdapterIds(saved, [1], [source], adapters, paths, monitors, out _));
    }

    [Fact]
    public void MappingDoesNotAssignTwoSavedAdaptersToOneCurrentAdapter()
    {
        WINDOWS_DISPLAY_CONFIG saved = new WINDOWS_DISPLAY_CONFIG
        {
            DisplayAdapters = new Dictionary<ulong, string> { [1] = "adapter", [2] = "adapter" },
            DisplayConfigPaths = [CreatePath(1, 3, 4), CreatePath(2, 5, 6)]
        };

        Assert.False(AgentWinLibrary.TryResolveAdapterIds(saved, [1, 2], [], new Dictionary<ulong, string> { [9] = "adapter" }, [], new(), out _));
    }

    private static DISPLAYCONFIG_PATH_INFO CreatePath(uint adapter, uint source, uint target) => new DISPLAYCONFIG_PATH_INFO
    {
        SourceInfo = new DISPLAYCONFIG_PATH_SOURCE_INFO { AdapterId = new LUID { LowPart = adapter }, Id = source },
        TargetInfo = new DISPLAYCONFIG_PATH_TARGET_INFO { AdapterId = new LUID { LowPart = adapter }, Id = target }
    };
}
