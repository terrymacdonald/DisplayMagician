using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Diagnostics;
using DisplayMagician.Processes;
using System.ComponentModel;
using Newtonsoft.Json;
using Windows.ApplicationModel;
using Windows.System;
using Windows.ApplicationModel.Core;
using Windows.System.Diagnostics;
using System.Threading.Tasks;
using System.Threading;
using System.Runtime.InteropServices;

namespace DisplayMagician.AppLibraries
{
    public class LocalApp : App
    {
        private string _LocalAppId;
        private string _LocalAppName;
        private string _LocalAppExePath;
        private string _LocalAppDir;
        private string _LocalAppExe;
        private bool _LocalExecutableArgumentsRequired = false;
        private string _LocalAppProcessName;
        private List<Process> _LocalAppProcesses = new List<Process>();
        private string _LocalAppIconPath;
        private InstalledAppType _LocalAppType = InstalledAppType.InstalledProgram;
        //private Package _LocalAppPackage;
        private AppListEntry _LocalAppListEntry;
        private Package _LocalAppPackage;
        private AppDiagnosticInfoWatcher _LocalAppUWPWatcher = null;
        private string _LocalAppFamilyName = "";
        private AppResourceGroupExecutionState _LocalAppIsRunning = AppResourceGroupExecutionState.NotRunning;
        //private string _gogURI;
        private static readonly LocalLibrary _LocalAppLibrary = LocalLibrary.GetLibrary();
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public LocalApp() 
        {
            // put in some sensible defaults for the properties
            _LocalAppId = "";
            _LocalAppName = "";
            _LocalAppExePath = "";
            _LocalAppDir = "";
            _LocalAppExe = "";
            _LocalAppProcessName = "";
            _LocalAppIconPath = "";
        }

        public LocalApp(string LocalAppId, string LocalAppName, string LocalAppExePath, string LocalAppIconPath)
        {

            //_AppRegistryKey = $@"{LocalLibrary.registryGogInstallsKey}\\{LocalAppId}";
            _LocalAppId = LocalAppId;
            _LocalAppName = LocalAppName;
            _LocalAppExePath = LocalAppExePath;
            _LocalAppDir = Path.GetDirectoryName(LocalAppExePath);
            _LocalAppExe = Path.GetFileName(_LocalAppExePath);
            _LocalAppProcessName = Path.GetFileNameWithoutExtension(_LocalAppExePath);
            _LocalAppIconPath = LocalAppIconPath;

        }

        [DefaultValue("")]
        public override string Id
        {
            get => _LocalAppId;
            set => _LocalAppId = value;
        }

        [DefaultValue("")]
        public override string Name
        {
            get => _LocalAppName;
            set => _LocalAppName = value;
        }

        [DefaultValue(SupportedAppLibraryType.Unknown)]
        public override SupportedAppLibraryType AppLibraryType
        {
            get
            {
                if (_LocalAppType == InstalledAppType.InstalledProgram)
                {
                    return SupportedAppLibraryType.LocalInstalledApp;
                }
                else if (_LocalAppType == InstalledAppType.UWP)
                {
                    return SupportedAppLibraryType.LocalUWPApp;
                }
                return SupportedAppLibraryType.Unknown;
            }
        }

        [DefaultValue("")]
        public override string IconPath
        {
            get => _LocalAppIconPath;
            set => _LocalAppIconPath = value;
        }

        [DefaultValue("")]
        public override string ExePath
        {
            get => _LocalAppExePath;
            set => _LocalAppExePath = value;
        }

        [DefaultValue(false)]
        public override bool ExecutableArgumentsRequired {
            get => _LocalExecutableArgumentsRequired;
            set => _LocalExecutableArgumentsRequired = value;
        }

        [DefaultValue("")]
        public override string Directory
        {
            get => _LocalAppDir;
            set => _LocalAppDir = value;
        }

        [DefaultValue("")]
        public override string ProcessName
        {
            get => _LocalAppProcessName;
            set => _LocalAppProcessName = value;
        }

        [DefaultValue(default(List<Process>))]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Process discovery replaces the process list through the public virtual property.")]
        public override List<Process> Processes
        {
            get => _LocalAppProcesses;
            set => _LocalAppProcesses = value;
        }

