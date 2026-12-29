using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using ValveKeyValue;
using DisplayMagician.GameLibraries.SteamAppInfoParser;
using Microsoft.Win32;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Security;
using System.Diagnostics;
using DisplayMagician.Processes;
using YamlDotNet.Serialization;
using Windows.Devices.Perception;
using Windows.Devices.Printers;

namespace DisplayMagician.GameLibraries
{
    public sealed class SteamLibrary : GameLibrary
    {

        private struct SteamAppInfo
        {
            public string GameID;
            public string GameName;
            public string AppType;
            public List<string> GameExes;
            public string GameInstallDir;
            public string GameIconPath;
            public string CachedIconPath;
        }

        #region Class Variables
        // Static members are 'eagerly initialized', that is, 
        // immediately when class is loaded for the first time.
        // .NET guarantees thread safety for static initialization
        private static SteamLibrary _instance = new SteamLibrary();

        // Common items to the class
        private List<Game> _allSteamGames = new List<Game>();
        private string _steamExe;
        private string _steamPath;
        private string _steamConfigVdfFile;
        private List<string> _steamProcessList = new List<string>() { "steam"};
        private string _registrySteamKey = @"SOFTWARE\WOW6432Node\Valve\Steam"; // under LocalMachine
        private string _registryAppsKey = $@"SOFTWARE\Valve\Steam\Apps"; // under CurrentUser
        private string _registryUsersKey = $@"SOFTWARE\Valve\Steam\Users"; // under CurrentUser
        private bool _isSteamInstalled = false;
        private readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        // Other constants that are useful
        #endregion

        #region Class Constructors
        static SteamLibrary() { }

        private SteamLibrary()
        {
            RefreshInstallation();
        }
        #endregion

        #region Installation Discovery
        public override void RefreshInstallation()
        {
            _isSteamInstalled = false;
            _steamExe = null;
            _steamPath = null;
            _steamConfigVdfFile = null;
            try
            {
                logger.Trace($"SteamLibrary/RefreshInstallation: Steam launcher registry key = HKLM\\{_registrySteamKey}");
                // Find the SteamExe location, and the SteamPath for later
                using (var steamInstallKey = Registry.LocalMachine.OpenSubKey(_registrySteamKey, RegistryKeyPermissionCheck.ReadSubTree))
                {
                    if (steamInstallKey == null)
                    {
                        logger.Info($"SteamLibrary/RefreshInstallation: Steam library is not installed!");
                        return;
                    }
                    _steamPath = steamInstallKey.GetValue("InstallPath", "C:\\Program Files (x86)\\Steam").ToString();
                    _steamExe = $"{_steamPath}\\steam.exe";
                }                   
                if (File.Exists(_steamExe))
                {
                    logger.Info($"SteamLibrary/RefreshInstallation: Steam library is installed in {_steamPath}. Found {_steamExe}");
                       _isSteamInstalled = true;
                    }
                else
                {
                    logger.Info($"SteamLibrary/RefreshInstallation: Steam library is not installed!");
                }
            }
            catch (SecurityException ex)
            {
                logger.Warn(ex, "SteamLibrary/RefreshInstallation: The user does not have the permissions required to read the Steam registry key.");
            }
            catch (ObjectDisposedException ex)
            {
                logger.Warn(ex, "SteamLibrary/RefreshInstallation: The Microsoft.Win32.RegistryKey is closed when trying to access the Steam registry key (closed keys cannot be accessed).");
            }
            catch (IOException ex)
            {
                logger.Warn(ex, "SteamLibrary/RefreshInstallation: The Steam registry key has been marked for deletion so we cannot access the value during the SteamLibrary check.");
            }
            catch (UnauthorizedAccessException ex)
            {
                logger.Warn(ex, "SteamLibrary/RefreshInstallation: The user does not have the necessary registry rights to check whether Steam is installed.");
            }
        }
        #endregion

        #region Class Properties
        public override List<Game> AllInstalledGames
        {
            get
            {
                // Disabled as we now do it manually when DM starts
                // Load the Steam Games from Steam Client if needed
                /*if (_allSteamGames.Count == 0)
                    LoadInstalledGames();*/
                return _allSteamGames;
            }
        }


        public override int InstalledGameCount
        {
            get
            {
                return _allSteamGames.Count;
            }
        }

