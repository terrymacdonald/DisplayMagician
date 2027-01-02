using Microsoft.Toolkit.Uwp.Notifications;
using DisplayMagicianShared;
using Microsoft.Win32;
using Windows.UI.Notifications;
using NLog;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Text.RegularExpressions;
using System.Text;

namespace DisplayMagician
{ 

    static class Utils
    {
        // 1. Import InteropServices

        /// 2. Declare DownloadsFolder KNOWNFOLDERID
        private static Guid FolderDownloads = new Guid("374DE290-123F-4565-9164-39C4925E467B");
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        private const string ShortcutStatusTag = "shortcut-status";
        private const string ProfileStatusTag = "profile-status";
        private const string MinimisedTag = "dm-minimised";
        internal const string NewMessagesTag = "new-messages";

        internal static void ShowStatusToast(ToastContentBuilder builder, string tag = ShortcutStatusTag)
        {
            if (Program.AppProgramSettings.ShowStatusMessageInActionCenter)
                ShowToast(builder, tag);
        }

        internal static void ShowProfileAlreadyActiveToast(string profileName)
        {
            ShowStatusToast(CreateNotificationToast("Display Profile Already Active",
                $"\"{profileName}\" is already the current display profile."), ProfileStatusTag);
        }

        internal static void ShowProfileAppliedToast(string profileName, ApplyProfileResult result)
        {
            string warning = ProfileRepository.GetApplyWarning(result);
            if (warning != null)
                ShowWarningToast("Display Profile Applied With Warnings", warning, "profile-warning");
            else
                ShowStatusToast(CreateNotificationToast("Display Profile Applied",
                    $"\"{profileName}\" has been applied successfully."), ProfileStatusTag);
        }

        internal static void ShowWarningToast(string title, string message, string tag)
        {
            ShowToast(CreateNotificationToast(title, message), tag);
        }

        private static ToastContentBuilder CreateNotificationToast(string title, string message)
        {
            return new ToastContentBuilder()
                .AddText(title, hintMaxLines: 1)
                .AddText(message)
                .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                .SetToastDuration(ToastDuration.Short);
        }

        private static void ShowToast(ToastContentBuilder builder, string tag, bool suppressPopup = false)
        {
            try
            {
                var document = new Windows.Data.Xml.Dom.XmlDocument();
                document.LoadXml(builder.Content.GetContent());
                var toast = new ToastNotification(document)
                {
                    Tag = tag,
                    SuppressPopup = suppressPopup
                };
                ToastNotificationManagerCompat.CreateToastNotifier().Show(toast);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, $"Utils/ShowToast: Could not show the '{tag}' notification.");
            }
        }

        internal static void ShowMinimisedNotification(bool suppressPopup = false)
        {
            ShowToast(new ToastContentBuilder()
                .AddText("DisplayMagician is minimised...", hintMaxLines: 1)
                .AddText("DisplayMagician will wait in the background until you need it.")
                .AddButton(new ToastButton().SetContent("Open").AddArgument("action", "open").SetBackgroundActivation())
                .AddButton(new ToastButton().SetContent("Exit").AddArgument("action", "exit").SetBackgroundActivation())
                .AddAudio(new Uri("ms-winsoundevent:Notification.Default"), false, true)
                .SetToastDuration(ToastDuration.Short), tag: MinimisedTag, suppressPopup: suppressPopup);
        }

        internal static void ClearRoutineToasts()
        {
            var history = ToastNotificationManagerCompat.History;
            history.Remove(ShortcutStatusTag);
            history.Remove(ProfileStatusTag);
            history.Remove(MinimisedTag);
            history.Remove(NewMessagesTag);
        }