        [DefaultValue(InstalledAppType.InstalledProgram)]
        public InstalledAppType LocalAppType
        {
            get => _LocalAppType;
            set => _LocalAppType = value;
        }

        [DefaultValue("")]
        public string FamilyName
        {
            get => _LocalAppFamilyName;
            set => _LocalAppFamilyName = value;
        }

        [JsonIgnore]
        public AppListEntry AppListEntry
        {
            get => _LocalAppListEntry;
            set => _LocalAppListEntry = value;
        }

        [JsonIgnore]
        public Package AppPackage
        {
            get => _LocalAppPackage;
            set => _LocalAppPackage = value;
        }

        [JsonIgnore]
        public override AppLibrary AppLibrary
        {
            get => _LocalAppLibrary;
        }

        [JsonIgnore]
        public override bool IsRunning
        {
            get
            {
                // Check if it is an installed program app
                if (LocalAppType == InstalledAppType.InstalledProgram)
                {
                    return ProcessUtils.IsConfiguredProgramRunning(_LocalAppExePath);
                }
                else if (LocalAppType == InstalledAppType.UWP)
                {
                    if (_LocalAppListEntry is AppListEntry)
                    {
                        if (UWPIsRunning(_LocalAppId).Result)
                        {
                            return true;
                        }
                        else
                        {
                            // UWP App has exited, so we should remove the UWPWatcher if it hasn't already been done
                            if (_LocalAppUWPWatcher != null)
                            {
                                _LocalAppUWPWatcher.Stop();
                                _LocalAppUWPWatcher = null;
                            }
                            return false;
                        }
                        
                    }
                    else
                    {
                        logger.Error($"LocalApp/IsRunning: This UWP LocalApp does not have a Package associated with it. There was an error created when we started the LocalApp, which means we cannot use the same reference now.");
                        return false;
                    }
                }
                else
                {
                    logger.Error($"LocalApp/IsRunning: This LocalApp is not a recognised InstalledAppType.");
                    return false;
                }
                    

            }
                
                
        }        

        [JsonIgnore]
        public override bool IsUpdating
        {
            get
            {
                return false;
            }
        }

        [JsonIgnore]
        public override bool IsInstalled
        {
            get
            {
                // Check if it is an installed program app
                if (LocalAppType == InstalledAppType.InstalledProgram)
                {
                    return !string.IsNullOrWhiteSpace(_LocalAppExePath) && File.Exists(_LocalAppExePath);
                }
                else if (LocalAppType == InstalledAppType.UWP)
                {
                    if (UWPIsInstalled(_LocalAppId).Result)
                    {
                        return true;
                    }
                    else
                    {
                        return false;
                    }
                }
                else
                {
                    logger.Error($"LocalApp/IsRunning: This LocalApp is not a recognised InstalledAppType.");
                    return false;
                }
            }
        }

        private void UWPWatcherAdded(AppDiagnosticInfoWatcher sender, AppDiagnosticInfoWatcherEventArgs args)
        {
            // This function is run whenever a new UWP app is started
            if (args.AppDiagnosticInfo.AppInfo.AppUserModelId == _LocalAppId)
            {
                _LocalAppIsRunning = AppResourceGroupExecutionState.Running;
            }

        }

        private void UWPWatcherRemoved(AppDiagnosticInfoWatcher sender, AppDiagnosticInfoWatcherEventArgs args)
        {
            // This function is run whenever a new UWP app is stopped or terminated
            if (args.AppDiagnosticInfo.AppInfo.AppUserModelId == _LocalAppId)
            {
                _LocalAppIsRunning = AppResourceGroupExecutionState.NotRunning;                
            }

        }