        public string SteamRegistryKey
        {
            get
            {
                return _registrySteamKey;
            }
        }

        public string SteamAppsRegistryKey
        {
            get
            {
                return _registryAppsKey;
            }
        }

        public override string GameLibraryName
        {
            get
            {
                return "Steam";
            }
        }

        public override SupportedGameLibraryType GameLibraryType
        {
            get
            {
                return SupportedGameLibraryType.Steam;
            }
        }

        public override string GameLibraryExe
        {
            get
            {
                return _steamExe;
            }
        }

        public override string GameLibraryPath
        {
            get
            {
                return _steamPath;
            }
        }

        public override bool IsGameLibraryInstalled
        {
            get
            {
                return _isSteamInstalled;
            }

        }

        public override bool IsRunning
        {
            get
            {
                List<Process> steamLibraryProcesses = new List<Process>();

                try
                {
                    foreach (string steamLibraryProcessName in _steamProcessList)
                    {
                        // Look for the processes with the ProcessName we sorted out earlier
                        steamLibraryProcesses.AddRange(Process.GetProcessesByName(steamLibraryProcessName));
                    }

                    // If we have found one or more processes then we should be good to go
                    // so let's break, and get to the next step....
                    if (steamLibraryProcesses.Count > 0)
                        return true;
                    else
                        return false;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"SteamLibrary/IsRunning: Exception while trying to get the steam library processes matching process names: {string.Join(", ", _steamProcessList)}.");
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
                // TODO Implement Origin specific detection for updating the game client
                return false;
            }

        }

        public override List<string> GameLibraryProcesses
        {
            get
            {
                return _steamProcessList;
            }
        }


        #endregion

        #region Class Methods
        public static SteamLibrary GetLibrary()
        {
            return _instance;
        }

        public override bool AddGame(Game steamGame)
        {
            if (steamGame is not SteamGame gameToAdd)
                return false;

            // Doublecheck if it already exists
            // Because then we just update the one that already exists
            if (ContainsGame(steamGame))
            {
                logger.Debug($"SteamLibrary/AddSteamGame: Updating Steam game {steamGame.Name} in our Steam library");
                // We update the existing Shortcut with the data over
                SteamGame steamGameToUpdate = (SteamGame)GetGameById(gameToAdd.Id);
                return gameToAdd.CopyTo(steamGameToUpdate);
            }
            else
            {
                logger.Debug($"SteamLibrary/AddSteamGame: Adding Steam game {steamGame.Name} to our Steam library");
                // Add the steamGame to the list of steamGames
                _allSteamGames.Add(steamGame);
            }

            //Doublecheck it's been added
            if (ContainsGame(steamGame))
            {
                return true;
            }
            else
                return false;

        }

        public override bool RemoveGame(Game steamGame)
        {
            if (!(steamGame is SteamGame))
                return false;

            logger.Debug($"SteamLibrary/RemoveSteamGame: Removing Steam game {steamGame.Name} from our Steam library");

            // Remove the steamGame from the list.
            int numRemoved = _allSteamGames.RemoveAll(item => item.Id.Equals(steamGame.Id));

            if (numRemoved == 1)
            {
                logger.Debug($"SteamLibrary/RemoveSteamGame: Removed Steam game with name {steamGame.Name}");
                return true;
            }
            else if (numRemoved == 0)
            {
                logger.Debug($"SteamLibrary/RemoveSteamGame: Didn't remove Steam game with ID {steamGame.Name} from the Steam Library");
                return false;
            }
            else
                throw new SteamLibraryException();
        }

        public override bool RemoveGameById(string steamGameId)
        {
            if (String.IsNullOrWhiteSpace(steamGameId) || steamGameId == "0")
                return false;

            logger.Debug($"SteamLibrary/RemoveSteamGame2: Removing Steam game with ID {steamGameId} from the Steam library");

            // Remove the steamGame from the list.
            int numRemoved = _allSteamGames.RemoveAll(item => item.Id.Equals(steamGameId));

            if (numRemoved == 1)
            {
                logger.Debug($"SteamLibrary/RemoveSteamGame2: Removed Steam game with ID {steamGameId}");
                return true;
            }
            else if (numRemoved == 0)
            {
                logger.Debug($"SteamLibrary/RemoveSteamGame2: Didn't remove Steam game with ID {steamGameId} from the Steam Library");
                return false;
            }
            else
                throw new SteamLibraryException();
        }


