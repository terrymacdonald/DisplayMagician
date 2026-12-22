using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security;
//using DisplayMagician.Resources;
using Microsoft.Win32;
using System.Diagnostics;
using DisplayMagician.Processes;
using Newtonsoft.Json;

namespace DisplayMagician.GameLibraries
{
    public class SteamGame : Game
    {
        private string _gameRegistryKey;
        private string _steamGameId;
        private string _steamGameName;
        private string _steamGameExePath;
        private string _steamGameDir;
        private string _steamGameExe;
        private string _steamGameProcessName;
        private List<Process> _steamGameProcesses = new List<Process>();
        private string _steamGameIconPath;
        private SteamBigPicture _bigPicture;
        private static readonly SteamLibrary _steamGameLibrary = SteamLibrary.GetLibrary();
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();


        public SteamGame(string steamGameId, string steamGameName, string steamGameExePath, string steamGameIconPath)
        {

            _gameRegistryKey = $@"{_steamGameLibrary.SteamAppsRegistryKey}\\{steamGameId}";
            _steamGameId = steamGameId;
            _steamGameName = steamGameName;
            _steamGameExePath = steamGameExePath;
            _steamGameDir = Path.GetDirectoryName(steamGameExePath);
            _steamGameExe = Path.GetFileName(_steamGameExePath);
            _steamGameProcessName = Path.GetFileNameWithoutExtension(_steamGameExePath);
            _steamGameIconPath = steamGameIconPath;

        }

        public override string Id { 
            get => _steamGameId;
            set => _steamGameId = value;
        }

        public override string Name
        {
            get => _steamGameName;
            set => _steamGameName = value;
        }

        public override SupportedGameLibraryType GameLibraryType { 
            get => SupportedGameLibraryType.Steam; 
        }

        [JsonIgnore]
        public override GameLibrary GameLibrary
        {
            get => _steamGameLibrary;
        }

        public override string IconPath { 
            get => _steamGameIconPath; 
            set => _steamGameIconPath = value;
        }

        public override string ExePath
        {
            get => _steamGameExePath;
            set => _steamGameExePath = value;
        }

        public override string Directory
        {
            get => _steamGameDir;
            set => _steamGameDir = value;
        }

        public override string Executable 
        {
            get => _steamGameExe;
            set => _steamGameExe = value;
        }

        public override string ProcessName 
        {
            get => _steamGameProcessName;
            set => _steamGameProcessName = value;
        }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Process discovery replaces the process list through the public virtual property.")]
        public override List<Process> Processes
        {
            get => _steamGameProcesses;
            set => _steamGameProcesses = value;
        }

        private bool IsBigPicture => string.Equals(Id, SteamBigPicture.GameId, StringComparison.OrdinalIgnoreCase);

        internal SteamBigPicture BigPicture => IsBigPicture && IsInstalled ? _bigPicture ??= new SteamBigPicture(ExePath) : null;

        public override bool IsRunning
        {
            get
            {
                if (IsBigPicture)
                    return BigPicture?.IsOpen == true;

                if (IsProcessTreeMonitorActive)
                    return IsProcessTreeRunning;
                //int numGameProcesses = 0;
                return !ProcessUtils.ProcessExited(_steamGameProcessName);
                /*_steamGameProcesses = Process.GetProcessesByName(_steamGameProcessName).ToList();
                foreach (Process gameProcess in _steamGameProcesses)
                {
                    try
                    {
                        //if (gameProcess.MainModule.FileName.StartsWith(_steamGameExePath))
                        //    numGameProcesses++;
                        if (!gameProcess.HasExited)
                        {
                            numGameProcesses++;
                        }
                            
                    }
                    catch (Exception ex)
                    {
                        logger.Debug(ex, $"SteamGame/IsRunning: Accessing Process.MainModule caused exception. Trying GameUtils.GetMainModuleFilepath instead");

                        // If there is a race condition where MainModule isn't available, then we 
                        // instead try the much slower GetMainModuleFilepath (which does the same thing)
                        string filePath = GameUtils.GetMainModuleFilepath(gameProcess.Id);
                        if (filePath == null)
                        {
                            // if we hit this bit then GameUtils.GetMainModuleFilepath failed,
                            // so we just assume that the process is a game process
                            // as it matched the original process search
                            numGameProcesses++;
                            continue;
                        }
                        else
                        {
                            if (filePath.StartsWith(_steamGameExePath))
                                numGameProcesses++;
                        }
                    }
                }
                if (numGameProcesses > 0)
                    return true;
                else
                    return false;*/
            }
        }