        private async Task<bool> UWPIsRunning(string aumid)
        {
            if (!Program.AppHasPackageIdentity)
            {
                logger.Debug($"LocalApp/UWPIsRunning: DisplayMagician is not running with package identity. UWP running-state checks are disabled for {aumid}.");
                return false;
            }

            // First check whether we actually have permission to use the AppDiagnosticInfo APIs.
            // Without a package identity (i.e. running as an unpackaged Win32 app), this will
            // return Limited or Denied, and calling RequestInfoForAppAsync will throw a
            // ThreadAbortException / "insufficient rights" error. Fall back to the watcher state
            // in that case — the watcher was started in Start() and tracks Added/Removed events.
            var accessStatus = await AppDiagnosticInfo.RequestAccessAsync();
            if (accessStatus != DiagnosticAccessStatus.Allowed)
            {
                logger.Debug($"LocalApp/UWPIsRunning: AppDiagnosticInfo access is {accessStatus} (not Allowed) for {aumid}. Falling back to watcher state.");
                return _LocalAppIsRunning == AppResourceGroupExecutionState.Running;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                IList<AppDiagnosticInfo> infos = await AppDiagnosticInfo.RequestInfoForAppAsync(aumid).AsTask(cts.Token);
                foreach (var thing in infos)
                {
                    var groups = thing.GetResourceGroups();
                    if (groups.Count == 0)
                        return false;

                    // We only check the first resource group as it represents the main part of the UWP app.
                    // NOTE: this may not always be the right group, but there is no reliable way to pick the correct one.
                    AppResourceGroupExecutionState status = groups[0].GetStateReport().ExecutionState;

                    // NotRunning: Windows has terminated the app (~10s after user closes it).
                    // Unknown:    Windows cannot determine the state — treat as not running.
                    // Running / Suspending: the app is alive (Suspending is a transient state, app is still present).
                    // Suspended: the app is frozen in memory. Treated as not running so DisplayMagician
                    //            reverts settings promptly once the app is suspended/closed.
                    //            Change to `true` here if you want to keep waiting while the app is suspended.
                    return status == AppResourceGroupExecutionState.Running
                        || status == AppResourceGroupExecutionState.Suspending;
                }

                // No diagnostic info returned — app is not running.
                return false;
            }
            catch (OperationCanceledException)
            {
                logger.Debug($"LocalApp/UWPIsRunning: Timeout waiting for AppDiagnosticInfo for {aumid}. Falling back to watcher state.");
                return _LocalAppIsRunning == AppResourceGroupExecutionState.Running;
            }
            catch (Exception ex)
            {
                logger.Debug(ex, $"LocalApp/UWPIsRunning: AppDiagnosticInfo.RequestInfoForAppAsync({aumid}) caused an exception. Falling back to watcher state.");
                return _LocalAppIsRunning == AppResourceGroupExecutionState.Running;
            }
        }

        private async Task<bool> UWPIsInstalled(string aumid)
        {
            if (!Program.AppHasPackageIdentity)
            {
                logger.Debug($"LocalApp/UWPIsInstalled: DisplayMagician is not running with package identity. UWP install checks are disabled for {aumid}.");
                return false;
            }

            // Request access to app diagnostics
            var accessStatus = await AppDiagnosticInfo.RequestAccessAsync();
            if (accessStatus != DiagnosticAccessStatus.Allowed)
            {
                logger.Debug($"LocalApp/UWPIsInstalled: Access to app diagnostics denied or limited: {accessStatus}");
                return false;
            }

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            try
            {
                // Attempt to retrieve diagnostic info with a timeout
                var infos = await AppDiagnosticInfo.RequestInfoForAppAsync(aumid).AsTask(cts.Token);
                foreach (var info in infos)
                {
                    var installPath = info.AppInfo.Package.InstalledPath;
                    return !string.IsNullOrWhiteSpace(installPath) && File.Exists(installPath);
                }
                return false;
            }
            catch (OperationCanceledException)
            {
                logger.Debug($"\"LocalApp/UWPIsInstalled: Timeout while retrieving diagnostic info for AUMID: {aumid}");
                return false;
            }
            catch (Exception ex)
            {
                logger.Debug(ex, $"\"LocalApp/UWPIsInstalled: Exception occurred while retrieving diagnostic info for AUMID: {aumid}");
                return false;
            }
        }

        public override bool CopyTo(App LocalApp)
        {
            if (!(LocalApp is LocalApp))
                return false;

            // Copy all the App data over to the other App
            LocalApp.IconPath = IconPath;
            LocalApp.Id = Id;
            LocalApp.Name = Name;
            LocalApp.ExePath = ExePath;
            LocalApp.Directory = Directory;
            return true;
        }

