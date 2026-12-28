using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Diagnostics;
using ProtoBuf;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using System.Globalization;
using DisplayMagician.Processes;

namespace DisplayMagician.GameLibraries
{
    public class UplayLibrary : GameLibrary
    {


        #region Class Variables
        // Static members are 'eagerly initialized', that is, 
        // immediately when class is loaded for the first time.
        // .NET guarantees thread safety for static initialization
        private static readonly UplayLibrary _instance = new UplayLibrary();
       
        // Common items to the class
        private List<Game> _allGames = new List<Game>();
        private string uplayAppIdRegex = @"^[0-9A-F]{1,10}$";
        private bool _isUplayInstalled = false;
        private string _uplayExe;
        private string _uplayPath;
        private List<string> _uplayProcessList = new List<string>() { "upc", "UbisoftConnect", "UbisoftGameLauncher", "UbisoftGameLauncher64" };
        //private string _uplayConfigVdfFile;
        internal string registryUplayLauncherKey = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher";
        internal string registryUplayInstallsKey = @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs";
        internal string registryUplayOpenCmdKey = @"SOFTWARE\Classes\uplay\Shell\Open\Command";
        private readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();


        // Other constants that are useful
        #endregion


        #region Class Constructors
        static UplayLibrary() { }

        private UplayLibrary()
        {
            RefreshInstallation();
        }
        #endregion

        #region Installation Discovery
        public sealed override void RefreshInstallation()
        {
            _isUplayInstalled = false;
            _uplayExe = null;
            _uplayPath = null;
            List<string> candidates = new List<string>();
            try
            {
                using RegistryKey protocol = Registry.ClassesRoot.OpenSubKey(@"uplay\shell\open\command");
                string command = protocol?.GetValue(null) as string;
                if (!string.IsNullOrWhiteSpace(command))
                {
                    try
                    {
                        candidates.Add(NativeMethods.CommandLineToArgvW(Environment.ExpandEnvironmentVariables(command))[0]);
                    }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        logger.Warn(ex, "UplayLibrary/RefreshInstallation: Could not parse the Ubisoft Connect protocol command.");
                    }
                }
            }
            catch (Exception ex) when (ex is SecurityException || ex is UnauthorizedAccessException || ex is IOException)
            {
                logger.Warn(ex, "UplayLibrary/RefreshInstallation: Could not read the Ubisoft Connect protocol registration.");
            }

            List<string> directories = new List<string>();
            foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
            {
                foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                {
                    try
                    {
                        using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
                        using RegistryKey key = root.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher");
                        if (key?.GetValue("InstallDir") is string directory && !string.IsNullOrWhiteSpace(directory))
                            directories.Add(Environment.ExpandEnvironmentVariables(directory));
                    }
                    catch (Exception ex) when (ex is SecurityException || ex is UnauthorizedAccessException || ex is IOException)
                    {
                        logger.Warn(ex, $"UplayLibrary/RefreshInstallation: Could not read Ubisoft Connect installation in {hive}, {view}.");
                    }
                }
            }
            directories.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Ubisoft", "Ubisoft Game Launcher"));
            directories.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Ubisoft", "Ubisoft Game Launcher"));
            foreach (string directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(Path.Combine(directory, "UbisoftConnect.exe"));
                candidates.Add(Path.Combine(directory, "upc.exe"));
            }
            foreach (string executable in candidates)
            {
                if (File.Exists(executable))
                {
                    _uplayExe = executable;
                    _uplayPath = Path.GetDirectoryName(executable);
                    _isUplayInstalled = true;
                    logger.Info($"UplayLibrary/RefreshInstallation: Found Ubisoft Connect at {executable}");
                    return;
                }
            }
            logger.Info("UplayLibrary/RefreshInstallation: Ubisoft Connect was not found in registered or default locations.");
        }
        #endregion

        #region Class Properties
        public override List<Game> AllInstalledGames
        {
            get
            {
                // Disabled as we now do it manually when DM starts
                // Load the Uplay Games from Uplay Client if needed
                /*if (_allGames.Count == 0)
                    LoadInstalledGames();*/
                return _allGames;
            }
        }


        public override int InstalledGameCount
        {
            get
            {
                return _allGames.Count;
            }
        }

