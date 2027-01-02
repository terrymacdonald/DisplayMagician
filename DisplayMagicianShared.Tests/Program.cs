using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;
using DisplayMagician;
using DisplayMagician.UIForms;
using DisplayMagicianShared;
using DisplayMagicianShared.AMD;
using DisplayMagicianShared.Intel;
using DisplayMagicianShared.NVIDIA;
using DisplayMagicianShared.Windows;
using Newtonsoft.Json.Linq;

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

    private static void TestDriverSettings()
    {
        ProfileItem Capture(string vendor, bool supported, bool enabled, bool failed = false)
        {
            ProfileItem profile = (ProfileItem)RuntimeHelpers.GetUninitializedObject(typeof(ProfileItem));
            profile.ProfileDisplayIdentifiers = new List<string> { "monitor" };
            profile.WindowsDisplayConfig = new WINDOWS_DISPLAY_CONFIG();
            var intel = new INTEL_DISPLAY_CONFIG { IsInUse = vendor == "Intel", SettingsCaptureVersion = 1 };
            var amd = new AMD_DISPLAY_CONFIG { IsInUse = vendor == "AMD" };
            var nvidia = new NVIDIA_DISPLAY_CONFIG { IsInUse = vendor == "NVIDIA" };
            var adapter = new INTEL_ADAPTER { IsSupportedThreeDSettings = true };
            if (supported)
                adapter.ThreeDSettings.Add(new IGCLWrapper.ThreeDFeatureGetSetDto
                {
                    FeatureType = IGCLWrapper.ctl_3d_feature_t.CTL_3D_FEATURE_LOW_LATENCY,
                    Value = new IGCLWrapper.PropertyDto { BoolType = new IGCLWrapper.PropertyBooleanDto { Enable = enabled } }
                });
            intel.PhysicalAdapters.Add("gpu", adapter);
            amd.Displays.Add(1, new AMD_DISPLAY_WITH_SETTINGS { IsSupportedFreeSync = supported, IsEnabledFreeSync = enabled });
            var drs = new NVIDIA_DRS_CONFIG { IsBaseProfile = true };
            if (supported)
                drs.DriverSettings.Add(new NVAPIWrapper.NVAPIDrsSettingDto { SettingId = 7, SettingName = "Frame limit", CurrentDwordValue = enabled ? 1u : 0u });
            drs.ProfileInfo.NumOfSettings = (uint)drs.DriverSettings.Count;
            nvidia.DRSSettings.Add(drs);
            if (failed)
            {
                T Fail<T>(T data, string name) where T : struct
                {
                    object boxed = data;
                    typeof(T).GetField("ReadFailures", BindingFlags.NonPublic | BindingFlags.Instance)
                        .SetValue(boxed, new HashSet<string> { name });
                    return (T)boxed;
                }
                intel = Fail(intel, "Low Latency");
                amd = Fail(amd, "FreeSync");
                nvidia = Fail(nvidia, "driver settings");
            }
            profile.IntelDisplayConfig = intel.IsInUse ? intel : new INTEL_DISPLAY_CONFIG();
            profile.AMDDisplayConfig = amd.IsInUse ? amd : new AMD_DISPLAY_CONFIG();
            profile.NVIDIADisplayConfig = nvidia.IsInUse ? nvidia : new NVIDIA_DISPLAY_CONFIG();
            return profile;
        }

        FieldInfo cache = typeof(ProfileRepository).GetField("_liveProfile", BindingFlags.Static | BindingFlags.NonPublic);
        object previous = cache.GetValue(null);
        string Advisory(ProfileItem saved, ProfileItem live)
        {
            cache.SetValue(null, live);
            return string.Join(" ", ProfileRepository.GetDriverSettingsAdvisories(saved));
        }

        try
        {
            foreach (string vendor in new[] { "Intel", "AMD", "NVIDIA" })
            {
                ProfileItem missing = Capture(vendor, false, false);
                ProfileItem saved = Capture(vendor, true, true);
                ProfileItem same = Capture(vendor, true, true);
                ProfileItem changed = Capture(vendor, true, false);
                ProfileItem failed = Capture(vendor, false, false, true);
                Check($"{vendor} unavailable on both sides", missing.MatchesCurrentLayout(Capture(vendor, false, false)) && Advisory(missing, missing) == "");
                Check($"{vendor} shared value agrees", saved.MatchesCurrentLayout(same) && Advisory(saved, same) == "");
                Check($"{vendor} shared value differs", !saved.MatchesCurrentLayout(changed) && Advisory(saved, changed) == "");
                Check($"{vendor} driver upgrade", missing.MatchesCurrentLayout(saved) && Advisory(missing, saved).Contains("Newly available"));
                Check($"{vendor} driver downgrade", saved.MatchesCurrentLayout(missing) && Advisory(saved, missing).Contains("no longer available"));
                string warning = Advisory(saved, failed);
                Check($"{vendor} failed read is unverified", warning.Contains("Could not verify") && !warning.Contains("no longer available"));
                Check($"{vendor} strict equality and original settings preserved", !missing.Equals(saved) && saved.Equals(same));
            }

            var amdOld = Capture("AMD", true, true);
            var amdNew = Capture("AMD", true, true);
            amdOld.AMDDisplayConfig.GPUs["gpu"] = new AMD_GPU_WITH_SETTINGS { HasThreeDSettings = true };
            var gpu = new AMD_GPU_WITH_SETTINGS
            {
                HasThreeDSettings = true,
                ThreeDSettings = new ADLXWrapper.All3DSettingsDto
                {
                    AntiLag = new ADLXWrapper.AntiLagDto { IsSupported = true, IsEnabled = true }
                }
            };
            amdNew.AMDDisplayConfig.GPUs["gpu"] = gpu;
            Check("AMD GPU feature added", amdOld.MatchesCurrentLayout(amdNew) && Advisory(amdOld, amdNew).Contains("Anti-Lag"));
            gpu.ThreeDSettings = gpu.ThreeDSettings with { AntiLag = gpu.ThreeDSettings.AntiLag with { IsEnabled = false } };
            amdOld.AMDDisplayConfig.GPUs["gpu"] = gpu;
            Check("AMD GPU shared value changed", !amdOld.MatchesCurrentLayout(amdNew));

            var nvOld = Capture("NVIDIA", true, true);
            var nvNew = Capture("NVIDIA", true, true);
            var nvAdapter = new NVIDIA_PER_ADAPTER_CONFIG();
            nvAdapter.Displays["monitor"] = new NVIDIA_PER_DISPLAY_CONFIG();
            nvOld.NVIDIADisplayConfig.PhysicalAdapters["gpu"] = nvAdapter;
            nvAdapter = new NVIDIA_PER_ADAPTER_CONFIG();
            nvAdapter.Displays["monitor"] = new NVIDIA_PER_DISPLAY_CONFIG { HasOutputMode = true, OutputMode = NVAPIWrapper._NV_DISPLAY_OUTPUT_MODE.NV_DISPLAY_OUTPUT_MODE_HDR10 };
            nvNew.NVIDIADisplayConfig.PhysicalAdapters["gpu"] = nvAdapter;
            Check("NVIDIA display feature added", !nvOld.Equals(nvNew) && nvOld.MatchesCurrentLayout(nvNew) && Advisory(nvOld, nvNew).Contains("output mode"));
            nvOld.NVIDIADisplayConfig.PhysicalAdapters["gpu"].Displays["monitor"] = new NVIDIA_PER_DISPLAY_CONFIG { HasOutputMode = true };
            Check("NVIDIA display shared value changed", !nvOld.MatchesCurrentLayout(nvNew));

            var intelOld = Capture("Intel", true, false);
            var intelNew = Capture("Intel", true, true);
            intelNew.IntelDisplayConfig.PhysicalAdapters["gpu"].ThreeDSettings.Add(new IGCLWrapper.ThreeDFeatureGetSetDto
            {
                FeatureType = IGCLWrapper.ctl_3d_feature_t.CTL_3D_FEATURE_FRAME_LIMIT
            });
            Check("Intel addition cannot mask changed shared setting", !intelOld.MatchesCurrentLayout(intelNew)
                && Advisory(intelOld, intelNew).Contains("Frame Limit"));
            intelOld = Capture("Intel", true, true);
            Check("Intel shared value preserved with added feature", intelOld.MatchesCurrentLayout(intelNew));
            intelNew.IntelDisplayConfig.PhysicalAdapters["gpu"].ThreeDSettings.Reverse();
            Check("Intel comparison does not modify capture", intelOld.MatchesCurrentLayout(intelNew)
                && intelNew.IntelDisplayConfig.PhysicalAdapters["gpu"].ThreeDSettings.Count == 2);

            var original = Capture("Intel", false, false);
            var current = Capture("Intel", true, true);
            original.AMDDisplayConfig = Capture("AMD", true, true).AMDDisplayConfig;
            current.AMDDisplayConfig = Capture("AMD", false, false).AMDDisplayConfig;
            original.NVIDIADisplayConfig = Capture("NVIDIA", true, false).NVIDIADisplayConfig;
            current.NVIDIADisplayConfig = Capture("NVIDIA", true, true).NVIDIADisplayConfig;
            string combined = Advisory(original, current);
            Check("Mixed driver availability cannot hide a shared mismatch", !original.MatchesCurrentLayout(current)
                && combined.Contains("Intel") && combined.Contains("AMD"));
            current.NVIDIADisplayConfig = original.NVIDIADisplayConfig;
            Check("Mixed driver support changes preserve active layout", original.MatchesCurrentLayout(current));
            var legacy = original.IntelDisplayConfig;
            legacy.SettingsCaptureVersion = 0;
            original.IntelDisplayConfig = legacy;
            Check("Legacy Intel profile remains usable", original.MatchesCurrentLayout(current));
            Check("Recapture clears advisory", Advisory(current, current) == "");
        }
        finally
        {
            cache.SetValue(null, previous);
        }
    }

    [STAThread]
    private static int Main()
    {
        TestDriverSettings();
        TestNotificationSettingsLayout();
        TestDisplayProfileStepDelay();
        TestDisplayProfileTimingLog();
        TestShortcutDisplaySnapshot();
        TestConfigurationOnlyPresentation();
        TestDisplayDetectionRefresh();
        TestWindowsDisplayCacheInvalidation();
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

    private static void TestDisplayDetectionRefresh()
    {
        MethodInfo combine = typeof(ProfileItem).GetMethod("CombineConnectedIdentifiers", BindingFlags.Static | BindingFlags.NonPublic);
        List<string>[] sources =
        {
            new List<string> { "nvidia", "shared" },
            new List<string> { "amd", "shared" },
            new List<string>(),
            new List<string> { "windows" }
        };
        List<string> combined = (List<string>)combine.Invoke(null, new object[] { sources });
        Check("connected discovery preserves all sources, duplicates, and sorted order",
            combined.SequenceEqual(new[] { "amd", "nvidia", "shared", "shared", "windows" }));
        sources[2] = null;
        Check("failed connected discovery is not treated as a complete snapshot",
            combine.Invoke(null, new object[] { sources }) == null);

        MethodInfo refresh = typeof(ProfileRepository).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Single(method => method.Name == "RefreshDisplayState" && method.GetParameters().Length == 3);
        FieldInfo connectedField = typeof(ProfileRepository).GetField("_connectedDisplayIdentifiers", BindingFlags.Static | BindingFlags.NonPublic);
        List<string> original = (List<string>)connectedField.GetValue(null);
        ProfileItem profile = (ProfileItem)RuntimeHelpers.GetUninitializedObject(typeof(ProfileItem));
        int discoveries = 0;
        bool captureSucceeded = true;
        List<string> captured = combined;
        Func<(bool Success, ProfileItem Profile, List<string> Identifiers)> capture = () => (captureSucceeded, profile, captured);
        Func<List<string>> discover = () =>
        {
            discoveries++;
            return new List<string> { "fallback" };
        };

        (bool Success, ProfileItem Profile) Run()
        {
            object[] arguments = { capture, discover, null };
            bool succeeded = (bool)refresh.Invoke(null, arguments);
            return (succeeded, (ProfileItem)arguments[2]);
        }

        try
        {
            var result = Run();
            Check("successful display refresh reuses discovery from the same capture",
                result.Success && ReferenceEquals(result.Profile, profile) && discoveries == 0 &&
                ((List<string>)connectedField.GetValue(null)).SequenceEqual(combined));

            captured = new List<string> { "new-monitor" };
            result = Run();
            Check("a later display refresh uses its own new discovery",
                result.Success && discoveries == 0 &&
                ((List<string>)connectedField.GetValue(null)).SequenceEqual(captured));

            captured = null;
            result = Run();
            Check("incomplete discovery falls back without losing a successful active profile",
                result.Success && ReferenceEquals(result.Profile, profile) && discoveries == 1 &&
                ((List<string>)connectedField.GetValue(null)).SequenceEqual(new[] { "fallback" }));

            captured = combined;
            captureSucceeded = false;
            result = Run();
            Check("failed active capture uses independent discovery instead of partial results",
                !result.Success && discoveries == 2 &&
                ((List<string>)connectedField.GetValue(null)).SequenceEqual(new[] { "fallback" }));
        }
        finally
        {
            connectedField.SetValue(null, original);
        }
    }

    private static void TestWindowsDisplayCacheInvalidation()
    {
        WinLibrary library = (WinLibrary)RuntimeHelpers.GetUninitializedObject(typeof(WinLibrary));
        FieldInfo active = typeof(WinLibrary).GetField("_activeDisplayConfig", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo invalidate = typeof(WinLibrary).GetMethod("InvalidateActiveConfig", BindingFlags.Instance | BindingFlags.NonPublic);
        active.SetValue(library, new WINDOWS_DISPLAY_CONFIG());
        invalidate.Invoke(library, null);
        Check("Windows configuration cache can be invalidated after a layout change", active.GetValue(library) == null);
    }

    private static void TestConfigurationOnlyPresentation()
    {
        ProfileItem full = (ProfileItem)RuntimeHelpers.GetUninitializedObject(typeof(ProfileItem));
        full.NVIDIADisplayConfig = new NVIDIA_DISPLAY_CONFIG();
        full.AMDDisplayConfig = new AMD_DISPLAY_CONFIG();
        full.IntelDisplayConfig = new INTEL_DISPLAY_CONFIG();
        full.WindowsDisplayConfig = new WINDOWS_DISPLAY_CONFIG();
        full.ProfileDisplayIdentifiers = new List<string> { "captured-monitor" };

        MethodInfo update = typeof(ProfileItem).GetMethod("UpdateCapturedPresentation", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo screens = typeof(ProfileItem).GetField("_screens", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo icon = typeof(ProfileItem).GetField("_profileIcon", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo bitmap = typeof(ProfileItem).GetField("_profileBitmap", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo shortcutBitmap = typeof(ProfileItem).GetField("_profileShortcutBitmap", BindingFlags.Instance | BindingFlags.NonPublic);
        int positionCaptures = 0;
        Func<List<ScreenPosition>> capturePositions = () =>
        {
            positionCaptures++;
            return new List<ScreenPosition>
            {
                new ScreenPosition { ScreenWidth = 1920, ScreenHeight = 1080, Colour = Color.Blue }
            };
        };

        update.Invoke(full, new object[] { true, capturePositions });
        Bitmap fullBitmap = (Bitmap)bitmap.GetValue(full);
        Bitmap fullShortcutBitmap = (Bitmap)shortcutBitmap.GetValue(full);
        Check("full capture generates screen positions and presentation",
            positionCaptures == 1 && ((List<ScreenPosition>)screens.GetValue(full)).Count == 1 &&
            icon.GetValue(full) != null && fullBitmap != null && fullShortcutBitmap != null);

        ProfileItem configurationOnly = (ProfileItem)clone.Invoke(full, null);
        update.Invoke(configurationOnly, new object[] { false, capturePositions });
        Check("configuration-only capture skips screen positions and clears presentation",
            positionCaptures == 1 && ((List<ScreenPosition>)screens.GetValue(configurationOnly)).Count == 0 &&
            icon.GetValue(configurationOnly) == null && bitmap.GetValue(configurationOnly) == null &&
            shortcutBitmap.GetValue(configurationOnly) == null);
        Check("clearing a temporary snapshot does not alter shared presentation",
            ((List<ScreenPosition>)screens.GetValue(full)).Count == 1 &&
            ReferenceEquals(fullBitmap, bitmap.GetValue(full)) && ReferenceEquals(fullShortcutBitmap, shortcutBitmap.GetValue(full)));
        Check("configuration-only snapshot preserves captured configuration and equality",
            configurationOnly.ProfileDisplayIdentifiers.SequenceEqual(full.ProfileDisplayIdentifiers) && full.Equals(configurationOnly));

        update.Invoke(configurationOnly, new object[] { true, capturePositions });
        Bitmap regeneratedBitmap = (Bitmap)bitmap.GetValue(configurationOnly);
        Bitmap regeneratedShortcutBitmap = (Bitmap)shortcutBitmap.GetValue(configurationOnly);
        Check("a later full capture regenerates presentation",
            positionCaptures == 2 && icon.GetValue(configurationOnly) != null &&
            regeneratedBitmap != null && !ReferenceEquals(fullBitmap, regeneratedBitmap) &&
            regeneratedShortcutBitmap != null && !ReferenceEquals(fullShortcutBitmap, regeneratedShortcutBitmap));

        fullBitmap.Dispose();
        fullShortcutBitmap.Dispose();
        regeneratedBitmap.Dispose();
        regeneratedShortcutBitmap.Dispose();
    }

    private static void TestNotificationSettingsLayout()
    {
        using SettingsForm form = new SettingsForm();
        Control status = form.Controls.Find("cb_show_status_action", true).Single();
        Control messages = form.Controls.Find("cb_show_message_toasts", true).Single();
        Control reminder = form.Controls.Find("cb_show_minimise_action", true).Single();
        Control warning = form.Controls.Find("lbl_notification_warnings", true).Single();
        Control nextSetting = form.Controls.Find("cb_wake_up_gpus", true).Single();
        Check("notification warning fits below the notification checkboxes and above the next setting",
            new[] { status, messages, reminder }.All(control => control.Bottom <= warning.Top)
            && warning.Bottom <= nextSetting.Top
            && new[] { status, messages, reminder, warning }.All(control => control.Parent.ClientRectangle.Contains(control.Bounds)));
    }

    private static void TestDisplayProfileStepDelay()
    {
        using (SettingsForm form = new SettingsForm())
        {
            NumericUpDown control = (NumericUpDown)form.Controls.Find("nud_display_profile_step_delay", true)[0];
            Control label = form.Controls.Find("lbl_display_profile_step_delay", true)[0];
            Control units = form.Controls.Find("lbl_display_profile_step_delay_unit", true)[0];
            Check("settings form exposes the step delay with the expected range and default",
                control.Minimum == 0 && control.Maximum == 5000 && control.Value == 300);
            Check("step delay controls do not overlap",
                !label.Bounds.IntersectsWith(control.Bounds) && !units.Bounds.IntersectsWith(control.Bounds));
        }

        MethodInfo readSettings = typeof(ProgramSettings).GetMethod("ReadSettings", BindingFlags.Static | BindingFlags.NonPublic);
        Check("new settings default the display step delay to 300 ms", new ProgramSettings().DisplayProfileStepDelayMs == 300);
        ProgramSettings legacy = (ProgramSettings)readSettings.Invoke(null, new object[] { "{\"SettingsFileVersion\":\"3\",\"Settings\":{}}" });
        Check("legacy settings default the display step delay to 300 ms", legacy.DisplayProfileStepDelayMs == 300);
        ProgramSettings defaults = (ProgramSettings)readSettings.Invoke(null, new object[] { "{\"SettingsFileVersion\":\"4\",\"Settings\":{}}" });
        Check("older settings default the display step delay to 300 ms", defaults.DisplayProfileStepDelayMs == 300);

        bool rejected = false;
        try { defaults.DisplayProfileStepDelayMs = 5001; }
        catch (ArgumentOutOfRangeException) { rejected = true; }
        Check("out-of-range display step delay is rejected", rejected);

        string file = Path.Combine(Path.GetTempPath(), $"DisplayMagician-step-delay-{Guid.NewGuid():N}.json");
        string backup = file + ".v4-legacy.bak";
        string explicitFile = file + ".explicit";
        string explicitBackup = explicitFile + ".v4-legacy.bak";
        string previousSettingsFile = ProgramSettings._programSettingsStorageJsonFullFileName;
        try
        {
            ProgramSettings._programSettingsStorageJsonFullFileName = file;
            foreach (int value in new[] { 0, 500, 5000 })
            {
                defaults.DisplayProfileStepDelayMs = value;
                bool saved = defaults.SaveSettings();
                ProgramSettings restored = ProgramSettings.LoadSettings();
                Check($"display step delay {value} ms survives a settings save and load", saved && restored != null && restored.DisplayProfileStepDelayMs == value);
            }

            string original = "{\"SettingsFileVersion\":\"4\",\"Settings\":{\"ShowSplashScreen\":false,\"CustomSetting\":\"preserved\"}}";
            File.WriteAllText(file, original);
            JObject root = JObject.Parse(original);
            Type migrator = typeof(ProgramSettings).Assembly.GetType("DisplayMagician.ConfigMigrationRunner");
            MethodInfo migrate = migrator.GetMethod("MigratePreviousSettings", BindingFlags.Static | BindingFlags.NonPublic);
            migrate.Invoke(null, new object[] { file, root, (JObject)root["Settings"] });
            JObject migrated = JObject.Parse(File.ReadAllText(file));
            Check("settings migration backs up and preserves existing settings",
                File.ReadAllText(backup) == original && (string)migrated["SettingsFileVersion"] == "5"
                && (bool)migrated["Settings"]["ShowSplashScreen"] == false
                && (string)migrated["Settings"]["CustomSetting"] == "preserved"
                && (int)migrated["Settings"]["DisplayProfileStepDelayMs"] == 300);

            string explicitOriginal = "{\"SettingsFileVersion\":\"4\",\"Settings\":{\"DisplayProfileStepDelayMs\":500}}";
            File.WriteAllText(explicitFile, explicitOriginal);
            JObject explicitRoot = JObject.Parse(explicitOriginal);
            migrate.Invoke(null, new object[] { explicitFile, explicitRoot, (JObject)explicitRoot["Settings"] });
            Check("settings migration preserves an explicit existing step delay",
                (int)JObject.Parse(File.ReadAllText(explicitFile))["Settings"]["DisplayProfileStepDelayMs"] == 500);

            Type consoleProgram = Assembly.Load("DisplayMagicianConsole").GetType("DisplayMagicianConsole.Program");
            MethodInfo readConsoleDelay = consoleProgram.GetMethod("ReadDisplayProfileStepDelayMs", BindingFlags.Static | BindingFlags.NonPublic);
            Check("console reads migrated step delay", (int)readConsoleDelay.Invoke(null, new object[] { file }) == 300);
            File.WriteAllText(file, "{\"Settings\":{}}");
            Check("console defaults older settings to 300 ms", (int)readConsoleDelay.Invoke(null, new object[] { file }) == 300);
            File.WriteAllText(file, "{\"Settings\":{\"DisplayProfileStepDelayMs\":null}}");
            Check("console defaults a null step delay to 300 ms", (int)readConsoleDelay.Invoke(null, new object[] { file }) == 300);
            File.WriteAllText(file, "{\"Settings\":{\"DisplayProfileStepDelayMs\":0}}");
            Check("console accepts zero step delay", (int)readConsoleDelay.Invoke(null, new object[] { file }) == 0);
            File.WriteAllText(file, "{\"Settings\":{\"DisplayProfileStepDelayMs\":5000}}");
            Check("console accepts maximum step delay", (int)readConsoleDelay.Invoke(null, new object[] { file }) == 5000);
            File.WriteAllText(file, "{\"Settings\":{\"DisplayProfileStepDelayMs\":5001}}");
            rejected = false;
            try { readConsoleDelay.Invoke(null, new object[] { file }); }
            catch (TargetInvocationException ex) when (ex.InnerException is InvalidDataException) { rejected = true; }
            Check("console rejects out-of-range step delay", rejected);
        }
        finally
        {
            ProgramSettings._programSettingsStorageJsonFullFileName = previousSettingsFile;
            if (File.Exists(file)) File.Delete(file);
            if (File.Exists(backup)) File.Delete(backup);
            if (File.Exists(explicitFile)) File.Delete(explicitFile);
            if (File.Exists(explicitBackup)) File.Delete(explicitBackup);
            if (File.Exists(file + ".bak")) File.Delete(file + ".bak");
        }
    }

    private static void TestDisplayProfileTimingLog()
    {
        NLog.Logger previousLogger = SharedLogger.logger;
        using NLog.LogFactory factory = new NLog.LogFactory();
        NLog.Targets.MemoryTarget target = new NLog.Targets.MemoryTarget("timing") { Layout = "${message}" };
        NLog.Config.LoggingConfiguration configuration = new NLog.Config.LoggingConfiguration(factory);
        configuration.AddRule(NLog.LogLevel.Debug, NLog.LogLevel.Fatal, target);
        factory.Configuration = configuration;
        try
        {
            SharedLogger.logger = factory.GetLogger("timing-test");
            ConstructorInfo constructor = typeof(ProfileRepository.DisplayOperation).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(Mutex) }, null);
            Mutex mutex = new Mutex(true);
            using ProfileRepository.DisplayOperation operation = (ProfileRepository.DisplayOperation)constructor.Invoke(new object[] { mutex });
            ApplyProfileResult result = operation.ApplyRequestedProfile(null, CancellationToken.None, true, 300);
            Check("failed profile application emits a timed result using the existing logger",
                result == ApplyProfileResult.Error && target.Logs.Any(message =>
                    message.Contains("ProfileRepository/ApplyRequestedProfile: Applying '<null>' took ")
                    && message.Contains("result=Error") && message.Contains("stepDelay=300 ms")));
        }
        finally
        {
            SharedLogger.logger = previousLogger;
        }
    }

    private static void TestShortcutDisplaySnapshot()
    {
        ProfileItem profile = (ProfileItem)RuntimeHelpers.GetUninitializedObject(typeof(ProfileItem));
        profile.Name = "Snapshot test";
        profile.NVIDIADisplayConfig = new NVIDIA_DISPLAY_CONFIG();
        profile.AMDDisplayConfig = new AMD_DISPLAY_CONFIG();
        profile.IntelDisplayConfig = new INTEL_DISPLAY_CONFIG();
        profile.WindowsDisplayConfig = new WINDOWS_DISPLAY_CONFIG
        {
            DisplayConfigPaths = new DISPLAYCONFIG_PATH_INFO[1]
        };
        profile.WallpaperConfiguration = new WallpaperConfig { WallpaperMode = Wallpaper.Mode.DoNothing };

        MethodInfo core = typeof(ProfileRepository).GetMethod("ApplyRequestedProfileCore", BindingFlags.Static | BindingFlags.NonPublic);
        int captures = 0;
        int applies = 0;
        bool captureSucceeded = true;
        bool allowedFallback = false;
        bool capturedWallpaper = false;
        bool appliedLayout = false;
        bool appliedWallpaper = false;
        ProfileItem current = profile;
        CancellationTokenSource cancelDuringCapture = null;
        Func<bool, bool, (ProfileItem Profile, bool Captured)> capture = (wallpaper, fallback) =>
        {
            captures++;
            capturedWallpaper = wallpaper;
            allowedFallback = fallback;
            cancelDuringCapture?.Cancel();
            return (current, captureSucceeded);
        };
        Func<ProfileItem, CancellationToken, bool, bool, int, ApplyProfileResult> apply = (requested, token, layout, wallpaper, delay) =>
        {
            applies++;
            appliedLayout = layout;
            appliedWallpaper = wallpaper;
            return ApplyProfileResult.Successful;
        };

        (ApplyProfileResult Result, ProfileItem Rollback, bool CaptureFailed, bool ApplicationStarted) Run(bool rollback, bool requireWallpaper, CancellationToken token = default)
        {
            object[] arguments = { profile, token, true, 300, rollback, requireWallpaper, capture, apply, null, false, false };
            ApplyProfileResult result = (ApplyProfileResult)core.Invoke(null, arguments);
            return (result, (ProfileItem)arguments[8], (bool)arguments[9], (bool)arguments[10]);
        }

        var outcome = Run(true, true);
        Check("shortcut uses one strict snapshot for rollback and an already-active comparison",
            outcome.Result == ApplyProfileResult.Successful && ReferenceEquals(outcome.Rollback, profile)
            && !outcome.CaptureFailed && !outcome.ApplicationStarted && captures == 1 && applies == 0 && !allowedFallback && !capturedWallpaper);
        ProfileItem originalRollback = outcome.Rollback;

        captureSucceeded = false;
        outcome = Run(true, true);
        Check("failed rollback snapshot prevents display application",
            outcome.Result == ApplyProfileResult.Error && outcome.Rollback == null && outcome.CaptureFailed && !outcome.ApplicationStarted && applies == 0);

        captureSucceeded = true;
        profile.WallpaperConfiguration = new WallpaperConfig { WallpaperMode = Wallpaper.Mode.Apply };
        outcome = Run(true, true);
        Check("temporary shortcut does not change wallpaper when rollback wallpaper is unavailable",
            outcome.Result == ApplyProfileResult.Successful && capturedWallpaper && !allowedFallback
            && outcome.Rollback.WallpaperConfiguration.WallpaperMode == Wallpaper.Mode.DoNothing
            && profile.WallpaperConfiguration.WallpaperMode == Wallpaper.Mode.Apply
            && outcome.ApplicationStarted && applies == 1 && !appliedLayout && !appliedWallpaper);

        outcome = Run(true, false);
        Check("permanent shortcut can apply wallpaper when rollback wallpaper is unavailable",
            outcome.Result == ApplyProfileResult.Successful && applies == 2 && appliedWallpaper);

        captureSucceeded = false;
        outcome = Run(false, false);
        Check("ordinary application retains vendor fallback and proceeds after capture failure",
            outcome.Result == ApplyProfileResult.Successful && allowedFallback && !outcome.CaptureFailed
            && outcome.Rollback == null && applies == 3 && appliedLayout);

        captureSucceeded = true;
        profile.WallpaperConfiguration = new WallpaperConfig { WallpaperMode = Wallpaper.Mode.DoNothing };
        MethodInfo clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
        current = (ProfileItem)clone.Invoke(profile, null);
        NVIDIA_DISPLAY_CONFIG changedNvidia = current.NVIDIADisplayConfig;
        changedNvidia.IsCloned = true;
        current.NVIDIADisplayConfig = changedNvidia;
        int beforeRetry = captures;
        outcome = Run(false, false);
        Check("retry captures the current layout again and preserves the original rollback",
            outcome.Result == ApplyProfileResult.Successful && captures == beforeRetry + 1 && allowedFallback
            && outcome.Rollback == null && ReferenceEquals(originalRollback, profile) && applies == 4 && appliedLayout);

        WINDOWS_DISPLAY_CONFIG invalidWindows = current.WindowsDisplayConfig;
        invalidWindows.DisplayConfigPaths = Array.Empty<DISPLAYCONFIG_PATH_INFO>();
        current.WindowsDisplayConfig = invalidWindows;
        outcome = Run(true, true);
        Check("unusable rollback snapshot prevents display application",
            outcome.Result == ApplyProfileResult.Error && outcome.CaptureFailed && outcome.Rollback == null && applies == 4);

        current = profile;
        using CancellationTokenSource duringCapture = new CancellationTokenSource();
        cancelDuringCapture = duringCapture;
        outcome = Run(true, true, duringCapture.Token);
        cancelDuringCapture = null;
        Check("cancellation during snapshot prevents display application",
            outcome.Result == ApplyProfileResult.Cancelled && ReferenceEquals(outcome.Rollback, profile) && !outcome.ApplicationStarted && applies == 4);

        using CancellationTokenSource cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        int previousCaptures = captures;
        outcome = Run(true, true, cancellation.Token);
        Check("cancelled shortcut does not capture or apply a display profile",
            outcome.Result == ApplyProfileResult.Cancelled && captures == previousCaptures && applies == 4);

        profile.ProfileDisplayIdentifiers = new List<string> { "monitor" };
        profile.AMDDisplayConfig = new AMD_DISPLAY_CONFIG { IsInUse = true };
        profile.AMDDisplayConfig.Displays.Add(1, new AMD_DISPLAY_WITH_SETTINGS { IsSupportedFreeSync = true });
        current = (ProfileItem)clone.Invoke(profile, null);
        current.AMDDisplayConfig = new AMD_DISPLAY_CONFIG { IsInUse = true };
        current.AMDDisplayConfig.Displays.Add(1, new AMD_DISPLAY_WITH_SETTINGS());
        outcome = Run(false, false);
        Check("shortcut skips application for availability changes", outcome.Result == ApplyProfileResult.Successful && applies == 4);
        object failed = current.AMDDisplayConfig;
        typeof(AMD_DISPLAY_CONFIG).GetField("ReadFailures", BindingFlags.NonPublic | BindingFlags.Instance)
            .SetValue(failed, new HashSet<string> { "FreeSync" });
        current.AMDDisplayConfig = (AMD_DISPLAY_CONFIG)failed;
        outcome = Run(false, false);
        Check("shortcut reports a failed query without reapplying", outcome.Result == ApplyProfileResult.VendorVerificationIncomplete && applies == 4);
    }
}
