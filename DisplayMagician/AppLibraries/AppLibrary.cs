using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Xml.Linq;
using DisplayMagician;
using DisplayMagician.GameLibraries;
using DisplayMagician.Processes;
using Newtonsoft.Json;
using Windows.ApplicationModel.Core;
using Windows.System;

namespace DisplayMagician.AppLibraries
{
    public enum SupportedAppLibraryType
    {
        Unknown = 0,
        LocalInstalledApp = 1,
        LocalUWPApp = 2
    }

    public class AppLibrary
    {

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private static readonly object _appLoadLock = new object();
        private static volatile bool _appsLoaded;

        #region Class Properties

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "The public catalog accepts replacement snapshots across application libraries.")]
        public static List<App> AllInstalledAppsInAllLibraries { get; set; } = new List<App>();
        public static bool AppsLoaded { get => _appsLoaded; set => _appsLoaded = value; }

        public static bool AppImagesLoaded { get; set; } = false;

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Application libraries can replace their own discovery results.")]
        public virtual List<App> AllInstalledApps { get; set; }

        public virtual int InstalledAppCount { get; set; }

        public virtual string AppLibraryName { get; set; }

        public virtual SupportedAppLibraryType AppLibraryType { get; set; }
        
        public virtual string AppLibraryExe { get; set; }

        public virtual string AppLibraryPath { get; set; }

        public virtual bool IsAppLibraryInstalled { get; set; }

        public virtual bool IsRunning { get; set; }

        public virtual bool IsUpdating { get; set; }

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "Application libraries supply their own process names through this virtual setter.")]
        public virtual List<string> AppLibraryProcesses { get; set; }
        #endregion

        #region Class Methods
        public virtual bool AddApp(App app)
        {
            return false;
        }

        public virtual bool RemoveApp(App app)
        {
            return false;
        }

        public virtual bool RemoveAppById(string appId)
        {
            return false;
        }

        public virtual bool RemoveApp(string appNameOrId)
        {
            return false;
        }

        public virtual bool ContainsApp(App app)
        {
            return false;
        }

        public virtual bool ContainsAppById(string appId)
        {
            return false;
        }

        public virtual bool ContainsApp(string appNameOrId)
        {
            return false;
        }


        public virtual App GetApp(string appNameOrId)
        {
            return null;
        }

        public virtual App GetAppById(string appId)
        {
            return null;
        }

        public virtual bool LoadInstalledApps()
        {           
            return false;
        }

        public virtual List<Process> StartApp(App App, string AppArguments = "", ProcessPriority processPriority = ProcessPriority.Normal)
        {
            return null;
        }

        public virtual bool StopApp(App App)
        {
            return false;
        }
        public virtual bool AppIsRunning(App App)
        {
            return false;
        }

        public static App GetAnyAppById(string appId)
        {
            List<App> installedApps = AllInstalledAppsInAllLibraries;
            if (installedApps == null || string.IsNullOrWhiteSpace(appId))
                return null;

            App appToUse = null;
            foreach (App app in installedApps)
            {
                if (string.Equals(app.Id, appId, StringComparison.Ordinal))
                {
                    appToUse = app;
                    break;
                }
            }

            if (appToUse is App)
            {
                logger.Info($"AppLibrary/GetAppById: Found App {appToUse.Name} from ID {appId}");
                if (File.Exists(appToUse.ExePath))
                {
                    logger.Trace($"AppLibrary/GetAppById: App {appToUse.Name} executable {appToUse.ExePath} exists so we know it is still installed. Returning appToUse");
                    return appToUse;
                }                
            }
            else
            {
                logger.Info($"AppLibrary/GetAppById: Didn't find App from ID {appId}");
                
            }
            return appToUse;
        }

        public static bool LoadAppsInBackground() => LoadInstalledApps(forceRefresh: true);

        internal static bool EnsureAppsLoaded() => LoadInstalledApps(forceRefresh: false);

        private static bool LoadInstalledApps(bool forceRefresh)
        {
            lock (_appLoadLock)
            {
                if (!forceRefresh && AppsLoaded)
                    return true;

                try
                {
                    LocalLibrary localLibrary = LocalLibrary.GetLibrary();
                    localLibrary.AllInstalledApps.Clear();
                    if (!localLibrary.IsAppLibraryInstalled || !localLibrary.LoadInstalledApps())
                    {
                        logger.Warn("AppLibrary/LoadInstalledApps: Could not load the local application catalog.");
                        return false;
                    }

                    // Share the completed catalog with the UI and shortcut runner.
                    List<App> installedApps = new List<App>(localLibrary.AllInstalledApps);
                    AllInstalledAppsInAllLibraries = installedApps;
                    Program.AppAppList = installedApps;
                    AppsLoaded = true;
                    logger.Info($"AppLibrary/LoadInstalledApps: Found {installedApps.Count} locally installed apps.");
                    return true;
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "AppLibrary/LoadInstalledApps: Could not load installed applications.");
                    return false;
                }
            }
        }

        internal static int GetUWPLogoPriority(ShortcutBitmap bitmap)
        {
            if (bitmap.Image == null || bitmap.Image.Width != bitmap.Image.Height ||
                (bitmap.Image.Width != 256 && bitmap.Image.Width != 512) ||
                !System.Text.RegularExpressions.Regex.IsMatch(bitmap.Source ?? "",
                    @"\.(?:targetsize-(?:256|512)(?:_altform-unplated)?|altform-unplated_targetsize-(?:256|512))\.png$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return 0;
            int size = bitmap.Image.Width;
            if (bitmap.Source.IndexOf($"targetsize-{size}", StringComparison.OrdinalIgnoreCase) < 0)
                return 0;
            return (size == 512 ? 3 : 1) +
                (bitmap.Source.EndsWith($".targetsize-{size}.png", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        }

        internal static ShortcutBitmap GetPreferredUWPBitmap(List<ShortcutBitmap> bitmaps)
        {
            ShortcutBitmap? preferred = null;
            int bestPriority = 0;
            foreach (ShortcutBitmap bitmap in bitmaps)
            {
                int priority = GetUWPLogoPriority(bitmap);
                if (priority > bestPriority)
                {
                    preferred = bitmap;
                    bestPriority = priority;
                }
            }
            return preferred ?? ImageUtils.GetPreferredGameBitmap(bitmaps);
        }

        public static void RefreshAppBitmaps()
        {
            foreach (App app in AllInstalledAppsInAllLibraries)
            {
                bool isUwp = app.AppLibraryType == SupportedAppLibraryType.LocalUWPApp;
                List<ShortcutBitmap> bitmaps = new List<ShortcutBitmap>();
                // UWP discovery supplies the actual app-entry logo; explorer.exe is only its launch host.
                if (isUwp && app.AvailableAppBitmaps != null)
                    bitmaps.AddRange(app.AvailableAppBitmaps);
                if (File.Exists(app.IconPath))
                    foreach (ShortcutBitmap bitmap in ImageUtils.GetMeAllBitmapsFromFile(app.IconPath))
                    {
                        bool duplicate = isUwp && bitmaps.Exists(existing =>
                            String.Equals(existing.Source, bitmap.Source, StringComparison.OrdinalIgnoreCase) &&
                            existing.Size == bitmap.Size && existing.Image != null &&
                            ImageUtils.ImagesAreEqual(existing.Image, bitmap.Image));
                        if (duplicate)
                            bitmap.Image.Dispose();
                        else
                            bitmaps.Add(bitmap);
                    }
                if (!isUwp && File.Exists(app.ExePath) && !String.Equals(app.ExePath, app.IconPath, StringComparison.OrdinalIgnoreCase))
                    bitmaps.AddRange(ImageUtils.GetMeAllBitmapsFromFile(app.ExePath));
                if (bitmaps.Count == 0 && app.AvailableAppBitmaps != null)
                    bitmaps.AddRange(app.AvailableAppBitmaps);

                if (bitmaps.Count == 0)
                {
                    ShortcutBitmap bm = new ShortcutBitmap();
                    if (app.AppLibraryType == SupportedAppLibraryType.LocalInstalledApp || isUwp)
                    {
                        bm = ImageUtils.CreateShortcutBitmap(Properties.Resources.exe, "Exe Icon", app.ExePath, 0);
                    }
                    else
                    {
                        bm = ImageUtils.CreateShortcutBitmap(Properties.Resources.displaymagician.ToBitmap(), "DisplayMagician Icon", app.ExePath, 0);
                    }
                    bitmaps.Add(bm);
                }
                app.AvailableAppBitmaps = bitmaps;
                app.AppBitmap = isUwp ? GetPreferredUWPBitmap(bitmaps) : ImageUtils.GetPreferredGameBitmap(bitmaps);
                app.ArtworkIsTransient = true;
                logger.Trace($"AppLibrary/RefreshAppBitmaps: Selected {app.AppBitmap.Size.Width}x{app.AppBitmap.Size.Height} artwork for {app.Name} from {bitmaps.Count} images.");
            }
            AppImagesLoaded = true;
        }



        #endregion

    }

    [global::System.Serializable]
    public class AppLibraryException : Exception
    {
        public AppLibraryException() { }
        public AppLibraryException(string message) : base(message) { }
        public AppLibraryException(string message, Exception inner) : base(message, inner) { }
        public AppLibraryException(string message, Exception inner, string appLibraryName) : base(message + " AppLibrary: " + appLibraryName, inner) { }
    }

}
