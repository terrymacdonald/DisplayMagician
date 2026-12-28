using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.IO;
using System.Security;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using System.Web;
using System.Diagnostics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using DisplayMagician.Processes;

namespace DisplayMagician.GameLibraries
{
    public sealed class EpicLibrary : GameLibrary
    {
        #region Class Variables
        // Static members are 'eagerly initialized', that is, 
        // immediately when class is loaded for the first time.
        // .NET guarantees thread safety for static initialization
        private static readonly EpicLibrary _instance = new EpicLibrary();


        // Common items to the class
        private List<Game> _allEpicGames = new List<Game>();
        private string EpicAppIdRegex = @"^[0-9A-F]{1,10}$";
        private string _epicExe;
        private string _epicPath;
        private string _epicLocalContent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic");
        private string _epicProgramFiles = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Epic Games");
        private bool _isEpicInstalled = false;
        private List<string> _epicProcessList = new List<string>(){ "EpicGamesLauncher" };

        internal string registryEpicOnlineServicesKey = @"SOFTWARE\Epic Games\EOS";
        //internal string registryEpicLauncherKey = @"SOFTWARE\WOW6432Node\Epic";
        private readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();


        // Other constants that are useful
        #endregion

        #region Class Constructors
        static EpicLibrary() { }

        private EpicLibrary()
        {
            RefreshInstallation();
        }
        #endregion

        #region Installation Discovery
        public override void RefreshInstallation()
        {
            _isEpicInstalled = false;
            _epicExe = null;
            _epicPath = null;
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string[] candidates =
            {
                ReadEpicRegistryValue(Registry.ClassesRoot, @"com.epicgames.launcher\shell\open\command", null),
                ReadEpicRegistryValue(Registry.CurrentUser, registryEpicOnlineServicesKey, "ModSdkCommand"),
                Path.Combine(_epicProgramFiles, "Launcher", "Portal", "Binaries", "Win64", "EpicGamesLauncher.exe"),
                Path.Combine(localAppData, "Epic Games", "Launcher", "EpicGamesLauncher.exe")
            };

            foreach (string candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate))
                    continue;

                try
                {
                    string command = Environment.ExpandEnvironmentVariables(candidate.Trim());
                    string executable = File.Exists(command) ? command : NativeMethods.CommandLineToArgvW(command)[0];
                    if (!File.Exists(executable))
                    {
                        logger.Debug($"EpicLibrary/RefreshInstallation: Launcher candidate does not exist: {executable}");
                        continue;
                    }

                    _epicExe = executable;
                    _epicPath = Path.GetDirectoryName(executable);
                    _isEpicInstalled = true;
                    logger.Info($"EpicLibrary/RefreshInstallation: Found Epic launcher {_epicExe} using candidate {candidate}");
                    return;
                }
                catch (Exception ex) when (ex is ArgumentException || ex is IOException ||
                    ex is UnauthorizedAccessException || ex is SecurityException || ex is System.ComponentModel.Win32Exception)
                {
                    logger.Warn(ex, $"EpicLibrary/RefreshInstallation: Could not inspect launcher candidate {candidate}");
                }
            }