        public override string GameLibraryName
        {
            get
            {
                return GameLibrary.GetLibraryDisplayName(SupportedGameLibraryType.Uplay);
            }
        }

        public override SupportedGameLibraryType GameLibraryType
        {
            get
            {
                return SupportedGameLibraryType.Uplay;
            }
        }

        public override string GameLibraryExe
        {
            get
            {
                return _uplayExe;
            }
        }

        public override string GameLibraryPath
        {
            get
            {
                return _uplayPath;
            }
        }

        public override bool IsGameLibraryInstalled
        {
            get
            {
                return _isUplayInstalled;
            }

        }

        public override bool IsRunning
        {
            get
            {
                List<Process> uplayLibraryProcesses = new List<Process>();

                try
                {
                    foreach (string uplayLibraryProcessName in _uplayProcessList)
                    {
                        // Look for the processes with the ProcessName we sorted out earlier
                        uplayLibraryProcesses.AddRange(Process.GetProcessesByName(uplayLibraryProcessName));
                    }

                    // If we have found one or more processes then we should be good to go
                    // so let's break, and get to the next step....
                    if (uplayLibraryProcesses.Count > 0)
                        return true;
                    else
                        return false;
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"UplayLibrary/IsRunning: Exception while trying to get the Uplay Library processes with names: {string.Join(", ", _uplayProcessList)}");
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
                // TODO Implement Uplay specific detection for updating the game client
                return false;
            }

        }

        public override List<string> GameLibraryProcesses
        {
            get
            {
                return _uplayProcessList;
            }
        }


        #endregion

        #region Class Methods
        public static UplayLibrary GetLibrary()
        {
            return _instance;
        }

        public override bool AddGame(Game uplayGame)
        {
            if (!(uplayGame is UplayGame))
                return false;
            
            // Doublecheck if it already exists
            // Because then we just update the one that already exists
            if (ContainsGame(uplayGame))
            {
                logger.Debug($"UplayLibrary/AddGame: Updating Uplay game {uplayGame.Name} in our Uplay library");
                // We update the existing Shortcut with the data over
                UplayGame uplayGameToUpdate = (UplayGame)GetGame(uplayGame.Id.ToString());
                uplayGame.CopyTo(uplayGameToUpdate);
            }
            else
            {
                logger.Debug($"UplayLibrary/AddGame: Adding Uplay game {uplayGame.Name} to our Uplay library");
                // Add the uplayGame to the list of uplayGames
                _allGames.Add(uplayGame);
            }

            //Doublecheck it's been added
            if (ContainsGame(uplayGame))
            {
                return true;
            }
            else
                return false;

        }

        public override bool RemoveGame(Game uplayGame)
        {
            if (!(uplayGame is Game))
                return false;

            logger.Debug($"UplayLibrary/RemoveGame: Removing Uplay game {uplayGame.Name} from our Uplay library");

            // Remove the uplayGame from the list.
            int numRemoved = _allGames.RemoveAll(item => item.Id.Equals(uplayGame.Id));

            if (numRemoved == 1)
            {
                logger.Debug($"UplayLibrary/RemoveGame: Removed Uplay game with name {uplayGame.Name}");
                return true;
            }
            else if (numRemoved == 0)
            {
                logger.Debug($"UplayLibrary/RemoveGame: Didn't remove Uplay game with ID {uplayGame.Name} from the Uplay Library");
                return false;
            }                
            else
                throw new UplayLibraryException();
        }

        public override bool RemoveGameById(string uplayGameId)
        {
            // Fix: Validate the string identity accurately against a valid text check
            if (string.IsNullOrWhiteSpace(uplayGameId) || uplayGameId == "0")
                return false;

            logger.Debug($"UplayLibrary/RemoveGame2: Removing Uplay game with ID {uplayGameId} from the Uplay library");

            // Remove the uplayGame from the list.
            int numRemoved = _allGames.RemoveAll(item => item.Id.Equals(uplayGameId));

            if (numRemoved == 1)
            {
                logger.Debug($"UplayLibrary/RemoveGame2: Removed Uplay game with ID {uplayGameId}");
                return true;
            }
            else if (numRemoved == 0)
            {
                logger.Debug($"UplayLibrary/RemoveGame2: Didn't remove Uplay game with ID {uplayGameId} from the Uplay Library");
                return false;
            }
            else
                throw new UplayLibraryException();
        }

