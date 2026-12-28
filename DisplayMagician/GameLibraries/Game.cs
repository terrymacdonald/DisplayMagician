using DisplayMagician.Processes;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;

namespace DisplayMagician.GameLibraries
{
    public class Game
    {

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private ProcessTreeMonitor _processTreeMonitor;
        private List<ShortcutBitmap> _availableGameBitmaps;

        public Game()
        {
            // put in some sensible defaults for a blank App
            Id = "";
            Name = "";
            ExePath = "";
            IconPath = "";
            Directory = "";
            Executable = "";
            ProcessName = "";
            GameBitmap = new ShortcutBitmap() { };
            AvailableGameBitmaps = new List<ShortcutBitmap>() { };
        }

        #region Properties
        public virtual string Id { get; set; }

        public virtual SupportedGameLibraryType GameLibraryType { get; }

        [JsonIgnore]
        public virtual GameLibrary GameLibrary { get; }

        [JsonIgnore]
        public virtual bool IsRunning { get; set; }

        [JsonIgnore]
        public virtual bool IsUpdating { get; set; }

        [JsonIgnore]
        public virtual bool IsInstalled { get; set; }

        public virtual string Name { get; set; }

        public virtual string ExePath { get; set; }

        public virtual string IconPath { get; set; }

        public virtual string Directory { get; set; }

        public virtual string Executable { get; set; }

        public virtual string ProcessName { get; set; }

        [JsonIgnore]
        internal List<string> ArtworkPaths { get; } = new List<string>();

        [JsonIgnore]
        internal bool IsPackagedArtwork { get; set; }

        [JsonIgnore]
        internal bool ArtworkIsTransient { get; set; }

        [JsonIgnore]
        internal bool ArtworkChoicesPending { get; set; }

        public bool ShouldSerializeGameBitmap() => !ArtworkIsTransient;

        public bool ShouldSerializeAvailableGameBitmaps() => !ArtworkIsTransient;

        [JsonIgnore]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Process discovery replaces the process list through the public virtual property.")]
        public virtual List<Process> Processes { get; set; }

        public ShortcutBitmap GameBitmap { get; set; }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Callers supply the complete set of game icons.")]
        public List<ShortcutBitmap> AvailableGameBitmaps
        {
            get
            {
                if (ArtworkChoicesPending)
                {
                    _availableGameBitmaps = DisplayMagician.GameLibraries.GameLibrary.LoadGameArtworkChoices(this);
                    ArtworkChoicesPending = false;
                }
                return _availableGameBitmaps;
            }
            set => _availableGameBitmaps = value;
        }

        #endregion


        #region Methods

        public virtual bool CopyTo(Game steamGame)
        {
            return true;
        }

        public virtual bool Start(out List<Process> processesStarted, string gameArguments = "", ProcessPriority priority = ProcessPriority.Normal, int timeout = 20, bool runExeAsAdmin = false)
        {
            processesStarted = new List<Process>();
            return false;
        }

        public virtual bool Stop()
        {
            return true;
        }

        protected virtual string LaunchApplicationId => null;

        internal string ProcessTrackingIdentity => string.IsNullOrWhiteSpace(LaunchApplicationId) ? ExePath : LaunchApplicationId;

        protected void BeginProcessTreeMonitoring(int timeout)
        {
            _processTreeMonitor?.Dispose();
            _processTreeMonitor = ProcessTreeMonitor.BeginWatchingGame(ExePath, LaunchApplicationId, timeout, includeExisting: true);
        }

        protected bool StartGameExecutable(out List<Process> processesStarted, string arguments,
            ProcessPriority priority, int timeout, bool runAsAdministrator)
        {
            if (!File.Exists(ExePath))
            {
                processesStarted = new List<Process>();
                return false;
            }

            processesStarted = ProcessUtils.StartProcess(ExePath, arguments, priority, timeout, runAsAdministrator);
            _processTreeMonitor?.RegisterLaunchedProcesses(processesStarted, requireExpectedIdentity: true);
            return processesStarted.Count > 0;
        }

        protected bool IsProcessTreeMonitorActive => _processTreeMonitor != null;

        internal bool IsProcessTreeRunning => _processTreeMonitor != null && _processTreeMonitor.IsRunning;

        public bool HasObservedProcessTreeRoot => _processTreeMonitor != null && _processTreeMonitor.HasObservedExpectedProcess;

        public List<Process> GetTrackedProcessTree()
        {
            return _processTreeMonitor?.GetTrackedProcesses() ?? new List<Process>();
        }

        public void RestartProcessTreeMonitoring(int timeout)
        {
            if (_processTreeMonitor == null)
                BeginProcessTreeMonitoring(timeout);
            else
                _processTreeMonitor.ContinueGameDiscovery(timeout);
        }

        public void EndProcessTreeMonitoring()
        {
            _processTreeMonitor?.Dispose();
            _processTreeMonitor = null;
        }

        #endregion
    }
}
