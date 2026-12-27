using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;
using Windows.ApplicationModel;
using Windows.Management.Deployment;
using IWshRuntimeLibrary;
using System.Windows.Forms;
using static System.Windows.Forms.LinkLabel;
using Windows.ApplicationModel.Core;
using System.Windows.Media.Imaging;
using System.Drawing;
using System.Web;
//using DisplayMagician.GameLibraries.SteamAppInfoParser;

namespace DisplayMagician.AppLibraries
{

    public enum InstalledAppType : UInt32
    {
        InstalledProgram = 0,
        UWP = 1,
    }

    class InstalledProgram
    {

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public string Path { get; set; } = "";
        public string Arguments { get; set; } = "";
        public string IconPath { get; set; } = "";
        //public int IconIndex { get; set; }
        public string WorkDir { get; set; } = "";
        public string Name { get; set; } = "";
        public string AppId { get; set; } = "";

        public InstalledAppType AppType { get; set; } = InstalledAppType.InstalledProgram;

        public string FamilyName { get; set; } = "";

        public AppListEntry AppListEntry { get; set; } = null;

        public Package AppPackage { get; set; } = null;

        public ShortcutBitmap Logo { get; set; }

        public List<ShortcutBitmap> AllLogos { get; set; } = null;

        public override string ToString()
        {
            return Name;
        }