        /// <summary>
        /// Returns the absolute downloads directory specified on the system.
        /// </summary>
        /// <returns></returns>
        public static string GetDownloadsPath()
        {
            if (Environment.OSVersion.Version.Major < 6) throw new NotSupportedException();

            IntPtr pathPtr = IntPtr.Zero;

            try
            {
                int result = SafeNativeMethods.SHGetKnownFolderPath(ref FolderDownloads, 0, IntPtr.Zero, out pathPtr);
                if (result < 0)
                    logger.Warn($"Utils/GetDownloadsPath: SHGetKnownFolderPath failed for Downloads (0x{result:X8}).");
                return Marshal.PtrToStringUni(pathPtr);
            }
            finally
            {
                Marshal.FreeCoTaskMem(pathPtr);
            }
        }

        public static void LoadFormState(Form frm)
        {
            if (frm == null) return;

            bool max = false;
            int width = 0;
            int height = 0;

            if (frm.GetType().Name == "ShortcutLibraryForm")
            {
                max = Program.AppProgramSettings.ShortcutLibraryFormMaximized;
                width = Program.AppProgramSettings.ShortcutLibraryFormWidth;
                height = Program.AppProgramSettings.ShortcutLibraryFormHeight;
            }
            else
            {
                return;
            }

            frm.SuspendLayout();

            frm.StartPosition = FormStartPosition.Manual;

            if (width > 0 && height > 0)
                frm.Size = new Size(width, height);

            CenterInWorkingArea(frm, frm.Owner);

            if (max)
            {
                frm.WindowState = FormWindowState.Maximized;
            }
            else
            {
                frm.WindowState = FormWindowState.Normal;
            }

            frm.ResumeLayout(true);
        }

        public static void SaveFormState(Form frm)
        {
            if (frm == null) return;

            bool max = (frm.WindowState == FormWindowState.Maximized);
            int width;
            int height;

            if (max)
            {
                width = frm.RestoreBounds.Width;
                height = frm.RestoreBounds.Height;
            }
            else
            {
                width = frm.Width;
                height = frm.Height;
            }

            bool changed = false;

            if (frm.GetType().Name == "ShortcutLibraryForm")
            {
                if (Program.AppProgramSettings.ShortcutLibraryFormMaximized != max ||
                    Program.AppProgramSettings.ShortcutLibraryFormWidth != width ||
                    Program.AppProgramSettings.ShortcutLibraryFormHeight != height)
                {
                    Program.AppProgramSettings.ShortcutLibraryFormMaximized = max;
                    Program.AppProgramSettings.ShortcutLibraryFormWidth = width;
                    Program.AppProgramSettings.ShortcutLibraryFormHeight = height;
                    changed = true;
                }
            }

            if (changed)
            {
                Program.AppProgramSettings.SaveSettings();
            }
        }

        public static void ActivateCenteredOnPrimaryScreen(this Form frm)
        {
            if (!(frm is Form))
            {
                logger.Trace($"Utils/ActivateCenteredOnPrimaryScreen: frm passed in is not a Form. Not able to center the form.");
                return;
            }


            CenterOnPrimaryScreen(frm);
            frm.Visible = true;
            frm.Activate();
            //frm.BringToFront();
        }


        public static void ShowCenteredOnPrimaryScreen(this Form frm)
        {
            if (!(frm is Form))
            {
                logger.Trace($"Utils/ShowCenteredOnPrimaryScreen: frm passed in is not a Form. Not able to center the form.");
                return;
            }
            CenterOnPrimaryScreen(frm);
            frm.Show();
        }

        public static void CenterOnPrimaryScreen(this Form frm)
        {
            if (!(frm is Form))
            {
                logger.Trace($"Utils/CenterOnPrimaryScreen: frm passed in is not a Form. Not able to center the form.");
                return;
            }
            CenterInWorkingArea(frm, null);
        }

        internal static void RepositionWindowTree(Form form)
        {
            if (form.IsDisposed || form.Disposing)
                return;

            // Never show or activate a window in response to a background display change.
            if (form.WindowState != FormWindowState.Normal)
            {
                form.Resize -= CenterWhenRestored;
                form.Resize += CenterWhenRestored;
            }
            else if (form.Visible)
            {
                CenterInWorkingArea(form, form.Owner);
            }

            // OwnedForms is a snapshot. Move parents first so dialogs use their updated bounds.
            foreach (Form child in form.OwnedForms)
                RepositionWindowTree(child);
        }