            logger.Info("EpicLibrary/RefreshInstallation: Epic launcher was not found in registered or default locations.");
        }
        #endregion

        #region Class Properties
        public override List<Game> AllInstalledGames
        {
            get
            {
                // Disabled as we now do it manually when DM starts
                // Load the Epic Games from Epic Client if needed
                /*if (_allEpicGames.Count == 0)
                    LoadInstalledGames();*/
                return _allEpicGames;
            }
        }


        public override int InstalledGameCount
        {
            get
            {
                return _allEpicGames.Count;
            }
        }

        public override string GameLibraryName 
        { 
            get 
            {
                return "Epic";
            } 
        }

        public override SupportedGameLibraryType GameLibraryType
        {
            get
            {
                return SupportedGameLibraryType.Epic;
            }
        }

        public override string GameLibraryExe
        {
            get
            {
                return _epicExe;
            }
        }

        public override string GameLibraryPath
        {
            get
            {
                return _epicPath;
            }
        }

        public override bool IsGameLibraryInstalled
        {
            get
            {
                return _isEpicInstalled;
            }

        }

        public override bool IsRunning
        {
            get
            {
                List<Process> epicLibraryProcesses = new List<Process>();

                try
                {
                    foreach (string epicLibraryProcessName in _epicProcessList)
                    {
                        // Look for the processes with the ProcessName we sorted out earlier
                        epicLibraryProcesses.AddRange(Process.GetProcessesByName(epicLibraryProcessName));
                    }

                    // If we have found one or more processes then we should be good to go
                    // so let's break, and get to the next step....
                    if (epicLibraryProcesses.Count > 0)
                        return true;
                    else
                        return false;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"EpicLibrary/IsRunning: Exception while trying to get the Epic Library processes with names: {_epicProcessList.ToString()}");
                    return false;
                }
            }

        }

        public override bool IsUpdating
        {
            get
            {
                // Not implemeted at present
                // so we just return a false
                // TODO Implement Epic specific detection for updating the game client
                return false;
            }

        }

        public override List<string> GameLibraryProcesses
        {
            get
            {
                return _epicProcessList;
            }
        }


        #endregion

        #region Class Methods
        private string ReadEpicRegistryValue(RegistryKey root, string path, string name)
        {
            try
            {
                using RegistryKey key = root.OpenSubKey(path);
                // Missing registry entries are expected across launcher generations.
                return key?.GetValue(name) as string;
            }
            catch (Exception ex) when (ex is SecurityException || ex is IOException || ex is UnauthorizedAccessException)
            {
                logger.Warn(ex, $"EpicLibrary/ReadEpicRegistryValue: Could not read {root.Name}\\{path}, value {name ?? "(default)"}");
                return null;
            }
        }

        private bool LoadInstallationJournal(string path)
        {
            Dictionary<string, EpicInstallation> installations = new Dictionary<string, EpicInstallation>(StringComparer.Ordinal);
            bool headerRead = false;
            int lineNumber = 0;
            foreach (string line in File.ReadLines(path))
            {
                lineNumber++;
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                try
                {
                    JObject record = JObject.Parse(line);
                    if (!headerRead)
                    {
                        if (record["version"]?.Type != JTokenType.Integer || record.Value<int>("version") != 1)
                            throw new JsonSerializationException("Unsupported or missing installation journal version.");
                        headerRead = true;
                        continue;
                    }

                    EpicInstallation installation = record.ToObject<EpicInstallation>();
                    if (string.IsNullOrWhiteSpace(installation?.InstallationId))
                        throw new JsonSerializationException("Installation record has no installationId.");
                    // The journal includes updates and deletion markers; only the last record is authoritative.
                    installations[installation.InstallationId] = installation;
                }
                catch (JsonException ex)
                {
                    logger.Error(ex, $"EpicLibrary/LoadInstallationJournal: Invalid journal {path} at line {lineNumber}; retaining the previous game list.");
                    return false;
                }
            }

            if (!headerRead)
            {
                logger.Error($"EpicLibrary/LoadInstallationJournal: Journal {path} has no version header; retaining the previous game list.");
                return false;
            }

            List<Game> games = new List<Game>();
            foreach (EpicInstallation installation in installations.Values)
            {
                if (installation.Deleted || installation.Complete != true ||
                    !string.IsNullOrWhiteSpace(installation.ParentInstallationId))
                {
                    logger.Debug($"EpicLibrary/LoadInstallationJournal: Skipping {installation.InstallationId}: deleted={installation.Deleted}, complete={installation.Complete}, parent={installation.ParentInstallationId}");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(installation.Directory) || !Path.IsPathFullyQualified(installation.Directory) ||
                    string.IsNullOrWhiteSpace(installation.LaunchExecutable) ||
                    string.IsNullOrWhiteSpace(installation.Namespace) || string.IsNullOrWhiteSpace(installation.ItemId) ||
                    string.IsNullOrWhiteSpace(installation.ArtifactId))
                {
                    logger.Warn($"EpicLibrary/LoadInstallationJournal: Skipping {installation.InstallationId} in {path}: missing or invalid game paths or catalog identifiers.");
                    continue;
                }

                if ((!string.IsNullOrWhiteSpace(installation.Platform) &&
                    !installation.Platform.Equals("Windows", StringComparison.OrdinalIgnoreCase)) ||
                    installation.ArtifactId.StartsWith("UE_", StringComparison.Ordinal))
                    continue;

                string executable = Path.Combine(installation.Directory, installation.LaunchExecutable);
                if (!File.Exists(executable))
                {
                    logger.Warn($"EpicLibrary/LoadInstallationJournal: Skipping {installation.InstallationId}: executable not found at {executable}");
                    continue;
                }

                string name = null;
                try
                {
                    name = FileVersionInfo.GetVersionInfo(executable).ProductName?.Trim();
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                    ex is System.ComponentModel.Win32Exception)
                {
                    logger.Warn(ex, $"EpicLibrary/LoadInstallationJournal: Could not read product name from {executable}; using its file name.");
                }
                if (string.IsNullOrWhiteSpace(name))
                    name = Path.GetFileNameWithoutExtension(executable);
                if (string.IsNullOrWhiteSpace(name))
                    name = Path.GetFileName(Path.TrimEndingDirectorySeparator(installation.Directory));

                string id = $"{Uri.EscapeDataString(installation.Namespace)}%3A{Uri.EscapeDataString(installation.ItemId)}%3A{Uri.EscapeDataString(installation.ArtifactId)}";
                EpicGame game = new EpicGame(id, name, executable, FindGameIcon(executable, installation.Directory));
                game.Directory = installation.Directory;
                game.Executable = installation.LaunchExecutable;
                games.Add(game);
            }

            _allEpicGames.Clear();
            _allEpicGames.AddRange(games);
            logger.Info($"EpicLibrary/LoadInstallationJournal: Found {games.Count} installed Epic games in {path}");
            return true;
        }

        private sealed class EpicInstallation
        {
            [JsonProperty("installationId")]
            public string InstallationId { get; set; }
            [JsonProperty("complete")]
            public bool? Complete { get; set; }
            [JsonProperty("deleted")]
            public bool Deleted { get; set; }
            [JsonProperty("parentInstallationId")]
            public string ParentInstallationId { get; set; }
            [JsonProperty("dir")]
            public string Directory { get; set; }
            [JsonProperty("launchExecutable")]
            public string LaunchExecutable { get; set; }
            [JsonProperty("namespace")]
            public string Namespace { get; set; }
            [JsonProperty("itemId")]
            public string ItemId { get; set; }
            [JsonProperty("artifactId")]
            public string ArtifactId { get; set; }
            [JsonProperty("platform")]
            public string Platform { get; set; }
        }

        public static EpicLibrary GetLibrary()
        {
            return _instance;
        }


        public override bool AddGame(Game epicGame)
        {
            if (!(epicGame is EpicGame))
                return false;

            // Doublecheck if it already exists
            // Because then we just update the one that already exists
            if (ContainsGame(epicGame))
            {
                logger.Debug($"EpicLibrary/AddEpicGame: Updating Epic game {epicGame.Name} in our Epic library");
                // We update the existing Shortcut with the data over
                EpicGame epicGameToUpdate = (EpicGame)GetGameById(epicGame.Id);
                ((EpicGame)epicGame).CopyTo(epicGameToUpdate);
            }
            else
            {
                logger.Debug($"EpicLibrary/AddEpicGame: Adding Epic game {epicGame.Name} to our Epic library");
                // Add the EpicGame to the list of EpicGames
                _allEpicGames.Add(epicGame);
            }

            //Doublecheck it's been added
            if (ContainsGame(epicGame))
            {
                return true;
            }
            else
                return false;

        }

        public override bool RemoveGame(Game epicGame)
        {
            if (!(epicGame is EpicGame))
                return false;

            logger.Debug($"EpicLibrary/RemoveEpicGame: Removing Epic game {epicGame.Name} from our Epic library");

            // Remove the EpicGame from the list.
            int numRemoved = _allEpicGames.RemoveAll(item => item.Id.Equals(epicGame.Id));

            if (numRemoved == 1)
            {
                logger.Debug($"EpicLibrary/RemoveEpicGame: Removed Epic game with name {epicGame.Name}");
                return true;
            }
            else if (numRemoved == 0)
            {
                logger.Debug($"EpicLibrary/RemoveEpicGame: Didn't remove Epic game with ID {epicGame.Name} from the Epic Library");
                return false;
            }                
            else
                throw new EpicLibraryException();
        }

        public override bool RemoveGameById(string epicGameId)
        {
            if (epicGameId.Equals(0))
                return false;

            logger.Debug($"EpicLibrary/RemoveEpicGame2: Removing Epic game with ID {epicGameId} from the Epic library");

            // Remove the EpicGame from the list.
            int numRemoved = _allEpicGames.RemoveAll(item => item.Id.Equals(epicGameId));

            if (numRemoved == 1)
            {
                logger.Debug($"EpicLibrary/RemoveEpicGame2: Removed Epic game with ID {epicGameId}");
                return true;
            }
            else if (numRemoved == 0)
            {
                logger.Debug($"EpicLibrary/RemoveEpicGame2: Didn't remove Epic game with ID {epicGameId} from the Epic Library");
                return false;
            }
            else
                throw new EpicLibraryException();
        }

        public override bool RemoveGame(string epicGameNameOrId)
        {
            if (String.IsNullOrWhiteSpace(epicGameNameOrId))
                return false;

            logger.Debug($"EpicLibrary/RemoveEpicGame3: Removing Epic game with Name or ID {epicGameNameOrId} from the Epic library");

            int numRemoved;
            Match match = Regex.Match(epicGameNameOrId, EpicAppIdRegex, RegexOptions.IgnoreCase);
            if (match.Success || ContainsGameById(epicGameNameOrId))
                numRemoved = _allEpicGames.RemoveAll(item => epicGameNameOrId.Equals(item.Id));
            else
                numRemoved = _allEpicGames.RemoveAll(item => epicGameNameOrId.Equals(item.Name));

            if (numRemoved == 1)
            {
                logger.Debug($"EpicLibrary/RemoveEpicGame3: Removed Epic game with Name or UUID {epicGameNameOrId} ");
                return true;
            }
            else if (numRemoved == 0)
            {
                logger.Debug($"EpicLibrary/RemoveEpicGame3: Didn't remove Epic game with Name or UUID {epicGameNameOrId} from the Epic Library");
                return false;
            }
            else
                throw new EpicLibraryException();

        }

        public override bool ContainsGame(Game epicGame)
        {
            if (!(epicGame is EpicGame))
                return false;

            foreach (EpicGame testEpicGame in _allEpicGames)
            {
                if (testEpicGame.Id.Equals(epicGame.Id))
                    return true;
            }

            return false;
        }

        public override bool ContainsGameById(string epicGameId)
        {
            foreach (EpicGame testEpicGame in _allEpicGames)
            {
                if (epicGameId == testEpicGame.Id)
                    return true;
            }


            return false;

        }

        public override bool ContainsGame(string epicGameNameOrId)
        {
            if (String.IsNullOrWhiteSpace(epicGameNameOrId))
                return false;


            Match match = Regex.Match(epicGameNameOrId, EpicAppIdRegex, RegexOptions.IgnoreCase);
            if (match.Success || ContainsGameById(epicGameNameOrId))
            {
                foreach (EpicGame testEpicGame in _allEpicGames)
                {
                    if (epicGameNameOrId.Equals(testEpicGame.Id))
                        return true;
                }

            }
            else
            {
                foreach (EpicGame testEpicGame in _allEpicGames)
                {
                    if (epicGameNameOrId.Equals(testEpicGame.Name))
                        return true;
                }

            }

            return false;

        }


        public override Game GetGame(string epicGameNameOrId)
        {
            if (String.IsNullOrWhiteSpace(epicGameNameOrId))
                return null;

            Match match = Regex.Match(epicGameNameOrId, EpicAppIdRegex, RegexOptions.IgnoreCase);
            if (match.Success || ContainsGameById(epicGameNameOrId))
            {
                foreach (EpicGame testEpicGame in _allEpicGames)
                {
                    if (epicGameNameOrId.Equals(testEpicGame.Id))
                        return testEpicGame;
                }

            }
            else
            {
                foreach (EpicGame testEpicGame in _allEpicGames)
                {
                    if (epicGameNameOrId.Equals(testEpicGame.Name))
                        return testEpicGame;
                }

            }

            return null;

        }

        public override Game GetGameById(string epicGameId)
        {
            foreach (EpicGame testEpicGame in _allEpicGames)
            {
                if (epicGameId == testEpicGame.Id)
                    return testEpicGame;
            }

            return null;

        }

        private Dictionary<string, string> ParseEpicManifest(string path)
        {
            string encodedContents = File.ReadAllText(path);
            Dictionary<string, string> parameters = Regex.Matches(encodedContents, "([^?=&]+)(=([^&]*))?").Cast<Match>().ToDictionary(x => x.Groups[1].Value, x => x.Groups[3].Value);
            return parameters;
        }


        public override bool LoadInstalledGames()
        {
            try
            {
                if (!_isEpicInstalled)
                {
                    logger.Info($"EpicLibrary/LoadInstalledGames: Epic library is not installed");
                    return false;
                }

                string appDataPath = ReadEpicRegistryValue(Registry.CurrentUser, @"Software\Epic Games\EpicGamesLauncher", "AppDataPath");
                string[] journalDirectories =
                {
                    appDataPath,
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "com.epicgames.eglv2")
                };
                foreach (string directory in journalDirectories)
                {
                    if (string.IsNullOrWhiteSpace(directory))
                        continue;
                    string journal = Path.Combine(Environment.ExpandEnvironmentVariables(directory), "installations.jsonl");
                    try
                    {
                        File.GetAttributes(journal);
                    }
                    catch (FileNotFoundException)
                    {
                        // New-format metadata is absent for legacy launchers.
                        continue;
                    }
                    catch (DirectoryNotFoundException)
                    {
                        // New-format metadata is absent for legacy launchers.
                        continue;
                    }
                    logger.Info($"EpicLibrary/LoadInstalledGames: Reading new launcher installation journal {journal}");
                    bool loaded = LoadInstallationJournal(journal);
                    if (loaded)
                        AddCachedArtwork(directory);
                    return loaded;
                }

                bool legacyLoaded = LoadLegacyInstalledGames();
                if (legacyLoaded)
                    foreach (string directory in journalDirectories.Where(value => !String.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase))
                        AddCachedArtwork(Environment.ExpandEnvironmentVariables(directory));
                return legacyLoaded;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is SecurityException || ex is ArgumentException || ex is JsonException)
            {
                logger.Error(ex, "EpicLibrary/LoadInstalledGames: Could not read Epic installation metadata; retaining the previous game list.");
                return false;
            }
        }

        private void AddCachedArtwork(string directory)
        {
            string catalog = Path.Combine(directory, "cache", "prod", "catalog-cache.json");
            if (!File.Exists(catalog))
                return;
            try
            {
                JObject entries = JObject.Parse(File.ReadAllText(catalog))["items"] as JObject;
                if (entries == null)
                {
                    logger.Warn($"EpicLibrary/AddCachedArtwork: Catalog {catalog} has no items object.");
                    return;
                }
                foreach (Game game in _allEpicGames)
                {
                    string[] identity = Uri.UnescapeDataString(game.Id ?? "").Split(':');
                    if (identity.Length != 3 || entries[identity[1]]?["item"] is not JObject item ||
                        !String.Equals(item["namespace"]?.ToString(), identity[0], StringComparison.OrdinalIgnoreCase) ||
                        !String.Equals(item["id"]?.ToString(), identity[1], StringComparison.OrdinalIgnoreCase) ||
                        item["keyImages"] is not JArray images)
                        continue;
                    foreach (JToken image in images)
                    {
                        if (image is not JObject imageObject)
                            continue;
                        string name = imageObject["md5"]?.ToString();
                        if (!Regex.IsMatch(name ?? "", @"\A[0-9a-fA-F]{32}\z"))
                            continue;
                        foreach (string extension in new[] { ".jpg", ".png", ".jpeg" })
                        {
                            string candidate = Path.Combine(directory, "images", name + extension);
                            if (File.Exists(candidate))
                                game.ArtworkPaths.Add(candidate);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException ||
                ex is JsonException || ex is ArgumentException || ex is NotSupportedException)
            {
                logger.Warn(ex, $"EpicLibrary/AddCachedArtwork: Could not read local artwork metadata in {catalog}.");
            }
        }

        private bool LoadLegacyInstalledGames()
        {
            try
            {
                var localInstalledGameListFile = Path.Combine(_epicLocalContent, "UnrealEngineLauncher", "LauncherInstalled.dat");
                logger.Trace($"EpicLibrary/LoadInstalledGames: Looking for locally installed games file {localInstalledGameListFile}");
                if (!File.Exists(localInstalledGameListFile))
                {
                    logger.Error($"EpicLibrary/LoadInstalledGames: Couldn't find locally installed games file {localInstalledGameListFile}. There seems to be a problem with your Epic installation.");
                    return false;
                }

                logger.Trace($"EpicLibrary/LoadInstalledGames: Locally installed games file {localInstalledGameListFile} exists!");
                LauncherInstalled epicLauncherInstalledDat;
                try
                {
                    epicLauncherInstalledDat = JsonConvert.DeserializeObject<LauncherInstalled>(File.ReadAllText(localInstalledGameListFile));
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"EpicLibrary/LoadInstalledGames: Exception trying to convert the {localInstalledGameListFile} to a JSON object to read the installed games. There seems to be a problem with your Epic installation.");
                    return false;
                }

                if (epicLauncherInstalledDat?.InstallationList == null)
                {
                    logger.Warn($"EpicLibrary/LoadInstalledGames: {localInstalledGameListFile} did not contain an installation list.");
                    return false;
                }

                List<InstalledManifiest> allManifests = new List<InstalledManifiest>();
                var installListPath = Path.Combine(_epicLocalContent, "EpicGamesLauncher", "Data", "Manifests");
                if (!Directory.Exists(installListPath))
                {
                    logger.Error($"EpicLibrary/LoadInstalledGames: Couldn't find the manifests for any locally installed games {installListPath}. There seems to be a problem with your Epic installation.");
                    return false;
                }

                foreach (string localInstalledGameManifestFile in Directory.GetFiles(installListPath, "*.item"))
                {
                    InstalledManifiest epicManifest;
                    try
                    {
                        epicManifest = JsonConvert.DeserializeObject<InstalledManifiest>(File.ReadAllText(localInstalledGameManifestFile));
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, $"EpicLibrary/LoadInstalledGames: Exception trying to convert manifest to a JSON object. Skipping file: {localInstalledGameManifestFile}");
                        continue;
                    }

                    if (epicManifest != null)
                    {
                        allManifests.Add(epicManifest);
                    }
                }

                if (allManifests.Count == 0)
                {
                    logger.Warn($"EpicLibrary/LoadInstalledGames: No Epic games installed in the Epic library");
                    return false;
                }

                List<Game> games = new List<Game>();

                foreach (LauncherInstalled.InstalledApp installedApp in epicLauncherInstalledDat.InstallationList)
                {
                    if (string.IsNullOrWhiteSpace(installedApp?.AppName))
                    {
                        logger.Warn($"EpicLibrary/LoadInstalledGames: Ignoring an installation with no app name in {localInstalledGameListFile}.");
                        continue;
                    }

                    if (installedApp.AppName.StartsWith("UE_", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    InstalledManifiest installedAppManifest = allManifests.FirstOrDefault(a => a.AppName == installedApp.AppName);

                    if (installedAppManifest == null)
                        continue;

                    // DLC Filtering
                    if (installedAppManifest.AppName != installedAppManifest.MainGameAppName)
                    {
                        continue;
                    }

                    // UE plugins Filtering
                    if (installedAppManifest.AppCategories?.Any(a => a == "plugins" || a == "plugins/engine") == true)
                    {
                        continue;
                    }

                    string gameDirectory = string.IsNullOrWhiteSpace(installedAppManifest.InstallLocation)
                        ? installedApp.InstallLocation : installedAppManifest.InstallLocation;
                    if (string.IsNullOrWhiteSpace(gameDirectory) || string.IsNullOrWhiteSpace(installedAppManifest.LaunchExecutable))
                    {
                        logger.Warn($"EpicLibrary/LoadInstalledGames: Ignoring {installedApp.AppName} because its install directory or executable is missing.");
                        continue;
                    }

                    // Extract the info into an EpicGame object
                    EpicGame epicGame = new EpicGame();
                    epicGame.Name = installedAppManifest.DisplayName ?? Path.GetFileName(Path.TrimEndingDirectorySeparator(gameDirectory));
                    epicGame.Directory = gameDirectory;
                    epicGame.Executable = installedAppManifest.LaunchExecutable;
                    epicGame.ExePath = Path.Combine(epicGame.Directory, installedAppManifest.LaunchExecutable);
                    epicGame.IconPath = FindGameIcon(epicGame.ExePath, gameDirectory);
                    epicGame.ProcessName = Path.GetFileNameWithoutExtension(epicGame.ExePath);

                    // =========================================================================
                    // NEW FORMAT FIX: Assemble the URL-encoded composite ID format
                    // Structure: SandboxID%3ACatalogID%3AArtifactID
                    // =========================================================================
                    string sandboxId = installedAppManifest.CatalogNamespace;
                    string catalogItemId = installedAppManifest.CatalogItemId;
                    string artifactId = installedAppManifest?.MainGameAppName ?? installedApp.AppName;

                    if (!string.IsNullOrWhiteSpace(sandboxId) && !string.IsNullOrWhiteSpace(catalogItemId))
                    {
                        epicGame.Id = $"{sandboxId}%3A{catalogItemId}%3A{artifactId}";
                    }
                    else
                    {
                        // Fallback context in case an old/incomplete manifest file misses catalog properties
                        epicGame.Id = artifactId;
                    }
                    // =========================================================================

                    // Add the Epic Game to the list of tracked Epic Games
                    games.Add(epicGame);
                }

                _allEpicGames.Clear();
                _allEpicGames.AddRange(games);
                logger.Info($"EpicLibrary/LoadInstalledGames: Found {_allEpicGames.Count} installed Epic games");
            }
            catch (Exception ex)
            {
                logger.Error(ex, "EpicLibrary/LoadInstalledGames: Unexpected core exception occurred while loading installed games.");
                return false;
            }

            return true;
        }

        /*public override Process StartGame(Game game, string gameArguments = "", ProcessPriorityClass processPriority = ProcessPriorityClass.Normal)
        {
            string address = $@"com.epicgames.launcher://apps/{game.Id}?action=launch&silent=true";
            if (String.IsNullOrWhiteSpace(gameArguments))
            {
                address += "/" + gameArguments;
            }
            Process gameProcess = Process.Start(address);
            gameProcess.PriorityClass = processPriority;
            return gameProcess;
        }*/

        public override List<Process> StartGame(Game game, string gameArguments = "", ProcessPriority processPriority = ProcessPriority.Normal)
        {
            List<Process> startedProcesses = new List<Process>();
            if (game.Start(out startedProcesses, gameArguments, processPriority))
            {
                logger.Trace($"EpicLibrary/StartGame: Successfully started Epic game {game.Name}");
            }
            else
            {
                logger.Trace($"EpicLibrary/StartGame: Failed to start Epic game {game.Name}");
            }
            return startedProcesses;
        }

        public override bool StopGame(Game game)
        {
            if (game.Stop())
            {
                logger.Trace($"EpicLibrary/StopGame: Successfully stopped Epic game {game.Name}");
                return true;
            }
            else
            {
                logger.Trace($"EpicLibrary/StopGame: Failed to stop Epic game {game.Name}");
                return false;
            }
        }
        #endregion

    }

    public class LauncherInstalled
    {
        public class InstalledApp
        {
            public string InstallLocation;
            public string AppName;
            public long AppID;
            public string AppVersion;
        }

        public List<InstalledApp> InstallationList;
    }

    public class InstalledManifiest
    {
        public int FormatVersion;
        public bool bIsCompleteInstalln;
        public string LaunchCommand;
        public string LaunchExecutable;
        public string ManifestLocation;
        public bool bIsApplication;
        public bool bIsExecutable;
        public bool bIsManaged;
        public bool bNeedsValidation;
        public bool bRequiresAuth;
        public bool bAllowMultipleInstances;
        public bool bCanRunOffline;
        public string AppName;
        public string CatalogNamespace;
        public string CatalogItemId;
        public List<string> AppCategories;
        public string DisplayName;
        public string FullAppName;
        public string InstallationGuid;
        public string InstallLocation;
        public string InstallSessionId;
        public string StagingLocation;
        public string TechnicalType;
        public string VaultThumbnailUrl;
        public string VaultTitleText;
        public string InstallSize;
        public string MainWindowProcessName;
        public List<string> ProcessNames;
        public string MainGameAppName;
        public string MainGameCatalogueItemId;
        public string MandatoryAppFolderName;
    }

    [global::System.Serializable]
    public class EpicLibraryException : GameLibraryException
    {
        public EpicLibraryException() { }
        public EpicLibraryException(string message) : base(message) { }
        public EpicLibraryException(string message, Exception inner) : base(message, inner) { }
    }

}