        public override bool RemoveGame(string steamGameNameOrId)
        {
            if (String.IsNullOrWhiteSpace(steamGameNameOrId))
                return false;

            logger.Debug($"SteamLibrary/RemoveSteamGame3: Removing Steam game with Name or UUID {steamGameNameOrId} from the Steam library");

            Game game = GetGame(steamGameNameOrId);
            return game != null && RemoveGame(game);

        }

        public override bool ContainsGame(Game steamGame)
        {
            if (!(steamGame is SteamGame))
                return false;

            foreach (SteamGame testSteamGame in _allSteamGames)
            {
                if (testSteamGame.Id.Equals(steamGame.Id))
                    return true;
            }

            return false;
        }

        public override bool ContainsGame(string steamGameNameOrUuid)
        {
            return GetGame(steamGameNameOrUuid) != null;

        }

        public override bool ContainsGameById(string steamGameId)
        {
            foreach (SteamGame testSteamGame in _allSteamGames)
            {
                if (steamGameId == testSteamGame.Id)
                    return true;
            }

           
            return false;

        }


        public override Game GetGame(string steamGameNameOrUuid)
        {
            if (String.IsNullOrWhiteSpace(steamGameNameOrUuid))
                return null;

            return GetGameById(steamGameNameOrUuid) ??
                _allSteamGames.FirstOrDefault(game => steamGameNameOrUuid.Equals(game.Name));

        }

        public override Game GetGameById(string steamGameId)
        {
            foreach (SteamGame testSteamGame in _allSteamGames)
            {
                if (steamGameId == testSteamGame.Id)
                    return testSteamGame;
            }

            return null;

        }

        public override bool LoadInstalledGames()
        {
            if (!_isSteamInstalled)
            {
                logger.Info("SteamLibrary/LoadInstalledGames: Steam library is not installed.");
                return false;
            }

            _allSteamGames.Clear();
            bool loadedSteamGames = LoadSteamGames();
            bool loadedShortcuts = LoadNonSteamShortcuts();
            logger.Info($"SteamLibrary/LoadInstalledGames: Found {_allSteamGames.Count} installed Steam titles and shortcuts.");
            _allSteamGames.Add(new SteamGame(SteamBigPicture.GameId, "Steam Big Picture", _steamExe, _steamExe));
            return loadedSteamGames && loadedShortcuts;
        }