        private static void CenterWhenRestored(object sender, EventArgs e)
        {
            if (sender is not Form form || form.WindowState != FormWindowState.Normal)
                return;

            form.Resize -= CenterWhenRestored;
            if (form.IsHandleCreated && !form.Disposing)
                form.BeginInvoke(() => RepositionWindowTree(form));
        }

        private static void CenterInWorkingArea(Form form, Form owner)
        {
            if (form.WindowState != FormWindowState.Normal)
                return;

            bool useOwner = owner != null && !owner.IsDisposed && owner.Visible && owner.WindowState != FormWindowState.Minimized;
            Screen screen = useOwner ? Screen.FromControl(owner) : Screen.PrimaryScreen;
            if (screen == null || screen.WorkingArea.Width <= 0 || screen.WorkingArea.Height <= 0)
                return;

            Rectangle area = screen.WorkingArea;
            Rectangle anchor = useOwner ? owner.Bounds : area;
            Rectangle target = FitToWorkingArea(form, form.Bounds, area, anchor);
            // Move before resizing across monitors. Windows may rescale the form at the destination DPI.
            if (form.IsHandleCreated && Screen.FromControl(form).DeviceName != screen.DeviceName)
            {
                form.Location = target.Location;
                target = FitToWorkingArea(form, form.Bounds, area, anchor);
            }

            if (form.Bounds != target)
                form.Bounds = target;
        }

        internal static Rectangle FitToWorkingArea(Form form, Rectangle bounds, Rectangle area, Rectangle? centerOn = null)
        {
            if (form.FormBorderStyle is FormBorderStyle.Sizable or FormBorderStyle.SizableToolWindow)
            {
                bounds.Width = Math.Max(form.MinimumSize.Width, Math.Min(bounds.Width, area.Width));
                bounds.Height = Math.Max(form.MinimumSize.Height, Math.Min(bounds.Height, area.Height));
            }

            if (centerOn is Rectangle anchor)
            {
                bounds.X = anchor.Left + (anchor.Width - bounds.Width) / 2;
                bounds.Y = anchor.Top + (anchor.Height - bounds.Height) / 2;
            }

            // If even the minimum size is too large, keep the title bar and top-left corner accessible.
            bounds.X = Math.Clamp(bounds.X, area.Left, Math.Max(area.Left, area.Right - bounds.Width));
            bounds.Y = Math.Clamp(bounds.Y, area.Top, Math.Max(area.Top, area.Bottom - bounds.Height));
            return bounds;
        }

        public static void ShowDialogCentered(this Form frm, Form owner)
        {
            if (!(frm is Form))
            {
                logger.Trace($"Utils/ShowDialogCentered: frm passed in is not a Form. Not able to center the dialog.");
                return;
            }
            if (!(owner is Form))
            {
                logger.Trace($"Utils/ShowDialogCentered: owner passed in is not a Form. Not able to center the dialog.");
                return;
            }
            CenterInWorkingArea(frm, owner);
            frm.ShowDialog(owner);
        }

        public static bool IsWindows11()
        {
            var reg = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var currentBuildStr = reg?.GetValue("CurrentBuild") as string;
            return int.TryParse(currentBuildStr, out int currentBuild) && currentBuild >= 22000;
        }

        public static string NormaliseGameName(this string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }

            var newName = name;
            newName = RemoveTrademarks(newName);
            newName = newName.Replace("_", " ");
            newName = newName.Replace(".", " ");
            newName = newName.Replace('’', '\'');
            newName = RemoveUnlessThatEmptiesTheString(newName, @"\[.*?\]");
            newName = RemoveUnlessThatEmptiesTheString(newName, @"\(.*?\)");
            newName = Regex.Replace(newName, @"\s*:\s*", ": ");
            newName = Regex.Replace(newName, @"\s+", " ");
            if (Regex.IsMatch(newName, @",\s*The$"))
            {
                newName = "The " + Regex.Replace(newName, @",\s*The$", "", RegexOptions.IgnoreCase);
            }

