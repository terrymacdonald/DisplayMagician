using DisplayMagician.Processes;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DisplayMagician.GameLibraries
{
    internal sealed class SteamBigPicture
    {
        #region Class Variables
        private const string LaunchUri = "steam://open/bigpicture";

        private static readonly TimeSpan _exitGracePeriod = TimeSpan.FromSeconds(5);
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private static readonly Regex _titleValue = new Regex(
            """
            "SP_WindowTitle_BigPicture"\s*:\s*("(?:[^"\\]|\\.)*")
            """);

        private readonly string _steamExe;
        private readonly string _steamDirectory;
        private readonly Lazy<HashSet<string>> _windowTitles;
        private readonly Func<bool, bool?> _readWindowState;
        private readonly Func<bool> _requestOpen;

        [return: MarshalAs(UnmanagedType.Bool)]
        private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetWindowTextW(IntPtr window, StringBuilder title, int size);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
        #endregion

        #region Constructors
        internal SteamBigPicture(string steamExe, Func<bool, bool?>? readWindowState = null, Func<bool>? requestOpen = null)
        {
            _steamExe = Path.GetFullPath(steamExe);
            _steamDirectory = Path.GetDirectoryName(_steamExe)!;
            _windowTitles = new Lazy<HashSet<string>>(ReadWindowTitles);
            _readWindowState = readWindowState ?? GetWindowState;
            _requestOpen = requestOpen ?? DispatchLaunch;
        }
        #endregion

        #region Properties
        internal bool IsOpen => _readWindowState(true) == true;
        #endregion

        #region Methods
        internal bool TryOpen() => _requestOpen();

        private bool DispatchLaunch()
        {
            try
            {
                // An existing Steam client can handle the URI without returning a new process.
                using Process? launcher = Process.Start(new ProcessStartInfo(LaunchUri) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                logger.Warn(ex, "SteamBigPicture/DispatchLaunch: Could not dispatch the Big Picture URI for Steam at {0}.", _steamExe);
                return false;
            }
        }

        internal async Task<bool> WaitForOpenAsync(TimeSpan timeout, CancellationToken cancellationToken)
        {
            Stopwatch waiting = Stopwatch.StartNew();
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsOpen)
                    return true;

                TimeSpan remaining = timeout - waiting.Elapsed;
                if (remaining <= TimeSpan.Zero)
                    return false;

                await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(remaining.TotalMilliseconds, 250)), cancellationToken).ConfigureAwait(false);
            }
        }

        internal async Task WaitForExitAsync(CancellationToken cancellationToken)
        {
            Stopwatch windowAbsent = new Stopwatch();
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Keep tracking hidden windows and allow Steam time to recreate its UI.
                if (_readWindowState(false) != false)
                    windowAbsent.Reset();
                else if (!windowAbsent.IsRunning)
                    windowAbsent.Start();
                else if (windowAbsent.Elapsed >= _exitGracePeriod)
                    return;

                await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            }
        }

        private bool? GetWindowState(bool requireVisible)
        {
            HashSet<string> titles = _windowTitles.Value;
            StringBuilder title = new StringBuilder(256);
            string directoryPrefix = Path.EndsInDirectorySeparator(_steamDirectory) ? _steamDirectory : _steamDirectory + Path.DirectorySeparatorChar;
            bool found = false;
            bool unknownOwner = false;
            bool enumerated = EnumWindows((window, _) =>
            {
                if ((requireVisible && !IsWindowVisible(window)) || GetWindowTextW(window, title, title.Capacity) == 0 ||
                    !titles.Contains(title.ToString().Replace('\u00A0', ' ').Trim()))
                {
                    return true;
                }

                if (GetWindowThreadProcessId(window, out int processId) == 0)
                {
                    unknownOwner = true;
                    return true;
                }

                string? executable = ProcessTreeMonitor.GetProcessImagePath(processId);
                if (string.IsNullOrEmpty(executable))
                {
                    unknownOwner = true;
                    return true;
                }

                found = string.Equals(executable, _steamExe, StringComparison.OrdinalIgnoreCase)
                    || (executable.StartsWith(directoryPrefix, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(Path.GetFileName(executable), "steamwebhelper.exe", StringComparison.OrdinalIgnoreCase));
                return !found;
            }, IntPtr.Zero);

            return found ? true : enumerated && !unknownOwner ? false : null;
        }

        private HashSet<string> ReadWindowTitles()
        {
            HashSet<string> titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Steam Big Picture Mode" };
            string localizationDirectory = Path.Combine(_steamDirectory, "steamui", "localization");
            try
            {
                // Steam's web UI sets its native window caption from this localized token.
                foreach (string file in Directory.EnumerateFiles(localizationDirectory, "steamui_*-json.js"))
                {
                    try
                    {
                        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var reader = new StreamReader(stream);
                        Match match = _titleValue.Match(reader.ReadToEnd());
                        if (match.Success)
                        {
                            string? value = JsonConvert.DeserializeObject<string>(match.Groups[1].Value);
                            if (!string.IsNullOrWhiteSpace(value))
                                titles.Add(value.Replace('\u00A0', ' ').Trim());
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
                    {
                        logger.Debug(ex, $"SteamBigPicture/ReadWindowTitles: Could not read the Big Picture title from {file}.");
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.Debug(ex, $"SteamBigPicture/ReadWindowTitles: Could not enumerate Steam language files in {localizationDirectory}.");
            }

            return titles;
        }
        #endregion
    }
}
