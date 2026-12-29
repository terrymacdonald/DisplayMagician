using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DisplayMagician;
using DisplayMagician.AppLibraries;

namespace DisplayMagician.GameLibraries
{
    public enum SupportedGameLibraryType
    {
        Unknown = 0,
        Steam = 1,
        Uplay = 2,
        Origin = 3,
        Epic = 4,
        GOG = 5,
        Xbox = 6
    }

    public class GameLibrary
    {

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private static readonly object _gameArtworkLock = new object();
        private static Dictionary<GameArtworkKey, GameArtwork> _gameArtwork = new();

        private readonly record struct ArtworkSource(string Path, long Length, DateTime LastWriteTimeUtc);
        private readonly record struct GameArtworkKey(SupportedGameLibraryType Library, string Id, string Name, bool IsPackaged,
            ArtworkSource Icon, ArtworkSource Executable, string DirectoryIcons);
        private sealed record GameArtwork(ShortcutBitmap Main, ShortcutBitmap[] Choices);

        public struct GameAppInfo
        {
            public string GameID;
            public string GameName;
            public string GameExePath;
            public string GameInstallDir;
            public string GameIconPath;
        }

        #region Class Properties

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "The public catalog accepts replacement snapshots across game libraries.")]
        public static List<Game> AllInstalledGamesInAllLibraries { get; set; }
        public static bool GamesLoaded { get; set; } = false;

        public static bool GamesImagesLoaded { get; set; } = false;

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Game libraries can replace their own discovery results.")]
        public virtual List<Game> AllInstalledGames { get; set; }

        public virtual int InstalledGameCount { get; set; }

        public virtual string GameLibraryName { get; set; }

        public virtual SupportedGameLibraryType GameLibraryType { get; set; }

        public virtual string GameLibraryExe { get; set; }

        public virtual string GameLibraryPath { get; set; }

        public virtual bool IsGameLibraryInstalled { get; set; }

        public virtual bool IsRunning { get; set; }

        public virtual bool IsUpdating { get; set; }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Game libraries supply their own process names through this virtual setter.")]
        public virtual List<string> GameLibraryProcesses { get; set; }
        #endregion

        #region Class Methods
        public virtual void RefreshInstallation()
        {
            throw new NotSupportedException("Launcher installation discovery is not implemented for this library.");
        }

        public static string GetLibraryDisplayName(SupportedGameLibraryType library)
        {
            return library switch
            {
                SupportedGameLibraryType.Steam => "Steam",
                SupportedGameLibraryType.Uplay => "Ubisoft Connect",
                SupportedGameLibraryType.Origin => "EA App",
                SupportedGameLibraryType.Epic => "Epic Games Launcher",
                SupportedGameLibraryType.GOG => "GOG Galaxy",
                SupportedGameLibraryType.Xbox => "Xbox",
                _ => "Unknown"
            };
        }

        public static IReadOnlyList<GameLibrary> GetSupportedLibraries()
        {
            return new GameLibrary[]
            {
                SteamLibrary.GetLibrary(), UplayLibrary.GetLibrary(), OriginLibrary.GetLibrary(),
                EpicLibrary.GetLibrary(), GogLibrary.GetLibrary(), XboxLibrary.GetLibrary()
            };
        }

        public virtual bool AddGame(Game game)
        {
            return false;
        }

        public virtual bool RemoveGame(Game game)
        {
            return false;
        }

        public virtual bool RemoveGameById(string gameId)
        {
            return false;
        }

        public virtual bool RemoveGame(string gameNameOrId)
        {
            return false;
        }

        public virtual bool ContainsGame(Game game)
        {
            return false;
        }

        public virtual bool ContainsGameById(string gameId)
        {
            return false;
        }

        public virtual bool ContainsGame(string gameNameOrId)
        {
            return false;
        }


        public virtual Game GetGame(string gameNameOrId)
        {
            return null;
        }

        public virtual Game GetGameById(string gameId)
        {
            return null;
        }

        public virtual bool LoadInstalledGames()
        {
            return false;
        }

        public virtual List<Process> StartGame(Game game, string gameArguments = "", ProcessPriority processPriority = ProcessPriority.Normal)
        {
            return null;
        }

        public virtual bool StopGame(Game game)
        {
            return true;
        }

        public static bool LoadGamesInBackground()
        {
            return LoadGamesInBackground(false);
        }

        public static bool LoadGamesInBackground(bool refreshLauncherDiscovery)
        {

            logger.Trace($"Program/LoadGamesInBackground: Attempting to load games from detected game libraries.");

            if (refreshLauncherDiscovery)
            {
                logger.Info("GameLibrary/LoadGamesInBackground: Retrying supported game launcher discovery.");
                foreach (GameLibrary library in GetSupportedLibraries())
                {
                    library.RefreshInstallation();
                    if (!library.IsGameLibraryInstalled)
                        library.AllInstalledGames.Clear();
                }
            }

            // Clear the game libraries in case this is a refresh
            SteamLibrary steamLibrary = SteamLibrary.GetLibrary();
            steamLibrary.AllInstalledGames.Clear();
            UplayLibrary uplayLibrary = UplayLibrary.GetLibrary();
            OriginLibrary originLibrary = OriginLibrary.GetLibrary();
            originLibrary.AllInstalledGames.Clear();
            EpicLibrary epicLibrary = EpicLibrary.GetLibrary();
            epicLibrary.AllInstalledGames.Clear();
            GogLibrary gogLibrary = GogLibrary.GetLibrary();
            gogLibrary.AllInstalledGames.Clear();
            XboxLibrary xboxLibrary = XboxLibrary.GetLibrary();
            xboxLibrary.AllInstalledGames.Clear();

            // Now lets prepare loading all the Steam games we have installed
            Action loadSteamGamesAction = new Action(() =>
            {
                SteamLibrary steamLibrary = SteamLibrary.GetLibrary();
                // Check if Steam is installed
                if (steamLibrary.IsGameLibraryInstalled)
                {
                    // Load Steam library games
                    logger.Info($"Program/LoadGamesInBackground: Loading Installed Steam Games");
                    if (!steamLibrary.LoadInstalledGames())
                    {
                        logger.Info($"Program/LoadGamesInBackground: Cannot load installed Steam Games!");
                    }
                    logger.Info($"Program/LoadGamesInBackground: Loaded all Installed Steam Games (found {steamLibrary.InstalledGameCount})");
                }
                else
                {
                    logger.Info($"Program/LoadGamesInBackground: Steam not installed.");
                    Console.WriteLine("Steam not installed.");
                }
            });

            // Now lets prepare loading all the Uplay games we have installed
            Action loadUplayGamesAction = new Action(() =>
            {
                UplayLibrary uplayLibrary = UplayLibrary.GetLibrary();
                // Check if Uplay is installed
                if (uplayLibrary.IsGameLibraryInstalled)
                {
                    // Load Uplay library games
                    logger.Info($"Program/LoadGamesInBackground: Loading Installed Uplay Games");
                    if (!uplayLibrary.LoadInstalledGames())
                    {
                        logger.Info($"Program/LoadGamesInBackground: Cannot load installed Uplay Games!");
                    }
                    logger.Info($"Program/LoadGamesInBackground: Loaded all Installed Uplay Games (found {uplayLibrary.InstalledGameCount})");
                }
                else
                {
                    logger.Info($"Program/LoadGamesInBackground: Uplay not installed.");
                    Console.WriteLine("Uplay not installed.");
                }

            });

            // Now lets prepare loading all the Origin games we have installed
            Action loadOriginGamesAction = new Action(() =>
            {
                OriginLibrary originLibrary = OriginLibrary.GetLibrary();
                // Check if Origin is installed
                if (originLibrary.IsGameLibraryInstalled)
                {
                    // Load Origin library games
                    logger.Info($"Program/LoadGamesInBackground: Loading Installed EA App Games");
                    if (!originLibrary.LoadInstalledGames())
                    {
                        logger.Info($"Program/LoadGamesInBackground: Cannot load installed EA App Games!");
                    }
                    logger.Info($"Program/LoadGamesInBackground: Loaded all Installed EA App Games (found {originLibrary.InstalledGameCount})");
                }
                else
                {
                    logger.Info($"Program/LoadGamesInBackground: EA App not installed.");
                    Console.WriteLine("EA App not installed.");
                }

            });

            // Now lets prepare loading all the Epic games we have installed
            Action loadEpicGamesAction = new Action(() =>
            {
                EpicLibrary epicLibrary = EpicLibrary.GetLibrary();
                // Check if Epic is installed
                if (epicLibrary.IsGameLibraryInstalled)
                {
                    // Load Origin library games
                    logger.Info($"Program/LoadGamesInBackground: Loading Installed Epic Games");
                    if (!epicLibrary.LoadInstalledGames())
                    {
                        logger.Info($"Program/LoadGamesInBackground: Cannot load installed Epic Games!");
                    }
                    logger.Info($"Program/LoadGamesInBackground: Loaded all Installed Epic Games (found {epicLibrary.InstalledGameCount})");
                }
                else
                {
                    logger.Info($"Program/LoadGamesInBackground: Epic not installed.");
                    Console.WriteLine("Epic not installed.");
                }

            });

            // Now lets prepare loading all the GOG games we have installed
            Action loadGogGamesAction = new Action(() =>
            {
                GogLibrary gogLibrary = GogLibrary.GetLibrary();
                // Check if GOG is installed
                if (gogLibrary.IsGameLibraryInstalled)
                {
                    // Load Origin library games
                    logger.Info($"Program/LoadGamesInBackground: Loading Installed GOG Games");
                    if (!gogLibrary.LoadInstalledGames())
                    {
                        logger.Info($"Program/LoadGamesInBackground: Cannot load installed GOG Games!");
                    }
                    logger.Info($"Program/LoadGamesInBackground: Loaded all Installed GOG Games (found {gogLibrary.InstalledGameCount})");
                }
                else
                {
                    logger.Info($"Program/LoadGamesInBackground: GOG not installed.");
                    Console.WriteLine("GOG not installed.");
                }

            });

            // Store all the actions in a array so we can wait on them later
            List<Action> loadGamesActions = new List<Action>();
            loadGamesActions.Add(loadSteamGamesAction);
            loadGamesActions.Add(loadUplayGamesAction);
            loadGamesActions.Add(loadOriginGamesAction);
            loadGamesActions.Add(loadEpicGamesAction);
            loadGamesActions.Add(loadGogGamesAction);
            if (Program.AppHasPackageIdentity)
                loadGamesActions.Add(() => xboxLibrary.LoadInstalledGames());

            try
            {
                logger.Debug($"Program/LoadGamesInBackground: Running game loading actions.");
                // Go through and start all the actions, making sure we only have one threat per action to avoid thread issues
                int threads = loadGamesActions.Count;
                ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = threads };
                Parallel.Invoke(options, loadGamesActions.ToArray());
                // Once we get here , we know that all the parallel actions have returned
                logger.Debug($"Program/LoadGamesInBackground: All game loading tasks finished");
            }
            catch (AggregateException ae)
            {
                logger.Error(ae, $"Program/LoadGamesInBackground: One or more exception during execution of loadGamesActions");
                foreach (Exception ex in ae.InnerExceptions)
                {
                    logger.Error(ex, $"Program/LoadGamesInBackground: LoadGamesActions exception:");
                }
            }
            
            // Produce a single array of Games we can reference later
            List<Game> games = new List<Game>();
            games.AddRange(steamLibrary.AllInstalledGames);
            games.AddRange(uplayLibrary.AllInstalledGames);
            games.AddRange(originLibrary.AllInstalledGames);
            games.AddRange(epicLibrary.AllInstalledGames);
            games.AddRange(gogLibrary.AllInstalledGames);
            games.AddRange(xboxLibrary.AllInstalledGames);

            lock (_gameArtworkLock)
            {
                AllInstalledGamesInAllLibraries = games;
                Program.AppGameList = games;
                _gameArtwork.Clear();
                GamesImagesLoaded = false;
            }

            GetGamesWithBitmaps();
            GamesLoaded = true;

            return true;
        }

        public static void RefreshGameBitmaps()
        {
            GetGamesWithBitmaps();
        }

        internal static IReadOnlyList<Game> GetGamesWithBitmaps()
        {
            lock (_gameArtworkLock)
            {
                List<Game> games = AllInstalledGamesInAllLibraries;
                Dictionary<GameArtworkKey, GameArtwork> currentArtwork = new();
                foreach (Game game in games)
                {
                    List<string> directoryIcons = GetGameDirectoryIcons(game, out bool cacheable);
                    cacheable &= TryGetArtworkSource(game.IconPath, out ArtworkSource icon)
                        & TryGetArtworkSource(game.ExePath, out ArtworkSource executable);
                    List<string> iconSources = new List<string>();
                    foreach (string path in directoryIcons)
                    {
                        cacheable &= TryGetArtworkSource(path, out ArtworkSource source);
                        iconSources.Add($"{source.Path}|{source.Length}|{source.LastWriteTimeUtc.Ticks}");
                    }
                    GameArtworkKey key = new(game.GameLibraryType, game.Id, game.Name, game.IsPackagedArtwork,
                        icon, executable, String.Join("\n", iconSources));
                    if (!cacheable || (!_gameArtwork.TryGetValue(key, out GameArtwork artwork)
                        && !currentArtwork.TryGetValue(key, out artwork)))
                    {
                        artwork = BuildGameArtwork(game, directoryIcons);
                    }

                    game.GameBitmap = artwork.Main;
                    game.AvailableGameBitmaps = new List<ShortcutBitmap>(artwork.Choices);
                    game.ArtworkIsTransient = true;
                    game.ArtworkChoicesPending = true;
                    if (cacheable)
                        currentArtwork[key] = artwork;
                }

                _gameArtwork = currentArtwork;
                GamesImagesLoaded = true;
                return games;
            }
        }

        private static List<string> GetGameDirectoryIcons(Game game, out bool cacheable)
        {
            cacheable = true;
            if (String.IsNullOrWhiteSpace(game.Directory))
                return new List<string>();

            try
            {
                string directory = Path.GetFullPath(game.Directory);
                return Directory.EnumerateFiles(directory, "*.ico", SearchOption.TopDirectoryOnly)
                    .Where(path => Path.GetExtension(path).Equals(".ico", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (DirectoryNotFoundException)
            {
                // A game directory can be absent while the launcher is updating or removing it.
                return new List<string>();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                logger.Warn(ex, $"GameLibrary/GetGameDirectoryIcons: Could not inspect the game directory '{game.Directory}' for '{game.Name}'.");
                cacheable = false;
                return new List<string>();
            }
        }

        private static bool TryGetArtworkSource(string path, out ArtworkSource source)
        {
            source = new ArtworkSource(path, -1, default);
            if (string.IsNullOrWhiteSpace(path))
                return true;

            try
            {
                FileInfo file = new FileInfo(path);
                source = new ArtworkSource(path, file.Length, file.LastWriteTimeUtc);
                return true;
            }
            catch (Exception ex) when (ex is FileNotFoundException || ex is DirectoryNotFoundException)
            {
                // Missing icon files are normal; a file appearing later changes the cache key.
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException)
            {
                logger.Warn(ex, $"GameLibrary/TryGetArtworkSource: Could not check game artwork source '{path}'.");
                return false;
            }
        }

        internal static string FindGameIcon(string executable, string installDirectory, params string[] iconPaths)
        {
            List<string> candidates = new(iconPaths);
            if (!String.IsNullOrWhiteSpace(executable))
            {
                candidates.Add(Path.ChangeExtension(executable, ".ico"));
                if (!String.IsNullOrWhiteSpace(installDirectory))
                    candidates.Add(Path.Combine(installDirectory, Path.GetFileNameWithoutExtension(executable) + ".ico"));
            }

            string bestPath = null;
            long bestArea = 0;
            int bestPriority = 0;
            bool bestUnplated = false;
            HashSet<string> inspectedPaths = new(StringComparer.OrdinalIgnoreCase);
            void Consider(string path)
            {
                if (!inspectedPaths.Add(path))
                    return;
                List<ShortcutBitmap> images = ImageUtils.GetMeAllBitmapsFromFile(path);
                try
                {
                    foreach (ShortcutBitmap image in images)
                    {
                        long area = (long)image.Size.Width * image.Size.Height;
                        bool unplated = path.EndsWith("_altform-unplated.png", StringComparison.OrdinalIgnoreCase);
                        int priority = AppLibrary.GetUWPLogoPriority(image);
                        if (priority > bestPriority || (priority == bestPriority &&
                            (area > bestArea || (area == bestArea && unplated && !bestUnplated))))
                        {
                            bestPath = path;
                            bestPriority = priority;
                            bestArea = area;
                            bestUnplated = unplated;
                        }
                    }
                }
                finally
                {
                    foreach (var image in images.Select(bitmap => bitmap.Image).Distinct())
                        image?.Dispose();
                }
            }

            foreach (string candidate in candidates.Where(path => !String.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string path = System.Text.RegularExpressions.Regex.Replace(candidate.Trim(), @",\s*-?\d+$", "").Trim('"');
                    path = Environment.ExpandEnvironmentVariables(path);
                    if (!Path.IsPathFullyQualified(path))
                        path = Path.Combine(installDirectory ?? Path.GetDirectoryName(executable) ?? "", path);
                    path = Path.GetFullPath(path);
                    if (String.Equals(path, executable, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (File.Exists(path))
                        Consider(path);

                    // A packaged app can ship a targetsize logo alongside its base PNG.
                    string directory = Path.GetDirectoryName(path);
                    if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(directory))
                        continue;
                    foreach (string variant in Directory.EnumerateFiles(directory, Path.GetFileNameWithoutExtension(path) + ".*.png"))
                    {
                        if (!System.Text.RegularExpressions.Regex.IsMatch(variant,
                            @"\.(?:scale-[0-9]+|targetsize-[0-9]+(?:_altform-unplated)?|altform-unplated_targetsize-256)\.png$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                            continue;
                        Consider(variant);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                    ex is NotSupportedException || ex is System.Security.SecurityException)
                {
                    logger.Warn(ex, $"GameLibrary/FindGameIcon: Could not inspect icon {candidate} for {executable}.");
                }
            }
            // Optional game-owned icon files may be absent; embedded executable icons remain the fallback.
            return bestPath ?? executable;
        }

        internal static void AddArtworkPaths(Game game, string installDirectory, params string[] candidates)
        {
            foreach (string candidate in candidates.Where(path => !String.IsNullOrWhiteSpace(path)))
            {
                try
                {
                    string path = System.Text.RegularExpressions.Regex.Replace(candidate.Trim(), @",\s*-?\d+$", "").Trim('"');
                    path = Environment.ExpandEnvironmentVariables(path);
                    if (!Path.IsPathFullyQualified(path))
                        path = Path.Combine(installDirectory ?? "", path);
                    path = Path.GetFullPath(path);
                    if (File.Exists(path))
                        game.ArtworkPaths.Add(path);
                    string directory = Path.GetDirectoryName(path);
                    if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(directory))
                        continue;
                    string basename = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(path),
                        @"\.(?:scale-\d+|targetsize-\d+(?:_altform-unplated)?|altform-unplated_targetsize-\d+)$", "",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    game.ArtworkPaths.AddRange(Directory.EnumerateFiles(directory, basename + ".*.png")
                        .Where(variant => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileNameWithoutExtension(variant),
                            "^" + System.Text.RegularExpressions.Regex.Escape(basename) +
                            @"\.(?:scale-\d+|targetsize-\d+(?:_altform-unplated)?|altform-unplated_targetsize-\d+)$",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        .OrderBy(variant => variant, StringComparer.OrdinalIgnoreCase));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                    ex is NotSupportedException || ex is System.Security.SecurityException)
                {
                    logger.Warn(ex, $"GameLibrary/AddArtworkPaths: Could not inspect artwork '{candidate}' for '{game.Name}'.");
                }
            }
        }

        private static GameArtwork BuildGameArtwork(Game game, List<string> directoryIcons)
        {
            if (!String.IsNullOrWhiteSpace(game.ExePath))
                AddArtworkPaths(game, game.Directory, Path.ChangeExtension(game.ExePath, ".ico"));
            ShortcutBitmap? selected = null;
            int selectedCategory = -1;
            int count = 0;
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> directoryIconPaths = new HashSet<string>(directoryIcons, StringComparer.OrdinalIgnoreCase);
            foreach (string path in new[] { game.IconPath, game.ExePath }.Concat(game.ArtworkPaths).Concat(directoryIcons))
            {
                if (String.IsNullOrWhiteSpace(path) || !paths.Add(path) || !File.Exists(path))
                    continue;
                List<ShortcutBitmap> images = ImageUtils.GetMeAllBitmapsFromFile(path);
                count += images.Count;
                List<ShortcutBitmap> candidates = images.Where(image =>
                    image.Image != null && image.Size.Width > 1 && image.Size.Height > 1).ToList();
                ShortcutBitmap? preferred = selected;
                if (game.IsPackagedArtwork)
                {
                    if (selected.HasValue)
                        candidates.Insert(0, selected.Value);
                    if (candidates.Count > 0)
                        preferred = AppLibrary.GetPreferredUWPBitmap(candidates);
                }
                else
                {
                    bool directoryIcon = directoryIconPaths.Contains(path);
                    foreach (ShortcutBitmap candidate in candidates)
                    {
                        int category = !directoryIcon ? 1 :
                            candidate.Size.Width == candidate.Size.Height && candidate.Size.Width >= 128 ? 2 : 0;
                        if (category > selectedCategory)
                        {
                            preferred = candidate;
                            selectedCategory = category;
                        }
                        else if (category == selectedCategory)
                        {
                            if (category == 2)
                            {
                                long area = (long)candidate.Size.Width * candidate.Size.Height;
                                long preferredArea = (long)preferred.Value.Size.Width * preferred.Value.Size.Height;
                                string candidateName = Path.GetFileNameWithoutExtension(candidate.Source);
                                string preferredName = Path.GetFileNameWithoutExtension(preferred.Value.Source);
                                string executableName = Path.GetFileNameWithoutExtension(game.ExePath);
                                bool candidateMatches = String.Equals(candidateName, game.Name, StringComparison.OrdinalIgnoreCase) ||
                                    String.Equals(candidateName, executableName, StringComparison.OrdinalIgnoreCase);
                                bool preferredMatches = String.Equals(preferredName, game.Name, StringComparison.OrdinalIgnoreCase) ||
                                    String.Equals(preferredName, executableName, StringComparison.OrdinalIgnoreCase);
                                if (area > preferredArea || (area == preferredArea &&
                                    (candidateMatches && !preferredMatches || candidateMatches == preferredMatches &&
                                    StringComparer.OrdinalIgnoreCase.Compare(candidate.Source, preferred.Value.Source) < 0)))
                                    preferred = candidate;
                            }
                            else
                            {
                                preferred = ImageUtils.GetPreferredGameBitmap(new[] { preferred.Value, candidate });
                            }
                        }
                    }
                }
                if (preferred.HasValue)
                {
                    if (selected.HasValue && selected.Value.UUID != preferred.Value.UUID)
                        selected.Value.Image?.Dispose();
                    selected = preferred;
                }
                foreach (ShortcutBitmap image in images)
                    if (!selected.HasValue || image.UUID != selected.Value.UUID)
                        image.Image?.Dispose();
            }

            if (!selected.HasValue)
            {
                var (image, name) = game.GameLibraryType switch
                {
                    SupportedGameLibraryType.Steam => (Properties.Resources.Steam, "Steam Icon"),
                    SupportedGameLibraryType.Uplay => (Properties.Resources.Uplay, "Ubisoft Connect Icon"),
                    SupportedGameLibraryType.Origin => (Properties.Resources.Origin, "EA App Icon"),
                    SupportedGameLibraryType.Epic => (Properties.Resources.Epic, "Epic Icon"),
                    SupportedGameLibraryType.GOG => (Properties.Resources.GOG, "GOG Icon"),
                    _ => (Properties.Resources.displaymagician.ToBitmap(), "DisplayMagician Icon"),
                };
                selected = ImageUtils.CreateShortcutBitmap(image, name, game.ExePath);
            }

            logger.Debug($"GameLibrary/BuildGameArtwork: Selected {selected.Value.Size.Width}x{selected.Value.Size.Height} from {count} images for {game.GameLibraryType} game '{game.Name}' ({game.Id}).");
            return new GameArtwork(selected.Value, new[] { selected.Value });
        }

        internal static List<ShortcutBitmap> LoadGameArtworkChoices(Game game)
        {
            List<ShortcutBitmap> images = new List<ShortcutBitmap>();
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string path in new[] { game.IconPath, game.ExePath }.Concat(game.ArtworkPaths).Concat(GetGameDirectoryIcons(game, out _)))
                if (!String.IsNullOrWhiteSpace(path) && paths.Add(path) && File.Exists(path))
                    images.AddRange(ImageUtils.GetMeAllBitmapsFromFile(path));
            if (images.Count == 0 && game.GameBitmap.Image != null)
                images.Add(game.GameBitmap);
            return images;
        }

        public static Game GetAnyGameById(string gameId) => GetGameById(SupportedGameLibraryType.Unknown, gameId);

        public static Game GetGameById(SupportedGameLibraryType library, string gameId)
        {
            if (string.IsNullOrWhiteSpace(gameId) || AllInstalledGamesInAllLibraries == null)
                return null;

            Game game = AllInstalledGamesInAllLibraries.FirstOrDefault(candidate =>
                (library == SupportedGameLibraryType.Unknown || candidate.GameLibraryType == library)
                && string.Equals(candidate.Id, gameId, StringComparison.OrdinalIgnoreCase));
            if (game == null && (library == SupportedGameLibraryType.Origin || library == SupportedGameLibraryType.Unknown))
                game = AllInstalledGamesInAllLibraries.OfType<OriginGame>().FirstOrDefault(candidate => candidate.MatchesOfferId(gameId));
            if (game == null)
                logger.Info($"GameLibrary/GetGameById: Could not find game {gameId} in {library}.");
            return game;
        }

        #endregion

    }

    [global::System.Serializable]
    public class GameLibraryException : Exception
    {
        public GameLibraryException() { }
        public GameLibraryException(string message) : base(message) { }
        public GameLibraryException(string message, Exception inner) : base(message, inner) { }
    }

}