        public override bool Start(out List<Process> processesStarted, string gameArguments = "", ProcessPriority priority = ProcessPriority.Normal, int timeout = 20, bool runExeAsAdmin = false)
        {
            processesStarted = new List<Process>();
            
            if (LocalAppType == InstalledAppType.InstalledProgram)
            {
                processesStarted = ProcessUtils.StartProcess(ExePath, Arguments, priority, timeout, runExeAsAdmin);
                if (processesStarted.Count > 0)
                {
                    logger.Trace($"LocalApp/Start: Started LocalApp installed program {Name} with {processesStarted.Count} processes.");
                    return true;
                }

                logger.Error($"LocalApp/Start: Unable to start LocalApp installed program {Name} as no processes were created!");
                return false;
            }
            else if (LocalAppType == InstalledAppType.UWP)
            {
                if (!Program.AppHasPackageIdentity)
                {
                    logger.Warn($"LocalApp/Start: Cannot start UWP app {Name} because DisplayMagician is not running with package identity.");
                    return false;
                }

                var accessStatus = AppDiagnosticInfo.RequestAccessAsync().GetResults();
                if (accessStatus != DiagnosticAccessStatus.Allowed)
                {
                    logger.Debug($"LocalApp/UWPIsRunning: Access to app diagnostics denied by user or limited: {accessStatus}");
                    return false;
                }

                // Create UWP watcher to watch this app starting
                _LocalAppUWPWatcher = Windows.System.AppDiagnosticInfo.CreateWatcher();
                _LocalAppUWPWatcher.Added += UWPWatcherAdded;
                _LocalAppUWPWatcher.Removed += UWPWatcherRemoved;
                _LocalAppUWPWatcher.Start();

                _LocalAppListEntry = InstalledProgram.GetUWPAppListEntryByAUMID(_LocalAppId);
                if (_LocalAppListEntry is AppListEntry)
                {
                    bool myLaunchWorked = StartUWPProcess().GetAwaiter().GetResult();

                    if (myLaunchWorked)
                    {
                        // app launched
                        logger.Error($"LocalApp/Start: Started LocalApp application {Name} successfully!");
                        _LocalAppIsRunning = AppResourceGroupExecutionState.Running;
                        return true;
                    }
                    else
                    {
                        // app not launched!
                        logger.Error($"LocalApp/Start: Unable to start LocalApp application {Name} as the launch didn't work!");
                        _LocalAppIsRunning = AppResourceGroupExecutionState.NotRunning;
                        return false;
                    }
                }    
                else
                {
                    // app not launched!
                    logger.Error($"LocalApp/Start: Unable to start LocalApp application {Name} as the AUMI {_LocalAppId} cannot be found!");
                    _LocalAppIsRunning = AppResourceGroupExecutionState.NotRunning;
                    return false;
                }                              
                
            }
            else
            {
                logger.Error($"LocalApp/Start: Unable to start LocalApp as the App is of an unknown type!");
                return false;
            }
        }        