        public override bool RemoveGame(string uplayGameNameOrId)
        {
            if (String.IsNullOrWhiteSpace(uplayGameNameOrId))
                return false;

            logger.Debug($"UplayLibrary/RemoveGame3: Removing Uplay game with Name or ID {uplayGameNameOrId} from the Uplay library");

            int numRemoved;
            Match match = Regex.Match(uplayGameNameOrId, uplayAppIdRegex, RegexOptions.IgnoreCase);
            if (match.Success)
                numRemoved = _allGames.RemoveAll(item => uplayGameNameOrId.Equals(item.Id));
            else
                numRemoved = _allGames.RemoveAll(item => uplayGameNameOrId.Equals(item.Name));

            if (numRemoved == 1)
            {
                logger.Debug($"UplayLibrary/RemoveGame3: Removed Uplay game with Name or UUID {uplayGameNameOrId} ");
                return true;
            }
            else if (numRemoved == 0)
            {
                logger.Debug($"UplayLibrary/RemoveGame3: Didn't remove Uplay game with Name or UUID {uplayGameNameOrId} from the Uplay Library");
                return false;
            }
            else
                throw new UplayLibraryException();

        }

        public override bool ContainsGame(Game uplayGame)
        {
            if (!(uplayGame is UplayGame))
                return false;

            foreach (UplayGame testGame in _allGames)
            {
                if (testGame.Id.Equals(uplayGame.Id))
                    return true;
            }

            return false;
        }

        public override bool ContainsGameById(string uplayGameId)
        {
            foreach (UplayGame testGame in _allGames)
            {
                if (uplayGameId == testGame.Id)
                    return true;
            }


            return false;

        }

        public override bool ContainsGame(string uplayGameNameOrId)
        {
            if (String.IsNullOrWhiteSpace(uplayGameNameOrId))
                return false;


            Match match = Regex.Match(uplayGameNameOrId, uplayAppIdRegex, RegexOptions.IgnoreCase);
            if (match.Success)
            {
                foreach (UplayGame testGame in _allGames)
                {
                    if (uplayGameNameOrId.Equals(testGame.Id))
                        return true;
                }

            }
            else
            {
                foreach (UplayGame testGame in _allGames)
                {
                    if (uplayGameNameOrId.Equals(testGame.Name))
                        return true;
                }

            }

            return false;

        }


        public override Game GetGame(string uplayGameNameOrId)
        {
            if (String.IsNullOrWhiteSpace(uplayGameNameOrId))
                return null;

            Match match = Regex.Match(uplayGameNameOrId, uplayAppIdRegex, RegexOptions.IgnoreCase);
            if (match.Success)
            {
                foreach (UplayGame testGame in _allGames)
                {
                    if (uplayGameNameOrId.Equals(testGame.Id))
                        return testGame;
                }

            }
            else
            {
                foreach (UplayGame testGame in _allGames)
                {
                    if (uplayGameNameOrId.Equals(testGame.Name))
                        return testGame;
                }

            }

            return null;

        }

        public override Game GetGameById(string uplayGameId)
        {
            foreach (UplayGame testGame in _allGames)
            {
                if (uplayGameId == testGame.Id)
                    return testGame;
            }

            return null;

        }

