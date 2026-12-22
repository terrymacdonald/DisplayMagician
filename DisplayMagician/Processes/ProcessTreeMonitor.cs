using System;
using System.Collections.Generic;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DisplayMagician.Processes
{
    public sealed class ProcessTreeMonitor : IDisposable
    {
        private const uint SnapshotProcesses = 0x00000002;
        private const uint ProcessQueryLimitedInformation = 0x00001000;
        private const uint Synchronize = 0x00100000;
        private const uint WaitTimeout = 258;
        private const int NoApplicationIdentity = 15703;
        private const int MaximumPathLength = 32768;
        private static readonly IntPtr InvalidHandle = new IntPtr(-1);
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private readonly object _syncRoot = new object();
        private readonly string _expectedExecutablePath;
        private readonly string _expectedExecutableName;
        private readonly string _expectedApplicationId;
        private readonly HashSet<int> _existingExpectedProcessIds = new HashSet<int>();
        private readonly Dictionary<int, TrackedProcess> _trackedProcesses = new Dictionary<int, TrackedProcess>();
        private readonly bool _trackIndependentLaunches;
        private readonly int _sessionId;
        private DateTime _deadlineUtc;
        private Timer _snapshotTimer;
        private int _snapshotInProgress;
        private int _completedSnapshotCount;
        private int _minimumSnapshotCountAfterObservation;
        private bool _hasObservedExpectedProcess;
        private bool _discoveryComplete;
        private bool _disposed;

        private ProcessTreeMonitor(string expectedExecutablePath, int startTimeout, bool trackIndependentLaunches,
            bool includeExisting, string expectedApplicationId = null)
        {
            _expectedExecutablePath = expectedExecutablePath == null ? null : Path.GetFullPath(expectedExecutablePath);
            _expectedExecutableName = Path.GetFileName(_expectedExecutablePath);
            _expectedApplicationId = expectedApplicationId;
            _deadlineUtc = DateTime.UtcNow.AddSeconds(startTimeout);
            _trackIndependentLaunches = trackIndependentLaunches;
            using Process current = Process.GetCurrentProcess();
            _sessionId = current.SessionId;
            if (!trackIndependentLaunches || includeExisting)
                return;

            foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(_expectedExecutableName)))
            {
                try
                {
                    if (process.SessionId == _sessionId && PathsMatch(process.Id))
                        _existingExpectedProcessIds.Add(process.Id);
                }
                catch (Exception ex)
                {
                    logger.Trace(ex, $"ProcessTreeMonitor/ProcessTreeMonitor: Could not inspect an existing process for {_expectedExecutablePath}.");
                }
                finally
                {
                    process.Dispose();
                }
            }
        }

        public bool HasObservedExpectedProcess
        {
            get
            {
                lock (_syncRoot)
                    return _hasObservedExpectedProcess;
            }
        }

        public bool IsDiscoveryComplete
        {
            get
            {
                lock (_syncRoot)
                    return _discoveryComplete;
            }
        }

        public bool IsRunning
        {
            get
            {
                lock (_syncRoot)
                {
                    if (_disposed)
                        return false;
                    return _trackedProcesses.Values.Any(process => NativeMethods.WaitForSingleObject(process.Handle, 0) == WaitTimeout)
                        || (_hasObservedExpectedProcess && !_discoveryComplete && _completedSnapshotCount < _minimumSnapshotCountAfterObservation);
                }
            }
        }

        public List<Process> GetTrackedProcesses()
        {
            List<Process> processes = new List<Process>();
            lock (_syncRoot)
            {
                foreach ((int processId, TrackedProcess tracked) in _trackedProcesses)
                {
                    if (NativeMethods.WaitForSingleObject(tracked.Handle, 0) != WaitTimeout)
                        continue;

                    Process process = null;
                    try
                    {
                        process = Process.GetProcessById(processId);
                        // Pin the same process object for the caller before releasing the monitor lock.
                        _ = process.SafeHandle;
                        if (!process.HasExited)
                        {
                            processes.Add(process);
                            process = null;
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Trace(ex, $"ProcessTreeMonitor/GetTrackedProcesses: Could not acquire tracked PID {processId}.");
                    }
                    finally
                    {
                        process?.Dispose();
                    }
                }
            }
            return processes;
        }

        public void RegisterLaunchedProcesses(IEnumerable<Process> launchedProcesses) =>
            RegisterLaunchedProcesses(launchedProcesses, requireExpectedIdentity: false);

        internal void RegisterLaunchedProcesses(IEnumerable<Process> launchedProcesses, bool requireExpectedIdentity)
        {
            if (launchedProcesses == null)
                return;

            bool registeredLaunchedProcess = false;
            foreach (Process process in launchedProcesses)
            {
                try
                {
                    if (process == null)
                        continue;

                    // Process.Start retains the original handle even if a bootstrapper has already exited.
                    _ = process.SafeHandle;
                    lock (_syncRoot)
                    {
                        if (TryTrackProcess(process.Id, null, long.MaxValue, requireExpectedIdentity))
                        {
                            _hasObservedExpectedProcess = true;
                            int snapshotsRequired = _completedSnapshotCount +
                                (Volatile.Read(ref _snapshotInProgress) != 0 ? 2 : 1);
                            _minimumSnapshotCountAfterObservation = Math.Max(_minimumSnapshotCountAfterObservation, snapshotsRequired);
                            registeredLaunchedProcess = true;
                            // A bootstrapper can exit before Process.Start returns its handle. Keep its
                            // PID so the following native snapshots can still identify its live children.
                            logger.Debug($"ProcessTreeMonitor/RegisterLaunchedProcesses: Tracking launched PID {process.Id} for {_expectedExecutablePath} as the expected executable.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    logger.Trace(ex, $"ProcessTreeMonitor/RegisterLaunchedProcesses: Could not register a launched process for {_expectedExecutablePath}.");
                }
            }

            if (registeredLaunchedProcess)
            {
                // Capture any child that was started before the launcher returned control.
                // If a timer snapshot is already in progress, IsRunning waits for the next one.
                CaptureProcessTree(null);
            }
        }

        public static ProcessTreeMonitor BeginWatching(string expectedExecutablePath, int startTimeout) => BeginWatching(expectedExecutablePath, startTimeout, true);

        internal static ProcessTreeMonitor BeginWatching(string expectedExecutablePath, int startTimeout, bool trackIndependentLaunches)
        {
            if (string.IsNullOrWhiteSpace(expectedExecutablePath) || !File.Exists(expectedExecutablePath))
                return null;

            ProcessTreeMonitor monitor = new ProcessTreeMonitor(expectedExecutablePath, Math.Clamp(startTimeout, 1, 30), trackIndependentLaunches, includeExisting: false);
            monitor.Start();
            return monitor;
        }

        internal static ProcessTreeMonitor BeginWatchingGame(string executablePath, string applicationId, int startupSeconds, bool includeExisting)
        {
            string expectedPath = Path.IsPathFullyQualified(executablePath ?? string.Empty) && File.Exists(executablePath)
                ? executablePath
                : null;
            if (string.IsNullOrWhiteSpace(applicationId))
                applicationId = null;
            if (expectedPath == null && applicationId == null)
                return null;

            ProcessTreeMonitor monitor = new ProcessTreeMonitor(expectedPath, Math.Clamp(startupSeconds, 1, 1440),
                trackIndependentLaunches: true, includeExisting, applicationId);
            monitor.Start();
            return monitor;
        }

        public static List<Process> StartAndCapture(string executable, string arguments, ProcessPriority processPriority, int startTimeout = 1, bool runAsAdministrator = false, bool captureDescendantsForStartupWindow = false)
        {
            ProcessTreeMonitor monitor = BeginWatching(executable, startTimeout);
            List<Process> startedProcesses = ProcessUtils.StartProcess(executable, arguments, processPriority, startTimeout, runAsAdministrator);
            if (monitor == null)
                return startedProcesses;

            try
            {
                // Register the direct process immediately. Some applications replace this
                // short-lived launcher with a child process before the first timer snapshot.
                monitor.RegisterLaunchedProcesses(startedProcesses);

                while (DateTime.UtcNow < monitor._deadlineUtc &&
                    (captureDescendantsForStartupWindow || !monitor.HasObservedExpectedProcess))
                {
                    Thread.Sleep(50);
                }

                List<Process> trackedProcesses = monitor.GetTrackedProcesses();
                if (trackedProcesses.Count == 0)
                    return startedProcesses;

                ProcessUtils.DisposeProcesses(startedProcesses);
                logger.Info($"ProcessTreeMonitor/StartAndCapture: Captured {trackedProcesses.Count} process(es) for {executable}{(captureDescendantsForStartupWindow ? " during the startup discovery window" : string.Empty)}.");
                return trackedProcesses;
            }
            finally
            {
                monitor.Dispose();
            }
        }

        internal void ContinueGameDiscovery(int seconds)
        {
            lock (_syncRoot)
            {
                if (_disposed)
                    return;

                _deadlineUtc = DateTime.UtcNow.AddSeconds(Math.Clamp(seconds, 1, 1440));
                if (_discoveryComplete)
                    Start();
            }
        }

        private void Start()
        {
            _discoveryComplete = false;
            _snapshotTimer = new Timer(CaptureProcessTree, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(250));
            logger.Debug($"ProcessTreeMonitor/Start: Capturing native process snapshots for {_expectedApplicationId ?? _expectedExecutablePath} until {_deadlineUtc:O}.");
        }

        private void CaptureProcessTree(object state)
        {
            if (_disposed || IsDiscoveryComplete || Interlocked.Exchange(ref _snapshotInProgress, 1) != 0)
                return;

            try
            {
                lock (_syncRoot)
                {
                    if (_disposed)
                        return;
                    if (DateTime.UtcNow > _deadlineUtc)
                    {
                        CompleteDiscovery();
                        return;
                    }
                }

                long snapshotStarted = DateTime.UtcNow.ToFileTimeUtc();
                List<ProcessSnapshot> runningProcesses = CaptureProcessSnapshot();
                lock (_syncRoot)
                {
                    if (_trackIndependentLaunches)
                    {
                        foreach (ProcessSnapshot process in runningProcesses)
                        {
                            if ((_expectedApplicationId != null || string.Equals(process.ExecutableName, _expectedExecutableName, StringComparison.OrdinalIgnoreCase))
                                && !_existingExpectedProcessIds.Contains(process.ProcessId)
                                && TryTrackProcess(process.ProcessId, null, snapshotStarted, requireExpectedIdentity: true))
                            {
                                _hasObservedExpectedProcess = true;
                                _minimumSnapshotCountAfterObservation = Math.Max(_minimumSnapshotCountAfterObservation, _completedSnapshotCount + 2);
                            }
                        }
                    }
                    if (_hasObservedExpectedProcess)
                        ExpandTrackedDescendants(runningProcesses, snapshotStarted);
                }
            }
            catch (Exception ex)
            {
                logger.Warn(ex, $"ProcessTreeMonitor/CaptureProcessTree: Could not capture the process tree for {_expectedExecutablePath}.");
            }
            finally
            {
                lock (_syncRoot)
                    _completedSnapshotCount++;
                Volatile.Write(ref _snapshotInProgress, 0);
            }
        }

        private bool TryTrackProcess(int processId, TrackedProcess parent, long snapshotStarted, bool requireExpectedIdentity = false)
        {
            if (_disposed || _trackedProcesses.ContainsKey(processId))
                return false;

            SafeProcessHandle handle = new SafeProcessHandle(NativeMethods.OpenProcess(ProcessQueryLimitedInformation | Synchronize, false, processId), ownsHandle: true);
            if (handle.IsInvalid || !NativeMethods.ProcessIdToSessionId(processId, out int sessionId) || sessionId != _sessionId
                || !NativeMethods.GetProcessTimes(handle, out long created, out _, out _, out _)
                || created > snapshotStarted
                || (parent != null && (!NativeMethods.GetProcessTimes(parent.Handle, out long parentCreated, out long parentExited, out _, out _)
                    || created < parentCreated || (NativeMethods.WaitForSingleObject(parent.Handle, 0) != WaitTimeout && created > parentExited)))
                || (requireExpectedIdentity && !MatchesExpectedIdentity(handle)))
            {
                handle.Dispose();
                return false;
            }

            _trackedProcesses.Add(processId, new TrackedProcess(handle));
            return true;
        }

        private void ExpandTrackedDescendants(List<ProcessSnapshot> runningProcesses, long snapshotStarted)
        {
            bool changed;
            do
            {
                changed = false;
                foreach (ProcessSnapshot process in runningProcesses)
                {
                    if (_trackedProcesses.TryGetValue(process.ParentProcessId, out TrackedProcess parent)
                        && TryTrackProcess(process.ProcessId, parent, snapshotStarted))
                        changed = true;
                }
            }
            while (changed);
        }

        private static List<ProcessSnapshot> CaptureProcessSnapshot()
        {
            List<ProcessSnapshot> processes = new List<ProcessSnapshot>();
            IntPtr snapshot = NativeMethods.CreateToolhelp32Snapshot(SnapshotProcesses, 0);
            if (snapshot == InvalidHandle)
            {
                logger.Warn($"ProcessTreeMonitor/CaptureProcessSnapshot: CreateToolhelp32Snapshot failed with Win32 error {Marshal.GetLastWin32Error()}.");
                return processes;
            }

            try
            {
                ProcessEntry32 entry = new ProcessEntry32
                {
                    Size = (uint)Marshal.SizeOf<ProcessEntry32>()
                };

                if (!NativeMethods.Process32First(snapshot, ref entry))
                    return processes;

                do
                {
                    processes.Add(new ProcessSnapshot((int)entry.ProcessId, (int)entry.ParentProcessId, entry.ExecutableFile ?? string.Empty));
                    entry.Size = (uint)Marshal.SizeOf<ProcessEntry32>();
                }
                while (NativeMethods.Process32Next(snapshot, ref entry));
            }
            finally
            {
                NativeMethods.CloseHandle(snapshot);
            }

            return processes;
        }

        private bool MatchesExpectedIdentity(SafeProcessHandle handle)
        {
            if (_expectedApplicationId != null)
            {
                // A shared executable can host several apps in the same package.
                uint length = (uint)_expectedApplicationId.Length + 1;
                StringBuilder applicationId = new StringBuilder((int)length);
                int result = NativeMethods.GetApplicationUserModelId(handle, ref length, applicationId);
                if (result == 0)
                    return string.Equals(applicationId.ToString(), _expectedApplicationId, StringComparison.OrdinalIgnoreCase);
                if (result != NoApplicationIdentity)
                    return false;
            }

            return _expectedExecutablePath != null && string.Equals(GetProcessImagePath(handle.DangerousGetHandle()),
                _expectedExecutablePath, StringComparison.OrdinalIgnoreCase);
        }

        private bool PathsMatch(int processId)
        {
            string processPath = GetProcessImagePath(processId);
            return !string.IsNullOrWhiteSpace(processPath)
                && string.Equals(Path.GetFullPath(processPath), _expectedExecutablePath, StringComparison.OrdinalIgnoreCase);
        }

        internal static string GetProcessImagePath(int processId)
        {
            IntPtr processHandle = NativeMethods.OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (processHandle == IntPtr.Zero)
                return null;

            try
            {
                return GetProcessImagePath(processHandle);
            }
            finally
            {
                NativeMethods.CloseHandle(processHandle);
            }
        }

        private static string GetProcessImagePath(IntPtr processHandle)
        {
            StringBuilder pathBuffer = new StringBuilder(MaximumPathLength);
            uint pathLength = (uint)pathBuffer.Capacity;
            return NativeMethods.QueryFullProcessImageName(processHandle, 0, pathBuffer, ref pathLength) ? pathBuffer.ToString() : null;
        }

        private void CompleteDiscovery()
        {
            lock (_syncRoot)
            {
                if (_discoveryComplete || _disposed)
                    return;
                _discoveryComplete = true;
                _snapshotTimer?.Dispose();
                _snapshotTimer = null;
            }
            if (!HasObservedExpectedProcess)
            {
                logger.Warn($"ProcessTreeMonitor/CompleteDiscovery: Native startup discovery ended without observing {_expectedApplicationId ?? _expectedExecutablePath}. The snapshot timer has stopped; the shortcut may need a different executable selected for monitoring.");
            }
            else
            {
                logger.Debug($"ProcessTreeMonitor/CompleteDiscovery: Native startup discovery completed for {_expectedApplicationId ?? _expectedExecutablePath}. Retaining the captured process tree for lifetime tracking.");
            }
        }

        public void Dispose()
        {
            lock (_syncRoot)
            {
                if (_disposed)
                    return;

                CompleteDiscovery();
                _disposed = true;
                foreach (TrackedProcess process in _trackedProcesses.Values)
                    process.Handle.Dispose();
                _trackedProcesses.Clear();
            }
        }

        private sealed record TrackedProcess(SafeProcessHandle Handle);
        private sealed record ProcessSnapshot(int ProcessId, int ParentProcessId, string ExecutableName);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ProcessEntry32
        {
            public uint Size;
            public uint Usage;
            public uint ProcessId;
            public IntPtr DefaultHeapId;
            public uint ModuleId;
            public uint Threads;
            public uint ParentProcessId;
            public int PriorityClassBase;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string ExecutableFile;
        }

        private static class NativeMethods
        {
            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern bool QueryFullProcessImageName(IntPtr processHandle, uint flags, StringBuilder executablePath, ref uint size);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 processEntry);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            internal static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 processEntry);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
            internal static extern int GetApplicationUserModelId(SafeProcessHandle process, ref uint length, StringBuilder applicationId);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern bool ProcessIdToSessionId(int processId, out int sessionId);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

            [DllImport("kernel32.dll", SetLastError = true)]
            internal static extern bool CloseHandle(IntPtr handle);
        }
    }
}
