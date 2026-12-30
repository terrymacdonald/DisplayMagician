using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using DisplayMagician;
using DisplayMagician.UIForms;
using DisplayMagicianShared;
using DisplayMagicianShared.AMD;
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

    [STAThread]
    private static int Main()
    {
        TestDisplayProfileStepDelay();
        TestDisplayProfileTimingLog();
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
}