        public bool GetInstallDirFromRegKey(string regKeyPath, out string filePath)
        {
            filePath = "";
            if (string.IsNullOrWhiteSpace(regKeyPath))
            {
                logger.Warn("UplayLibrary/GetInstallDirFromRegKey: Game registry path is missing.");
                return false;
            }
            string[] parts = regKeyPath.Split(new[] { '\\' }, 2);
            RegistryHive hive;
            if (parts.Length != 2 ||
                (!parts[0].Equals("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase) &&
                 !parts[0].Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase)))
            {
                logger.Warn($"UplayLibrary/GetInstallDirFromRegKey: Unsupported game registry path {regKeyPath}");
                return false;
            }
            hive = parts[0].Equals("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)
                ? RegistryHive.LocalMachine : RegistryHive.CurrentUser;
            string path = parts[1];
            if (path.EndsWith(@"\InstallDir", StringComparison.OrdinalIgnoreCase))
                path = path.Substring(0, path.Length - @"\InstallDir".Length);
            foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
            {
                using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey key = root.OpenSubKey(path);
                if (key?.GetValue("InstallDir") is string directory && !string.IsNullOrWhiteSpace(directory))
                {
                    filePath = Path.GetFullPath(Environment.ExpandEnvironmentVariables(directory));
                    return true;
                }
            }
            logger.Debug($"UplayLibrary/GetInstallDirFromRegKey: No installation directory found at {regKeyPath}");
            return false;
        }

        public override bool LoadInstalledGames()
        {
            try
            {
                if (!_isUplayInstalled)
                {
                    logger.Info("UplayLibrary/LoadInstalledGames: Ubisoft Connect is not installed.");
                    return false;
                }

                Dictionary<uint, string> installs = new Dictionary<uint, string>();
                foreach (RegistryHive hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
                {
                    foreach (RegistryView view in new[] { RegistryView.Registry32, RegistryView.Registry64 })
                    {
                        using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
                        using RegistryKey key = root.OpenSubKey(@"SOFTWARE\Ubisoft\Launcher\Installs");
                        if (key == null)
                            continue;
                        foreach (string name in key.GetSubKeyNames())
                        {
                            if (!uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out uint id))
                                continue;
                            using RegistryKey gameKey = key.OpenSubKey(name);
                            if (gameKey?.GetValue("InstallDir") is string directory && !string.IsNullOrWhiteSpace(directory))
                                installs.TryAdd(id, Environment.ExpandEnvironmentVariables(directory));
                        }
                    }
                }

                if (installs.Count == 0)
                {
                    _allGames.Clear();
                    logger.Info("UplayLibrary/LoadInstalledGames: No installed Ubisoft Connect games are registered.");
                    return true;
                }

                string localCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Ubisoft Game Launcher", "cache", "configuration");
                string installedCache = Path.Combine(_uplayPath, "cache", "configuration");
                string[] candidates =
                {
                    Path.Combine(localCache, "configurations.vdat"), Path.Combine(localCache, "configurations"),
                    Path.Combine(installedCache, "configurations.vdat"), Path.Combine(installedCache, "configurations")
                };
                string cachePath = null;
                foreach (string candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        File.GetAttributes(candidate);
                        cachePath = candidate;
                        break;
                    }
                    catch (FileNotFoundException)
                    {
                        // A cache location may be absent for this launcher generation.
                    }
                    catch (DirectoryNotFoundException)
                    {
                        // A cache location may be absent for this launcher generation.
                    }
                }
                if (cachePath == null)
                {
                    logger.Error("UplayLibrary/LoadInstalledGames: Ubisoft Connect configuration cache is missing. Start Ubisoft Connect and sign in to populate its local cache.");
                    return false;
                }
                logger.Info($"UplayLibrary/LoadInstalledGames: Reading Ubisoft Connect configuration cache {cachePath}");
                UplayCachedGameCollection collection = UbisoftCache.Read(cachePath);
                if (collection?.Games == null)
                {
                    logger.Error($"UplayLibrary/LoadInstalledGames: No product collection in {cachePath}; retaining the previous game list.");
                    return false;
                }
                IDeserializer deserializer = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();
                List<Game> games = new List<Game>();
                HashSet<string> gameIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (UplayCachedGame item in collection.Games)
                {
                    if (string.IsNullOrWhiteSpace(item?.GameInfo))
                        continue;
                    try
                    {
                        ProductInformation product = deserializer.Deserialize<ProductInformation>(item.GameInfo);
                        if (TryCreateGame(item, product, installs, out UplayGame game) && gameIds.Add(game.Id))
                            games.Add(game);
                    }
                    catch (Exception ex) when (ex is YamlDotNet.Core.YamlException || ex is ArgumentException)
                    {
                        logger.Warn(ex, $"UplayLibrary/LoadInstalledGames: Invalid product configuration for ID {item.UplayId} in {cachePath}");
                    }
                }
                _allGames.Clear();
                _allGames.AddRange(games);
                logger.Info($"UplayLibrary/LoadInstalledGames: Found {games.Count} installed Ubisoft Connect games.");
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException ||
                ex is CryptographicException || ex is ProtoException || ex is ArgumentException || ex is InvalidOperationException)
            {
                logger.Error(ex, "UplayLibrary/LoadInstalledGames: Could not read Ubisoft Connect registry or configuration cache; retaining the previous game list.");
                return false;
            }
        }

