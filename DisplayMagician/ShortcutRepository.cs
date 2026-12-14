using DisplayMagician.AppLibraries;
using DisplayMagician.GameLibraries;
using DisplayMagician.Processes;
using DisplayMagician.UIForms;
using DisplayMagicianShared;
using DisplayMagicianShared.Windows;
using Microsoft.Toolkit.Uwp.Notifications;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace DisplayMagician
{

    public enum RunShortcutResult
    {
        Successful,
        Cancelled,
        Error
    }


    public struct ShortcutFile
    {
        public string ShortcutFileVersion;
        public DateTime LastUpdated;
        public List<ShortcutItem> Shortcuts;

        public override bool Equals(object obj) => obj is ShortcutFile other && this.Equals(other);
        public bool Equals(ShortcutFile other)
        => ShortcutFileVersion.Equals(other.ShortcutFileVersion) &&
           LastUpdated.Equals(other.LastUpdated) &&
           Shortcuts.SequenceEqual(other.Shortcuts);
        public override int GetHashCode()
        {
            return (ShortcutFileVersion, LastUpdated, Shortcuts).GetHashCode();
        }

        public static bool operator ==(ShortcutFile lhs, ShortcutFile rhs) => lhs.Equals(rhs);

        public static bool operator !=(ShortcutFile lhs, ShortcutFile rhs) => !(lhs == rhs);
    }

    public static class ShortcutRepository
    {
        #region Class Variables
        // Common items to the class
        private static List<ShortcutItem> _allShortcuts = new List<ShortcutItem>();
        private static bool _shortcutsLoaded = false;
        private static bool _shortcutsLoadFailed;
        //private static bool _cancelWait = false;
        // Other constants that are useful
        private static string AppShortcutStoragePath = Path.Combine(Program.AppDataPath, $"Shortcuts");
        internal const string CurrentShortcutFileVersion = "7";
        private static string _shortcutFileVersion = CurrentShortcutFileVersion;
        private static string _shortcutStorageJsonFileName = "Shortcuts.json";
        private static string _shortcutStorageJsonFullFileName = Path.Combine(AppShortcutStoragePath, _shortcutStorageJsonFileName);
        private static string uuidV4Regex = @"(?im)^[{(]?[0-9A-F]{8}[-]?(?:[0-9A-F]{4}[-]?){3}[0-9A-F]{12}[)}]?$";
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        #endregion

        #region Class Constructors
        static ShortcutRepository()
        {
            // Load the Shortcuts from storage
            try
            {
                LoadShortcuts();
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"ShortcutRepository/ShortcutRepository: Exception while trying to load the Shortcuts from the ShortcutRespository initialiser. You probably have an issue with the configuration of your Shortcuts JSON file.");
            }
        }

        #endregion

        #region Class Properties

        public static List<ShortcutItem> AllShortcuts
        {
            get
            {
                if (!_shortcutsLoaded)
                    // Load the Shortcuts from storage
                    LoadShortcuts();

                return _allShortcuts;
            }
        }

        public static int ShortcutCount
        {
            get
            {
                if (!_shortcutsLoaded)
                    // Load the Shortcuts from storage
                    LoadShortcuts();

                return _allShortcuts.Count;
            }
        }

        public static string ShortcutStorageFileName
        {
            get => _shortcutStorageJsonFullFileName;
        }

        public static string ShortcutStorageFileVersion
        {
            get => _shortcutFileVersion;
        }

        /*public static bool CancelWait {
            get => _cancelWait;
            set => _cancelWait = value;
        }*/

        #endregion

        #region Class Methods
        public static bool AddShortcut(ShortcutItem shortcut)
        {
            logger.Trace($"ShortcutRepository/AddShortcut: Adding shortcut {shortcut.Name} to our shortcut repository");

            if (!(shortcut is ShortcutItem))
                return false;

            // Add the shortcut to the list of shortcuts
            _allShortcuts.Add(shortcut);

            //Doublecheck it's been added
            if (ContainsShortcut(shortcut))
            {
                // Save the shortcuts JSON as it's different
                if (!SaveShortcuts())
                {
                    _allShortcuts.RemoveAll(saved => ReferenceEquals(saved, shortcut));
                    return false;
                }
                IsValidRefresh();

                return true;
            }
            else
                return false;

        }

        public static bool ReplaceShortcut(ShortcutItem shortcut)
        {
            int index = _allShortcuts.FindIndex(existing => string.Equals(existing.UUID, shortcut.UUID, StringComparison.OrdinalIgnoreCase));
            if (index < 0 || _shortcutsLoadFailed)
                return false;

            ShortcutItem original = _allShortcuts[index];
            _allShortcuts[index] = shortcut;
            if (!SaveShortcuts())
            {
                _allShortcuts[index] = original;
                return false;
            }
            IsValidRefresh();
            return true;
        }

        public static bool RemoveShortcut(ShortcutItem shortcut)
        {
            if (shortcut == null || _shortcutsLoadFailed)
                return false;

            int index = _allShortcuts.FindIndex(item => string.Equals(item.UUID, shortcut.UUID, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
                return false;

            ShortcutItem removed = _allShortcuts[index];
            _allShortcuts.RemoveAt(index);
            if (!SaveShortcuts())
            {
                _allShortcuts.Insert(index, removed);
                return false;
            }

            try
            {
                if (!string.IsNullOrWhiteSpace(removed.SavedShortcutIconCacheFilename))
                    File.Delete(removed.SavedShortcutIconCacheFilename);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, $"ShortcutRepository/RemoveShortcut: Could not delete the cached icon for {removed.Name}.");
            }
            Program.AppDirectInputManager?.RemoveHotkeysByUUID(removed.UUID);
            IsValidRefresh();
            return true;
        }

        public static bool RemoveShortcut(string shortcutNameOrUuid)
        {
            return !string.IsNullOrWhiteSpace(shortcutNameOrUuid) && RemoveShortcut(GetShortcut(shortcutNameOrUuid));
        }

        public static bool ContainsShortcut(ShortcutItem shortcut)
        {

            //logger.Trace($"ShortcutRepository/ContainsShortcut: Checking whether {shortcut.Name} exists in our shortcut repository");

            if (!(shortcut is ShortcutItem))
                return false;

            foreach (ShortcutItem testShortcut in _allShortcuts)
            {
                if (testShortcut.UUID.Equals(shortcut.UUID, StringComparison.OrdinalIgnoreCase))
                {
                    //logger.Trace($"ShortcutRepository/ContainsShortcut: {shortcut.Name} does exist in our shortcut repository");
                    return true;
                }
            }
            logger.Trace($"ShortcutRepository/ContainsShortcut: Shortcut with name {shortcut.Name} doesn't exist in our shortcut repository");
            return false;
        }

        public static bool ContainsShortcut(string shortcutNameOrUuid)
        {

            //logger.Trace($"ShortcutRepository/ContainsShortcut2: Checking whether {shortcutNameOrUuid} exists in our shortcut repository");

            if (String.IsNullOrWhiteSpace(shortcutNameOrUuid))
            {
                logger.Error($"ShortcutRepository/ContainsShortcut2: Shortcut to look for was empty or only whitespace");
                return false;
            }

            Match match = Regex.Match(shortcutNameOrUuid, uuidV4Regex, RegexOptions.IgnoreCase);
            if (match.Success)
            {
                foreach (ShortcutItem testShortcut in _allShortcuts)
                {
                    if (testShortcut.UUID.Equals(shortcutNameOrUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        //logger.Trace($"ShortcutRepository/ContainsShortcut2: Shortcut with UUID {shortcutNameOrUuid} does exist in our shortcut repository");
                        return true;
                    }
                }

            }
            else
            {
                foreach (ShortcutItem testShortcut in _allShortcuts)
                {
                    if (testShortcut.Name.Equals(shortcutNameOrUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        //logger.Trace($"ShortcutRepository/ContainsShortcut2: Shortcut with name {shortcutNameOrUuid} does exist in our shortcut repository");
                        return true;
                    }
                }

            }

            logger.Trace($"ShortcutRepository/ContainsShortcut2: Shortcut with name {shortcutNameOrUuid} doesn't exist in our shortcut repository");
            return false;

        }


        public static ShortcutItem GetShortcut(string shortcutNameOrUuid)
        {
            //logger.Trace($"ShortcutRepository/GetShortcut: Finding and returning {shortcutNameOrUuid} if it exists in our shortcut repository");

            if (String.IsNullOrWhiteSpace(shortcutNameOrUuid))
            {
                logger.Error($"ShortcutRepository/GetShortcut: Shortcut to get was empty or only whitespace");
                return null;
            }

            Match match = Regex.Match(shortcutNameOrUuid, uuidV4Regex, RegexOptions.IgnoreCase);
            if (match.Success)
            {
                foreach (ShortcutItem testShortcut in _allShortcuts)
                {
                    if (testShortcut.UUID.Equals(shortcutNameOrUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        //logger.Trace($"ShortcutRepository/GetShortcut: Returning shortcut with UUID {shortcutNameOrUuid}");
                        return testShortcut;
                    }
                }

            }
            else
            {
                foreach (ShortcutItem testShortcut in _allShortcuts)
                {
                    if (testShortcut.Name.Equals(shortcutNameOrUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        //logger.Trace($"ShortcutRepository/GetShortcut: Returning shortcut with Name {shortcutNameOrUuid}");
                        return testShortcut;
                    }
                }

            }

            logger.Warn($"ShortcutRepository/GetShortcut: No shortcut was found to return with UUID or Name {shortcutNameOrUuid}");
            return null;

        }

        public static string GetShortcutName(string shortcutNameOrUuid)
        {
            logger.Trace($"ShortcutRepository/GetShortcutName: Finding and returning {shortcutNameOrUuid} if it exists in our shortcut repository");

            if (String.IsNullOrWhiteSpace(shortcutNameOrUuid))
            {
                logger.Error($"ShortcutRepository/GetShortcutName: Shortcut to get was empty or only whitespace");
                return string.Empty;
            }

            Match match = Regex.Match(shortcutNameOrUuid, uuidV4Regex, RegexOptions.IgnoreCase);
            if (match.Success)
            {
                foreach (ShortcutItem testShortcut in _allShortcuts)
                {
                    if (testShortcut.UUID.Equals(shortcutNameOrUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        logger.Trace($"ShortcutRepository/GetShortcutName: Returning shortcut '{testShortcut.Name}' with UUID {shortcutNameOrUuid}");
                        return testShortcut.Name;
                    }
                }

            }
            else
            {
                foreach (ShortcutItem testShortcut in _allShortcuts)
                {
                    if (testShortcut.Name.Equals(shortcutNameOrUuid, StringComparison.OrdinalIgnoreCase))
                    {
                        logger.Trace($"ShortcutRepository/GetShortcutName: Returning shortcut '{testShortcut.Name}' with Name {shortcutNameOrUuid}");
                        return testShortcut.Name;
                    }
                }

            }

            logger.Warn($"ShortcutRepository/GetShortcutName: No shortcut was found to return with UUID or Name {shortcutNameOrUuid}");
            return string.Empty;

        }

#pragma warning disable CS3001 // Argument type is not CLS-compliant
        public static bool RenameShortcutProfile(ProfileItem newProfile)
#pragma warning restore CS3001 // Argument type is not CLS-compliant
        {
            logger.Debug($"ShortcutRepository/RenameShortcutProfile: Renaming the profile in any shortcuts containing the old profile name");

            if (!(newProfile is ProfileItem))
                return false;

            foreach (ShortcutItem testShortcut in ShortcutRepository.AllShortcuts)
            {
                if (testShortcut.ProfileUUID.Equals(newProfile.UUID, StringComparison.OrdinalIgnoreCase) && testShortcut.AutoName)
                {
                    logger.Debug($"ShortcutRepository/RenameShortcutProfile: Renaming {testShortcut.Name} shortcut's profile to {newProfile.Name} since the original profile has just been renamed.");
                    testShortcut.ProfileToUse = newProfile;
                    testShortcut.AutoSuggestShortcutName();
                }
            }

            if (!SaveShortcuts())
                return false;
            IsValidRefresh();
            return true;
        }

        public static bool CopyShortcut(ShortcutItem shortcut, out ShortcutItem copiedShortcut)
        {

            logger.Trace($"ShortcutRepository/CopyShortcut: Checking whether {shortcut.Name} exists in our shortcut repository");

            copiedShortcut = new ShortcutItem();

            if (!(shortcut is ShortcutItem))
                return false;


            if (shortcut.CopyTo(copiedShortcut,false))
            {
                // Copy worked!
                // Add the shortcut to the list of shortcuts
                _allShortcuts.Add(copiedShortcut);

                //Doublecheck it's been added
                if (ContainsShortcut(copiedShortcut))
                {
                    // Select the copied shortcut

                    // Save the shortcuts JSON as it's different
                    if (!SaveShortcuts())
                    {
                        ShortcutItem unsaved = copiedShortcut;
                        _allShortcuts.RemoveAll(saved => ReferenceEquals(saved, unsaved));
                        copiedShortcut = null;
                        return false;
                    }
                    IsValidRefresh();
                    return true;
                }
                else
                    return false;
            }
            else
            {
                // Copy failed
                return false;
            }
        }

        public static bool LoadShortcuts()
        {
            try
            {
                if (!File.Exists(_shortcutStorageJsonFullFileName) && !File.Exists(_shortcutStorageJsonFullFileName + ".bak")
                    && Utils.OldFileVersionsExist(AppShortcutStoragePath, "Shortcuts_*.json")
                    && !Utils.UpgradeOldFileVersions(AppShortcutStoragePath, "Shortcuts_*.json", _shortcutStorageJsonFileName))
                    throw new IOException("The legacy shortcuts file could not be copied.");

                List<ShortcutItem> shortcuts = AtomicFile.ReadWithBackup(_shortcutStorageJsonFullFileName, Encoding.Unicode, ReadShortcuts,
                    backup => MessageBox.Show(Program.AppMainForm, $"The Game Shortcuts file could not be loaded. Restore the validated backup at\n\n{backup}?",
                        "Game Shortcuts Recovery", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes);

                ConfigMigrationRunner.MigrationResult migration = ConfigMigrationRunner.MigrateShortcutProgramDelays(_shortcutStorageJsonFullFileName);
                if (!migration.Success)
                    throw new InvalidDataException(migration.Message);

                foreach (ShortcutItem shortcut in shortcuts ?? Enumerable.Empty<ShortcutItem>())
                {
                    shortcut.ProfileToUse = ProfileRepository.AllProfiles.FirstOrDefault(profile =>
                        string.Equals(profile.UUID, shortcut.ProfileUUID, StringComparison.OrdinalIgnoreCase));
                }

                _allShortcuts = shortcuts ?? new List<ShortcutItem>();
                _allShortcuts.Sort();
                _shortcutsLoadFailed = false;
                return true;
            }
            catch (Exception ex)
            {
                _shortcutsLoadFailed = true;
                logger.Error(ex, $"ShortcutRepository/LoadShortcuts: Could not load {_shortcutStorageJsonFullFileName}.");
                MessageBox.Show(Program.AppMainForm, $"The Game Shortcuts could not be loaded from\n\n{_shortcutStorageJsonFullFileName}\n\nThe file has been preserved. Restore a backup and restart DisplayMagician to edit shortcuts.",
                    "Error Loading Game Shortcuts", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            finally
            {
                _shortcutsLoaded = true;
            }
        }

        private static List<ShortcutItem> ReadShortcuts(string json)
        {
            JToken root = JToken.Parse(json);
            JToken entries = root;
            if (root is JObject file)
            {
                string version = file["ShortcutFileVersion"]?.ToString();
                if (!string.IsNullOrWhiteSpace(version)
                    && (!int.TryParse(version, out int number) || number < 1 || number > int.Parse(CurrentShortcutFileVersion)))
                    throw new InvalidDataException($"Unsupported shortcut file version {version}.");
                entries = file["Shortcuts"];
            }
            JArray array = entries as JArray ?? (entries as JObject)?["$values"] as JArray;
            if (array == null || array.Any(item => item is not JObject))
                throw new InvalidDataException("The shortcut file did not contain a valid shortcut collection.");

            foreach (JObject shortcut in array.Cast<JObject>())
            {
                foreach (string field in new[] { "StartPrograms", "StopPrograms", "AfterPrograms" })
                {
                    if (shortcut[field] is JObject collection && collection["$values"] is JArray values)
                        shortcut[field] = values.DeepClone();
                }
            }

            JsonSerializer serializer = JsonSerializer.Create(new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Ignore,
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Populate,
                TypeNameHandling = TypeNameHandling.Auto,
                SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                ObjectCreationHandling = ObjectCreationHandling.Replace,
            });
            return array.ToObject<List<ShortcutItem>>(serializer);
        }

        public static bool SaveShortcuts()
        {
            if (_shortcutsLoadFailed)
                return false;

            try
            {
                ShortcutFile file = new ShortcutFile
                {
                    ShortcutFileVersion = _shortcutFileVersion,
                    LastUpdated = DateTime.Now,
                    Shortcuts = _allShortcuts,
                };
                JsonSerializerSettings settings = new JsonSerializerSettings
                {
                    NullValueHandling = NullValueHandling.Include,
                    DefaultValueHandling = DefaultValueHandling.Include,
                    TypeNameHandling = TypeNameHandling.Auto,
                    SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                    ObjectCreationHandling = ObjectCreationHandling.Replace,
                };
                string json = JsonConvert.SerializeObject(file, Formatting.Indented, settings);
                AtomicFile.WriteAllText(_shortcutStorageJsonFullFileName, json, Encoding.Unicode, candidate => ReadShortcuts(candidate));
                return true;
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"ShortcutRepository/SaveShortcuts: Could not save {_shortcutStorageJsonFullFileName}.");
                return false;
            }
        }

        public static void IsValidRefresh()
        {
            // We need to refresh the cached answer
            // Get the list of connected devices
            logger.Trace($"ShortcutRepository/IsValidRefresh: IsValidRefresh starting.");
            foreach (ShortcutItem loadedShortcut in AllShortcuts)
            {
                logger.Trace($"ShortcutRepository/IsValidRefresh: Running RefreshValidity on Shortcut {loadedShortcut.Name}");
                loadedShortcut.RefreshValidity();
            }
            logger.Trace($"ShortcutRepository/IsValidRefresh: IsValidRefresh completed.");
        }

        private static ProcessPriorityClass TranslatePriorityClassToClass(ProcessPriority processPriority)
        {
            ProcessPriorityClass wantedPriorityClass = ProcessPriorityClass.Normal;
            switch (processPriority.ToString("G"))
            {
                case "High":
                    wantedPriorityClass = ProcessPriorityClass.High;
                    break;
                case "AboveNormal":
                    wantedPriorityClass = ProcessPriorityClass.AboveNormal;
                    break;
                case "Normal":
                    wantedPriorityClass = ProcessPriorityClass.Normal;
                    break;
                case "BelowNormal":
                    wantedPriorityClass = ProcessPriorityClass.BelowNormal;
                    break;
                case "Idle":
                    wantedPriorityClass = ProcessPriorityClass.Idle;
                    break;
                default:
                    wantedPriorityClass = ProcessPriorityClass.Normal;
                    break;
            }
            return wantedPriorityClass;

        }


        public static RunShortcutResult RunShortcut(ShortcutItem shortcutToUse, CancellationToken cancelToken)
        {
            logger.Debug($"ShortcutRepository/RunShortcut: Running the shortcut {shortcutToUse?.Name}.");

            // Do some validation to make sure the shortcut is sensible
            // And that we have enough to try and action within the shortcut
            // including checking the Profile in the shortcut is possible
            // (in other words check everything in the shortcut is still valid)
            if (shortcutToUse == null)
                return RunShortcutResult.Error;

            MainForm myMainForm = Program.AppMainForm;

            // The user may have changed microphone privacy access since DisplayMagician
            // started, including before invoking this through the command line.
            Program.RefreshAudioAccessStatus();

            // Check the shortcut is still valid.
            ProfileItem displayProfile = shortcutToUse.RefreshValidity(resolveForRun: true);

            if (shortcutToUse.IsValid == ShortcutValidity.Error)
            {
                logger.Error($"ShortcutRepository/RunShortcut: Cannot run the shortcut {shortcutToUse.Name} as it isn't valid");
                string errorReasons = String.Join(Environment.NewLine, (from error in shortcutToUse.Errors select $"• {error.Message}"));
                MessageBox.Show(
                    $"Your shortcut cannot run:{Environment.NewLine}{Environment.NewLine}{errorReasons}{Environment.NewLine}{Environment.NewLine}Edit the shortcut to correct the issue, then try again.",
                    @"Cannot run the Shortcut",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Exclamation);

                return RunShortcutResult.Error;
            }
            else if (shortcutToUse.IsValid == ShortcutValidity.Warning)
            {
                logger.Warn($"ShortcutRepository/RunShortcut: Shortcut '{shortcutToUse.Name}' has warnings. Asking the user whether to continue.");
                List<string> warningReasons = shortcutToUse.Errors.Select(error => $"• {error.Message}").ToList();
                if (!AskToContinue(
                    $"Your shortcut may not run as expected:{Environment.NewLine}{Environment.NewLine}{String.Join(Environment.NewLine, warningReasons)}{Environment.NewLine}{Environment.NewLine}You can still run the shortcut if you want to, but it may not work as expected.",
                    "Shortcut Warnings"))
                {
                    return RunShortcutResult.Cancelled;
                }
            }

            ToastContentBuilder tcBuilder = new ToastContentBuilder();
            ToastContent toastContent = tcBuilder.Content;
            var doc = new Windows.Data.Xml.Dom.XmlDocument();
            var toast = new ToastNotification(doc);

            bool changeDisplay = displayProfile != null;
            using ProfileRepository.DisplayOperation displayOperation = changeDisplay ? ProfileRepository.TryBeginDisplayOperation() : null;
            if (changeDisplay && displayOperation == null)
            {
                logger.Warn($"ShortcutRepository/RunShortcut: A display operation is already in progress while starting {shortcutToUse.Name}.");
                if (myMainForm != null && !myMainForm.IsDisposed && myMainForm.IsHandleCreated)
                    myMainForm.BeginInvoke(() => MessageBox.Show(myMainForm, "Wait for the other display operation to finish, then run the shortcut again.", "Display Change In Progress", MessageBoxButtons.OK, MessageBoxIcon.Information));
                return RunShortcutResult.Error;
            }

            ProfileItem rollbackProfile = null;
            AudioProfileItem rollbackAudioProfile = null;
            bool restoreDisplay = false;
            bool restoreAudio = false;
            Func<bool> restoreAudioEndpoints = null;
            bool cleanupComplete = false;
            bool wallpaperRestoreFailed = false;
            string displayRestoreCheckpoint = null;
            string audioRestoreCheckpoint = null;
            string restoreCheckpointId = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}";

            string SaveRestoreCheckpoint<TProfile>(string kind, TProfile originalProfile)
            {
                string path = Path.Combine(Program.AppDataPath, "Recovery", $"{restoreCheckpointId}-{kind}.json");
                try
                {
                    string json = JsonConvert.SerializeObject(new { Shortcut = shortcutToUse.Name, SavedUtc = DateTime.UtcNow, Profile = originalProfile },
                        Formatting.Indented, new JsonSerializerSettings
                        {
                            TypeNameHandling = TypeNameHandling.Auto,
                            SerializationBinder = DisplayMagicianSerializationBinder.Instance,
                        });
                    AtomicFile.WriteAllText(path, json, Encoding.Unicode);
                    return path;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutRepository/RunShortcut: Could not save the original {kind} settings for {shortcutToUse.Name} to {path}.");
                    return null;
                }
            }

            void ClearRestoreCheckpoint(ref string path)
            {
                if (path == null)
                    return;

                try
                {
                    File.Delete(path);
                    path = null;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutRepository/RunShortcut: Could not remove the completed restore checkpoint at {path}.");
                }
            }

            // Run pre-game start/stop programs in UI Priority order (interleaved)
            List<(int Priority, string Name, List<Process> Processes, ProcessTreeMonitor Monitor)> startedProgramsForCleanup = new();
            List<(int Priority, string Name, Func<bool> Close)> startedUwpProgramsForCleanup = new();
            List<StopProgram> stopProgramsToRestart = new List<StopProgram>();
            List<Process> monitoredProcessHandles = new List<Process>();
            List<Action> monitorCleanupActions = new List<Action>();

            void ReleaseMonitoringResources()
            {
                foreach (Action cleanupAction in monitorCleanupActions)
                {
                    try
                    {
                        cleanupAction();
                    }
                    catch (Exception ex)
                    {
                        logger.Trace(ex, "ShortcutRepository/RunShortcut: Could not stop a process monitor during cleanup.");
                    }
                }
                monitorCleanupActions.Clear();

                ProcessUtils.DisposeProcesses(monitoredProcessHandles);
                monitoredProcessHandles.Clear();
            }

            void SetGameProcessTreePriority(Game gameToPrioritize)
            {
                List<Process> trackedProcesses = gameToPrioritize.GetTrackedProcessTree();
                try
                {
                    foreach (Process monitoredProcess in trackedProcesses)
                    {
                        logger.Trace($"ShortcutRepository/RunShortcut: Setting priority of game tree process {monitoredProcess.ProcessName} to {shortcutToUse.ProcessPriority.ToString("G")}");
                        monitoredProcess.PriorityClass = TranslatePriorityClassToClass(shortcutToUse.ProcessPriority);
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutRepository/RunShortcut: Exception setting priority of game process tree for {gameToPrioritize.Name} to {shortcutToUse.ProcessPriority.ToString("G")}");
                }
                finally
                {
                    ProcessUtils.DisposeProcesses(trackedProcesses);
                }
            }

            ProcessTreeMonitor BeginAlternativeExecutableMonitoring(string executablePath)
            {
                ProcessTreeMonitor monitor = ProcessTreeMonitor.BeginWatching(executablePath, shortcutToUse.StartTimeout);
                if (monitor == null)
                {
                    logger.Warn($"ShortcutRepository/RunShortcut: Could not start process-tree monitoring for alternative executable '{executablePath}'.");
                    return null;
                }

                monitorCleanupActions.Add(monitor.Dispose);
                return monitor;
            }

            bool WaitForAlternativeExecutable(ProcessTreeMonitor monitor)
            {
                if (monitor == null)
                    return false;

                while (!monitor.HasObservedExpectedProcess && !monitor.IsDiscoveryComplete && !cancelToken.IsCancellationRequested)
                    Thread.Sleep(250);

                return monitor.HasObservedExpectedProcess;
            }

            bool StopStartedProgram(List<Process> processes, ProcessTreeMonitor monitor)
            {
                List<Process> processesToStop = monitor?.GetTrackedProcesses() ?? new List<Process>();
                foreach (Process process in processes)
                {
                    try
                    {
                        if (!ProcessUtils.ProcessExited(process) && processesToStop.All(trackedProcess => trackedProcess.Id != process.Id))
                            processesToStop.Add(process);
                    }
                    catch (Exception ex)
                    {
                        logger.Trace(ex, "ShortcutRepository/RunShortcut: Could not include a directly launched start-program process during cleanup.");
                    }
                }
                try
                {
                    return ProcessUtils.StopProcess(processesToStop);
                }
                finally
                {
                    ProcessUtils.DisposeProcesses(processesToStop);
                    monitor?.Dispose();
                }
            }

            bool FinishShortcut(bool gameFinished)
            {
                if (cleanupComplete)
                    return true;
                cleanupComplete = true;

                List<string> failures = new List<string>();
                try
                {
                    // Stop started programs and restart stopped programs in the same Priority order as pre-game
                    if (startedProgramsForCleanup.Count > 0 || startedUwpProgramsForCleanup.Count > 0 || stopProgramsToRestart.Count > 0)
                    {
                        logger.Debug($"ShortcutRepository/RunShortcut: We started {startedProgramsForCleanup.Count} executable program(s), {startedUwpProgramsForCleanup.Count} UWP program(s), and stopped {stopProgramsToRestart.Count} program(s) before the main executable or game — now performing post-game cleanup in the same order");

                        var postGameActions = new List<(int Priority, string Name, bool IsRestart, List<Process> ToStop, StopProgram ToRestart, ProcessTreeMonitor Monitor, Func<bool> CloseUwpInstance)>();
                        foreach (var entry in startedProgramsForCleanup)
                            postGameActions.Add((entry.Priority, entry.Name, false, entry.Processes, default, entry.Monitor, null));
                        foreach (var entry in startedUwpProgramsForCleanup)
                            postGameActions.Add((entry.Priority, entry.Name, false, null, default, null, entry.Close));
                        foreach (StopProgram sp in stopProgramsToRestart)
                            postGameActions.Add((sp.Priority, sp.Executable, true, null, sp, null, null));
                        if (gameFinished)
                            postGameActions.Sort((a, b) => a.Priority.CompareTo(b.Priority));
                        else
                            postGameActions = postGameActions.OrderBy(action => action.IsRestart)
                                .ThenBy(action => action.IsRestart ? action.Priority : -action.Priority).ToList();

                        foreach (var action in postGameActions)
                        {
                            if (Program.IsWindowsSessionEnding)
                                break;

                            try
                            {
                                bool succeeded;
                                if (action.IsRestart)
                                {
                                    logger.Info($"ShortcutRepository/RunShortcut: Restarting '{action.Name}'.");
                                    List<Process> restartedProcesses = ProcessUtils.StartProcess(action.Name, "", action.ToRestart.RestartProcessPriority, 10, action.ToRestart.RunAsAdministrator);
                                    succeeded = restartedProcesses.Count > 0;
                                    ProcessUtils.DisposeProcesses(restartedProcesses);
                                }
                                else
                                {
                                    succeeded = action.CloseUwpInstance != null
                                        ? action.CloseUwpInstance()
                                        : StopStartedProgram(action.ToStop, action.Monitor);
                                }

                                if (!succeeded)
                                    failures.Add(action.IsRestart ? $"Could not restart '{action.Name}'." : $"Could not stop '{action.Name}'.");
                            }
                            catch (Exception ex)
                            {
                                logger.Warn(ex, $"ShortcutRepository/RunShortcut: Could not clean up '{action.Name}'.");
                                failures.Add(action.IsRestart ? $"Could not restart '{action.Name}'." : $"Could not stop '{action.Name}'.");
                            }
                        }

                        // Refresh the system tray / notification tray area to clean out any applications we stopped
                        if (!Program.IsWindowsSessionEnding)
                            WinLibrary.RefreshTrayArea();
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutRepository/RunShortcut: Program cleanup failed for {shortcutToUse.Name}.");
                    failures.Add("Cleanup of the shortcut's programs did not finish.");
                }
                finally
                {
                    ReleaseMonitoringResources();
                }

                // Audio endpoints supplied by HDMI or DisplayPort may disappear during display rollback.
                bool audioEndpointsRestored = false;
                try
                {
                    audioEndpointsRestored = restoreAudioEndpoints == null || restoreAudioEndpoints();
                    if (!audioEndpointsRestored)
                        failures.Add("Settings on one or more audio devices used by the shortcut could not be restored.");
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutRepository/RunShortcut: Could not restore audio endpoint settings for {shortcutToUse.Name}.");
                    failures.Add("Settings on one or more audio devices used by the shortcut could not be restored.");
                }
                finally
                {
                    restoreAudioEndpoints = null;
                }

                if (restoreDisplay)
                {
                    try
                    {
                        restoreDisplay = !RestoreOriginalDisplayProfile();
                        if (restoreDisplay)
                            failures.Add("The original display layout could not be restored.");
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, $"ShortcutRepository/RunShortcut: Could not restore the display layout for {shortcutToUse.Name}.");
                        failures.Add("The original display layout could not be restored.");
                    }
                }

                if (restoreAudio)
                {
                    restoreAudio = !RestoreOriginalAudioProfile(out List<string> missingDevices);
                    if (restoreAudio)
                    {
                        string details = missingDevices.Count > 0 ? $" Missing audio devices: {string.Join(", ", missingDevices)}." : string.Empty;
                        failures.Add($"The original audio settings could not be restored.{details}");
                    }
                }

                if (!restoreDisplay && !wallpaperRestoreFailed)
                    ClearRestoreCheckpoint(ref displayRestoreCheckpoint);
                if (!restoreAudio && audioEndpointsRestored)
                    ClearRestoreCheckpoint(ref audioRestoreCheckpoint);

                if (failures.Count > 0)
                {
                    string message = string.Join(Environment.NewLine, failures);
                    logger.Warn($"ShortcutRepository/RunShortcut: Cleanup for {shortcutToUse.Name}: {message}");
                    if (!Program.IsWindowsSessionEnding && myMainForm != null && !myMainForm.IsDisposed && myMainForm.IsHandleCreated)
                    {
                        try
                        {
                            myMainForm.BeginInvoke(() =>
                            {
                                if (!Program.IsWindowsSessionEnding)
                                    MessageBox.Show(myMainForm, message, "Shortcut Cleanup Incomplete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            });
                        }
                        catch (InvalidOperationException ex)
                        {
                            logger.Warn(ex, "ShortcutRepository/RunShortcut: Could not display the cleanup message as the main window closed.");
                        }
                    }
                }

                SetTrayText(myMainForm, $"DisplayMagician ({ProfileRepository.CurrentProfile?.Name})");
                return failures.Count == 0;
            }

            bool RestoreOriginalDisplayProfile()
            {
                logger.Debug($"ShortcutRepository/RunShortcut: Restoring the display profile that was active before '{shortcutToUse.Name}' was run.");

                ProfileItem currentDisplayProfile = new ProfileItem();
                bool captureWallpaper = rollbackProfile.WallpaperConfiguration?.WallpaperMode == Wallpaper.Mode.Apply;
                bool captured = currentDisplayProfile.CreateProfileFromCurrentDisplaySettings(captureWallpaper);
                bool restoreLayout = !captured || !rollbackProfile.Equals(currentDisplayProfile);
                if (!restoreLayout && Wallpaper.Matches(rollbackProfile.WallpaperConfiguration, currentDisplayProfile.WallpaperConfiguration))
                {
                    wallpaperRestoreFailed = false;
                    return true;
                }

                ApplyProfileResult rollbackResult = displayOperation.Apply(rollbackProfile, CancellationToken.None, restoreLayout);
                if (ProfileRepository.IsLayoutApplied(rollbackResult))
                {
                    wallpaperRestoreFailed = rollbackResult == ApplyProfileResult.WallpaperUnavailable;
                    if (wallpaperRestoreFailed)
                        ReportWallpaperWarning("The original display layout was restored, but its wallpaper could not be restored.");
                    return true;
                }

                logger.Error($"ShortcutRepository/RunShortcut: Could not restore the original '{rollbackProfile.Name}' display profile.");
                return false;
            }

            bool RestoreOriginalAudioProfile(out List<string> missingAudioDeviceNames)
            {
                missingAudioDeviceNames = new List<string>();
                if (rollbackAudioProfile == null || !AudioProfileRepository.CanAccessAudioSettings)
                {
                    logger.Warn("ShortcutRepository/RestoreOriginalAudioProfile: Audio access is unavailable, so there is no original audio profile to restore.");
                    return false;
                }
                try
                {
                    AudioProfileItem currentAudioProfile = new AudioProfileItem();
                    currentAudioProfile.CreateProfileFromCurrentAudioSettings();
                    if (currentAudioProfile.WindowsAudioConfig != null && rollbackAudioProfile.WindowsAudioConfig != null)
                    {
                        if (rollbackAudioProfile.MatchesCurrentAudioSettings(currentAudioProfile.WindowsAudioConfig))
                        {
                            logger.Debug($"ShortcutRepository/RestoreOriginalAudioProfile: The original '{rollbackAudioProfile.Name}' audio profile is already active. Skipping restore.");
                            return true;
                        }

                        logger.Debug($"ShortcutRepository/RestoreOriginalAudioProfile: The current audio configuration differs from the original '{rollbackAudioProfile.Name}' audio profile. Restoring it now.");
                    }
                    else
                    {
                        logger.Warn($"ShortcutRepository/RestoreOriginalAudioProfile: Could not determine the current audio configuration. Attempting to restore the original '{rollbackAudioProfile.Name}' audio profile anyway.");
                    }

                    int rollbackAudioTimeoutInMs = Program.IsWindowsSessionEnding ? 0 : Program.AppProgramSettings.AudioDeviceWaitSecs * 1000;
                    bool rollbackResult = rollbackAudioProfile.TrySetActive(rollbackAudioTimeoutInMs, 500, out missingAudioDeviceNames);
                    if (!rollbackResult)
                        logger.Warn($"ShortcutRepository/RunShortcut: Could not fully restore the original '{rollbackAudioProfile.Name}' audio profile.");
                    return rollbackResult;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ShortcutRepository/RunShortcut: Exception restoring the original '{rollbackAudioProfile.Name}' audio profile.");
                    return false;
                }
            }

            bool AskToContinue(string message, string title)
            {
                if (cancelToken.IsCancellationRequested)
                    return false;

                try
                {
                    if (myMainForm == null || myMainForm.IsDisposed)
                    {
                        return MessageBox.Show(message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
                    }

                    if (!myMainForm.InvokeRequired)
                    {
                        return MessageBox.Show(myMainForm, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
                    }

                    TaskCompletionSource<DialogResult> dialogResult = new TaskCompletionSource<DialogResult>();
                    myMainForm.BeginInvoke((MethodInvoker)delegate
                    {
                        try
                        {
                            dialogResult.TrySetResult(MessageBox.Show(myMainForm, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning));
                        }
                        catch (Exception ex)
                        {
                            logger.Warn(ex, $"ShortcutRepository/RunShortcut: Could not show '{title}' confirmation dialog.");
                            dialogResult.TrySetResult(DialogResult.No);
                        }
                    });
                    return dialogResult.Task.WaitAsync(cancelToken).GetAwaiter().GetResult() == DialogResult.Yes;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutRepository/RunShortcut: Could not queue '{title}' confirmation dialog.");
                    return false;
                }
            }

            DisplayApplyFailureAction AskDisplayApplyFailureAction(bool timedOut, int timeoutSeconds)
            {
                if (cancelToken.IsCancellationRequested)
                    return DisplayApplyFailureAction.Cancel;

                try
                {
                    if (myMainForm == null || myMainForm.IsDisposed)
                    {
                        using (DisplayApplyFailureForm failureForm = new DisplayApplyFailureForm(displayProfile.Name, timedOut, timeoutSeconds))
                        {
                            failureForm.ShowDialog();
                            return failureForm.SelectedAction;
                        }
                    }

                    if (!myMainForm.InvokeRequired)
                    {
                        using (DisplayApplyFailureForm failureForm = new DisplayApplyFailureForm(displayProfile.Name, timedOut, timeoutSeconds))
                        {
                            failureForm.ShowDialog(myMainForm);
                            return failureForm.SelectedAction;
                        }
                    }

                    TaskCompletionSource<DisplayApplyFailureAction> dialogResult = new TaskCompletionSource<DisplayApplyFailureAction>();
                    myMainForm.BeginInvoke((MethodInvoker)delegate
                    {
                        try
                        {
                            using (DisplayApplyFailureForm failureForm = new DisplayApplyFailureForm(displayProfile.Name, timedOut, timeoutSeconds))
                            {
                                failureForm.ShowDialog(myMainForm);
                                dialogResult.TrySetResult(failureForm.SelectedAction);
                            }
                        }
                        catch (Exception ex)
                        {
                            logger.Warn(ex, "ShortcutRepository/RunShortcut: Could not show the display profile recovery dialog.");
                            dialogResult.TrySetResult(DisplayApplyFailureAction.Cancel);
                        }
                    });
                    return dialogResult.Task.WaitAsync(cancelToken).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "ShortcutRepository/RunShortcut: Could not queue the display profile recovery dialog.");
                    return DisplayApplyFailureAction.Cancel;
                }
            }

            AudioApplyFailureAction AskAudioApplyFailureAction(List<string> missingAudioDeviceNames)
            {
                if (cancelToken.IsCancellationRequested)
                    return AudioApplyFailureAction.Cancel;

                try
                {
                    if (myMainForm == null || myMainForm.IsDisposed)
                    {
                        using (AudioApplyFailureForm failureForm = new AudioApplyFailureForm(shortcutToUse.AudioProfileToUse.Name, missingAudioDeviceNames))
                        {
                            failureForm.ShowDialog();
                            return failureForm.SelectedAction;
                        }
                    }

                    if (!myMainForm.InvokeRequired)
                    {
                        using (AudioApplyFailureForm failureForm = new AudioApplyFailureForm(shortcutToUse.AudioProfileToUse.Name, missingAudioDeviceNames))
                        {
                            failureForm.ShowDialog(myMainForm);
                            return failureForm.SelectedAction;
                        }
                    }

                    TaskCompletionSource<AudioApplyFailureAction> dialogResult = new TaskCompletionSource<AudioApplyFailureAction>();
                    myMainForm.BeginInvoke((MethodInvoker)delegate
                    {
                        try
                        {
                            using (AudioApplyFailureForm failureForm = new AudioApplyFailureForm(shortcutToUse.AudioProfileToUse.Name, missingAudioDeviceNames))
                            {
                                failureForm.ShowDialog(myMainForm);
                                dialogResult.TrySetResult(failureForm.SelectedAction);
                            }
                        }
                        catch (Exception ex)
                        {
                            logger.Warn(ex, "ShortcutRepository/RunShortcut: Could not show the audio profile recovery dialog.");
                            dialogResult.TrySetResult(AudioApplyFailureAction.Cancel);
                        }
                    });
                    return dialogResult.Task.WaitAsync(cancelToken).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "ShortcutRepository/RunShortcut: Could not queue the audio profile recovery dialog.");
                    return AudioApplyFailureAction.Cancel;
                }
            }

            void ReportWallpaperWarning(string message)
            {
                logger.Warn($"ShortcutRepository/RunShortcut: {shortcutToUse.Name}: {message}");
                if (Program.IsWindowsSessionEnding)
                    return;
                if (!Program.AppProgramSettings.ShowStatusMessageInActionCenter)
                    return;

                try
                {
                    new ToastContentBuilder().AddText("Wallpaper Unavailable").AddText(message).Show();
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutRepository/RunShortcut: Could not show the wallpaper warning for {shortcutToUse.Name}.");
                }
            }

            using ShortcutCleanup cleanup = new ShortcutCleanup(() => FinishShortcut(gameFinished: false));

            bool applyWallpaper = true;
            if (changeDisplay)
            {
                rollbackProfile = new ProfileItem();
                bool captureWallpaper = displayProfile.WallpaperConfiguration?.WallpaperMode == Wallpaper.Mode.Apply;
                if (!rollbackProfile.CreateProfileFromCurrentDisplaySettings(captureWallpaper) || !rollbackProfile.HasUsableSavedConfiguration(out _))
                {
                    if (!AskToContinue("The current display layout could not be saved for restoration. Run the shortcut without changing displays?", "Display Snapshot Failed"))
                        return RunShortcutResult.Cancelled;
                    changeDisplay = false;
                }
                else if (captureWallpaper && rollbackProfile.WallpaperConfiguration?.WallpaperSettings == null)
                {
                    rollbackProfile.WallpaperConfiguration = new WallpaperConfig { WallpaperMode = Wallpaper.Mode.DoNothing };
                    applyWallpaper = shortcutToUse.DisplayPermanence != ShortcutPermanence.Temporary;
                }
            }

            bool changeAudio = AudioProfileRepository.CanAccessAudioSettings
                && !string.Equals(shortcutToUse.AudioProfileUUID, AudioProfileItem.SkipAudioProfilesChangeUUID, StringComparison.OrdinalIgnoreCase);
            if (changeAudio)
            {
                rollbackAudioProfile = new AudioProfileItem();
                if (!rollbackAudioProfile.CreateProfileFromCurrentAudioSettings() || rollbackAudioProfile.WindowsAudioConfig == null)
                {
                    if (!AskToContinue("The current audio settings could not be saved for restoration. Run the shortcut without changing audio?", "Audio Snapshot Failed"))
                        return RunShortcutResult.Cancelled;
                    changeAudio = false;
                }
            }

            bool changeLayout = changeDisplay && !rollbackProfile.Equals(displayProfile);
            if (changeDisplay && (changeLayout || !Wallpaper.Matches(displayProfile.WallpaperConfiguration, rollbackProfile.WallpaperConfiguration)))
            {
                int timeout = Math.Clamp(Program.AppProgramSettings.DisplayProfileWaitSecs, 5, 120);
                if (shortcutToUse.DisplayPermanence == ShortcutPermanence.Temporary && !cancelToken.IsCancellationRequested)
                    displayRestoreCheckpoint = SaveRestoreCheckpoint("display", rollbackProfile);
                while (!cancelToken.IsCancellationRequested)
                {
                    bool restorePreviousAttempt = restoreDisplay;
                    restoreDisplay = true;
                    SetTrayText(myMainForm, "DisplayMagician (Changing displays)");
                    Task<ApplyProfileResult> apply = Task.Run(() => displayOperation.Apply(displayProfile, cancelToken, changeLayout, applyWallpaper));
                    bool timedOut = !apply.Wait(TimeSpan.FromSeconds(timeout));
                    DisplayApplyFailureAction action = DisplayApplyFailureAction.Retry;
                    if (timedOut)
                    {
                        logger.Warn($"ShortcutRepository/RunShortcut: Display profile {displayProfile.Name} is still applying after {timeout} seconds.");
                        SetTrayText(myMainForm, "DisplayMagician (Display change still running)");
                        action = AskDisplayApplyFailureAction(true, timeout);
                    }

                    // Keep the reservation until the native operation has returned, even after cancellation.
                    ApplyProfileResult result = apply.GetAwaiter().GetResult();
                    if (result == ApplyProfileResult.AdapterUnavailable)
                        restoreDisplay = restorePreviousAttempt;
                    if (cancelToken.IsCancellationRequested || (timedOut && action == DisplayApplyFailureAction.Cancel))
                        return RunShortcutResult.Cancelled;

                    if (ProfileRepository.IsLayoutApplied(result) && (!timedOut || action == DisplayApplyFailureAction.Retry))
                    {
                        if (result == ApplyProfileResult.WallpaperUnavailable)
                            ReportWallpaperWarning(ProfileRepository.WallpaperUnavailableMessage);
                        restoreDisplay = shortcutToUse.DisplayPermanence == ShortcutPermanence.Temporary;
                        break;
                    }

                    if (result == ApplyProfileResult.AdapterUnavailable && !timedOut)
                    {
                        if (!AskToContinue($"{ProfileRepository.DisplayAdapterUnavailableMessage} Run the shortcut without applying the display profile?", "Display Layout Unavailable"))
                            return RunShortcutResult.Cancelled;
                        action = DisplayApplyFailureAction.RunWithoutChangingDisplays;
                    }
                    else if (!timedOut)
                        action = AskDisplayApplyFailureAction(false, timeout);
                    if (action == DisplayApplyFailureAction.Cancel)
                        return RunShortcutResult.Cancelled;
                    if (action == DisplayApplyFailureAction.Retry)
                        continue;

                    if (!restoreDisplay || RestoreOriginalDisplayProfile())
                        restoreDisplay = false;
                    else if (!AskToContinue("DisplayMagician could not restore the original display layout. Run the shortcut anyway?", "Display Restore Failed"))
                        return RunShortcutResult.Cancelled;
                    break;
                }
            }

            if (cancelToken.IsCancellationRequested)
                return RunShortcutResult.Cancelled;

            if (!restoreDisplay)
            {
                if (!wallpaperRestoreFailed)
                    ClearRestoreCheckpoint(ref displayRestoreCheckpoint);
                displayOperation?.Dispose();
            }

            AudioProfileItem targetAudio = changeAudio ? shortcutToUse.AudioProfileToUse.WithVolumeOverrides(
                shortcutToUse.OverrideAudioSpeakerVolume ? shortcutToUse.OverrideAudioSpeakerVolumeLevel : null,
                shortcutToUse.OverrideAudioMicrophoneVolume ? shortcutToUse.OverrideAudioMicrophoneVolumeLevel : null) : null;
            bool audioAlreadyApplied = false;
            if (changeAudio && !cancelToken.IsCancellationRequested)
            {
                // Changing the display layout can also change the available audio endpoints and defaults.
                AudioProfileItem currentAudioProfile = new AudioProfileItem();
                audioAlreadyApplied = currentAudioProfile.CreateProfileFromCurrentAudioSettings()
                    && targetAudio.MatchesCurrentAudioSettings(currentAudioProfile.WindowsAudioConfig);
                if (audioAlreadyApplied && shortcutToUse.AudioPermanence == ShortcutPermanence.Temporary
                    && !rollbackAudioProfile.MatchesCurrentAudioSettings(currentAudioProfile.WindowsAudioConfig))
                {
                    restoreAudio = true;
                    audioRestoreCheckpoint = SaveRestoreCheckpoint("audio", rollbackAudioProfile);
                }
            }

            if (changeAudio && !audioAlreadyApplied)
            {
                int timeout = Math.Clamp(Program.AppProgramSettings.AudioDeviceWaitSecs, 0, 120) * 1000;
                if (shortcutToUse.AudioPermanence == ShortcutPermanence.Temporary && !cancelToken.IsCancellationRequested)
                    audioRestoreCheckpoint = SaveRestoreCheckpoint("audio", rollbackAudioProfile);
                while (!cancelToken.IsCancellationRequested)
                {
                    restoreAudio = true;
                    bool applied = targetAudio.TrySetActive(timeout, 500, out List<string> missingAudioDeviceNames, out restoreAudioEndpoints, cancelToken);
                    if (cancelToken.IsCancellationRequested)
                        return RunShortcutResult.Cancelled;
                    if (applied)
                    {
                        restoreAudio = shortcutToUse.AudioPermanence == ShortcutPermanence.Temporary;
                        if (!restoreAudio)
                            restoreAudioEndpoints = null;
                        break;
                    }

                    AudioApplyFailureAction action = AskAudioApplyFailureAction(missingAudioDeviceNames);
                    if (restoreAudioEndpoints != null && restoreAudioEndpoints())
                        restoreAudioEndpoints = null;
                    if (action == AudioApplyFailureAction.Retry && restoreAudioEndpoints == null)
                        continue;
                    if (action == AudioApplyFailureAction.Cancel || action == AudioApplyFailureAction.Retry)
                        return RunShortcutResult.Cancelled;

                    if (RestoreOriginalAudioProfile(out _))
                        restoreAudio = false;
                    else if (!AskToContinue("DisplayMagician could not restore the original audio settings. Run the shortcut anyway?", "Audio Restore Failed"))
                        return RunShortcutResult.Cancelled;
                    break;
                }
            }

            if (cancelToken.IsCancellationRequested)
                return RunShortcutResult.Cancelled;

            bool WaitAfterProgramAction(int waitSecs, string programName, string action)
            {
                if (cancelToken.IsCancellationRequested)
                    return false;
                if (waitSecs == 0)
                    return true;

                logger.Info($"ShortcutRepository/RunShortcut: Shortcut '{shortcutToUse.Name}' waiting {waitSecs} seconds after {action} of '{programName}'.");
                SetTrayText(myMainForm, $"DisplayMagician: Waiting {waitSecs}s after {action}...");
                bool cancelled = cancelToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(waitSecs));
                if (cancelled)
                    logger.Info($"ShortcutRepository/RunShortcut: Cancelled while waiting after {action} of '{programName}'.");
                else
                    SetTrayText(myMainForm, $"DisplayMagician: Preparing {shortcutToUse.Name}...");
                return !cancelled;
            }

            var programsInOrder = new List<(int Priority, bool IsStop, StartProgram StartProg, StopProgram StopProg)>();
            foreach (StartProgram sp in shortcutToUse.StartPrograms.Where(p => !p.Disabled && (!String.IsNullOrWhiteSpace(p.Executable) || !String.IsNullOrWhiteSpace(p.ApplicationId))))
                programsInOrder.Add((sp.Priority, false, sp, default));
            foreach (StopProgram sp in shortcutToUse.StopPrograms.Where(p => !p.Disabled && !String.IsNullOrWhiteSpace(p.Executable)))
                programsInOrder.Add((sp.Priority, true, default, sp));
            programsInOrder.Sort((a, b) => a.Priority.CompareTo(b.Priority));

            if (programsInOrder.Count > 0)
            {
                logger.Info($"ShortcutRepository/RunShortcut: Processing {programsInOrder.Count} pre-game program action(s) in UI order");
                foreach (var item in programsInOrder)
                {
                    if (cancelToken.IsCancellationRequested)
                    {
                        return RunShortcutResult.Cancelled;
                    }

                    if (item.IsStop)
                    {
                        StopProgram stopProgramEntry = item.StopProg;
                        bool stopSucceeded = false;
                        try
                        {
                            stopSucceeded = ProcessUtils.StopConfiguredProgram(stopProgramEntry.Executable, stopProgramEntry.ForceClose, cancelToken, out int matched, out int stopped);
                            if (stopProgramEntry.RestartAfterwards && stopped > 0)
                                stopProgramsToRestart.Add(stopProgramEntry);
                            if (cancelToken.IsCancellationRequested)
                                return RunShortcutResult.Cancelled;
                            if (stopSucceeded && matched == 0)
                            {
                                logger.Info($"ShortcutRepository/RunShortcut: {stopProgramEntry.Executable} is not running in this session.");
                                continue;
                            }
                            if (!stopSucceeded && !AskToContinue($"DisplayMagician could not verify or close every matching instance of {stopProgramEntry.Executable}. Run the shortcut anyway?", "Stop Program Failed"))
                                return RunShortcutResult.Cancelled;
                            WinLibrary.RefreshTrayArea();
                        }
                        catch (Exception ex)
                        {
                            stopSucceeded = false;
                            logger.Warn(ex, $"ShortcutRepository/RunShortcut: Exception while stopping program '{stopProgramEntry.Executable}'.");
                            bool continueAnyway = AskToContinue(
                                $"An exception occurred while trying to stop the program '{stopProgramEntry.Executable}': {ex.Message}\n\nDo you want to continue running the shortcut?",
                                "Stop Program Failed");

                            if (!continueAnyway)
                            {
                                return RunShortcutResult.Cancelled;
                            }
                        }
                        if (stopSucceeded && !WaitAfterProgramAction(stopProgramEntry.WaitAfterStopSecs, stopProgramEntry.Executable, "stop"))
                        {
                            return RunShortcutResult.Cancelled;
                        }
                    }
                    else
                    {
                        StartProgram processToStart = item.StartProg;
                        if (!String.IsNullOrWhiteSpace(processToStart.ApplicationId))
                        {
                            LocalApp uwpApp = AppLibrary.GetAnyAppById(processToStart.ApplicationId) as LocalApp;
                            bool skipped = false;
                            Func<bool> closeUwpInstance = null;
                            bool startedUwpApp = uwpApp != null && uwpApp.StartForShortcut(processToStart.DontStartIfAlreadyRunning,
                                processToStart.CloseOnFinish, out skipped, out closeUwpInstance);
                            if (skipped)
                            {
                                logger.Info($"ShortcutRepository/RunShortcut: UWP start program '{uwpApp.Name}' is already running.");
                                continue;
                            }

                            if (!startedUwpApp)
                            {
                                if (!AskToContinue($"The UWP start program '{processToStart.ApplicationName}' could not be launched. Do you want to continue running the shortcut?", "UWP Start Program Failed"))
                                {
                                    return RunShortcutResult.Cancelled;
                                }
                            }
                            else
                            {
                                if (closeUwpInstance != null)
                                    startedUwpProgramsForCleanup.Add((processToStart.Priority, processToStart.ApplicationName, closeUwpInstance));

                                if (!String.IsNullOrWhiteSpace(processToStart.Arguments) ||
                                    processToStart.ProcessPriority != ProcessPriority.Normal ||
                                    processToStart.RunAsAdministrator)
                                {
                                    logger.Warn($"ShortcutRepository/RunShortcut: UWP start program '{uwpApp.Name}' was launched, but its arguments, priority, and Run as administrator settings are not supported by the UWP launch API.");
                                }
                                if (!WaitAfterProgramAction(processToStart.WaitAfterStartSecs, uwpApp.Name, "start"))
                                {
                                    return RunShortcutResult.Cancelled;
                                }
                            }
                            continue;
                        }
                        if (processToStart.DontStartIfAlreadyRunning)
                        {
                            List<Process> running = ProcessUtils.GetRunningConfiguredProcesses(processToStart.Executable);
                            try
                            {
                                if (running.Count > 0)
                                {
                                    logger.Info($"ShortcutRepository/RunShortcut: {processToStart.Executable} is already running in this Windows session.");
                                    foreach (Process process in running)
                                    {
                                        try
                                        {
                                            process.PriorityClass = TranslatePriorityClassToClass(processToStart.ProcessPriority);
                                        }
                                        catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException)
                                        {
                                            logger.Warn(ex, $"ShortcutRepository/RunShortcut: Could not set priority for {processToStart.Executable}, PID {process.Id}.");
                                        }
                                    }
                                    continue;
                                }
                            }
                            finally
                            {
                                ProcessUtils.DisposeProcesses(running);
                            }
                        }

                        // Start the executable
                        logger.Info($"ShortcutRepository/RunShortcut: Starting Start Program process {processToStart.Executable}");
                        List<Process> processesCreated = new List<Process>();
                        ProcessTreeMonitor startProgramMonitor = ProcessTreeMonitor.BeginWatching(
                            processToStart.Executable,
                            10, trackIndependentLaunches: !processToStart.CloseOnFinish);
                        bool startFailed = false;
                        string failReason = "";
                        try
                        {
                            processesCreated = ProcessUtils.StartProcess(processToStart.Executable, processToStart.Arguments, processToStart.ProcessPriority, 10, processToStart.RunAsAdministrator);
                            startProgramMonitor?.RegisterLaunchedProcesses(processesCreated);

                            // Record the program we started so we can close it later (if we have any!)
                            if (processesCreated.Count > 0)
                            {
                                if (processToStart.CloseOnFinish)
                                {
                                    foreach (Process p in processesCreated)
                                    {
                                        logger.Debug($"ShortcutRepository/RunShortcut: We need to stop launched PID {p.Id} after the main game or executable is closed.");
                                    }
                                    startedProgramsForCleanup.Add((processToStart.Priority, processToStart.Executable, processesCreated, startProgramMonitor));
                                    startProgramMonitor = null;
                                }
                                else
                                {
                                    foreach (Process p in processesCreated)
                                    {
                                        logger.Debug($"ShortcutRepository/RunShortcut: No need to stop launched PID {p.Id} after the main game or executable is closed, so we'll just leave it running");
                                    }
                                    monitoredProcessHandles.AddRange(processesCreated);
                                    if (startProgramMonitor != null)
                                    {
                                        monitorCleanupActions.Add(startProgramMonitor.Dispose);
                                        startProgramMonitor = null;
                                    }
                                }
                            }
                            else
                            {
                                List<Process> running = ProcessUtils.GetRunningConfiguredProcesses(processToStart.Executable);
                                int runningCount = running.Count;
                                ProcessUtils.DisposeProcesses(running);
                                if (runningCount == 0)
                                {
                                    logger.Warn($"ShortcutRepository/RunShortcut: No process was launched for {processToStart.Executable} and no matching instance is running in this session.");
                                    startFailed = true;
                                    failReason = "The application did not launch a process and no running instances were found.";
                                }
                                else
                                {
                                    logger.Info($"ShortcutRepository/RunShortcut: Launch of {processToStart.Executable} returned no process; found {runningCount} verified running instance(s).");
                                }
                            }
                        }
                        catch (Win32Exception ex)
                        {
                            logger.Error(ex, $"ShortcutRepository/RunShortcut: Win32Exception starting process {processToStart.Executable}. Windows complained about something while trying to create a new process.");
                            startFailed = true;
                            failReason = ex.Message;
                        }
                        catch (ObjectDisposedException ex)
                        {
                            logger.Error(ex, $"ShortcutRepository/RunShortcut: Exception starting process {processToStart.Executable}. The object was disposed before we could start the process.");
                            startFailed = true;
                            failReason = ex.Message;
                        }
                        catch (FileNotFoundException ex)
                        {
                            logger.Error(ex, $"ShortcutRepository/RunShortcut: Win32Exception starting process {processToStart.Executable}. The file wasn't found by DisplayMagician and so we couldn't start it");
                            startFailed = true;
                            failReason = "File not found.";
                        }
                        catch (InvalidOperationException ex)
                        {
                            logger.Error(ex, $"ShortcutRepository/RunShortcut: Exception starting process {processToStart.Executable}. Method call is invalid for the current state.");
                            startFailed = true;
                            failReason = ex.Message;
                        }
                        finally
                        {
                            startProgramMonitor?.Dispose();
                        }

                        if (startFailed)
                        {
                            bool continueAnyway = AskToContinue(
                                $"The start program '{Path.GetFileName(processToStart.Executable)}' failed to start.\nReason: {failReason}\n\nDo you want to continue running the shortcut?",
                                "Start Program Failed");

                            if (!continueAnyway)
                            {
                                return RunShortcutResult.Cancelled;
                            }
                        }
                        if (!startFailed && !WaitAfterProgramAction(processToStart.WaitAfterStartSecs, processToStart.Executable, "start"))
                        {
                            return RunShortcutResult.Cancelled;
                        }
                    }
                }
            }
            else
            {
                logger.Info($"ShortcutRepository/RunShortcut: No pre-game programs to start or stop");
            }

            if (cancelToken.IsCancellationRequested)
            {
                return RunShortcutResult.Cancelled;
            }

            // Now start the main game/exe, and wait if we have to
            if (shortcutToUse.Category.Equals(ShortcutCategory.Application))
            {
                // Add a status notification icon in the status area
                SetTrayText(myMainForm, $"DisplayMagician: Running {shortcutToUse.ApplicationName} application...");

                string processToMonitorName;
                //bool isUWPApp = false;
                if (shortcutToUse.ProcessNameToMonitorUsesExecutable)
                {
                    processToMonitorName = shortcutToUse.ExecutableNameAndPath;
                }
                else
                {
                    processToMonitorName = shortcutToUse.DifferentExecutableToMonitor;
                }

                ProcessTreeMonitor alternativeApplicationProcessMonitor = shortcutToUse.ProcessNameToMonitorUsesExecutable
                    ? null
                    : BeginAlternativeExecutableMonitoring(shortcutToUse.DifferentExecutableToMonitor);

                if (Program.AppProgramSettings.ShowStatusMessageInActionCenter)
                {
                    logger.Debug($"ShortcutRepository/RunShortcut: Creating the Windows Toast to notify the user we're going to wait for the {shortcutToUse.ApplicationName} application to close.");
                    // Now we want to tell the user we're running an application!
                    // Construct the Windows toast content
                    tcBuilder = new ToastContentBuilder()
                        .AddText($"Running {shortcutToUse.ApplicationName}", hintMaxLines: 1)
                        .AddText($"Waiting for the {shortcutToUse.ApplicationName} application to be closed...")
                        .AddButton(new ToastButton()
                            .SetContent("Cancel")
                            .AddArgument("action", "stopWaiting")
                            .SetBackgroundActivation())
                        .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                        .SetToastDuration(ToastDuration.Short);
                    ShowStatusToast(tcBuilder);
                }

                logger.Info($"ShortcutRepository/RunShortcut: Starting the main executable that we wanted to run, and that we're going to monitor and watch");
                // Start the main executable

                List<Process> processesCreated = new List<Process>();
                if (!AppLibrary.AppsLoaded)
                {
                    logger.Info("ShortcutRepository/RunShortcut: Loading installed applications before starting an application shortcut.");
                    AppLibrary.LoadAppsInBackground();
                }

                App appToUse = AppLibrary.AllInstalledAppsInAllLibraries != null
                    ? AppLibrary.GetAnyAppById(shortcutToUse.ApplicationId)
                    : null;
                ProcessTreeMonitor applicationProcessMonitor = shortcutToUse.ProcessNameToMonitorUsesExecutable && appToUse is LocalApp localApplication && localApplication.LocalAppType == InstalledAppType.InstalledProgram
                    ? BeginAlternativeExecutableMonitoring(appToUse.ExePath)
                    : null;

                bool appStartFailed = appToUse == null;
                try
                {
                     if (!appStartFailed && appToUse is App)
                    {
                        if (appToUse.Start(out processesCreated, shortcutToUse.ExecutableArguments, shortcutToUse.ProcessPriority,shortcutToUse.StartTimeout, shortcutToUse.RunExeAsAdministrator))
                        {
                            logger.Debug($"ShortcutRepository/RunShortcut: Application '{appToUse.Name}' was launched as the main application to monitor.");
                        }
                        else
                        {
                            logger.Error($"ShortcutRepository/RunShortcut: Unable to launch application '{appToUse.Name}' as the main application to monitor.");
                            appStartFailed = true;
                        }
                    }

                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"ShortcutRepository/RunShortcut: Exception caused whilst starting application '{shortcutToUse.ApplicationName}'.");
                    appStartFailed = true;
                }

                applicationProcessMonitor?.RegisterLaunchedProcesses(processesCreated);
                monitoredProcessHandles.AddRange(processesCreated);

                if (appStartFailed)
                {
                    while (appStartFailed)
                    {
                        bool continueAnyway = AskToContinue(
                            $"Unable to launch application '{shortcutToUse.ApplicationName}'. Start it manually if needed, then select Continue to wait for it.\n\nDo you want to continue?",
                            "Application Failed to Start");

                        if (!continueAnyway)
                        {
                            return RunShortcutResult.Cancelled;
                        }

                        if (applicationProcessMonitor != null && !applicationProcessMonitor.HasObservedExpectedProcess)
                        {
                            applicationProcessMonitor.Dispose();
                            applicationProcessMonitor = BeginAlternativeExecutableMonitoring(appToUse.ExePath);
                        }

                        for (int secs = 0; secs <= (shortcutToUse.StartTimeout * 1000); secs += 500)
                        {
                            if ((applicationProcessMonitor != null && applicationProcessMonitor.HasObservedExpectedProcess) ||
                                (appToUse != null && appToUse.IsRunning))
                            {
                                appStartFailed = false;
                                logger.Debug($"ShortcutRepository/RunShortcut: Found manually started application '{appToUse.Name}'.");
                                break;
                            }

                            Thread.Sleep(500);
                        }
                    }
                }

                if (shortcutToUse.ProcessNameToMonitorUsesExecutable)
                {
                    bool applicationDetected = processesCreated.Any(process => !ProcessUtils.ProcessExited(process)) ||
                        (applicationProcessMonitor != null && applicationProcessMonitor.HasObservedExpectedProcess) ||
                        (appToUse != null && appToUse.IsRunning);
                    while (!applicationDetected)
                    {
                        bool continueAnyway = AskToContinue(
                            $"The application '{shortcutToUse.ApplicationName}' was not detected. Start it manually if needed, then select Continue to wait for it.\n\nDo you want to continue?",
                            "Application Process Missing");

                        if (!continueAnyway)
                        {
                            return RunShortcutResult.Cancelled;
                        }

                        if (applicationProcessMonitor != null && !applicationProcessMonitor.HasObservedExpectedProcess)
                        {
                            applicationProcessMonitor.Dispose();
                            applicationProcessMonitor = BeginAlternativeExecutableMonitoring(appToUse.ExePath);
                        }

                        for (int secs = 0; secs <= (shortcutToUse.StartTimeout * 1000); secs += 500)
                        {
                            if ((applicationProcessMonitor != null && applicationProcessMonitor.HasObservedExpectedProcess) ||
                                (appToUse != null && appToUse.IsRunning) || processesCreated.Any(process => !ProcessUtils.ProcessExited(process)))
                            {
                                applicationDetected = true;
                                logger.Debug($"ShortcutRepository/RunShortcut: Found manually started application '{shortcutToUse.ApplicationName}'.");
                                break;
                            }

                            Thread.Sleep(500);
                        }
                    }
                }

                // Wait an extra 2 seconds to give the application time to settle down
                //Task.Delay(2000).Wait(cancelToken);

                // Now we need to decide what we are monitoring. If the user has supplied an alternative process to monitor, then we monitor that instead!
                bool foundSomethingToMonitor = false;
                List<Process> processesToMonitor = new List<Process>();
                if (shortcutToUse.ProcessNameToMonitorUsesExecutable)
                {
                    try
                    {
                        if (applicationProcessMonitor != null && applicationProcessMonitor.HasObservedExpectedProcess)
                        {
                            logger.Debug($"ShortcutRepository/RunShortcut: Waiting for the process tree started by {shortcutToUse.ApplicationName} to exit.");
                            while (applicationProcessMonitor.IsRunning)
                            {
                                if (cancelToken.IsCancellationRequested)
                                {
                                    logger.Debug($"ShortcutRepository/RunShortcut: User requested we stop waiting for {shortcutToUse.ApplicationName} to close.");
                                    break;
                                }
                                Thread.Sleep(1000);
                            }
                        }
                        else if (appToUse.IsRunning)
                        {
                            logger.Debug($"ShortcutRepository/RunShortcut: Found that {shortcutToUse.ApplicationName} ({shortcutToUse.ApplicationId}) application was running");

                            // if we have things to monitor, then we should start to wait for them
                            logger.Debug($"ShortcutRepository/RunShortcut: Waiting for application {appToUse.Name} to exit.");
                            while (true)
                            {
                                // If we have no more processes left then we're done!
                                if (!appToUse.IsRunning)
                                {
                                    logger.Debug($"ShortcutRepository/RunShortcut: The application {appToUse.Name} has exited!");
                                    break;
                                }

                                if (cancelToken.IsCancellationRequested)
                                {
                                    logger.Debug($"ShortcutRepository/RunShortcut: User requested we stop waiting. Exiting loop while waiting for application {appToUse.Name} to close.");
                                    break;
                                }
                                Thread.Sleep(1000);
                            }

                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, $"ShortcutRepository/RunShortcut: Exception whilst checking if App {shortcutToUse.ApplicationName} ({shortcutToUse.ApplicationId}) App was running.");
                    }

                    if (Program.AppProgramSettings.ShowStatusMessageInActionCenter)
                    {
                        if (cancelToken.IsCancellationRequested)
                        {

                            // The monitoring was stopped by the user
                            logger.Debug($"ShortcutRepository/RunShortcut: Creating a Windows Toast to notify the user that the UWP App {shortcutToUse.ApplicationName} ({shortcutToUse.ApplicationId}) monitoring was stopped by the user.");
                            // Construct the toast content
                            tcBuilder = new ToastContentBuilder()
                                .AddText($"UWP App {shortcutToUse.ApplicationName} monitoring cancelled", hintMaxLines: 1)
                                .AddText($"Monitoring of UWP App {shortcutToUse.ApplicationName} was stopped by the user.")
                                .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                                .SetToastDuration(ToastDuration.Short);
                        }


                        else
                        {
                            // The program was closed normally
                            logger.Debug($"ShortcutRepository/RunShortcut: Creating a Windows Toast to notify the user that the UWP App {shortcutToUse.ApplicationName} was closed.");
                            // Tell the user that the application has closed
                            // Construct the toast content
                            tcBuilder = new ToastContentBuilder()
                                .AddText($"{shortcutToUse.ApplicationName} app was closed", hintMaxLines: 1)
                                .AddText($"All {shortcutToUse.ApplicationName} aplication processes were shutdown and changes were reverted.")
                                .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                                .SetToastDuration(ToastDuration.Short);

                        }
                        ShowStatusToast(tcBuilder);

                    }
                }
                else
                {
                    // We use the a user supplied executable as the thing we're monitoring instead!
                RetryApplicationAlternativeMonitorDetection:
                    foundSomethingToMonitor = WaitForAlternativeExecutable(alternativeApplicationProcessMonitor);
                    if (foundSomethingToMonitor)
                    {
                        logger.Trace($"ShortcutRepository/RunShortcut: Detected alternative executable '{shortcutToUse.DifferentExecutableToMonitor}' and its process tree.");
                    }
                    else
                    {
                        logger.Warn($"ShortcutRepository/RunShortcut: Alternative executable '{shortcutToUse.DifferentExecutableToMonitor}' was not detected during its startup discovery window.");
                    }

                    // if we have things to monitor, then we should start to wait for them
                    logger.Debug($"ShortcutRepository/RunShortcut: Waiting for different executable {shortcutToUse.DifferentExecutableToMonitor} to exit.");
                    if (foundSomethingToMonitor)
                    {
                        while (true)
                        {
                            // If we have no more processes left then we're done!
                            if (!alternativeApplicationProcessMonitor.IsRunning)
                            {
                                logger.Debug($"ShortcutRepository/RunShortcut: The different executable {shortcutToUse.DifferentExecutableToMonitor} has exited!");
                                break;
                            }

                            if (cancelToken.IsCancellationRequested)
                            {
                                logger.Debug($"ShortcutRepository/RunShortcut: User requested we stop waiting. Exiting loop while waiting for different executable {shortcutToUse.DifferentExecutableToMonitor} to exit.");
                                break;
                            }
                            // Send a message to windows so that it doesn't think
                            // we're locked and try to kill us
                            System.Threading.Thread.CurrentThread.Join(0);
                            Thread.Sleep(1000);
                        }

                        if (Program.AppProgramSettings.ShowStatusMessageInActionCenter)
                        {
                            if (cancelToken.IsCancellationRequested)
                            {

                                // The monitoring was stopped by the user
                                logger.Debug($"ShortcutRepository/RunShortcut: Creating a Windows Toast to notify the user that the different executable {shortcutToUse.DifferentExecutableToMonitor} monitoring was stopped by the user.");
                                // Construct the toast content
                                tcBuilder = new ToastContentBuilder()
                                    .AddText($"Different executable {shortcutToUse.DifferentExecutableToMonitor} monitoring cancelled", hintMaxLines: 1)
                                    .AddText($"Monitoring of different executable {shortcutToUse.DifferentExecutableToMonitor} was stopped by the user.")
                                    .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                                    .SetToastDuration(ToastDuration.Short);
                            }
                            else
                            {
                                // The program was closed normally
                                logger.Debug($"ShortcutRepository/RunShortcut: Creating a Windows Toast to notify the user that the different executable {shortcutToUse.DifferentExecutableToMonitor} was closed.");
                                // Tell the user that the application has closed
                                // Construct the toast content
                                tcBuilder = new ToastContentBuilder()
                                    .AddText($"Different executable {shortcutToUse.DifferentExecutableToMonitor} was closed", hintMaxLines: 1)
                                    .AddText($"All different executable {shortcutToUse.DifferentExecutableToMonitor} processes were shutdown and changes were reverted.")
                                    .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                                    .SetToastDuration(ToastDuration.Short);

                            }
                            ShowStatusToast(tcBuilder);

                        }
                    }
                    else
                    {
                        bool continueAnyway = AskToContinue(
                            $"The application process '{shortcutToUse.DifferentExecutableToMonitor}' was not detected. Start it manually if needed, then select Continue to wait for it.\n\nDo you want to continue?",
                            "Application Process Missing");

                        if (!continueAnyway)
                        {
                            return RunShortcutResult.Cancelled;
                        }

                        alternativeApplicationProcessMonitor?.Dispose();
                        alternativeApplicationProcessMonitor = BeginAlternativeExecutableMonitoring(shortcutToUse.DifferentExecutableToMonitor);
                        goto RetryApplicationAlternativeMonitorDetection;
                    }
                }

                ReleaseMonitoringResources();

            }
            else if (shortcutToUse.Category.Equals(ShortcutCategory.Executable))
            {
                // Store the process to monitor for later
                //IPCService.GetInstance().HoldProcessId = processesToMonitor.FirstOrDefault()?.Id ?? 0;
                //IPCService.GetInstance().Status = InstanceStatus.OnHold;

                // Add a status notification icon in the status area
                SetTrayText(myMainForm, $"DisplayMagician: Running {shortcutToUse.ExecutableNameAndPath} executable...");

                string processToMonitorName;
                if (shortcutToUse.ProcessNameToMonitorUsesExecutable)
                {
                    // If this is a normal app we're starting
                    processToMonitorName = shortcutToUse.ExecutableNameAndPath;
                }
                else
                {
                    processToMonitorName = shortcutToUse.DifferentExecutableToMonitor;
                }

                ProcessTreeMonitor alternativeExecutableProcessMonitor = shortcutToUse.ProcessNameToMonitorUsesExecutable
                    ? null
                    : BeginAlternativeExecutableMonitoring(shortcutToUse.DifferentExecutableToMonitor);
                ProcessTreeMonitor executableProcessMonitor = shortcutToUse.ProcessNameToMonitorUsesExecutable
                    ? BeginAlternativeExecutableMonitoring(shortcutToUse.ExecutableNameAndPath)
                    : null;

                if (Program.AppProgramSettings.ShowStatusMessageInActionCenter)
                {
                    logger.Debug($"ShortcutRepository/RunShortcut: Creating the Windows Toast to notify the user we're going to wait for the executable {shortcutToUse.ExecutableNameAndPath} to close.");
                    // Now we want to tell the user we're running an application!
                    // Construct the Windows toast content
                    tcBuilder = new ToastContentBuilder()
                        .AddText($"Running {shortcutToUse.ExecutableNameAndPath}", hintMaxLines: 1)
                        .AddText($"Waiting for all {processToMonitorName } processes to exit...")
                        .AddButton(new ToastButton()
                            .SetContent("Cancel")
                            .AddArgument("action", "stopWaiting")
                            .SetBackgroundActivation())
                        .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                        .SetToastDuration(ToastDuration.Short);
                    ShowStatusToast(tcBuilder);
                }


                logger.Info($"ShortcutRepository/RunShortcut: Starting the main executable that we wanted to run, and that we're going to monitor and watch");
                // Start the main executable
                List<Process> processesCreated = new List<Process>();
                bool exeStartFailed = false;
                try
                {
                    processesCreated = ProcessUtils.StartProcess(shortcutToUse.ExecutableNameAndPath, shortcutToUse.ExecutableArguments, shortcutToUse.ProcessPriority, shortcutToUse.StartTimeout, shortcutToUse.RunExeAsAdministrator);
                    executableProcessMonitor?.RegisterLaunchedProcesses(processesCreated);
                    monitoredProcessHandles.AddRange(processesCreated);

                    // Record the program we started so we can close it later
                        foreach (Process p in processesCreated)
                        {
                            logger.Debug($"ShortcutRepository/RunShortcut: Launched PID {p.Id} when starting main application {shortcutToUse.ExecutableNameAndPath}.");
                        }

                }
                catch (Win32Exception ex)
                {
                    logger.Error(ex, $"ShortcutRepository/RunShortcut: Win32Exception starting main executable process {shortcutToUse.ExecutableNameAndPath}. Windows complained about something while trying to create a new process.");
                    exeStartFailed = true;
                }
                catch (ObjectDisposedException ex)
                {
                    logger.Error(ex, $"ShortcutRepository/RunShortcut: Exception starting main executable process {shortcutToUse.ExecutableNameAndPath}. The object was disposed before we could start the process.");
                    exeStartFailed = true;
                }
                catch (FileNotFoundException ex)
                {
                    logger.Error(ex, $"ShortcutRepository/RunShortcut: Win32Exception starting main executable process {shortcutToUse.ExecutableNameAndPath}. The file wasn't found by DisplayMagician and so we couldn't start it");
                    exeStartFailed = true;
                }
                catch (InvalidOperationException ex)
                {
                    logger.Error(ex, $"ShortcutRepository/RunShortcut: Exception starting main executable process {shortcutToUse.ExecutableNameAndPath}. Method call is invalid for the current state.");
                    exeStartFailed = true;
                }

                if (exeStartFailed || (shortcutToUse.ProcessNameToMonitorUsesExecutable && processesCreated.Count == 0))
                {
                    bool continueAnyway = AskToContinue(
                        $"The executable '{Path.GetFileName(shortcutToUse.ExecutableNameAndPath)}' did not start or couldn't be detected.\n\nDo you want to continue running the shortcut anyway?",
                        "Executable Failed to Start");

                    if (!continueAnyway)
                    {
                        return RunShortcutResult.Cancelled;
                    }
                }

                // Wait an extra few seconds to give the application time to settle down
                //Thread.Sleep(2000);

                // Now we need to decide what we are monitoring. If the user has supplied an alternative process to monitor, then we monitor that instead!
            RetryExecutableProcessDetection:
                bool foundSomethingToMonitor = false;
                List<Process> processesToMonitor = new List<Process>();
                if (shortcutToUse.ProcessNameToMonitorUsesExecutable)
                {
                    if (executableProcessMonitor != null)
                    {
                        foundSomethingToMonitor = WaitForAlternativeExecutable(executableProcessMonitor);
                    }
                    else
                    {
                        processesToMonitor = processesCreated;
                        foundSomethingToMonitor = processesToMonitor.Count > 0;
                    }
                }
                else
                {
                    // We use the a user supplied executable as the thing we're monitoring instead!
                    foundSomethingToMonitor = WaitForAlternativeExecutable(alternativeExecutableProcessMonitor);
                    if (foundSomethingToMonitor)
                    {
                        logger.Trace($"ShortcutRepository/RunShortcut: Detected alternative executable '{shortcutToUse.DifferentExecutableToMonitor}' and its process tree.");
                    }
                    else
                    {
                        logger.Warn($"ShortcutRepository/RunShortcut: Alternative executable '{shortcutToUse.DifferentExecutableToMonitor}' was not detected during its startup discovery window.");
                    }
                }

                // if we have things to monitor, then we should start to wait for them
                logger.Debug($"ShortcutRepository/RunShortcut: Waiting for application {shortcutToUse.ExecutableNameAndPath} to exit.");
                if (foundSomethingToMonitor)
                {
                    while (true)
                    {
                        // If we have no more processes left then we're done!
                        if (shortcutToUse.ProcessNameToMonitorUsesExecutable
                            ? (executableProcessMonitor != null ? !executableProcessMonitor.IsRunning : ProcessUtils.ProcessExited(processesToMonitor))
                            : !alternativeExecutableProcessMonitor.IsRunning)
                        {
                            logger.Debug($"ShortcutRepository/RunShortcut: No more processes to monitor are still running. It, and all it's child processes have exited!");
                            break;
                        }

                        if (cancelToken.IsCancellationRequested)
                        {
                            logger.Debug($"ShortcutRepository/RunShortcut: User requested we stop waiting. Exiting loop while waiting for application {shortcutToUse.ExecutableNameAndPath} to close.");
                            break;
                        }
                        Thread.Sleep(1000);
                    }
                    if (Program.AppProgramSettings.ShowStatusMessageInActionCenter)
                    {
                        if (cancelToken.IsCancellationRequested)
                        {
                            // The monitoring was stopped by the user
                            if (shortcutToUse.ProcessNameToMonitorUsesExecutable)
                            {
                                logger.Debug($"ShortcutRepository/RunShortcut: Creating a Windows Toast to notify the user that the executable {shortcutToUse.ExecutableNameAndPath} monitoring was stopped by the user.");
                                // Construct the toast content
                                tcBuilder = new ToastContentBuilder()
                                    .AddText($"{shortcutToUse.ExecutableNameAndPath} monitoring cancelled", hintMaxLines: 1)
                                    .AddText($"Monitoring of {processToMonitorName} processes were stopped by the user.")
                                    .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                                    .SetToastDuration(ToastDuration.Short);
                            }
                            else
                            {
                                logger.Debug($"ShortcutRepository/RunShortcut: Creating a Windows Toast to notify the user that the different executable {shortcutToUse.ExecutableNameAndPath} monitoring was stopped by the user.");
                                // Construct the toast content
                                tcBuilder = new ToastContentBuilder()
                                    .AddText($"Different executable {shortcutToUse.ExecutableNameAndPath} monitoring cancelled", hintMaxLines: 1)
                                    .AddText($"Monitoring of different executable {processToMonitorName} processes were stopped by the user.")
                                    .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                                    .SetToastDuration(ToastDuration.Short);
                            }
                        }
                        else
                        {
                            // The monitoring was stopped by the user
                            if (shortcutToUse.ProcessNameToMonitorUsesExecutable)
                            {
                                // The program was closed normally
                                logger.Debug($"ShortcutRepository/RunShortcut: Creating a Windows Toast to notify the user that the executable {shortcutToUse.ExecutableNameAndPath} was closed.");
                                // Tell the user that the application has closed
                                // Construct the toast content
                                tcBuilder = new ToastContentBuilder()
                                    .AddText($"{shortcutToUse.ExecutableNameAndPath} was closed", hintMaxLines: 1)
                                    .AddText($"All {processToMonitorName} processes were shutdown and changes were reverted.")
                                    .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                                    .SetToastDuration(ToastDuration.Short);
                            }
                            else
                            {
                                logger.Debug($"ShortcutRepository/RunShortcut: Creating a Windows Toast to notify the user that the different executable {shortcutToUse.ExecutableNameAndPath} was closed.");
                                // Construct the toast content
                                tcBuilder = new ToastContentBuilder()
                                    .AddText($"Different executable {shortcutToUse.DifferentExecutableToMonitor} was closed", hintMaxLines: 1)
                                    .AddText($"All different executable {processToMonitorName} processes were shutdown and changes were reverted.")
                                    .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                                    .SetToastDuration(ToastDuration.Short);
                            }

                        }
                        ShowStatusToast(tcBuilder);

                    }
                }
                else
                {
                    bool continueAnyway = AskToContinue(
                        $"The executable '{Path.GetFileName(processToMonitorName)}' was not detected. Start it manually if needed, then select Continue to wait for it.\n\nDo you want to continue?",
                        "Executable Process Missing");

                    if (!continueAnyway)
                    {
                        return RunShortcutResult.Cancelled;
                    }

                    if (shortcutToUse.ProcessNameToMonitorUsesExecutable)
                    {
                        if (executableProcessMonitor != null)
                        {
                            executableProcessMonitor.Dispose();
                            executableProcessMonitor = BeginAlternativeExecutableMonitoring(shortcutToUse.ExecutableNameAndPath);
                        }
                        else
                        {
                            for (int secs = 0; secs <= (shortcutToUse.StartTimeout * 1000); secs += 500)
                            {
                                if (Process.GetProcessesByName(ProcessUtils.GetProcessName(processToMonitorName)).Length > 0)
                                    break;

                                Thread.Sleep(500);
                            }
                        }
                    }
                    else
                    {
                        alternativeExecutableProcessMonitor?.Dispose();
                        alternativeExecutableProcessMonitor = BeginAlternativeExecutableMonitoring(shortcutToUse.DifferentExecutableToMonitor);
                    }

                    goto RetryExecutableProcessDetection;
                }

                ReleaseMonitoringResources();


            }
            else if (shortcutToUse.Category.Equals(ShortcutCategory.Game))
            {
                logger.Info($"ShortcutRepository/RunShortcut: Starting the game that we wanted to run, and that we're going to monitor and watch");

                if (!GameLibrary.GamesLoaded)
                {
                    logger.Info("ShortcutRepository/RunShortcut: Loading installed games before starting a game shortcut.");
                    GameLibrary.LoadGamesInBackground();
                }

                Game gameToRun = GameLibrary.AllInstalledGamesInAllLibraries != null
                    ? GameLibrary.GetAnyGameById(shortcutToUse.GameAppId)
                    : null;

                // If the GameAppID is not null, then we've matched a game! Lets run it.
                if (gameToRun != null)
                {
                    int startupSeconds = Math.Clamp(shortcutToUse.StartTimeout, 1, 1440);
                    string alternativePath = shortcutToUse.MonitorDifferentGameExe ? shortcutToUse.DifferentGameExeToMonitor : null;
                    using ProcessTreeMonitor alternative = ProcessTreeMonitor.BeginWatchingGame(alternativePath, null, startupSeconds, includeExisting: false);

                    void ContinueGameDiscovery(int seconds)
                    {
                        gameToRun.RestartProcessTreeMonitoring(seconds);
                        alternative?.ContinueGameDiscovery(seconds);
                    }

                    bool WaitForUpdate(string name, Func<bool> updating, int limitSeconds)
                    {
                        if (!AskToContinue($"'{name}' is updating. Continue waiting for the game?", "Game Updating"))
                            return false;

                        logger.Info($"ShortcutRepository/RunShortcut: Waiting for {name} to update.");
                        ContinueGameDiscovery(limitSeconds + startupSeconds);
                        Stopwatch updateWait = Stopwatch.StartNew();
                        while (updateWait.Elapsed.TotalSeconds < limitSeconds && updating()
                            && !gameToRun.HasObservedProcessTreeRoot && alternative?.HasObservedExpectedProcess != true)
                        {
                            if (cancelToken.WaitHandle.WaitOne(500))
                                return false;
                        }

                        return !cancelToken.IsCancellationRequested;
                    }

                    SetTrayText(myMainForm, $"DisplayMagician: Starting {gameToRun.Name}...");
                    monitorCleanupActions.Add(gameToRun.EndProcessTreeMonitoring);
                    bool accepted = gameToRun.Start(out List<Process> gameProcesses, shortcutToUse.GameArguments,
                        shortcutToUse.ProcessPriority, startupSeconds, shortcutToUse.RunExeAsAdministrator);
                    monitoredProcessHandles.AddRange(gameProcesses);
                    if (!accepted)
                    {
                        logger.Warn($"ShortcutRepository/RunShortcut: Windows or the launcher rejected the request to start {gameToRun.Name}.");
                        if (!AskToContinue(
                            $"The launch request for '{gameToRun.Name}' failed. Start it manually if needed, then select Continue to wait for it.",
                            "Game Failed to Start"))
                            return RunShortcutResult.Cancelled;
                    }

                    ContinueGameDiscovery(startupSeconds);
                    Stopwatch startupWait = Stopwatch.StartNew();
                    TimeSpan nextUpdateCheck = TimeSpan.Zero;
                    bool waitedForLauncherUpdate = false;
                    bool waitedForGameUpdate = false;
                    while (!cancelToken.IsCancellationRequested)
                    {
                        if (alternative?.HasObservedExpectedProcess == true || (alternative == null && gameToRun.HasObservedProcessTreeRoot))
                            break;

                        if (!gameToRun.HasObservedProcessTreeRoot && startupWait.Elapsed >= nextUpdateCheck)
                        {
                            if (!waitedForLauncherUpdate && gameToRun.GameLibrary.IsUpdating)
                            {
                                waitedForLauncherUpdate = true;
                                if (!WaitForUpdate(gameToRun.GameLibrary.GameLibraryName, () => gameToRun.GameLibrary.IsUpdating, limitSeconds: 300))
                                    return RunShortcutResult.Cancelled;
                                startupWait.Restart();
                                ContinueGameDiscovery(startupSeconds);
                            }
                            else if (!waitedForGameUpdate && gameToRun.IsUpdating)
                            {
                                waitedForGameUpdate = true;
                                if (!WaitForUpdate(gameToRun.Name, () => gameToRun.IsUpdating, limitSeconds: 900))
                                    return RunShortcutResult.Cancelled;
                                startupWait.Restart();
                                ContinueGameDiscovery(startupSeconds);
                            }
                            nextUpdateCheck = startupWait.Elapsed + TimeSpan.FromSeconds(1);
                        }

                        if (startupWait.Elapsed.TotalSeconds >= startupSeconds)
                        {
                            if (gameToRun.HasObservedProcessTreeRoot || alternative?.HasObservedExpectedProcess == true)
                                break;

                            logger.Warn($"ShortcutRepository/RunShortcut: No verified process started for {gameToRun.Name} after {startupSeconds} seconds. Expected '{gameToRun.ProcessTrackingIdentity}' or the configured alternative '{alternativePath}'.");
                            if (!AskToContinue(
                                $"DisplayMagician could not verify that '{gameToRun.Name}' started. Start it manually if needed, then select Continue to keep waiting.",
                                "Game Launch Timeout"))
                                return RunShortcutResult.Cancelled;

                            ContinueGameDiscovery(startupSeconds);
                            startupWait.Restart();
                            nextUpdateCheck = TimeSpan.Zero;
                        }

                        cancelToken.WaitHandle.WaitOne(250);
                    }

                    if (cancelToken.IsCancellationRequested)
                        return RunShortcutResult.Cancelled;

                    bool monitorAlternative = alternative?.HasObservedExpectedProcess == true;
                    logger.Info($"ShortcutRepository/RunShortcut: Verified the process for {gameToRun.Name} using {(monitorAlternative ? alternativePath : gameToRun.ProcessTrackingIdentity)}.");
                    SetGameProcessTreePriority(gameToRun);
                    SetTrayText(myMainForm, $"DisplayMagician: Running {gameToRun.Name}...");

                    if (Program.AppProgramSettings.ShowStatusMessageInActionCenter)
                    {
                        ShowStatusToast(new ToastContentBuilder()
                            .AddText($"Running {gameToRun.Name}", hintMaxLines: 1)
                            .AddText($"Waiting for {(monitorAlternative ? Path.GetFileName(alternativePath) : gameToRun.Name)} to exit.")
                            .AddButton(new ToastButton().SetContent("Cancel").AddArgument("action", "stopWaiting").SetBackgroundActivation())
                            .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true));
                    }

                    while (monitorAlternative ? alternative.IsRunning : gameToRun.IsProcessTreeRunning)
                    {
                        if (cancelToken.WaitHandle.WaitOne(500))
                            break;
                    }

                    if (Program.AppProgramSettings.ShowStatusMessageInActionCenter && !Program.IsWindowsSessionEnding)
                    {
                        string status = cancelToken.IsCancellationRequested
                            ? $"Stopped waiting for {gameToRun.Name}"
                            : $"{gameToRun.Name} was closed";
                        ShowStatusToast(new ToastContentBuilder()
                            .AddText(status, hintMaxLines: 1)
                            .AddText("DisplayMagician is finishing the shortcut.")
                            .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true));
                    }
                }
                else
                {
                    logger.Error($"ShortcutRepository/RunShortcut: The game '{shortcutToUse.GameName}' (ID: {shortcutToUse.GameAppId}) was not available when runtime attempted to start it.");
                    if (!AskToContinue(
                        $"The game '{shortcutToUse.GameName}' is no longer available. Do you want to continue running the shortcut anyway?",
                        "Game Not Available"))
                    {
                        return RunShortcutResult.Cancelled;
                    }
                }

                ReleaseMonitoringResources();
            }

            // Only replace the notification if we're minimised
            if (Program.AppProgramSettings.MinimiseOnStart && Program.AppProgramSettings.ShowStatusMessageInActionCenter)
            {
                logger.Debug($"ShortcutRepository/RunShortcut: We're minimised, so we also need to update the Windows notification content");
                // Remind the user that DisplayMagician is running the in background
                // Construct the toast content
                tcBuilder = new ToastContentBuilder()
                    .AddText("DisplayMagician is minimised...", hintMaxLines: 1)
                    .AddText("DisplayMagician will wait in the background until you need it.")
                    .AddButton(new ToastButton()
                        .SetContent("Open")
                        .AddArgument("action", "open")
                        .SetBackgroundActivation())
                    .AddButton(new ToastButton()
                        .SetContent("Exit")
                        .AddArgument("action", "exit")
                        .SetBackgroundActivation())
                    .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                    .SetToastDuration(ToastDuration.Short);
                toastContent = tcBuilder.Content;
                // Make sure to use Windows.Data.Xml.Dom
                doc = new Windows.Data.Xml.Dom.XmlDocument();
                doc.LoadXml(toastContent.GetContent());

                // And create the toast notification
                toast = new ToastNotification(doc)
                {
                    SuppressPopup = true
                };

                // And then show it
                ToastNotificationManagerCompat.CreateToastNotifier().Show(toast);
            }


            bool restored = FinishShortcut(gameFinished: true);

            // And finally run the stop program we have
            if (!Program.IsWindowsSessionEnding && shortcutToUse.AfterPrograms.Count > 0)
            {
                // At the moment we only allow one stop program
                AfterProgram stopProg = shortcutToUse.AfterPrograms[0];
                try
                {
                    // Only start if not disabled
                    if (!stopProg.Disabled)
                    {
                        // Check if the application we want to start is actually still there
                        if (!String.IsNullOrWhiteSpace(stopProg.Executable) && File.Exists(stopProg.Executable))
                        {
                            // If required, check whether a process is started already
                            if (stopProg.DontStartIfAlreadyRunning)
                            {
                                logger.Info($"ShortcutRepository/RunShortcut: Checking if Stop Program {stopProg.Executable} is already running");
                                if (ProcessUtils.IsConfiguredProgramRunning(stopProg.Executable))
                                {
                                    logger.Info($"ShortcutRepository/RunShortcut: Process {stopProg.Executable} is already running, so we won't start a new one");
                                }
                                else
                                {
                                    logger.Info($"ShortcutRepository/RunShortcut: Starting Stop Program {stopProg.Executable} as no other processes running");
                                    if (!ProcessUtils.StartProcessAndForget(stopProg.Executable, stopProg.Arguments, ProcessPriority.Normal, 10, stopProg.RunAsAdministrator))
                                        logger.Warn($"ShortcutRepository/RunShortcut: No processes were created when starting After Program '{stopProg.Executable}'.");
                                }

                            }
                            else
                            {
                                logger.Info($"ShortcutRepository/RunShortcut: Starting Stop Program {stopProg.Executable}.");
                                if (!ProcessUtils.StartProcessAndForget(stopProg.Executable, stopProg.Arguments, ProcessPriority.Normal, 10, stopProg.RunAsAdministrator))
                                    logger.Warn($"ShortcutRepository/RunShortcut: No processes were created when starting After Program '{stopProg.Executable}'.");
                            }
                        }
                        else
                        {
                            logger.Trace($"ShortcutRepository/RunShortcut: Skipping starting Stop Program {stopProg.Executable} as it doesn't current exist! We can't start it if it's not there.");
                        }
                    }
                    else
                    {
                        logger.Trace($"ShortcutRepository/RunShortcut: Skipping starting Stop Program {stopProg.Executable} as it is disabled.");
                    }

                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"ShortcutRepository/RunShortcut: Exception while starting Stop Program {stopProg.Executable} {stopProg.Arguments}");
                }
            }

            // Reset the popup over the system tray icon to what's normal for it.
            // Set the notifyIcon text with the current profile
            SetTrayText(myMainForm, $"DisplayMagician ({ProfileRepository.CurrentProfile.Name})");

            // If we're running DisplayMagician from a Desktop Shortcut
            // We need to remove that Desktopicon to tidy up in that case.
            /*if (temporaryMainForm)
            {
                myMainForm.Dispose();
            }*/

            return restored ? RunShortcutResult.Successful : RunShortcutResult.Error;
        }

        private sealed class ShortcutCleanup(Action cleanup) : IDisposable
        {
            public void Dispose() => cleanup();
        }

        private static void ShowStatusToast(ToastContentBuilder builder)
        {
            var toastContent = builder.Content;
            var doc = new Windows.Data.Xml.Dom.XmlDocument();
            doc.LoadXml(toastContent.GetContent());
            var toast = new ToastNotification(doc);
            toast.SuppressPopup = false;
            ToastNotificationManagerCompat.History.Clear();
            ToastNotificationManagerCompat.CreateToastNotifier().Show(toast);
        }

        private static void SetTrayText(MainForm form, string text)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated)
                return;
            try
            {
                if (form.InvokeRequired)
                    form.BeginInvoke(() => form.UpdateNotifyIconText(text));
                else
                    form.UpdateNotifyIconText(text);
            }
            catch (InvalidOperationException ex)
            {
                logger.Trace(ex, "ShortcutRepository/SetTrayText: The main window was closed.");
            }
        }

        #endregion

    }

    [global::System.Serializable]
    public class ShortcutRepositoryException : Exception
    {
        public ShortcutRepositoryException() { }
        public ShortcutRepositoryException(string message) : base(message) { }
        public ShortcutRepositoryException(string message, Exception inner) : base(message, inner) { }
    }

}