            return newName.Trim();
        }

        public static string RemoveTrademarks(this string str, string remplacement = "")
        {
            if (String.IsNullOrEmpty(str))
            {
                return str;
            }

            return Regex.Replace(str, @"[™©®]", remplacement);
        }

        private static string RemoveUnlessThatEmptiesTheString(string input, string pattern)
        {
            string output = Regex.Replace(input, pattern, string.Empty);

            if (string.IsNullOrWhiteSpace(output))
            {
                return input;
            }
            return output;
        }

        public static void ExtractResource(string path, string name, string type, string destination)
        {
            IntPtr hMod = NativeMethods.LoadLibraryEx(path, IntPtr.Zero, 0x00000002);
            IntPtr hRes = NativeMethods.FindResource(hMod, name, type);
            uint size = NativeMethods.SizeofResource(hMod, hRes);
            IntPtr pt = NativeMethods.LoadResource(hMod, hRes);

            byte[] bPtr = new byte[size];
            Marshal.Copy(pt, bPtr, 0, (int)size);
            using (MemoryStream m = new MemoryStream(bPtr))
            {
                File.WriteAllBytes(destination, m.ToArray());
            }
        }

        public static long GetUriPackFileSize(string packUri)
        {
            var info = System.Windows.Application.GetResourceStream(new Uri(packUri));
            using (var stream = info.Stream)
            {
                return stream.Length;
            }
        }

        public static string ReadFileFromResource(string resource)
        {
            using (var stream = Assembly.GetCallingAssembly().GetManifestResourceStream(resource))
            {
                var tr = new StreamReader(stream);
                return tr.ReadToEnd();
            }
        }

        public static string GetIndirectResourceString(string fullName, string packageName, string resource)
        {
            var resUri = new Uri(resource);
            var resourceString = string.Empty;
            if (resource.StartsWith("ms-resource://"))
            {
                resourceString = $"@{{{fullName}? {resource}}}";
            }
            else if (resource.Contains('/'))
            {
                resourceString = $"@{{{fullName}? ms-resource://{packageName}/{resource.Replace("ms-resource:", "").Trim('/')}}}";
            }
            else
            {
                resourceString = $"@{{{fullName}? ms-resource://{packageName}/resources/{resUri.Segments.Last()}}}";
            }

            var sb = new StringBuilder(1024);
            var result = NativeMethods.SHLoadIndirectString(resourceString, sb, sb.Capacity, IntPtr.Zero);
            if (result == 0)
            {
                return sb.ToString();
            }

            resourceString = $"@{{{fullName}? ms-resource://{packageName}/{resUri.Segments.Last()}}}";
            result = NativeMethods.SHLoadIndirectString(resourceString, sb, sb.Capacity, IntPtr.Zero);
            if (result == 0)
            {
                return sb.ToString();
            }

            return string.Empty;
        }

        public static void AddAnimation(Button button)
        {
            var expandTimer = new System.Windows.Forms.Timer();
            var contractTimer = new System.Windows.Forms.Timer();
            var pauseTimer = new System.Windows.Forms.Timer();

            int buttonX = button.Location.X;
            int buttonY = button.Location.Y;

            expandTimer.Interval = 10;//can adjust to determine the refresh rate
            contractTimer.Interval = 10;
            pauseTimer.Interval = 1000;

            DateTime animationStarted = DateTime.Now;

            //TODO update as appropriate or make it a parameter
            TimeSpan animationDuration = TimeSpan.FromMilliseconds(250);
            int initialWidth = button.Width;
            int endWidth = button.Width + 20;
            int initialHeight = button.Height;
            int endHeight = button.Height + 20;
            bool expanding = false;
            int horDiff = endWidth - initialWidth;
            int vertDiff = endHeight - initialHeight;


            pauseTimer.Tick += (_, args) =>
            {
                animationStarted = DateTime.Now;
                if (!expanding)
                {
                    expandTimer.Start();
                    expanding = !expanding;
                }
                else
                {
                    contractTimer.Start();
                    expanding = !expanding;
                }
            };

            expandTimer.Tick += (_, args) =>
            {
                double percentComplete = (DateTime.Now - animationStarted).Ticks
                    / (double)animationDuration.Ticks;

                if (percentComplete >= 1)
                {
                    expandTimer.Stop();
                    //contractTimer.Start();
                }
                else
                {
                    button.Width = (int)(initialWidth +
                        horDiff * percentComplete);
                    button.Height = (int)(initialHeight +
                        vertDiff * percentComplete);
                    int x = buttonX - (int)(horDiff * percentComplete)/2;
                    int y = buttonY - (int)(vertDiff * percentComplete)/2;
                    button.Location = new Point(x,y);

                }
            };

            contractTimer.Tick += (_, args) =>
            {
                double percentComplete = (DateTime.Now - animationStarted).Ticks
                    / (double)animationDuration.Ticks;

                if (percentComplete >= 1)
                {
                    contractTimer.Stop();
                    //expandTimer.Start();
                }
                else
                {
                    button.Width = (int)(endWidth -
                        horDiff * percentComplete);
                    button.Height = (int)(endHeight -
                        vertDiff * percentComplete);
                    int x = buttonX - (int)(horDiff * (1-percentComplete)) / 2;
                    int y = buttonY - (int)(vertDiff * (1-percentComplete)) / 2;
                    button.Location = new Point(x, y);
                }
            };

            pauseTimer.Start();

            // Update the number of times the donation button animation has been run to zero, and record when it was run last
            Program.AppDonationSettings.LastDonateButtonAnimationDate = DateTime.UtcNow;
            Program.AppDonationSettings.NumberOfStartsSinceLastDonationButtonAnimation = 0;
            Program.AppDonationSettings.SaveSettings();
        }

        public static bool TimeToRunDonationAnimation()
        {
            // Run the donation animation if:
            // - the user has used DisplayMagician 5 times with no donations, or its longer than 5 days since the last donation animation
            // - the user has donated, but it was more than a year ago

            if (Program.AppDonationSettings.NumberOfTimesRun > 50)
            {

                //Check if the user has donated
                if (Program.AppDonationSettings.NumberOfDonations == 0)
                {
                    // User has not donated yet
                    // If the user has used DisplayMagician 5 times with no donations, or its longer than 5 days since the last donation animation
                    if (Program.AppDonationSettings.NumberOfStartsSinceLastDonationButtonAnimation >= 5 || Program.AppDonationSettings.LastDonateButtonAnimationDate.AddMonths(2) >= DateTime.UtcNow)
                    {
                        return true;
                    }
                }
                else
                {
                    // User has donated, but it's been a year since the last donation
                    if (Program.AppDonationSettings.LastDonationDate.AddYears(1) <= DateTime.UtcNow)
                    {
                        // If the user has used DisplayMagician 20 times with no donations, or its longer than 20 days since the last donation animation
                        if (Program.AppDonationSettings.NumberOfStartsSinceLastDonationButtonAnimation >= 20 || Program.AppDonationSettings.LastDonateButtonAnimationDate.AddMonths(2) >= DateTime.UtcNow)
                        {
                            return true;
                        }
                    }
                }
            }
            // If we get to here, then no need for the donation animation
            return false;
        }

        public static bool TimeToShowDonationForm()
        {
            // Show the donation form if it's been a year since last donation, or an anniversary of the first use of DisplayMagician

            if (Program.AppDonationSettings.NumberOfTimesRun > 50)
            {
                //Check if the user has donated
                if (Program.AppDonationSettings.NumberOfDonations == 0)
                {
                    // User has not donated yet
                    // If the user form has not been shown in a year, then show it!
                    if (Program.AppDonationSettings.LastDonationFormDate.AddYears(1) <= DateTime.UtcNow)
                    {
                        return true;
                    }
                }
                else
                {
                    // User has donated, but it's been two years since the last donation, then show the form
                    if (Program.AppDonationSettings.LastDonationDate.AddYears(1) <= DateTime.UtcNow && Program.AppDonationSettings.LastDonationFormDate.AddYears(2) <= DateTime.UtcNow)
                    {
                        return true;
                    }
                }
            }
            // If we get to here, then no need for the donation animation
            return false;
        }


        public static void UserHasDonated()
        {
            Program.AppDonationSettings.LastDonationDate = DateTime.UtcNow;
            Program.AppDonationSettings.NumberOfDonations++;
            Program.AppDonationSettings.SaveSettings();
        }

        public static bool OldFileVersionsExist(string path, string searchPattern = "", string skipFilename = "")
        {
            try
            {
                if (String.IsNullOrWhiteSpace(path))
                {
                    logger.Error($"Utils/OldFileVersionsExist: We were passed an empty path, so returning an empty list of matching files.");
                    return false;
                }

                string[] filesThatMatch;

                if (String.IsNullOrWhiteSpace(searchPattern))
                {
                    filesThatMatch = Directory.GetFiles(path);
                }
                else
                {
                    filesThatMatch = Directory.GetFiles(path, searchPattern);
                }

                if (filesThatMatch.Length > 0)
                {
                    logger.Trace($"Utils/OldFileVersionsExist: Found {filesThatMatch.Length} files matching the '{searchPattern}' pattern in {path}");
                    foreach (var filename in filesThatMatch)
                    {
                        // If this is the file we should skip, then let's skip it
                        if (filename.Equals(skipFilename, StringComparison.InvariantCultureIgnoreCase))
                        {
                            logger.Trace($"Utils/OldFileVersionsExist: Skipping {filename} as we want to ignore the {skipFilename} file.");
                            continue;
                        }

                        return true;
                    }
                }
                else
                {
                    logger.Trace($"Utils/OldFileVersionsExist: We tried looking for all files that matched the pattern '{searchPattern}' in path {path} and couldn't find any. skipping processing.");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Utils/OldFileVersionsExist: Exception while trying to OldFileVersionsExist. Unable to find the files.");
                return false;
            }
        }

        public static bool UpgradeOldFileVersions(string path, string searchPattern = "", string newFilename = "")
        {
            try
            {
                if (String.IsNullOrWhiteSpace(path))
                {
                    logger.Error($"Utils/UpgradeOldFileVersions: We were passed an empty path, so returning an empty list of matching files.");
                    return false;
                }

                string newFullFilename = Path.Combine(path, newFilename);

                // get all the names of the files that match the search pattern
                // get the last one (as it is the latest one in use) and convert it to the new file format
                // rename all the files matching the search to .old files

                string[] filesToUpgrade;

                if (String.IsNullOrWhiteSpace(searchPattern))
                {
                    filesToUpgrade = Directory.GetFiles(path);
                }
                else
                {
                    filesToUpgrade = Directory.GetFiles(path, searchPattern);
                }

                if (filesToUpgrade.Length > 0)
                {
                    logger.Trace($"Utils/UpgradeOldFileVersions: Found {filesToUpgrade.Length} files matching the '{searchPattern}' pattern in {path} to upgrade");

                    // get the last files in the list
                    var lastFile = filesToUpgrade.Last();
                    if (newFilename != Path.GetFileName(lastFile))
                    {
                        // If the new filename is different from the last file, then upgrade the last file
                        try
                        {
                            logger.Trace($"Utils/UpgradeOldFileVersions: Attempting to copy {lastFile} to {newFullFilename} to upgrade it.");
                            File.Copy(lastFile, newFullFilename);
                        }
                        catch (Exception ex1)
                        {
                            logger.Error(ex1, $"Utils/UpgradeOldFileVersions: Exception while trying to copy {lastFile} to {newFullFilename}. Unable to copy the file.");
                        }
                    }

                    // Now we need to rename all the old files to .old files
                    foreach (var filename in filesToUpgrade)
                    {
                        // If this is the file we should skip, then let's skip it
                        if (filename.Equals(newFilename, StringComparison.InvariantCultureIgnoreCase))
                        {
                            logger.Trace($"Utils/UpgradeOldFileVersions: Skipping renaming {filename} to {filename}.old as we want to keep the {newFilename} file.");
                            continue;
                        }

                        try
                        {
                            logger.Trace($"Utils/UpgradeOldFileVersions: Attempting to rename {filename} to {filename}.old");
                            File.Move(filename, $"{filename}.old");
                        }
                        catch (Exception ex2)
                        {
                            logger.Error(ex2, $"Utils/UpgradeOldFileVersions: Exception while trying to rename {filename} to {filename}.old. Skipping this rename.");
                        }
                    }
                }
                else
                {
                    logger.Trace($"Utils/UpgradeOldFileVersions: We tried looking for all files that matched the pattern '{searchPattern}' in path {path} and couldn't find any. skipping processing.");
                }

                return true;
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"Utils/UpgradeOldFileVersions: Exception while trying to RenameOldFileVersions. Unable to rename the files.");
                return false;
            }
        }

        private static class SafeNativeMethods
        {
            /// <summary>
            /// Retrieves the full path of a known folder identified by the folder's KnownFolderID.
            /// </summary>
            /// <param name="id">A KnownFolderID that identifies the folder.</param>
            /// <param name="flags">Flags that specify special retrieval options. This value can be
            ///     0; otherwise, one or more of the KnownFolderFlag values.</param>
            /// <param name="token">An access token that represents a particular user. If this
            ///     parameter is NULL, which is the most common usage, the function requests the known
            ///     folder for the current user. Assigning a value of -1 indicates the Default User.
            ///     The default user profile is duplicated when any new user account is created.
            ///     Note that access to the Default User folders requires administrator privileges.
            ///     </param>
            /// <param name="path">When this method returns, contains the address of a string that
            ///     specifies the path of the known folder. The returned path does not include a
            ///     trailing backslash.</param>
            /// <returns>Returns S_OK if successful, or an error value otherwise.</returns>
            [DllImport("shell32.dll", CharSet = CharSet.Auto)]
            internal static extern int SHGetKnownFolderPath(ref Guid id, int flags, IntPtr token, out IntPtr path);
        }
    }

    // Originally from https://stackoverflow.com/questions/9746538/fastest-safest-file-finding-parsing
    public class SafeFileEnumerator : IEnumerable<FileSystemInfo>
    {
        /// <summary>
        /// Helper class to enumerate the file system.
        /// </summary>
        private class Enumerator : IEnumerator<FileSystemInfo>
        {
            // Core enumerator that we will be walking though
            private IEnumerator<FileSystemInfo> fileEnumerator;
            // Directory enumerator to capture access errors
            private IEnumerator<DirectoryInfo> directoryEnumerator;

            private DirectoryInfo root;
            private string pattern;
            private SearchOption searchOption;
            private IList<Exception> errors;

            public Enumerator(DirectoryInfo root, string pattern, SearchOption option, IList<Exception> errors)
            {
                this.root = root;
                this.pattern = pattern;
                this.errors = errors;
                this.searchOption = option;

                Reset();
            }

            /// <summary>
            /// Current item the primary itterator is pointing to
            /// </summary>
            public FileSystemInfo Current
            {
                get
                {
                    //if (fileEnumerator == null) throw new ObjectDisposedException("FileEnumerator");
                    return fileEnumerator.Current as FileSystemInfo;
                }
            }

            object System.Collections.IEnumerator.Current
            {
                get { return Current; }
            }

            public void Dispose()
            {
                Dispose(true, true);
            }

            private void Dispose(bool file, bool dir)
            {
                if (file)
                {
                    if (fileEnumerator != null)
                        fileEnumerator.Dispose();

                    fileEnumerator = null;
                }

                if (dir)
                {
                    if (directoryEnumerator != null)
                        directoryEnumerator.Dispose();

                    directoryEnumerator = null;
                }
            }

            public bool MoveNext()
            {
                // Enumerate the files in the current folder
                if ((fileEnumerator != null) && (fileEnumerator.MoveNext()))
                    return true;

                // Don't go recursive...
                if (searchOption == SearchOption.TopDirectoryOnly) { return false; }

                while ((directoryEnumerator != null) && (directoryEnumerator.MoveNext()))
                {
                    Dispose(true, false);

                    try
                    {
                        fileEnumerator = new SafeFileEnumerator(
                            directoryEnumerator.Current,
                            pattern,
                            SearchOption.AllDirectories,
                            errors
                            ).GetEnumerator();
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                        continue;
                    }

                    // Open up the current folder file enumerator
                    if (fileEnumerator.MoveNext())
                        return true;
                }

                Dispose(true, true);

                return false;
            }

            public void Reset()
            {
                Dispose(true, true);

                // Safely get the enumerators, including in the case where the root is not accessable
                if (root != null)
                {
                    try
                    {
                        fileEnumerator = root.GetFileSystemInfos(pattern, SearchOption.TopDirectoryOnly).AsEnumerable<FileSystemInfo>().GetEnumerator();
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                        fileEnumerator = null;
                    }

                    try
                    {
                        directoryEnumerator = root.GetDirectories("*", SearchOption.TopDirectoryOnly).AsEnumerable<DirectoryInfo>().GetEnumerator();
                    }
                    catch (Exception ex)
                    {
                        errors.Add(ex);
                        directoryEnumerator = null;
                    }
                }
            }
        }

        /// <summary>
        /// Starting directory to search from
        /// </summary>
        private DirectoryInfo root;

        /// <summary>
        /// Filter pattern
        /// </summary>
        private string pattern;

        /// <summary>
        /// Indicator if search is recursive or not
        /// </summary>
        private SearchOption searchOption;

        /// <summary>
        /// Any errors captured
        /// </summary>
        private IList<Exception> errors;

        /// <summary>
        /// Create an Enumerator that will scan the file system, skipping directories where access is denied
        /// </summary>
        /// <param name="root">Starting Directory</param>
        /// <param name="pattern">Filter pattern</param>
        /// <param name="option">Recursive or not</param>
        public SafeFileEnumerator(string root, string pattern, SearchOption option)
            : this(new DirectoryInfo(root), pattern, option)
        { }

        /// <summary>
        /// Create an Enumerator that will scan the file system, skipping directories where access is denied
        /// </summary>
        /// <param name="root">Starting Directory</param>
        /// <param name="pattern">Filter pattern</param>
        /// <param name="option">Recursive or not</param>
        public SafeFileEnumerator(DirectoryInfo root, string pattern, SearchOption option)
            : this(root, pattern, option, new List<Exception>())
        { }

        // Internal constructor for recursive itterator
        private SafeFileEnumerator(DirectoryInfo root, string pattern, SearchOption option, IList<Exception> errors)
        {
            if (root == null || !root.Exists)
            {
                throw new ArgumentException("Root directory is not set or does not exist.", "root");
            }
            this.root = root;
            this.searchOption = option;
            this.pattern = String.IsNullOrEmpty(pattern)
                ? "*"
                : pattern;
            this.errors = errors;
        }

        /// <summary>
        /// Errors captured while parsing the file system.
        /// </summary>
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1819", Justification = "The public enumerator returns a snapshot. Mutating it cannot modify the collected errors.")]
        public Exception[] Errors
        {
            get
            {
                return errors.ToArray();
            }
        }

        public IEnumerator<FileSystemInfo> GetEnumerator()
        {
            return new Enumerator(root, pattern, searchOption, errors);
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }

}