        private bool TryCreateGame(UplayCachedGame item, ProductInformation product,
            Dictionary<uint, string> installs, out UplayGame game)
        {
            game = null;
            uint installId = item.InstallId != 0 ? item.InstallId :
                product != null && product.install_id != 0 ? product.install_id : item.UplayId;
            if (product?.root?.start_game == null || product.root.is_ulc ||
                !installs.TryGetValue(installId, out string installDirectory))
                return false;
            uint gameId = item.UplayId != 0 ? item.UplayId : product.uplay_id;
            if (gameId == 0)
            {
                logger.Warn($"UplayLibrary/TryCreateGame: Installed product {installId} has no launch ID.");
                return false;
            }
            IEnumerable<ProductInformation.Executable> candidates =
                (product.root.start_game.online?.executables ?? new List<ProductInformation.Executable>())
                .Concat(product.root.start_game.offline?.executables ?? new List<ProductInformation.Executable>());
            foreach (ProductInformation.Executable executable in candidates)
            {
                if (string.IsNullOrWhiteSpace(executable?.path?.relative))
                    continue;
                string directory = installDirectory;
                if (!string.IsNullOrWhiteSpace(executable.working_directory?.register) &&
                    GetInstallDirFromRegKey(executable.working_directory.register, out string registeredDirectory))
                    directory = registeredDirectory;
                if (!string.IsNullOrWhiteSpace(executable.working_directory?.append))
                    directory = Path.Combine(directory, executable.working_directory.append);
                string path = Path.Combine(directory, executable.path.relative);
                if (!File.Exists(path))
                    continue;

                string name = product.root.name;
                foreach (string language in new[] { CultureInfo.CurrentCulture.Name, CultureInfo.CurrentCulture.TwoLetterISOLanguageName, "default" })
                {
                    if (name != null && product.localizations?.TryGetValue(language, out Dictionary<string, string> translations) == true &&
                        translations.TryGetValue(name, out string translatedName) && !string.IsNullOrWhiteSpace(translatedName))
                    {
                        name = translatedName;
                        break;
                    }
                }
                if (string.IsNullOrWhiteSpace(name) || Regex.IsMatch(name, @"\Al\d+\z"))
                    name = !string.IsNullOrWhiteSpace(executable.shortcut_name) ? executable.shortcut_name : Path.GetFileNameWithoutExtension(path);
                string icon = string.IsNullOrWhiteSpace(product.root.icon_image) ? null :
                    Path.Combine(_uplayPath, "data", "games", product.root.icon_image);
                icon = FindGameIcon(path, installDirectory, icon);
                game = new UplayGame(gameId.ToString(CultureInfo.InvariantCulture), name, path, icon);
                game.Directory = installDirectory;
                AddArtworkPaths(game, Path.Combine(_uplayPath, "data", "games"),
                    product.root.icon_image, executable.icon_image, product.root.thumb_image,
                    product.root.logo_image, product.root.background_image, product.root.dialog_image);
                return true;
            }
            logger.Warn($"UplayLibrary/TryCreateGame: No existing executable found for installed Ubisoft Connect game {gameId} in {installDirectory}");
            return false;
        }

        public override List<Process> StartGame(Game game, string gameArguments = "", ProcessPriority processPriority = ProcessPriority.Normal)
        {
            List<Process> startedProcesses = new List<Process>();
            if (game.Start(out startedProcesses, gameArguments, processPriority))
            {
                logger.Trace($"UplayLibrary/StartGame: Successfully started Uplay game {game.Name}");
            }
            else
            {
                logger.Trace($"UplayLibrary/StartGame: Failed to start Uplay game {game.Name}");
            }
            return startedProcesses;
        }

        public override bool StopGame(Game game)
        {
            if (game.Stop())
            {
                logger.Trace($"UplayLibrary/StopGame: Successfully stopped Uplay game {game.Name}");
                return true;
            }
            else
            {
                logger.Trace($"UplayLibrary/StopGame: Failed to stop Uplay game {game.Name}");
                return false;
            }
        }

        #endregion

    }

    [global::System.Serializable]
    public class UplayLibraryException : Exception
    {
        public UplayLibraryException() { }
        public UplayLibraryException(string message) : base(message) { }
        public UplayLibraryException(string message, Exception inner) : base(message, inner) { }
    }

}