        internal bool StartForShortcut(bool skipIfRunning, bool closeOnFinish, out bool skipped, out Func<bool> closeStartedInstance)
        {
            skipped = false;
            closeStartedInstance = null;
            if (LocalAppType != InstalledAppType.UWP || !Program.AppHasPackageIdentity)
                return false;

            try
            {
                using Process current = Process.GetCurrentProcess();
                int sessionId = current.SessionId;
                List<AppResourceGroupInfo> before = null;
                if (skipIfRunning || closeOnFinish)
                {
                    using CancellationTokenSource deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try
                    {
                        DiagnosticAccessStatus access = AppDiagnosticInfo.RequestAccessAsync().AsTask(deadline.Token).GetAwaiter().GetResult();
                        if (access == DiagnosticAccessStatus.Allowed)
                            before = GetUwpResourceGroupsAsync(_LocalAppId, deadline.Token).GetAwaiter().GetResult();

                        if (skipIfRunning && before != null && before.SelectMany(group => group.GetProcessDiagnosticInfos())
                            .Any(info => IsUwpProcessInSession(info.ProcessId, sessionId)))
                        {
                            skipped = true;
                            return true;
                        }
                    }
                    catch (Exception ex)
                    {
                        before = null;
                        logger.Warn(ex, $"LocalApp/StartForShortcut: Could not inspect instances of {Name} before launch.");
                    }
                }

                if (!closeOnFinish || before == null)
                {
                    if (closeOnFinish)
                        logger.Info($"LocalApp/StartForShortcut: {Name} will stay open because its existing instances could not be verified.");
                    return LaunchUwpFromAppList();
                }

                DateTime activationStarted = DateTime.UtcNow;
                uint pid;
                try
                {
                    pid = ActivatePackagedApplication(_LocalAppId);
                }
                catch (COMException ex)
                {
                    logger.Warn(ex, $"LocalApp/StartForShortcut: Could not get an activation PID for {Name}. Launching without automatic cleanup.");
                    return LaunchUwpFromAppList();
                }

                try
                {
                    using Process process = Process.GetProcessById(checked((int)pid));
                    _ = process.SafeHandle;
                    DateTime started = process.StartTime.ToUniversalTime();
                    if (process.HasExited || process.SessionId != sessionId || started < activationStarted)
                    {
                        logger.Info($"LocalApp/StartForShortcut: Activation reused an existing instance of {Name} or the activated process already exited.");
                        return true;
                    }

                    var existingIds = before.Select(group => group.InstanceId).ToHashSet();
                    using CancellationTokenSource deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    while (!process.HasExited && !deadline.IsCancellationRequested)
                    {
                        List<AppResourceGroupInfo> groups = GetUwpResourceGroupsAsync(_LocalAppId, deadline.Token).GetAwaiter().GetResult();
                        List<AppResourceGroupInfo> matches = groups.Where(group => !group.IsShared && !existingIds.Contains(group.InstanceId)
                            && group.GetProcessDiagnosticInfos().Any(info => info.ProcessId == pid)).ToList();
                        if (matches.Count == 1)
                        {
                            var instanceId = matches[0].InstanceId;
                            closeStartedInstance = () => StopShortcutUwpInstanceAsync((int)pid, started,
                                group => group.InstanceId == instanceId).GetAwaiter().GetResult();
                            return true;
                        }
                        if (matches.Count > 1)
                            break;
                        deadline.Token.WaitHandle.WaitOne(100);
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"LocalApp/StartForShortcut: Could not verify ownership of {Name}, activation PID {pid}.");
                }

                logger.Info($"LocalApp/StartForShortcut: {Name} will stay open because its newly started instance could not be identified.");
                return true;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, $"LocalApp/StartForShortcut: Could not launch {Name}.");
                return false;
            }
        }