        private bool LoadSteamGames()
        {
            try
            {
                List<string> libraryPaths = GetSteamLibraryPaths(out bool loadedAll);
                List<(string Id, string Name, string InstallPath, string ManifestPath)> manifests =
                    new List<(string Id, string Name, string InstallPath, string ManifestPath)>();
                HashSet<string> installedIds = new HashSet<string>();
                foreach (string libraryPath in libraryPaths)
                {
                    string steamAppsPath = Path.Combine(libraryPath, "steamapps");
                    if (!Directory.Exists(steamAppsPath))
                    {
                        // Steam may not have created this directory before the first download.
                        logger.Info($"SteamLibrary/LoadSteamGames: No steamapps directory at {steamAppsPath}.");
                        continue;
                    }
                    try
                    {
                        foreach (string manifestPath in Directory.GetFiles(steamAppsPath, "appmanifest_*.acf"))
                        {
                            try
                            {
                                using var stream = new FileStream(manifestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                                KVObject state = KVSerializer.Create(KVSerializationFormat.KeyValues1Text)
                                    .Deserialize(stream, new KVSerializerOptions { HasEscapeSequences = true });
                                if (!state.IsCollection || !state.TryGetValue("appid", out KVObject idValue) ||
                                    !UInt32.TryParse((string)idValue, NumberStyles.None, CultureInfo.InvariantCulture, out uint appId) || appId == 0 ||
                                    !state.TryGetValue("StateFlags", out KVObject flagsValue) ||
                                    !UInt32.TryParse((string)flagsValue, NumberStyles.None, CultureInfo.InvariantCulture, out uint stateFlags) ||
                                    !state.TryGetValue("installdir", out KVObject directoryValue) || String.IsNullOrWhiteSpace((string)directoryValue))
                                {
                                    logger.Warn($"SteamLibrary/LoadSteamGames: Invalid installed-game metadata in {manifestPath}.");
                                    loadedAll = false;
                                    continue;
                                }
                                if ((stateFlags & 4) == 0)
                                {
                                    logger.Info($"SteamLibrary/LoadSteamGames: App {appId} in {manifestPath} is not fully installed, skipping.");
                                    continue;
                                }
                                string commonPath = Path.GetFullPath(Path.Combine(steamAppsPath, "common")) + Path.DirectorySeparatorChar;
                                string installPath = Path.GetFullPath(Path.Combine(commonPath, (string)directoryValue));
                                if (!installPath.StartsWith(commonPath, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(installPath))
                                {
                                    logger.Warn($"SteamLibrary/LoadSteamGames: Invalid or missing install directory {installPath} in {manifestPath}.");
                                    loadedAll = false;
                                    continue;
                                }
                                string id = appId.ToString(CultureInfo.InvariantCulture);
                                string name = state.TryGetValue("name", out KVObject nameValue) ? (string)nameValue : null;
                                if (!installedIds.Add(id))
                                {
                                    logger.Debug($"SteamLibrary/LoadSteamGames: Duplicate manifest for app {id} at {manifestPath}; keeping it until an executable is verified.");
                                }
                                manifests.Add((id, name, installPath, manifestPath));
                            }
                            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                ex is SecurityException || ex is KeyValueException || ex is ArgumentException ||
                                ex is InvalidCastException || ex is InvalidDataException)
                            {
                                logger.Warn(ex, $"SteamLibrary/LoadSteamGames: Could not read installed-game manifest {manifestPath}.");
                                loadedAll = false;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
                    {
                        logger.Warn(ex, $"SteamLibrary/LoadSteamGames: Could not enumerate manifests in {steamAppsPath}.");
                        loadedAll = false;
                    }
                }

                if (manifests.Count == 0)
                    return loadedAll;

                if (!TryReadSteamAppInfo(installedIds, out List<App> installedApps))
                    logger.Warn("SteamLibrary/LoadSteamGames: App-info cache is unavailable; installed items cannot be classified as games or demos.");

                Dictionary<string, SteamAppInfo> steamAppInfo = new Dictionary<string, SteamAppInfo>();
                foreach (App app in installedApps)
                {
                    if (app?.Data is null)
                    {
                        logger.Warn($"SteamLibrary/LoadSteamGames: Skipping app-info record with no data for app {app?.AppID}.");
                        continue;
                    }

                    string detectedAppID = app.AppID.ToString();
                    try
                    {
                        SteamAppInfo steamGameAppInfo = new SteamAppInfo
                        {
                            GameID = detectedAppID,
                            GameExes = new List<string>()
                        };
                        if (!app.Data.IsCollection)
                            throw new InvalidDataException("Steam app-info is not a collection.");
                        foreach (var (dataKey, data) in app.Data)
                        {
                            if (dataKey == "common")
                            {
                                if (!data.IsCollection)
                                    throw new InvalidDataException("Steam common metadata is not a collection.");
                                foreach (var (commonKey, common) in data)
                                {
                                    if (commonKey == "name")
                                    {
                                        steamGameAppInfo.GameName = (string)common;
                                    }
                                    else if (commonKey == "clienticon")
                                    {
                                        steamGameAppInfo.GameIconPath = Path.Combine(_steamPath, @"steam", @"games", String.Concat((string)common, @".ico"));
                                    }
                                    else if (commonKey == "icon" && (string)common is string hash && Regex.IsMatch(hash, @"\A[0-9a-fA-F]{40}\z"))
                                    {
                                        steamGameAppInfo.CachedIconPath = Path.Combine(_steamPath, "appcache", "librarycache", detectedAppID, hash + ".jpg");
                                    }
                                    else if (commonKey == "type")
                                    {
                                        steamGameAppInfo.AppType = (string)common;
                                    }
                                }
                            }
                            else if (dataKey == "config")
                            {
                                if (!data.IsCollection)
                                    throw new InvalidDataException("Steam configuration is not a collection.");
                                foreach (var (configKey, config) in data)
                                {
                                    if (configKey == "installdir")
                                    {
                                        steamGameAppInfo.GameInstallDir = (string)config;
                                    }
                                    else if (configKey == "launch")
                                    {
                                        if (!config.IsCollection)
                                            throw new InvalidDataException("Steam launch configuration is not a collection.");
                                        foreach (var (launchKey, launch) in config)
                                        {
                                            if (!launch.IsCollection)
                                                throw new InvalidDataException("Steam launch entry is not a collection.");
                                            string executable = null;
                                            string operatingSystems = null;
                                            foreach (var (launchNumKey, launch_num) in launch)
                                            {
                                                if (launchNumKey == "executable")
                                                    executable = (string)launch_num;
                                                else if (launchNumKey == "config" && launch_num.IsCollection &&
                                                    launch_num.TryGetValue("oslist", out KVObject osValue))
                                                    operatingSystems = (string)osValue;
                                            }
                                            if (!String.IsNullOrWhiteSpace(executable) &&
                                                (String.IsNullOrWhiteSpace(operatingSystems) ||
                                                operatingSystems.Split(',').Any(os => os.Trim().Equals("windows", StringComparison.OrdinalIgnoreCase))))
                                                steamGameAppInfo.GameExes.Add(executable);
                                        }
                                    }
                                }
                            }
                        }
                        steamAppInfo.TryAdd(detectedAppID, steamGameAppInfo);
                    }
                    catch (Exception ex) when (ex is ArgumentException || ex is KeyValueException ||
                        ex is InvalidCastException || ex is InvalidDataException)
                    {
                        logger.Warn(ex, $"SteamLibrary/LoadSteamGames: Could not process Steam app-info for app {detectedAppID}.");
                    }
                }

                foreach (var manifest in manifests)
                {
                    if (ContainsGameById(manifest.Id))
                        continue;
                    try
                    {
                        bool hasAppInfo = steamAppInfo.TryGetValue(manifest.Id, out SteamAppInfo appInfo);
                        if (!hasAppInfo || String.IsNullOrWhiteSpace(appInfo.AppType))
                        {
                            logger.Warn($"SteamLibrary/LoadSteamGames: Skipping Steam app {manifest.Id} ({manifest.Name}) because its type is unavailable.");
                            loadedAll = false;
                            continue;
                        }
                        if (!appInfo.AppType.Equals("Game", StringComparison.OrdinalIgnoreCase) &&
                            !appInfo.AppType.Equals("Demo", StringComparison.OrdinalIgnoreCase))
                        {
                            logger.Debug($"SteamLibrary/LoadSteamGames: Skipping unsupported Steam app {manifest.Id} ({appInfo.AppType}).");
                            continue;
                        }
                        string name = !String.IsNullOrWhiteSpace(appInfo.GameName) ? appInfo.GameName : manifest.Name;
                        if (String.IsNullOrWhiteSpace(name))
                            name = manifest.Id;
                        string executable = FindSteamGameExecutable(manifest.InstallPath, name, appInfo.GameExes);
                        if (executable == null)
                        {
                            logger.Warn($"SteamLibrary/LoadSteamGames: Hiding {name} ({manifest.Id}); no unambiguous, verified executable in {manifest.InstallPath}.");
                            loadedAll = false;
                            continue;
                        }
                        string icon = FindGameIcon(executable, manifest.InstallPath, appInfo.GameIconPath);
                        if (icon == executable && File.Exists(appInfo.CachedIconPath))
                            icon = appInfo.CachedIconPath;
                        SteamGame game = new SteamGame(manifest.Id, name, executable, icon);
                        game.Directory = manifest.InstallPath;
                        if (!String.IsNullOrWhiteSpace(appInfo.GameIconPath))
                            game.ArtworkPaths.Add(appInfo.GameIconPath);
                        if (!String.IsNullOrWhiteSpace(appInfo.CachedIconPath))
                            game.ArtworkPaths.Add(appInfo.CachedIconPath);
                        try
                        {
                            string artworkDirectory = Path.Combine(_steamPath, "appcache", "librarycache", manifest.Id);
                            if (Directory.Exists(artworkDirectory))
                                game.ArtworkPaths.AddRange(Directory.EnumerateFiles(artworkDirectory)
                                    .Where(path => new[] { ".ico", ".png", ".jpg", ".jpeg", ".bmp" }
                                        .Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
                                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
                            string legacyCache = Path.Combine(_steamPath, "appcache", "librarycache");
                            foreach (string suffix in new[] { "_header", "_library_600x900", "_library_hero", "_logo", "_icon" })
                                foreach (string extension in new[] { ".png", ".jpg", ".jpeg" })
                                    game.ArtworkPaths.Add(Path.Combine(legacyCache, manifest.Id + suffix + extension));
                            string userData = Path.Combine(_steamPath, "userdata");
                            if (Directory.Exists(userData))
                            {
                                foreach (string userDirectory in Directory.EnumerateDirectories(userData))
                                {
                                    string gridDirectory = Path.Combine(userDirectory, "config", "grid");
                                    if (!Directory.Exists(gridDirectory))
                                        continue;
                                    foreach (string suffix in new[] { "", "p", "_hero", "_logo", "_icon" })
                                        foreach (string extension in new[] { ".png", ".jpg", ".jpeg", ".ico" })
                                            game.ArtworkPaths.Add(Path.Combine(gridDirectory, manifest.Id + suffix + extension));
                                }
                            }
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
                        {
                            logger.Warn(ex, $"SteamLibrary/LoadSteamGames: Could not enumerate cached artwork for '{name}' ({manifest.Id}).");
                        }
                        AddGame(game);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                        ex is SecurityException || ex is ArgumentException)
                    {
                        logger.Warn(ex, $"SteamLibrary/LoadSteamGames: Could not resolve game {manifest.Id} in {manifest.InstallPath}.");
                        loadedAll = false;
                    }
                }

                return loadedAll;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is SecurityException || ex is ArgumentException || ex is KeyValueException || ex is InvalidDataException)
            {
                logger.Warn(ex, $"SteamLibrary/LoadSteamGames: Could not finish reading native Steam games in {_steamPath}.");
                return false;
            }
        }

        private List<string> GetSteamLibraryPaths(out bool loadedAllPaths)
        {
            List<string> paths = new List<string>();
            bool loaded = true;
            void AddPath(string candidate)
            {
                if (String.IsNullOrWhiteSpace(candidate))
                    throw new InvalidDataException("Steam library path is empty.");
                string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
                if (!Directory.Exists(path))
                {
                    logger.Warn($"SteamLibrary/GetSteamLibraryPaths: Steam library directory does not exist at {path}.");
                    loaded = false;
                }
                else if (!paths.Contains(path, StringComparer.OrdinalIgnoreCase))
                    paths.Add(path);
            }
            AddPath(_steamPath);
            string foldersFile = Path.Combine(_steamPath, "steamapps", "libraryfolders.vdf");
            if (File.Exists(foldersFile))
            {
                try
                {
                    using var stream = new FileStream(foldersFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var folders = KVSerializer.Create(KVSerializationFormat.KeyValues1Text)
                        .Deserialize(stream, new KVSerializerOptions { HasEscapeSequences = true });
                    if (!folders.Root.IsCollection)
                        throw new InvalidDataException("Steam library metadata is not a collection.");
                    foreach (var (key, folder) in folders.Root)
                    {
                        if (!UInt32.TryParse(key, out _))
                            continue;
                        try
                        {
                            if (folder.IsCollection)
                            {
                                string path = null;
                                foreach (var (field, value) in folder)
                                    if (field.Equals("path", StringComparison.OrdinalIgnoreCase))
                                        path = (string)value;
                                AddPath(path);
                            }
                            else
                                AddPath((string)folder);
                        }
                        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                            ex is SecurityException || ex is ArgumentException || ex is KeyValueException ||
                            ex is InvalidCastException || ex is InvalidDataException)
                        {
                            logger.Warn(ex, $"SteamLibrary/GetSteamLibraryPaths: Invalid library entry {key} in {foldersFile}.");
                            loaded = false;
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                    ex is SecurityException || ex is ArgumentException || ex is KeyValueException ||
                    ex is InvalidCastException || ex is InvalidDataException)
                {
                    logger.Warn(ex, $"SteamLibrary/GetSteamLibraryPaths: Could not read Steam libraries from {foldersFile}.");
                    loaded = false;
                }
            }
            _steamConfigVdfFile = Path.Combine(_steamPath, "config", "config.vdf");
            if (File.Exists(_steamConfigVdfFile))
            {
                try
                {
                    string config = File.ReadAllText(_steamConfigVdfFile, Encoding.UTF8);
                    foreach (Match match in Regex.Matches(config, @"""BaseInstallFolder_\d+""\s+""((?:\\.|[^""\\])*)""", RegexOptions.IgnoreCase))
                        AddPath(Regex.Unescape(match.Groups[1].Value));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                    ex is SecurityException || ex is ArgumentException || ex is InvalidDataException)
                {
                    logger.Warn(ex, $"SteamLibrary/GetSteamLibraryPaths: Could not read legacy Steam libraries from {_steamConfigVdfFile}.");
                    loaded = false;
                }
            }
            loadedAllPaths = loaded;
            return paths;
        }

        private string FindSteamGameExecutable(string installPath, string gameName, List<string> cachedExecutables)
        {
            if (cachedExecutables != null)
                foreach (string relativePath in cachedExecutables)
                {
                    string executable = Path.Combine(installPath, relativePath);
                    if (File.Exists(executable))
                        return executable;
                }

            string NameKey(string name) => String.Concat((name ?? "").Where(Char.IsLetterOrDigit)).ToUpperInvariant();
            HashSet<string> names = new HashSet<string> { NameKey(gameName), NameKey(Path.GetFileName(installPath)) };
            names.Remove("");
            List<string> matches = new List<string>();
            bool inspectedAll = true;
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
                foreach (string executable in Directory.EnumerateFiles(installPath, "*.exe", options))
                {
                    try
                    {
                        if (names.Contains(NameKey(Path.GetFileNameWithoutExtension(executable))) ||
                            names.Contains(NameKey(FileVersionInfo.GetVersionInfo(executable).ProductName)))
                            matches.Add(executable);
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                        ex is SecurityException || ex is System.ComponentModel.Win32Exception)
                    {
                        logger.Warn(ex, $"SteamLibrary/FindSteamGameExecutable: Could not inspect executable metadata at {executable}.");
                        inspectedAll = false;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
            {
                logger.Warn(ex, $"SteamLibrary/FindSteamGameExecutable: Could not enumerate executables in {installPath}.");
                return null;
            }
            if (inspectedAll && matches.Count == 1 && File.Exists(matches[0]))
                return matches[0];
            if (matches.Count > 1)
                logger.Warn($"SteamLibrary/FindSteamGameExecutable: Multiple executables match {gameName} in {installPath}; a cached launch entry is required.");
            return null;
        }

        private bool TryReadSteamAppInfo(HashSet<string> installedAppIds, out List<App> installedApps)
        {
            installedApps = new List<App>();
            string cachePath = Path.Combine(_steamPath, "appcache");
            string shardPath = Path.Combine(cachePath, "appinfo");
            string[] cacheFiles;
            try
            {
                cacheFiles = Directory.Exists(shardPath) ? Directory.GetFiles(shardPath, "appinfo_*.vdf") : [];
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
            {
                logger.Warn(ex, $"SteamLibrary/TryReadSteamAppInfo: Could not enumerate Steam app-info cache at {shardPath}.");
                return false;
            }
            if (cacheFiles.Length == 0)
                cacheFiles = [Path.Combine(cachePath, "appinfo.vdf")];
            else
                Array.Sort(cacheFiles, StringComparer.OrdinalIgnoreCase);

            bool readCache = false;
            foreach (string cacheFile in cacheFiles)
            {
                var appInfo = new AppInfo();
                try
                {
                    appInfo.Read(cacheFile);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                    ex is SecurityException || ex is KeyValueException || ex is ArgumentException ||
                    ex is InvalidCastException || ex is InvalidDataException)
                {
                    logger.Warn(ex, $"SteamLibrary/TryReadSteamAppInfo: Could not read Steam app-info cache file {cacheFile}.");
                    continue;
                }

                readCache = true;
                logger.Trace($"SteamLibrary/TryReadSteamAppInfo: Found {appInfo.Apps.Count} apps in {cacheFile}.");
                foreach (App app in appInfo.Apps)
                {
                    if (installedAppIds.Contains(app.AppID.ToString()))
                        installedApps.Add(app);
                }
            }

            return readCache;
        }

        private bool LoadNonSteamShortcuts()
        {
            try
            {
                using RegistryKey steamUsersKey = Registry.CurrentUser.OpenSubKey(_registryUsersKey, RegistryKeyPermissionCheck.ReadSubTree);
                if (steamUsersKey == null)
                    return true;

                bool allLoaded = true;
                foreach (string steamUserId in steamUsersKey.GetSubKeyNames())
                {
                    string shortcutsFile = Path.Combine(_steamPath, "userdata", steamUserId, "config", "shortcuts.vdf");
                    if (!File.Exists(shortcutsFile))
                        continue;

                    try
                    {
                        using var stream = new FileStream(shortcutsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        var deserializer = KVSerializer.Create(KVSerializationFormat.KeyValues1Binary);
                        var shortcuts = deserializer.Deserialize(stream);
                        if (!shortcuts.Root.IsCollection)
                            throw new InvalidDataException("Steam shortcuts are not a collection.");
                        foreach (var (_, shortcut) in shortcuts.Root)
                        {
                            try
                            {
                                if (!shortcut.IsCollection)
                                    throw new InvalidDataException("Steam shortcut is not a collection.");
                                string id = "";
                                string name = "";
                                string executable = "";
                                string iconPath = "";

                                foreach (var (key, value) in shortcut)
                                {
                                    switch (key.ToUpperInvariant())
                                    {
                                        case "APPID":
                                            var appId = unchecked((ulong)(int)value);
                                            id = ((appId << 32) | 0x02000000).ToString();
                                            break;
                                        case "APPNAME":
                                            string appName = (string)value;
                                            name = String.IsNullOrWhiteSpace(appName) ? null : $"{appName} (via Steam)";
                                            break;
                                        case "EXE":
                                            string path = (string)value;
                                            executable = path != null && path.StartsWith("\"") && path.EndsWith("\"") ? path[1..^1] : path;
                                            if (File.Exists(executable))
                                                iconPath = executable;
                                            break;
                                        case "ICON":
                                            if (File.Exists((string)value))
                                                iconPath = (string)value;
                                            break;
                                    }
                                }

                                if (String.IsNullOrWhiteSpace(id) || String.IsNullOrWhiteSpace(name) || !File.Exists(executable))
                                {
                                    logger.Warn($"SteamLibrary/LoadNonSteamShortcuts: Hiding {name} ({id}) in {shortcutsFile}; invalid shortcut metadata or missing executable {executable}.");
                                    allLoaded = false;
                                    continue;
                                }
                                AddGame(new SteamGame(id, name, executable, iconPath));
                            }
                            catch (Exception ex) when (ex is KeyValueException || ex is InvalidCastException ||
                                ex is ArgumentException || ex is InvalidDataException || ex is FormatException || ex is OverflowException)
                            {
                                logger.Warn(ex, $"SteamLibrary/LoadNonSteamShortcuts: Invalid shortcut entry in {shortcutsFile}.");
                                allLoaded = false;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                        ex is SecurityException || ex is KeyValueException || ex is ArgumentException ||
                        ex is InvalidCastException || ex is InvalidDataException)
                    {
                        allLoaded = false;
                        logger.Warn(ex, $"SteamLibrary/LoadNonSteamShortcuts: Could not read the Steam shortcuts in {shortcutsFile}.");
                    }
                }
                return allLoaded;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
            {
                logger.Warn(ex, $"SteamLibrary/LoadNonSteamShortcuts: Could not read the Steam user list at HKCU\\{_registryUsersKey}.");
                return false;
            }
        }

        public override List<Process> StartGame(Game game, string gameArguments = "", ProcessPriority processPriority = ProcessPriority.Normal)
        {
            List<Process> startedProcesses = new List<Process>();
            if (game.Start(out startedProcesses, gameArguments, processPriority))
            {
                logger.Trace($"SteamLibrary/StartGame: Successfully started Steam game {game.Name}");
            }
            else
            {
                logger.Trace($"SteamLibrary/StartGame: Failed to start Steam game {game.Name}");
            }
            return startedProcesses;
        }

        public override bool StopGame(Game game)
        {
            if (game.Stop())
            {
                logger.Trace($"SteamLibrary/StopGame: Successfully stopped Steam game {game.Name}");
                return true;
            }
            else
            {
                logger.Trace($"SteamLibrary/StopGame: Failed to stop Steam game {game.Name}");
                return false;
            }
        }
        #endregion

    }

    [global::System.Serializable]
    public class SteamLibraryException : GameLibraryException
    {
        public SteamLibraryException() { }
        public SteamLibraryException(string message) : base(message) { }
        public SteamLibraryException(string message, Exception inner) : base(message, inner) { }
    }

}
