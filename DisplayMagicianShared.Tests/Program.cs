using System;
using System.Reflection;
using DisplayMagicianShared.AMD;

internal static class Program
{
    private static int _failures;

    private static void Check(string name, bool value)
    {
        Console.WriteLine($"{(value ? "PASS" : "FAIL")} {name}");
        if (!value)
            _failures++;
    }

    private static AMD_SLSMAP_CONFIG CreateMap()
    {
        AMD_SLSMAP_CONFIG map = new AMD_SLSMAP_CONFIG();
        map.SLSMap.Grid.SLSGridRow = 1;
        map.SLSMap.Grid.SLSGridColumn = 2;
        map.SLSTargets.Add(new ADL_SLS_TARGET { SLSGridPositionX = 0, ViewSize = new ADL_MODE { XRes = 1920, YRes = 1080 } });
        map.SLSTargets.Add(new ADL_SLS_TARGET { SLSGridPositionX = 1, ViewSize = new ADL_MODE { XRes = 1920, YRes = 1080 } });
        map.SLSOffsets.Add(new ADL_SLS_OFFSET { BezelModeIndex = 1, BezelOffsetX = 20 });
        return map;
    }

    private static int Main()
    {
        AMD_SLSMAP_CONFIG saved = CreateMap();
        AMD_SLSMAP_CONFIG current = CreateMap();
        current.SLSMap.AdapterIndex = 99;
        current.SLSMap.SLSMapIndex = 77;
        current.SLSMap.NumNativeMode = 5;
        current.SLSMap.NumBezelMode = 6;
        current.SLSMap.SLSMapMask = 7;
        current.SLSMap.Grid.SLSGridMask = 8;
        current.NativeModes.Add(new ADL_SLS_MODE { SLSModeIndex = 7 });
        current.BezelModes.Add(new ADL_BEZEL_TRANSIENT_MODE { SLSModeIndex = 9 });
        current.TransientModes.Add(new ADL_BEZEL_TRANSIENT_MODE { SLSModeIndex = 3 });
        current.NativeModeOffsets.Add(new ADL_SLS_OFFSET { BezelOffsetX = 88 });
        ADL_SLS_TARGET target = current.SLSTargets[0];
        target.ViewSize.RefreshRate = 143.9f;
        target.ViewSize.ModeMask = 12;
        target.SLSTargetMask = 4;
        current.SLSTargets[0] = target;
        Check("capabilities, unused modes and runtime indexes do not affect equality", saved.Equals(current));
        Check("equal maps have equal hashes", saved.GetHashCode() == current.GetHashCode());
        Check("comparison preserves driver data", current.SLSMap.AdapterIndex == 99 && current.SLSMap.NumNativeMode == 5 && current.NativeModes.Count == 1);

        current = CreateMap();
        current.SLSMap.Grid.SLSGridColumn = 3;
        Check("different grid is rejected", !saved.Equals(current));
        current = CreateMap();
        target = current.SLSTargets[0];
        target.SLSGridPositionX = 4;
        current.SLSTargets[0] = target;
        Check("different grid placement is rejected", !saved.Equals(current));
        current = CreateMap();
        target = current.SLSTargets[0];
        target.DisplayTarget.DisplayID.DisplayPhysicalIndex = 4;
        current.SLSTargets[0] = target;
        Check("different grid membership is rejected", !saved.Equals(current));
        current = CreateMap();
        current.SLSMap.Orientation = 1;
        Check("different orientation is rejected", !saved.Equals(current));
        current = CreateMap();
        ADL_SLS_OFFSET offset = current.SLSOffsets[0];
        offset.BezelOffsetX++;
        current.SLSOffsets[0] = offset;
        Check("different bezel offsets are rejected", !saved.Equals(current));

        AMD_SLS_CONFIG savedConfig = new AMD_SLS_CONFIG { IsSlsEnabled = true };
        AMD_SLS_CONFIG currentConfig = new AMD_SLS_CONFIG { IsSlsEnabled = true };
        savedConfig.SLSMapConfigs.Add(saved);
        currentConfig.SLSMapConfigs.Add(saved);
        savedConfig.SLSEnabledDisplayTargets.Add(new ADL_MODE { XRes = 3840, YRes = 1080, RefreshRate = 144 });
        currentConfig.SLSEnabledDisplayTargets.Add(new ADL_MODE { XRes = 3840, YRes = 1080, RefreshRate = 143.9f, ModeMask = 7 });
        Check("ADL refresh readback and capabilities do not affect SLS equality",
            savedConfig.Equals(currentConfig) && savedConfig.GetHashCode() == currentConfig.GetHashCode());

        object boxed = new AMD_SLS_CONFIG();
        MethodInfo add = typeof(AMD_SLS_CONFIG).GetMethod("AddMatchingModes", BindingFlags.Instance | BindingFlags.NonPublic);
        ADL_MODE match = new ADL_MODE { XRes = 3840, YRes = 1080 };
        ADL_MODE mismatch = new ADL_MODE { XRes = 1920, YRes = 1080 };
        ADL_SLS_MODE[] native = { new ADL_SLS_MODE { DisplayMode = match } };
        ADL_BEZEL_TRANSIENT_MODE[] bezel = Array.Empty<ADL_BEZEL_TRANSIENT_MODE>();
        bool firstAdapter = (bool)add.Invoke(boxed, new object[] { new[] { match, mismatch }, native, bezel });
        AMD_SLS_CONFIG observed = (AMD_SLS_CONFIG)boxed;
        Check("only the matching mode is recorded", firstAdapter && observed.SLSEnabledDisplayTargets.Count == 1 && observed.SLSEnabledDisplayTargets[0].Equals(match));
        bool secondAdapter = (bool)add.Invoke(boxed, new object[] { new[] { mismatch }, native, bezel });
        Check("previous adapter does not mark the next adapter active", !secondAdapter && ((AMD_SLS_CONFIG)boxed).IsSlsEnabled);
        ADL_BEZEL_TRANSIENT_MODE[] matchingBezel = { new ADL_BEZEL_TRANSIENT_MODE { DisplayMode = mismatch } };
        bool bezelMatch = (bool)add.Invoke(boxed, new object[] { new[] { mismatch }, native, matchingBezel });
        Check("bezel-compensated mode is detected", bezelMatch && ((AMD_SLS_CONFIG)boxed).SLSEnabledDisplayTargets.Count == 2);
        return _failures;
    }
}