        private static bool IsUwpProcessInSession(uint processId, int sessionId)
        {
            try
            {
                using Process process = Process.GetProcessById(checked((int)processId));
                return !process.HasExited && process.SessionId == sessionId;
            }
            catch (ArgumentException)
            {
                // The process exited after Windows collected its diagnostics.
                return false;
            }
            catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException || ex is OverflowException)
            {
                logger.Debug(ex, $"LocalApp/IsUwpProcessInSession: Could not verify Windows session for PID {processId}.");
                return false;
            }
        }

        private bool LaunchUwpFromAppList()
        {
            AppListEntry entry = InstalledProgram.GetUWPAppListEntryByAUMID(_LocalAppId);
            return entry != null && entry.LaunchAsync().AsTask().GetAwaiter().GetResult();
        }

        private static async Task<List<AppResourceGroupInfo>> GetUwpResourceGroupsAsync(string aumid, CancellationToken cancellationToken)
        {
            IList<AppDiagnosticInfo> infos = await AppDiagnosticInfo.RequestInfoForAppAsync(aumid).AsTask(cancellationToken).ConfigureAwait(false);
            return infos.SelectMany(info => info.GetResourceGroups()).ToList();
        }

        private async Task<bool> StopShortcutUwpInstanceAsync(int pid, DateTime started, Func<AppResourceGroupInfo, bool> matchesInstance)
        {
            try
            {
                Process opened;
                try
                {
                    opened = Process.GetProcessById(pid);
                }
                catch (ArgumentException)
                {
                    // Windows no longer has a process for this identifier.
                    return true;
                }

                using Process process = opened;
                if (process.HasExited)
                    return true;
                _ = process.SafeHandle;
                if (process.StartTime.ToUniversalTime() != started)
                    return true;

                using CancellationTokenSource deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                List<AppResourceGroupInfo> groups = await GetUwpResourceGroupsAsync(_LocalAppId, deadline.Token).ConfigureAwait(false);
                List<AppResourceGroupInfo> matches = groups.Where(group => !group.IsShared && matchesInstance(group)
                    && group.GetProcessDiagnosticInfos().Any(info => info.ProcessId == (uint)pid)).ToList();
                if (process.HasExited)
                    return true;
                if (matches.Count != 1)
                {
                    logger.Warn($"LocalApp/StopShortcutUwpInstanceAsync: Could not verify the original instance of {Name} with PID {pid}.");
                    return false;
                }

                AppExecutionStateChangeResult result = await matches[0].StartTerminateAsync().AsTask(deadline.Token).ConfigureAwait(false);
                if (result.ExtendedError != null)
                    throw result.ExtendedError;
                return true;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, $"LocalApp/StopShortcutUwpInstanceAsync: Could not finish cleanup of {Name} with PID {pid}.");
                return false;
            }
        }

        internal static uint ActivatePackagedApplication(string applicationId)
        {
            IApplicationActivationManager activation = (IApplicationActivationManager)new ApplicationActivationManager();
            try
            {
                const uint noErrorUi = 2;
                Marshal.ThrowExceptionForHR(activation.ActivateApplication(applicationId, null, noErrorUi, out uint processId));
                return processId;
            }
            finally
            {
                Marshal.ReleaseComObject(activation);
            }
        }

        [ComImport]
        [Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
        private class ApplicationActivationManager
        {
        }

        [ComImport]
        [Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationActivationManager
        {
            [PreserveSig]
            int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string aumid,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
        }

        public override bool Stop()
        {
            if (LocalAppType == InstalledAppType.UWP)
                return StopUWPProcess().GetAwaiter().GetResult();

            return true;
        }

        public override string ToString()
        {
            var name = _LocalAppName;

            if (string.IsNullOrWhiteSpace(name))
            {
                name = "Unknown";
            }

            if (IsRunning)
            {
                return name + " " + "[Running]";
            }

            /*if (IsUpdating)
            {
                return name + " " + Language.Updating;
            }*/

            return name;
        }

        private async Task<bool> StartUWPProcess()
        {
            bool result = await _LocalAppListEntry.LaunchAsync();

            return result;
        }

        private async Task<bool> StopUWPProcess()
        {
            if (!Program.AppHasPackageIdentity)
            {
                logger.Warn($"LocalApp/StopUWPProcess: Cannot terminate UWP app {Name} because DisplayMagician is not running with package identity.");
                return false;
            }

            try
            {
                DiagnosticAccessStatus accessStatus = await AppDiagnosticInfo.RequestAccessAsync();
                if (accessStatus != DiagnosticAccessStatus.Allowed)
                {
                    logger.Warn($"LocalApp/StopUWPProcess: App diagnostics access is {accessStatus} for {Name}; the UWP app cannot be terminated.");
                    return false;
                }

                IList<AppDiagnosticInfo> infos = await AppDiagnosticInfo.RequestInfoForAppAsync(_LocalAppId);
                bool terminationRequested = false;
                foreach (AppDiagnosticInfo info in infos)
                {
                    foreach (AppResourceGroupInfo group in info.GetResourceGroups())
                    {
                        if (group.GetProcessDiagnosticInfos().Count == 0)
                            continue;

                        await group.StartTerminateAsync();
                        terminationRequested = true;
                    }
                }

                if (terminationRequested)
                    logger.Info($"LocalApp/StopUWPProcess: Requested normal lifecycle termination for UWP app {Name} ({_LocalAppId}).");
                return terminationRequested;
            }
            catch (Exception ex)
            {
                logger.Warn(ex, $"LocalApp/StopUWPProcess: Could not terminate UWP app {Name} ({_LocalAppId}).");
                return false;
            }
        }

    }
}