        public static async Task<List<InstalledProgram>> GetExecutablesFromFolder(string path, SearchOption searchOption, CancellationTokenSource cancelToken = null)
        {
            return await Task.Run(() =>
            {
                var execs = new List<InstalledProgram>();
                var files = new SafeFileEnumerator(path, "*.*", SearchOption.AllDirectories);

                foreach (var file in files)
                {
                    if (cancelToken?.IsCancellationRequested == true)
                    {
                        return null;
                    }

                    if (file.Attributes.HasFlag(FileAttributes.Directory))
                    {
                        continue;
                    }

                    if (UninstallProgram.IsFileUninstaller(file.Name))
                    {
                        continue;
                    }

                    if (String.IsNullOrEmpty(file.Extension))
                    {
                        continue;
                    }

                    if (file.Extension.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true ||
                        file.Extension.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) == true ||
                        file.Extension.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) == true)
                    {
                        execs.Add(GetProgramData(file.FullName));
                    }
                }

                return execs;
            });
        }

        public static InstalledProgram GetProgramData(string filePath)
        {
            var file = new FileInfo(filePath);
            if (file.Extension?.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) == true)
            {
                var versionInfo = FileVersionInfo.GetVersionInfo(file.FullName);
                var programName = !string.IsNullOrEmpty(versionInfo.ProductName?.Trim()) ? versionInfo.ProductName : new DirectoryInfo(System.IO.Path.GetDirectoryName(file.FullName)).Name;
                return new InstalledProgram
                {
                    Path = file.FullName,
                    IconPath = file.FullName,
                    WorkDir = System.IO.Path.GetDirectoryName(file.FullName),
                    Arguments = "",
                    Name = programName,
                    AppId = $"FromProgramData_{programName}",
                    AppType = InstalledAppType.InstalledProgram,
                    FamilyName = "",
                    AppListEntry = null,
                    AppPackage = null,
                };
            }
            else if (file.Extension?.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) == true)
            {
                var data = GetLnkShortcutData(file.FullName);
                var name = System.IO.Path.GetFileNameWithoutExtension(file.Name);
                if (System.IO.File.Exists(data.Path))
                {
                    var versionInfo = FileVersionInfo.GetVersionInfo(data.Path);
                    name = !string.IsNullOrEmpty(versionInfo.ProductName?.Trim()) ? versionInfo.ProductName : System.IO.Path.GetFileNameWithoutExtension(file.FullName);
                }

                var program = new InstalledProgram
                {
                    Path = data.Path,
                    WorkDir = data.WorkDir,
                    Arguments = data.Arguments,
                    Name = name,
                    AppId = $"FromProgramData_{name}",
                    AppType = InstalledAppType.InstalledProgram,
                    FamilyName = "",
                    AppListEntry = null,
                    AppPackage = null,
                };

                if (!String.IsNullOrEmpty(data.IconPath))
                {
                    var reg = Regex.Match(data.IconPath, @"^(.+),(\d+)$");
                    if (reg.Success)
                    {
                        program.IconPath = reg.Groups[1].Value;
                        //program.IconIndex = int.Parse(reg.Groups[2].Value);
                    }
                    else
                    {
                        program.IconPath = data.IconPath;
                    }
                }
                else
                {
                    program.IconPath = data.Path;
                }

                return program;
            }
            else if (file.Extension?.EndsWith(".bat", StringComparison.OrdinalIgnoreCase) == true)
            {
                return new InstalledProgram
                {
                    Path = file.FullName,
                    Name = System.IO.Path.GetFileNameWithoutExtension(file.FullName),
                    WorkDir = System.IO.Path.GetDirectoryName(file.FullName),
                    AppId = $"FromProgramData_{System.IO.Path.GetFileNameWithoutExtension(file.FullName)}",
                    Arguments = "",
                    IconPath = file.FullName,
                    AppType = InstalledAppType.InstalledProgram,
                    FamilyName = "",
                    AppListEntry = null,
                    AppPackage = null,
                };
            }

            throw new NotSupportedException("Only exe, bat and lnk files are supported.");
        }

        public static void CreateShortcut(string executablePath, string arguments, string iconPath, string shortcutPath)
        {
            var shell = new IWshRuntimeLibrary.WshShell();
            var link = (IWshRuntimeLibrary.IWshShortcut)shell.CreateShortcut(shortcutPath);
            link.TargetPath = executablePath;
            link.WorkingDirectory = System.IO.Path.GetDirectoryName(executablePath);
            link.Arguments = arguments;
            link.IconLocation = string.IsNullOrEmpty(iconPath) ? executablePath + ",0" : iconPath;
            link.Save();
        }

        public static InstalledProgram GetLnkShortcutData(string lnkPath)
        {
            var shell = new IWshRuntimeLibrary.WshShell();
            var link = (IWshRuntimeLibrary.IWshShortcut)shell.CreateShortcut(lnkPath);
            string iconLocation;
            if (!String.IsNullOrWhiteSpace(link.IconLocation))
            {
                if (Regex.IsMatch(link.IconLocation, @"^,\d+$"))
                {
                    // This is an empty shortcut path, so we need to use the target path instead
                    iconLocation = link.TargetPath;
                }
                else if (Regex.IsMatch(link.IconLocation, @",\d+$"))
                {
                    // This is a shortcut path, so we need to remove the icon number from the end
                    Match myMatches = Regex.Match(link.IconLocation, @"^(.*?),\d+$");
                    if (myMatches.Success)
                    {
                        iconLocation = myMatches.Groups[1].Value;
                    }
                    else
                    {
                        iconLocation = link.TargetPath;
                    }
                }
                else
                {
                    iconLocation = link.IconLocation;
                }
            }
            else
            {
                iconLocation = link.TargetPath;
            }


            return new InstalledProgram()
            {
                Path = link.TargetPath,
                IconPath = iconLocation,
                Arguments = link.Arguments,
                WorkDir = link.WorkingDirectory,
                Name = link.FullName,
                AppId = $"FromLink_{link.FullName}",
                AppType = InstalledAppType.InstalledProgram,
                FamilyName = "",
                AppListEntry = null,
                AppPackage = null,
            };
        }

        public static async Task<List<InstalledProgram>> GetShortcutProgramsFromFolderAsync(string path, CancellationTokenSource cancelToken = null)
        {
            
            var folderExceptions = new string[]
            {
                @"\Accessibility\",
                @"\Accessories\",
                @"\Administrative Tools\",
                @"\Maintenance\",
                @"\StartUp\",
                @"\Windows ",
                @"\Microsoft ",
            };

            var pathExceptions = new string[]
            {
                @"\system32\",
                @"\windows\",
            };

            var shell = new IWshRuntimeLibrary.WshShell();
            var apps = new List<InstalledProgram>();
            var shortcuts = new SafeFileEnumerator(path, "*.lnk", SearchOption.AllDirectories);

            foreach (var shortcut in shortcuts)
            {
                // Finish if this task is cancelled
                if (cancelToken?.IsCancellationRequested == true)
                {
                    return null;
                }

                // Skip this shortcut if it's a directory
                if (shortcut.Attributes.HasFlag(FileAttributes.Directory))
                {
                    continue;
                }

                // Get the link filename
                var fileName = shortcut.Name;
                var Directory = System.IO.Path.GetDirectoryName(shortcut.FullName);

                // Skip the folders we want to ignore
                if (folderExceptions.FirstOrDefault(a => shortcut.FullName.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0) != null)
                {
                    continue;
                }

                // Parse the link file to get access to the settings in it.
                var link = (IWshRuntimeLibrary.IWshShortcut)shell.CreateShortcut(shortcut.FullName);
                var target = link.TargetPath;

                // Skip the paths we don't want to process.
                if (pathExceptions.FirstOrDefault(a => target.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0) != null)
                {
                    continue;
                }

                // Ignore uninstallers
                if (UninstallProgram.IsFileUninstaller(System.IO.Path.GetFileName(target)))
                {
                    continue;
                }

                // Ignore duplicates
                if (apps.FirstOrDefault(a => a.Path == target) != null)
                {
                    continue;
                }

                // Ignore non-application links
                if (System.IO.Path.GetExtension(target) != ".exe")
                {
                    continue;
                }

                string iconLocation;
                if (!String.IsNullOrWhiteSpace(link.IconLocation))
                {
                    if (Regex.IsMatch(link.IconLocation, @"^,\d+$"))
                    {
                        // This is an empty shortcut path, so we need to use the target path instead
                        iconLocation = link.TargetPath;
                    }
                    else if (Regex.IsMatch(link.IconLocation, @",\d+$"))
                    {
                        // This is a shortcut path, so we need to remove the icon number from the end
                        Match myMatches = Regex.Match(link.IconLocation, @"^(.*?),\d+$");
                        if (myMatches.Success)
                        {
                            iconLocation = myMatches.Groups[1].Value;
                        }
                        else
                        {
                            iconLocation = link.TargetPath;
                        }
                    }                        
                }
                else
                {
                    iconLocation = link.TargetPath;
                }

                if (System.IO.File.Exists(link.IconLocation))
                {
                    iconLocation = link.IconLocation;
                }
                else
                {
                    iconLocation = link.TargetPath;
                }


                string workingDir = link.WorkingDirectory;
                if (link.WorkingDirectory == null || String.IsNullOrWhiteSpace(link.WorkingDirectory) || !System.IO.File.Exists(link.WorkingDirectory))
                {
                    workingDir = System.IO.Path.GetDirectoryName(target);
                }

                List<ShortcutBitmap> allLogos = ImageUtils.GetMeAllBitmapsFromFile(DecodeIndirectFolders(iconLocation));

                var app = new InstalledProgram()
                {
                    Path = DecodeIndirectFolders(target),
                    IconPath = DecodeIndirectFolders(iconLocation),
                    Name = System.IO.Path.GetFileNameWithoutExtension(shortcut.Name),
                    WorkDir = DecodeIndirectFolders(workingDir),
                    AppId = $"FromFolder_{System.IO.Path.GetFileNameWithoutExtension(shortcut.Name)}",
                    Logo = ImageUtils.GetMeLargestAvailableBitmap(allLogos),
                    AllLogos = allLogos,
                    Arguments = "",
                    AppType = InstalledAppType.InstalledProgram,
                    FamilyName = "",
                    AppListEntry = null,
                    AppPackage = null,
                };

                apps.Add(app);
            }

            return apps;            
        }

        public static List<InstalledProgram> GetInstalledPrograms(CancellationTokenSource cancelToken = null)
        {
            var apps = new List<InstalledProgram>();

            // Get apps from All Users
            string allPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs");
            List<InstalledProgram> allApps = GetShortcutProgramsFromFolderAsync(allPath, cancelToken).GetAwaiter().GetResult();
            if (cancelToken?.IsCancellationRequested == true)
            {
                return null;
            }
            else
            {
                apps.AddRange(allApps);
            }

            // Get current user apps
            string userPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs");
            List<InstalledProgram> userApps = GetShortcutProgramsFromFolderAsync(userPath, cancelToken).GetAwaiter().GetResult();
            if (cancelToken?.IsCancellationRequested == true)
            {
                return null;
            }
            else
            {
                apps.AddRange(userApps);
            }

            return apps;
        }

        private static List<ShortcutBitmap> GetUWPAppLogos(string installDirectory, string appUserModelId, string packageLogoPath)
        {
            List<string> logoPaths = new List<string>();
            try
            {
                XDocument manifest = XDocument.Load(System.IO.Path.Combine(installDirectory, "AppxManifest.xml"));
                string applicationId = appUserModelId.Substring(appUserModelId.LastIndexOf('!') + 1);
                XElement applications = manifest.Root?.Elements().FirstOrDefault(element => element.Name.LocalName == "Applications");
                XElement application = applications?.Elements().FirstOrDefault(element =>
                    element.Name.LocalName == "Application" && element.Attribute("Id")?.Value == applicationId);
                if (application == null)
                    logger.Warn($"InstalledProgram/GetUWPAppLogos: No matching application in the manifest for {appUserModelId} at {installDirectory}.");
                else
                {
                    XElement visuals = application.Elements().FirstOrDefault(element => element.Name.LocalName == "VisualElements");
                    if (visuals != null)
                    {
                        logoPaths.AddRange(visuals.Attributes().Where(attribute =>
                            attribute.Name.LocalName == "Logo" || attribute.Name.LocalName == "SmallLogo" ||
                            Regex.IsMatch(attribute.Name.LocalName, @"^Square\d+x\d+Logo$")).Select(attribute => attribute.Value));
                        XElement tile = visuals.Elements().FirstOrDefault(element => element.Name.LocalName == "DefaultTile");
                        if (tile != null)
                            logoPaths.AddRange(tile.Attributes().Where(attribute =>
                                Regex.IsMatch(attribute.Name.LocalName, @"^Square\d+x\d+Logo$")).Select(attribute => attribute.Value));
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException ||
                ex is ArgumentException || ex is NotSupportedException || ex is System.Security.SecurityException)
            {
                logger.Warn(ex, $"InstalledProgram/GetUWPAppLogos: Could not read the manifest for {appUserModelId} at {installDirectory}; retaining other available logos.");
            }
            logoPaths.Add(packageLogoPath);

            List<ShortcutBitmap> logos = new List<ShortcutBitmap>();
            HashSet<string> inspectedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            const string qualifierPattern = @"\.(?:scale-\d+|targetsize-\d+(?:_altform-unplated)?|altform-unplated_targetsize-\d+)$";
            foreach (string logoPath in logoPaths.Where(path => !String.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    string path = System.IO.Path.GetFullPath(System.IO.Path.Combine(installDirectory, logoPath));
                    List<string> candidates = new List<string>();
                    if (System.IO.File.Exists(path))
                        candidates.Add(path);
                    if (System.IO.Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
                    {
                        string directory = System.IO.Path.GetDirectoryName(path);
                        string baseName = Regex.Replace(System.IO.Path.GetFileNameWithoutExtension(path), qualifierPattern, "", RegexOptions.IgnoreCase);
                        // A declared base logo can be absent when only size-qualified assets are installed.
                        if (Directory.Exists(directory))
                        {
                            string basePath = System.IO.Path.Combine(directory, baseName + ".png");
                            if (System.IO.File.Exists(basePath))
                                candidates.Add(basePath);
                            candidates.AddRange(Directory.EnumerateFiles(directory, baseName + ".*.png")
                                .Where(candidate => Regex.IsMatch(System.IO.Path.GetFileNameWithoutExtension(candidate),
                                    "^" + Regex.Escape(baseName) + qualifierPattern, RegexOptions.IgnoreCase))
                                .OrderBy(candidate => candidate, StringComparer.OrdinalIgnoreCase));
                        }
                    }
                    foreach (string candidate in candidates)
                    {
                        if (!inspectedPaths.Add(candidate))
                            continue;
                        foreach (ShortcutBitmap logo in ImageUtils.GetMeAllBitmapsFromFile(candidate))
                        {
                            if (logo.Image != null && logo.Size.Width > 1 && logo.Size.Width == logo.Size.Height)
                                logos.Add(logo);
                            else
                                logo.Image?.Dispose();
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                    ex is NotSupportedException || ex is System.Security.SecurityException)
                {
                    logger.Warn(ex, $"InstalledProgram/GetUWPAppLogos: Could not inspect logo {logoPath} for {appUserModelId}.");
                }
            }
            return logos;
        }

        public static List<InstalledProgram> GetUWPApps()
        {
            var apps = new List<InstalledProgram>();
            if (!Program.AppHasPackageIdentity)
            {
                logger.Warn("InstalledProgram/GetUWPApps: Skipping UWP app enumeration because DisplayMagician is not running with package identity.");
                return apps;
            }

            try
            {
                var manager = new PackageManager();
                IEnumerable<Package> packages = manager.FindPackagesForUser(WindowsIdentity.GetCurrent().User.Value);
                foreach (var package in packages)
                {
                    if (package.IsFramework || package.IsResourcePackage || package.SignatureKind != PackageSignatureKind.Store)
                    {
                        continue;
                    }
                    
                    try
                    {
                        if (package.InstalledLocation == null)
                        {
                            continue;
                        }
                    }
                    catch
                    {
                        // InstalledLocation accessor may throw Win32 exception for unknown reason
                        continue;
                    }

                    try
                    {
                       
                        IReadOnlyList<AppListEntry> applListEntries = (IReadOnlyList<AppListEntry>)package.GetAppListEntries();
                        if (applListEntries.Count == 0)
                        {
                            continue;
                        }
                        string name = "";
                        string aumi = "";

                        // Go through each app entry in the package to add it to the list
                        foreach (AppListEntry entry in applListEntries)
                        {
                            aumi = entry.AppUserModelId;
                            name = entry.DisplayInfo.DisplayName;
                            List<ShortcutBitmap> allLogos = GetUWPAppLogos(package.InstalledLocation.Path, aumi, package.Logo.LocalPath);
                            try
                            {
                                var logoStream = entry.DisplayInfo.GetLogo(new Windows.Foundation.Size(256, 256));
                                var bitmapImage = new BitmapImage();
                                using (var randomAccessStream = logoStream.OpenReadAsync().GetResults())
                                using (var stream = randomAccessStream.AsStream())
                                {
                                    bitmapImage.BeginInit();
                                    bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
                                    bitmapImage.StreamSource = stream;
                                    bitmapImage.EndInit();
                                }
                                ShortcutBitmap entryLogo = ImageUtils.CreateShortcutBitmap(ImageUtils.BitmapImage2Bitmap(bitmapImage),
                                    "Windows app logo", aumi, 0);
                                if (allLogos.Exists(logo => logo.Size == entryLogo.Size && ImageUtils.ImagesAreEqual(logo.Image, entryLogo.Image)))
                                    entryLogo.Image.Dispose();
                                else
                                    allLogos.Insert(0, entryLogo);
                            }
                            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                                ex is NotSupportedException || ex is InvalidOperationException || ex is FormatException ||
                                ex is System.Runtime.InteropServices.ExternalException)
                            {
                                logger.Warn(ex, $"InstalledProgram/GetUWPApps: Could not read the 256x256 app logo for {aumi}; using available package artwork.");
                            }
                            var windowsDirectoryPath = System.Environment.GetFolderPath(System.Environment.SpecialFolder.Windows);

                            if (allLogos.Count == 0)
                            {
                                logger.Warn($"InstalledProgram/GetUWPApps: No usable logos found for {aumi} at {package.InstalledLocation.Path}; using the application placeholder.");
                                allLogos.Add(ImageUtils.CreateShortcutBitmap(new Bitmap(Properties.Resources.exe), "Exe Icon", aumi, 0));
                            }
                            ShortcutBitmap bitmap = ImageUtils.GetMeLargestAvailableBitmap(allLogos);

                            var app = new InstalledProgram()
                            {
                                Name = Utils.NormaliseGameName(name),
                                WorkDir = package.InstalledLocation.Path,
                                Path = $"{windowsDirectoryPath}\\explorer.exe",
                                Arguments = $"shell:AppsFolder\\{aumi}",
                                IconPath = System.IO.File.Exists(bitmap.Source) ? bitmap.Source : package.Logo.LocalPath,
                                Logo = bitmap,
                                AllLogos = allLogos,
                                FamilyName = package.Id.FamilyName,
                                AppId = aumi,
                                AppType = InstalledAppType.UWP,
                                AppListEntry = entry,
                                AppPackage = package,
                            };

                            apps.Add(app);
                        }
                        
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                        ex is NotSupportedException || ex is InvalidOperationException || ex is FormatException ||
                        ex is System.Runtime.InteropServices.ExternalException)
                    {
                        logger.Warn(ex, $"InstalledProgram/GetUWPApps: Could not enumerate apps for package {package.Id.FamilyName}.");
                    }

                    
                }
            }
            catch (Exception e) when (!Debugger.IsAttached)
            {
                logger.Error(e, "Failed to get list of installed UWP apps.");
            }

            return apps;
        }

        public static AppListEntry GetUWPAppListEntryByAUMID(string aumid)
        {
            if (!Program.AppHasPackageIdentity)
            {
                logger.Warn("InstalledProgram/GetUWPAppListEntryByAUMID: Skipping UWP app lookup because DisplayMagician is not running with package identity.");
                return null;
            }

            try
            {
                var manager = new PackageManager();
                IEnumerable<Package> packages = manager.FindPackagesForUser(WindowsIdentity.GetCurrent().User.Value);
                foreach (var package in packages)
                {
                    if (package.IsFramework || package.IsResourcePackage || package.SignatureKind != PackageSignatureKind.Store)
                    {
                        continue;
                    }

                    try
                    {
                        if (package.InstalledLocation == null)
                        {
                            continue;
                        }
                    }
                    catch
                    {
                        // InstalledLocation accessor may throw Win32 exception for unknown reason
                        continue;
                    }

                    try
                    {
                        IReadOnlyList<AppListEntry> applListEntries = (IReadOnlyList<AppListEntry>)package.GetAppListEntries();
                        if (applListEntries.Count == 0)
                        {
                            continue;
                        }
                        foreach (AppListEntry entry in applListEntries)
                        {
                            string aumi = "";

                            aumi = entry.AppUserModelId;
                            if (entry.AppUserModelId.Equals(aumid))
                            {
                                return entry;
                            }
                        }                                               
      
                    }
                    catch (Exception)
                    {
                        return null;
                    }

                }
            }
            catch (Exception e) when (!Debugger.IsAttached)
            {
                logger.Error(e, "Failed to get list of installed UWP apps.");
            }

            return null;
        }

        public static Package GetUWPAppPackageByAUMID(string aumid)
        {
            if (!Program.AppHasPackageIdentity)
            {
                logger.Warn("InstalledProgram/GetUWPAppPackageByAUMID: Skipping UWP package lookup because DisplayMagician is not running with package identity.");
                return null;
            }

            try
            {
                var manager = new PackageManager();
                IEnumerable<Package> packages = manager.FindPackagesForUser(WindowsIdentity.GetCurrent().User.Value);
                foreach (var package in packages)
                {
                    if (package.IsFramework || package.IsResourcePackage || package.SignatureKind != PackageSignatureKind.Store)
                    {
                        continue;
                    }

                    try
                    {
                        if (package.InstalledLocation == null)
                        {
                            continue;
                        }
                    }
                    catch
                    {
                        // InstalledLocation accessor may throw Win32 exception for unknown reason
                        continue;
                    }

                    try
                    {
                        IReadOnlyList<AppListEntry> applListEntries = (IReadOnlyList<AppListEntry>)package.GetAppListEntries();
                        if (applListEntries.Count == 0)
                        {
                            continue;
                        }
                        string aumi = "";

                        var entry = applListEntries[0];
                        aumi = entry.AppUserModelId;
                        if (entry.AppUserModelId.Equals(aumid))
                        {
                            return package;
                        }

                    }
                    catch (Exception)
                    {
                        return null;
                    }

                }
            }
            catch (Exception e) when (!Debugger.IsAttached)
            {
                logger.Error(e, "Failed to get list of installed UWP apps.");
            }

            return null;
        }

        public static bool IsUWPAppRunning(string aumid)
        {
            if (!Program.AppHasPackageIdentity)
            {
                logger.Warn("InstalledProgram/IsUWPAppRunning: Skipping UWP running-state check because DisplayMagician is not running with package identity.");
                return false;
            }

            try
            {
                Package package = GetUWPAppPackageByAUMID(aumid);
                Process process = new Process();
                //if (package.GetAppListEntries())
            }
            catch (Exception e) when (!Debugger.IsAttached)
            {
                logger.Error(e, "Failed to get list of installed UWP apps.");
            }

            return false;
        }

        public static string DecodeIndirectFolders(string indirectPath)
        {
            if (Regex.IsMatch(indirectPath, @"\%(.+?)\%"))
            {
                // This is a special folder variable, so we need to decode it
                Match myMatches = Regex.Match(indirectPath, @"\%(.+?)\%");
                if (myMatches.Success)
                {
                    string specialVariable = myMatches.Groups[1].Value;
                    string replacement = "";
                    if (specialVariable.Equals("ProgramFiles",StringComparison.CurrentCultureIgnoreCase))
                    {
                        replacement = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                        indirectPath = indirectPath.Replace("%ProgramFiles%", replacement);
                    }
                    else if (specialVariable.Equals("ProgramFilesX86", StringComparison.CurrentCultureIgnoreCase))
                    {
                        replacement = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                        indirectPath = indirectPath.Replace("%ProgramFilesX86%", replacement);
                    }
                    else if (specialVariable.Equals("ProgramFiles(x86)", StringComparison.CurrentCultureIgnoreCase))
                    {
                        replacement = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                        indirectPath = indirectPath.Replace("%ProgramFiles(x86)%", replacement);
                    }
                    else if (specialVariable.Equals("CommonProgramFiles", StringComparison.CurrentCultureIgnoreCase))
                    {
                        replacement = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
                        indirectPath = indirectPath.Replace("%CommonProgramFiles%", replacement);
                    }
                    else if (specialVariable.Equals("CommonProgramFilesX86", StringComparison.CurrentCultureIgnoreCase))
                    {
                        replacement = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86);
                        indirectPath = indirectPath.Replace("%CommonProgramFilesX86%", replacement);
                    }
                    else if (specialVariable.Equals("CommonProgramFiles(x86)", StringComparison.CurrentCultureIgnoreCase))
                    {
                        replacement = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86);
                        indirectPath = indirectPath.Replace("%CommonProgramFiles(x86)%", replacement);
                    }
                }
            }
            return indirectPath;
        }

    }
}