        public override bool IsUpdating
        {
            get
            {
                if (IsBigPicture)
                    return false;

                try
                {
                    using (var key = Registry.CurrentUser.OpenSubKey(_gameRegistryKey, RegistryKeyPermissionCheck.ReadSubTree))
                    {
                        if (key != null)
                        {
                            if (int.TryParse(key.GetValue(@"Updating", 0).ToString(), out int updateValue) && updateValue == 1)
                            {
                                return true;
                            }
                        }                        
                    }
                }
                catch (SecurityException ex)
                {
                    logger.Warn(ex, $"SteamGame/IsUpdating: SecurityException when trying to open {_gameRegistryKey} registry key");
                }
                catch (IOException ex)
                {
                    logger.Warn(ex, $"SteamGame/IsUpdating: IOException when trying to open {_gameRegistryKey} registry key");
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"SteamGame/IsUpdating: Exception when trying to open {_gameRegistryKey} registry key");
                }
                return false;
            }
        }

        public override bool IsInstalled
        {
            get
            {
                return !string.IsNullOrWhiteSpace(_steamGameExePath) && File.Exists(_steamGameExePath);
            }
        }

        public bool CopyTo(SteamGame steamGame)
        {
            if (steamGame == null)
                return false;

            // Copy ALL structural data variables to preserve runtime identity
            steamGame.IconPath = IconPath;
            steamGame.Id = Id;
            steamGame.Name = Name;
            steamGame.ExePath = ExePath;
            steamGame.Directory = Directory;
            steamGame.Executable = Executable;
            steamGame.ProcessName = ProcessName;
            return true;
        }

        public override string ToString()
        {
            var name = _steamGameName;

            if (string.IsNullOrWhiteSpace(name))
            {
                name = "Unknown";
            }

            if (IsRunning)
            {
                return name + " " + "[Running]";
            }

            if (IsUpdating)
            {
                return name + " " + "[Updating]";
            }

            return name;
        }

        public override bool Start(out List<Process> processesStarted, string gameArguments = "", ProcessPriority priority = ProcessPriority.Normal, int timeout = 20, bool runExeAsAdmin = false)
        {
            processesStarted = new List<Process>();
            if (IsBigPicture)
                return IsInstalled && ProcessUtils.TryDispatchLaunch(SteamBigPicture.LaunchUri);

            BeginProcessTreeMonitoring(timeout);

            if (!string.IsNullOrWhiteSpace(gameArguments))
            {
                string steamExePath = _steamGameLibrary.GameLibraryExe;
                logger.Info($"SteamGame/Start: Requesting Steam command-line launch for {Name}.");
                return File.Exists(steamExePath) && ProcessUtils.TryDispatchLaunch(steamExePath, $"-applaunch {Id} {gameArguments}", runExeAsAdmin);
            }

            logger.Info($"SteamGame/Start: Requesting Steam protocol launch for {Name}.");
            return ProcessUtils.TryDispatchLaunch($"steam://rungameid/{Id}");
        }

        public override bool Stop()
        {
            if (IsBigPicture)
                return !IsRunning;

            logger.Info($"SteamGame/Stop: Request received to stop {Name} (Process Name: {_steamGameProcessName})");
            bool allStopped = true;

            try
            {
                // Step 1: Kill tracked tracking list items via ProcessUtils
                if (Processes != null && Processes.Count > 0)
                {
                    allStopped = ProcessUtils.StopProcess(Processes);
                    Processes.Clear();
                }

                // Step 2: System-wide name query fallback sweep
                if (!string.IsNullOrWhiteSpace(_steamGameProcessName))
                {
                    var runningInstances = Process.GetProcessesByName(_steamGameProcessName).ToList();
                    if (runningInstances.Count > 0)
                    {
                        logger.Debug($"SteamGame/Stop: Clearing {runningInstances.Count} remaining untracked instances of '{_steamGameProcessName}'.");
                        bool backupStopped = ProcessUtils.StopProcess(runningInstances);
                        allStopped = allStopped && backupStopped;
                    }
                }

                return allStopped;
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"SteamGame/Stop: Exception encountered while shutting down {Name}");
                return false;
            }
        }

    }
}
