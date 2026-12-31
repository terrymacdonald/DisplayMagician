using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows.Forms;
//using DisplayMagician.Resources;
using DisplayMagicianShared;
using DisplayMagicianShared.UserControls;
using DisplayMagicianShared.Windows;
using Manina.Windows.Forms;
using System.Drawing;
//using NHotkey.WindowsForms;
//using NHotkey;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using DisplayMagician.Processes;
using static DisplayMagician.Program;

namespace DisplayMagician.UIForms
{
    internal partial class DisplayProfileForm : DisplayMagicianForm
    {
        private ProfileItem _selectedProfile;
        //private List<ProfileItem> _savedProfiles = new List<ProfileItem>();
        private string _saveOrRenameMode = "save";
        //private static bool _inDialog = false;
        private static ProfileItem _profileToLoad = null;
        private ProfileAdaptor _profileAdaptor = new ProfileAdaptor();
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213", Justification = "ImageListView.SetRenderer takes ownership and disposes the renderer on replacement or control disposal.")]
        private readonly ProfileILVRenderer _profileRenderer;
        //public static Dictionary<string, bool> profileValidity = new Dictionary<string, bool>();
        public Task _monitorTaskBarRegKeysForChangesTask = null;
        //public bool  _monitorTaskBarRegKeysForChanges = false;
        //private readonly object _monitorTaskBarRegKeysForChangesLock = new object();


        private List<HotkeyKeyboard> _shownKeyboardHotkeys = new();
        private List<HotkeyJoystick> _shownJoystickHotkeys = new();
        private readonly CancellationTokenSource _initialLoadCancellationTokenSource = new();
        private bool _initialLoadStarted;

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public DisplayProfileForm()
        {
            InitializeComponent();
            this.DoubleBuffered = true;
            this.AcceptButton = this.btn_save_or_rename;
            ilv_saved_profiles.MultiSelect = false;
            ilv_saved_profiles.AllowDrag = false;
            ilv_saved_profiles.AllowDrop = false;
            _profileRenderer = new ProfileILVRenderer();
            ilv_saved_profiles.SetRenderer(_profileRenderer);
        }

        public DisplayProfileForm(ProfileItem profileToLoad) : this()
        {
            _profileToLoad = profileToLoad;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _initialLoadCancellationTokenSource.Cancel();
            base.OnFormClosing(e);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            if (!_initialLoadStarted)
            {
                _initialLoadStarted = true;
                _ = InitialiseDisplayProfileAsync(_initialLoadCancellationTokenSource.Token);
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            ResizeProfileAdvisoryPanel();
        }

        private void btn_apply_Paint(object sender, PaintEventArgs e)
        {
            if (btn_apply.Enabled)
                return;

            // Replace the low-contrast disabled caption while keeping the flat button border.
            int inset = btn_apply.FlatAppearance.BorderSize + 1;
            Rectangle bounds = Rectangle.Inflate(btn_apply.ClientRectangle, -inset, -inset);
            using SolidBrush background = new SolidBrush(btn_apply.BackColor);
            e.Graphics.FillRectangle(background, bounds);
            TextRenderer.DrawText(e.Graphics, btn_apply.Text, btn_apply.Font, bounds, Color.Gray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.HidePrefix);
        }

        private async void Apply_Click(object sender, EventArgs e)
        {
            // Display change notifications can select the current layout while this attempt is running.
            ProfileItem requestedProfile = _selectedProfile;
            if (requestedProfile == null)
                return;

            if (!requestedProfile.HasUsableSavedConfiguration(out string profileErrorMessage))
            {
                logger.Warn($"DisplayProfileForm/Apply_Click: Cannot apply profile '{requestedProfile.Name}' ({requestedProfile.UUID}): {profileErrorMessage}");
                MessageBox.Show(this, $"This display profile contains errors and cannot be applied. {profileErrorMessage}",
                    "Apply Profile",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);

                return;
            }

            // Stop the user from applying this profile if one is already being applied
            if (ProfileRepository.UserChangingProfiles)
            {
                logger.Error($"DisplayProfileForm/Apply_Click: The User is currently changing to another Display Profile. We can't change to another Display Profile right now. Please wait.");
                MessageBox.Show("The User is currently changing to another Display Profile. We can't change to another Display Profile right now. Please wait.", "User changing profiles", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            btn_apply.Enabled = false;
            btn_apply.Update();
            cms_profiles.Items[0].Enabled = false;
            bool selectedProfileConfirmedActive = false;

            try
            {
                while (true)
                {
                    ApplyProfileResult result = await Program.ApplyProfileTaskAsync(requestedProfile);
                    if (ProfileRepository.IsLayoutApplied(result))
                    {
                        logger.Trace($"DisplayProfileForm/Apply_Click: The Profile {requestedProfile.Name} was successfully applied. Waiting 0.05 sec for the display to settle after the change.");
                        await Task.Delay(50);
                        logger.Trace($"DisplayProfileForm/Apply_Click: Changing the selected profile in the imagelistview to Profile {requestedProfile.Name}.");
                        selectedProfileConfirmedActive = ChangeSelectedProfile(requestedProfile);
                        MainForm myMainForm = Program.AppMainForm;
                        myMainForm.UpdateNotifyIconText($"DisplayMagician ({ProfileRepository.CurrentProfile?.Name})");
                        string warning = ProfileRepository.GetApplyWarning(result);
                        if (warning != null)
                        {
                            selectedProfileConfirmedActive = false;
                            MessageBox.Show(this, warning, "Display Profile Applied With Warnings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                        return;
                    }

                    if (result == ApplyProfileResult.Cancelled)
                    {
                        logger.Warn($"DisplayProfileForm/Apply_Click: The user cancelled changing to Profile {requestedProfile.Name}.");
                        return;
                    }

                    if (result == ApplyProfileResult.Busy)
                    {
                        MessageBox.Show(this, "Another display operation is in progress. Wait before starting a new one.",
                            "Display Change In Progress", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    if (result == ApplyProfileResult.Error)
                        logger.Error($"DisplayProfileForm/Apply_Click: Applying profile '{requestedProfile.Name}' ({requestedProfile.UUID}) failed.");
                    else
                        logger.Warn($"DisplayProfileForm/Apply_Click: Applying profile '{requestedProfile.Name}' ({requestedProfile.UUID}) returned {result}.");
                    using (DisplayApplyFailureForm failureForm = new DisplayApplyFailureForm(requestedProfile.Name, result))
                    {
                        if (failureForm.ShowDialog(this) != DialogResult.Retry || failureForm.SelectedAction != DisplayApplyFailureAction.Retry)
                            return;
                    }

                }
            }
            finally
            {
                btn_apply.Enabled = true;
                if (!(selectedProfileConfirmedActive && ReferenceEquals(_selectedProfile, requestedProfile)
                    && !ProfileRepository.UserChangingProfiles && ProfileRepository.IsActiveProfile(_selectedProfile))
                    && _selectedProfile != null && _selectedProfile.HasUsableSavedConfiguration(out _) && !ProfileRepository.RecheckIsActiveProfile(_selectedProfile))
                    cms_profiles.Items[0].Enabled = true;
            }
        }

        private void Exit_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            this.Close();
        }


        private void Delete_Click(object sender, EventArgs e)
        {
            if (_selectedProfile == null)
                return;

            if (MessageBox.Show($"Are you sure you want to delete the '{_selectedProfile.Name}' Display Profile? This cannot be undone.", $"Delete '{_selectedProfile.Name}' Display Profile?", MessageBoxButtons.YesNo, MessageBoxIcon.Error) == DialogResult.No)
                return;

            // remove the profile from the imagelistview
            int currentIlvIndex = ilv_saved_profiles.SelectedItems[0].Index;
            if (!ProfileRepository.RemoveProfile(_selectedProfile))
            {
                MessageBox.Show(this, "The display profile could not be deleted because the profile file could not be saved.",
                    "Display Profile Delete Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            ilv_saved_profiles.Items.RemoveAt(currentIlvIndex);
            Program.AppDirectInputManager?.RemoveHotkeysByUUID(_selectedProfile.UUID);

            _selectedProfile = null;

            // If the imageview isn't empty
            if (ilv_saved_profiles.Items.Count > 0)
            {
                // set the new selected profile as the next one in the imagelistview
                // or the new end one if we deleted the last one before
                int ilvItemToSelect = currentIlvIndex;
                if (ilv_saved_profiles.Items.Count < currentIlvIndex + 1)
                    ilvItemToSelect = ilv_saved_profiles.Items.Count - 1;

                // Set the nearest profile image as selected
                ilv_saved_profiles.Items[ilvItemToSelect].Selected = true;

                // select the 
                foreach (ProfileItem newSelectedProfile in ProfileRepository.AllProfiles)
                {
                    if (newSelectedProfile.UUID.Equals(ilv_saved_profiles.Items[ilvItemToSelect].EquipmentModel))
                    {
                        ChangeSelectedProfile(newSelectedProfile);
                    }
                }
            }
            else
            {
                // We now only have an unsaved current profile, and no saved ones
                // So we need to change the mode
                ChangeSelectedProfile(ProfileRepository.CurrentProfile);

            }

            // As this may impact which game shortcuts are now usable, also force a refresh of the game shortcuts validity
            ShortcutRepository.IsValidRefresh();
            // We update the Game Shortcut context menu is always updated and correct.
            if (Program.AppProgramSettings.InstallDesktopContextMenu)
            {
                DisplayMagician.ContextMenu.UpdateShortcutContextMenu();
                RefreshInstalledProfileContextMenu();
            }

            // Also refresh the right-click menu (if we have a main form loaded)
            if (Program.AppMainForm is Form)
            {
                Program.AppMainForm.RefreshNotifyIconMenus();
            }

        }

        private void Save_Click(object sender, EventArgs e)
        {
            //DialogResult = DialogResult.None;

            // Only do something if there is a shortcut selected
            if (_selectedProfile != null)
            {

                try
                {
                    // Set the profile save folder to the Desktop as that's where people will want it most likely
                    dialog_save.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                    // Try to set up some sensible suggestions for the profile name
                    dialog_save.FileName = _selectedProfile.Name;

                    // Show the Save Profile window
                    if (dialog_save.ShowDialog(this) == DialogResult.OK)
                    {
                        if (_selectedProfile.CreateShortcut(dialog_save.FileName))
                        {
                            MessageBox.Show(
                                String.Format("Shortcut successfully saved to '{0}'", dialog_save.FileName),
                                "Shortcut",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                        }
                        else
                        {
                            MessageBox.Show("Failed to create the shortcut. Unexpected exception occurred.",
                                "Shortcut",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Exclamation);
                        }

                        dialog_save.FileName = string.Empty;
                        //DialogResult = DialogResult.OK;
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "Shortcut", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

            }
        }


        private void RefreshDisplayProfileUI()
        {

            ImageListViewItem newItem = null;

            // Temporarily stop updating the saved_profiles listview
            // To stop the display showing all sorts of changes happening
            ilv_saved_profiles.SuspendLayout();

            // Figure out if anything is selected at the moment
            // and if it is save it to reselect it after the refresh
            // We only take the first as there is only one thing selected at a time
            /*string lastSelectedItemName = "";
            if (ilv_saved_profiles.SelectedItems.Count > 0)
                lastSelectedItemName = ilv_saved_profiles.SelectedItems[0].Text;
*/
            // Empty the imageListView
            ilv_saved_profiles.Items.Clear();

            //IOrderedEnumerable<ProfileItem> orderedProfiles = ProfileRepository.AllProfiles.OrderBy(p => p.Name);

            // Check if the last selected profile is still in the list of profiles
            //bool lastSelectedItemStillThere = (from profile in orderedProfiles select profile.Name).Contains(lastSelectedItemName);

            // Fill it back up with the Profiles we have
            foreach (ProfileItem profile in ProfileRepository.AllProfiles.OrderBy(p => p.Name))
            {
                // Create a new ImageListViewItem from the profile
                newItem = new ImageListViewItem(profile, profile.Name);

                // if the item was removed from the list during this 
                // list refresh, then we select this profile only if it 
                // is the currently used Profile
                if (profile.Equals(_selectedProfile))
                    newItem.Selected = true;

                // Add it to the list!
                ilv_saved_profiles.Items.Add(newItem, _profileAdaptor);

            }

            // Restart updating the saved_profiles listview
            ilv_saved_profiles.ResumeLayout();

        }


        /*private void DisplayProfileForm_Activated(object sender, EventArgs e)
        {
            // We handle the UI updating in DisplayProfileForm_Activated so that
            // the app will check for changes to the current profile when the
            // user clicks back to this app. This is designed to allow people to
            // alter their Windows Display settings then come back to our app
            // and the app will automatically recognise that things have changed.

            // Reload the profiles in case we swapped to another program to change it
            ChangeSelectedProfile(ProfileRepository.CurrentProfile);
            // Refresh the Profile UI
            RefreshDisplayProfileUI();
        }*/

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            ResizeSavedProfileStrip();
        }

        private void ResizeSavedProfileStrip()
        {
            // Thumbnails stay in pixels while the caption and scrollbar scale with DPI.
            // Reserve the original scrollbar and border allowance below one row.
            p_listview.Height = _profileRenderer.MeasureItem(ilv_saved_profiles.View).Height
                + _profileRenderer.MeasureItemMargin(ilv_saved_profiles.View).Height
                + LogicalToDeviceUnits(21);
        }

        private void DisplayProfileForm_Load(object sender, EventArgs e)
        {
            ResizeSavedProfileStrip();
            SetProfileActionsEnabled(false);
            lbl_profile_shown.Text = Properties.Resources.LoadingProfile;
            lbl_profile_shown_subtitle.Text = Properties.Resources.CheckingDisplays;
            lbl_profile_shown_subtitle.Visible = true;
        }

        private async Task InitialiseDisplayProfileAsync(CancellationToken cancellationToken)
        {
            Stopwatch totalStopwatch = Stopwatch.StartNew();

            try
            {
                // Allow the form and its static controls to complete their first paint before querying display hardware.
                await Task.Yield();

                int timeout = 30;
                while (ProfileRepository.UserChangingProfiles && timeout > 0)
                {
                    logger.Warn("DisplayProfileForm/InitialiseDisplayProfileAsync: Waiting for the current display profile operation to finish before loading the form.");
                    await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
                    timeout--;
                }

                if (timeout == 0 && ProfileRepository.UserChangingProfiles)
                {
                    logger.Error("DisplayProfileForm/InitialiseDisplayProfileAsync: The current display profile operation is still running after 30 seconds.");
                    MessageBox.Show(this, "DisplayMagician is still changing a display profile. The Display Profile window will continue loading when that operation has finished.", "Display Profile Window Loading", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                if (Program.AppBackgroundTaskSemaphoreSlim.CurrentCount == 0)
                {
                    logger.Trace("DisplayProfileForm/InitialiseDisplayProfileAsync: Waiting for another display task before reading the current display configuration.");
                }

                await Program.AppBackgroundTaskSemaphoreSlim.WaitAsync(cancellationToken);
                try
                {
                    Stopwatch displayDetectionStopwatch = Stopwatch.StartNew();
                    await Task.Run(() =>
                    {
                        ProfileRepository.RefreshDisplayDetectionState();
                        ProfileRepository.UpdateActiveProfile();
                    });
                    logger.Debug($"DisplayProfileForm/InitialiseDisplayProfileAsync: Display detection and current-profile capture took {displayDetectionStopwatch.ElapsedMilliseconds} ms.");
                }
                finally
                {
                    Program.AppBackgroundTaskSemaphoreSlim.Release();
                }

                cancellationToken.ThrowIfCancellationRequested();

                ChangeSelectedProfile(ProfileRepository.CurrentProfile);
                RefreshDisplayProfileUI();

                if (Utils.TimeToRunDonationAnimation())
                {
                    Utils.AddAnimation(btn_donate);
                }

                logger.Debug($"DisplayProfileForm/InitialiseDisplayProfileAsync: Initial Display Profile form load took {totalStopwatch.ElapsedMilliseconds} ms.");
            }
            catch (OperationCanceledException)
            {
                logger.Trace("DisplayProfileForm/InitialiseDisplayProfileAsync: Initial form loading was cancelled because the form closed.");
            }
            catch (Exception ex)
            {
                logger.Error(ex, "DisplayProfileForm/InitialiseDisplayProfileAsync: Failed to load the current display configuration.");
                if (!IsDisposed && IsHandleCreated)
                {
                    MessageBox.Show(this, "DisplayMagician could not read the current display configuration. You can close this window and try again.", "Display Profile Window Load Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!IsDisposed && IsHandleCreated)
                {
                    SetProfileActionsEnabled(true);
                }
            }
        }

        private void SetProfileActionsEnabled(bool enabled)
        {
            ilv_saved_profiles.Enabled = enabled;
            btn_view_current.Enabled = enabled;
            btn_save_or_rename.Enabled = enabled;
            btn_update.Enabled = enabled;
            btn_delete.Enabled = enabled;
            btn_apply.Enabled = enabled && btn_apply.Visible;
            btn_save.Enabled = enabled;
            btn_hotkey.Enabled = enabled;
            btn_profile_settings.Enabled = enabled;
            applyToolStripMenuItem.Enabled = enabled && btn_apply.Visible;
            saveProfileToDesktopToolStripMenuItem.Enabled = enabled;
            sendToClipboardToolStripMenuItem.Enabled = enabled;
            deleteProfileToolStripMenuItem.Enabled = enabled;
        }


        private bool ChangeSelectedProfile(ProfileItem profile, ProfileItem refreshedProfile = null)
        {
            bool confirmedActive = false;
            bool isSavedProfile = ProfileRepository.ContainsProfile(profile.UUID);
            if (!isSavedProfile && profile.WallpaperConfiguration.WallpaperSettings == null)
                profile.WallpaperConfiguration.WallpaperSettings = Wallpaper.CaptureCurrentWallpaperConfig().WallpaperSettings;

            // And we need to update the actual selected profile too!
            _selectedProfile = profile;

            // We also need to load the saved profile name to show the user
            lbl_profile_shown.Text = _selectedProfile.Name;

            /*// And show the logo for the driver
            if (_selectedProfile.VideoMode == VIDEO_MODE.NVIDIA)
            {
                pbLogo.Image = PickBitmapBasedOnBgColour(BackColor, Properties.Resources.nvidiablack, Properties.Resources.nvidiawhite);
            }
            else if (_selectedProfile.VideoMode == VIDEO_MODE.AMD)
            {
                pbLogo.Image = PickBitmapBasedOnBgColour(BackColor, Properties.Resources.amdblack, Properties.Resources.amdwhite);
            }
            else
            {
                pbLogo.Image = PickBitmapBasedOnBgColour(BackColor, Properties.Resources.winblack, Properties.Resources.winwhite);
            }*/

            // And update the save/rename textbox
            txt_profile_save_name.Text = _selectedProfile.Name;

            bool profileHasErrors = !_selectedProfile.HasUsableSavedConfiguration(out string profileErrorMessage);
            List<string> undetectedDisplays = profileHasErrors
                ? new List<string>()
                : _selectedProfile.GetUndetectedDisplayDescriptions();
            bool intelSettingsNotCaptured = _selectedProfile.IntelDisplayConfig.IsInUse &&
                _selectedProfile.IntelDisplayConfig.SettingsCaptureVersion == 0;
            bool intelLaceTableMissing = _selectedProfile.IntelDisplayConfig.IsInUse &&
                _selectedProfile.IntelDisplayConfig.HasMissingLaceTable();
            bool intelRefreshNeeded = intelSettingsNotCaptured || intelLaceTableMissing;

            // Refresh before building the advisory so it describes the same capture as the active badge.
            if (isSavedProfile && !profileHasErrors && ProfileRepository.IsActiveProfile(_selectedProfile))
            {
                bool currentLayoutFresh = refreshedProfile != null && !ProfileRepository.UserChangingProfiles
                    && ReferenceEquals(refreshedProfile, ProfileRepository.GetActiveProfile());
                confirmedActive = currentLayoutFresh
                    ? ProfileRepository.IsActiveProfileWithWallpaper(_selectedProfile)
                    : ProfileRepository.RecheckIsActiveProfile(_selectedProfile);
            }
            List<string> driverWarnings = isSavedProfile && !profileHasErrors
                ? ProfileRepository.GetDriverSettingsAdvisories(_selectedProfile)
                : new List<string>();

            p_profile_advisory.Visible = isSavedProfile && (profileHasErrors || undetectedDisplays.Count > 0 || intelRefreshNeeded || driverWarnings.Count > 0);
            if (profileHasErrors)
            {
                p_profile_advisory.BackColor = Color.Firebrick;
                lbl_profile_advisory.ForeColor = Color.White;
                lbl_profile_advisory_title.ForeColor = Color.White;
                lbl_profile_advisory_title.Text = Properties.Resources.ProfileCannotApply;
                lbl_profile_advisory.Text = $"{profileErrorMessage}{Environment.NewLine}Please update or recreate the profile.";
            }
            else if (undetectedDisplays.Count > 0 || intelRefreshNeeded || driverWarnings.Count > 0)
            {
                p_profile_advisory.BackColor = Color.FromArgb(255, 193, 7);
                lbl_profile_advisory.ForeColor = Color.Black;
                lbl_profile_advisory_title.ForeColor = Color.Black;
                lbl_profile_advisory_title.Text = undetectedDisplays.Count > 0
                    ? Properties.Resources.ProfileMayNotApply
                    : driverWarnings.Count > 0 ? "Graphics driver settings need attention" : "Intel settings need updating";
                List<string> warnings = new List<string>();
                if (undetectedDisplays.Count > 0)
                    warnings.Add($"• {String.Join(Environment.NewLine + "• ", undetectedDisplays)}{Environment.NewLine}You may still apply the profile but it may not apply as expected.");
                if (intelRefreshNeeded)
                {
                    List<string> missingSettings = new List<string>();
                    if (intelSettingsNotCaptured)
                        missingSettings.Add("Some Intel settings were not captured.");
                    if (intelLaceTableMissing)
                        missingSettings.Add("The Intel adaptive contrast (LACE) brightness table was not captured.");
                    warnings.Add($"{String.Join(" ", missingSettings)} You can still apply this profile, but those settings may not be restored. Apply the profile, check your settings, then select Update. Update captures the current display layout and wallpaper.");
                }
                warnings.AddRange(driverWarnings);
                lbl_profile_advisory.Text = String.Join(Environment.NewLine + Environment.NewLine, warnings);
            }

            ResizeProfileAdvisoryPanel();

            if (isSavedProfile)
            {
                // we already have the profile stored
                _saveOrRenameMode = "rename";
                btn_save_or_rename.Text = Properties.Resources.RenameTo;
                lbl_save_profile.Visible = false;
                btn_update.Visible = true;
                if (profileHasErrors)
                {
                    lbl_profile_shown_subtitle.Text = Properties.Resources.ProfileHasErrors;
                    lbl_profile_shown_subtitle.Visible = true;
                    btn_apply.Visible = false;
                    cms_profiles.Items[0].Enabled = false;
                }
                else
                {
                    if (confirmedActive)
                    {
                        btn_apply.Visible = false;
                        lbl_profile_shown_subtitle.Text = Properties.Resources.CurrentProfile;
                        lbl_profile_shown_subtitle.Visible = true;
                        cms_profiles.Items[0].Enabled = false;
                    }
                    else
                    {
                        btn_apply.Visible = true;
                        btn_apply.Enabled = ilv_saved_profiles.Enabled;
                        lbl_profile_shown_subtitle.Text = "";
                        lbl_profile_shown_subtitle.Visible = false;
                        cms_profiles.Items[0].Enabled = ilv_saved_profiles.Enabled;
                    }
                }
            }
            else
            {
                // we don't have the profile stored yet
                _saveOrRenameMode = "save";
                btn_save_or_rename.Text = Properties.Resources.SaveButton;
                lbl_profile_shown_subtitle.Text = Properties.Resources.ProfileNotSaved;
                lbl_profile_shown_subtitle.Visible = true;
                btn_apply.Visible = false;
                btn_update.Visible = false;
                lbl_save_profile.Visible = true;
            }

            // Update the Hotkey Label text
            UpdateHotkeyText();

            // Refresh the image list view
            //RefreshImageListView(profile);

            // Also refresh the right-click menu (if we have a main form loaded)
            if (Program.AppMainForm is Form)
            {
                Program.AppMainForm.RefreshNotifyIconMenus();
            }

            // And finally refresh the profile in the display view
            dv_profile.Profile = profile;
            dv_profile.Refresh();

            return confirmedActive;
        }



        private void btn_save_as_Click(object sender, EventArgs e)
        {
            // Stop the user from saving this profile if one is already being applied
            if (ProfileRepository.UserChangingProfiles)
            {
                logger.Error($"DisplayProfileForm/btn_save_as_Click: The User is currently changing profiles. We can't save this profile until they're finished.");
                MessageBox.Show("The User is currently changing profiles. We can't save this profile until they're finished.", "User changing profiles", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }


            // Check there is a name
            if (String.IsNullOrWhiteSpace(txt_profile_save_name.Text))
            {
                logger.Warn($"DisplayProfileForm/btn_save_as_Click: You need to provide a name for this profile before it can be saved.");
                MessageBox.Show("You need to provide a name for this profile before it can be saved.", "Your profile needs a name", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // Check the name is valid
            if (!Program.IsValidFilename(txt_profile_save_name.Text))
            {
                logger.Warn($"DisplayProfileForm/btn_save_as_Click: The profile name cannot contain the following characters: {Path.GetInvalidFileNameChars()}. Unable to save this profile.");
                MessageBox.Show($"The profile name cannot contain the following characters: [{Path.GetInvalidFileNameChars()}]. Please change the profile name.", "Invalid characters in profile name", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            if (_saveOrRenameMode == "save")
            {
                try
                {
                    // Check the config actual results in an image (might be a logic error that we missed)
                    if (_selectedProfile.ProfileBitmap.Width == 0 || _selectedProfile.ProfileBitmap.Height == 0)
                    {
                        logger.Warn($"DisplayProfileForm/btn_save_as_Click: Display Layout image rendering error (ProfileBitmap)! We won't be able to save this profile. Please log a new issue at https://github.com/terrymacdonald/DisplayMagician/issues/new/choose");
                        MessageBox.Show("Display Layout image rendering error (ProfileBitmap)! We won't be able to save this profile. Please log a new issue at https://github.com/terrymacdonald/DisplayMagician/issues/new/choose", "Display rendering error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }

                    // Check the config actual results in an image (might be a logic error that we missed)
                    if (_selectedProfile.ProfileTightestBitmap.Width == 0 || _selectedProfile.ProfileTightestBitmap.Height == 0)
                    {
                        logger.Warn($"DisplayProfileForm/btn_save_as_Click: Display Layout image rendering error (ProfileTightestBitmap)! We won't be able to save this profile. Please log a new issue at https://github.com/terrymacdonald/DisplayMagician/issues/new/choose");
                        MessageBox.Show("Display Layout image rendering error (ProfileTightestBitmap)! We won't be able to save this profile. Please log a new issue at https://github.com/terrymacdonald/DisplayMagician/issues/new/choose", "Display rendering error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"DisplayProfileForm/btn_save_as_Click: Exception whilst trying to save the display layout. We won't be able to save this profile. Please log a new issue at https://github.com/terrymacdonald/DisplayMagician/issues/new/choose");
                    MessageBox.Show("Exception whilst trying to save the display layout. We won't be able to save this profile. Please log a new issue at https://github.com/terrymacdonald/DisplayMagician/issues/new/choose", "Display rendering error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;

                }
                // So we've already passed the check that says this profile is unique

                // Update the name just to make sure we record it if the user changed it
                _selectedProfile.Name = txt_profile_save_name.Text;

                CreateDisplayProfileResult result = ProfileRepository.CreateProfile(_selectedProfile, replaceExistingName: false, out ProfileItem conflict);
                if (result != CreateDisplayProfileResult.Saved)
                {
                    if (result == CreateDisplayProfileResult.DuplicateLayout)
                        MessageBox.Show(this, $"This display layout was already saved as '{conflict.Name}'.", "Profile Already Saved", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    else if (result == CreateDisplayProfileResult.DuplicateName)
                        MessageBox.Show(this, "Each saved display profile needs a unique name. Please choose another name.", "Profile Name Already Exists", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    else
                        ShowProfileSaveFailed();
                    return;
                }

                // Also update the imagelistview so that we can see the new profile we just saved

                // Load the currentProfile image into the imagelistview
                //ImageListViewItem newItem = new ImageListViewItem(_selectedProfile.SavedProfileCacheFilename, _selectedProfile.Name);
                ImageListViewItem newItem = new ImageListViewItem(_selectedProfile, _selectedProfile.Name)
                {
                    Selected = true
                };
                //ilv_saved_profiles.Items.Add(newItem);
                ilv_saved_profiles.Items.Add(newItem, _profileAdaptor);
            }
            else
            {
                // We're in 'rename' mode!
                // Check the name is the same, and if so do nothing
                if (_selectedProfile.Name.Equals(txt_profile_save_name.Text))
                {
                    return;
                }

                // Lets save the old names for usage next
                string oldProfileName = _selectedProfile.Name;

                // Lets rename the selectedProfile to the new name
                if (!ProfileRepository.RenameProfile(_selectedProfile, txt_profile_save_name.Text))
                {
                    if (ProfileRepository.AllProfiles.Any(profile => profile.UUID != _selectedProfile.UUID
                        && string.Equals(profile.Name, txt_profile_save_name.Text, StringComparison.OrdinalIgnoreCase)))
                        MessageBox.Show(this, "Each saved display profile needs a unique name. Please choose another name.", "Profile Name Already Exists", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    else
                        ShowProfileSaveFailed();
                    return;
                }

                // Lets rename the entry in the imagelistview to the new name
                foreach (ImageListViewItem myItem in ilv_saved_profiles.Items)
                {
                    if (myItem.Text == oldProfileName)
                    {
                        myItem.Text = txt_profile_save_name.Text;
                    }
                }

                // Lets update the rest of the profile screen too
                lbl_profile_shown.Text = txt_profile_save_name.Text;

                // And we also need to go through the any Shortcuts that use the profile and rename them too!
                if (!ShortcutRepository.RenameShortcutProfile(_selectedProfile))
                    MessageBox.Show(this, "The profile was renamed, but the related shortcut names could not be saved.",
                        "Game Shortcut Save Failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);


            }

            ChangeSelectedProfile(_selectedProfile);

            // now update the profiles image listview
            RefreshDisplayProfileUI();
            // We update the Game Shortcut context menu is always updated and correct.
            if (Program.AppProgramSettings.InstallDesktopContextMenu)
            {
                DisplayMagician.ContextMenu.UpdateShortcutContextMenu();
                RefreshInstalledProfileContextMenu();
            }


            // Also refresh the right-click menu (if we have a main form loaded)
            if (Program.AppMainForm is Form)
            {
                Program.AppMainForm.RefreshNotifyIconMenus();
            }

        }

        private void ilv_saved_profiles_ItemClick(object sender, ItemClickEventArgs e)
        {
            foreach (ProfileItem savedProfile in ProfileRepository.AllProfiles)
            {
                if (savedProfile.Name == e.Item.Text)
                {
                    ChangeSelectedProfile(savedProfile);
                }
            }

            if (e.Buttons == MouseButtons.Right)
            {
                cms_profiles.Show(ilv_saved_profiles, e.Location);
            }

        }

        private void btn_view_current_Click(object sender, EventArgs e)
        {
            if (ProfileRepository.UserChangingProfiles)
            {
                logger.Error($"DisplayProfileForm/btn_view_current_Click: The User is currently changing profiles. We can't view the current display layout until they're finished.");
                MessageBox.Show("The User is currently changing profiles. We can't view the current display layout until they're finished.", "User changing profiles", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            ProfileRepository.RefreshDisplayDetectionState();
            // Reload the profiles in case we swapped to another program to change it
            ProfileRepository.TryUpdateActiveProfile(out ProfileItem refreshedProfile);
            RefreshCurrentView(refreshedProfile);
        }

        public void RefreshCurrentView(ProfileItem refreshedProfile = null)
        {
            // Both the display change timer and View Current have already refreshed the repository.
            if (!btn_view_current.CanSelect || ProfileRepository.GetActiveProfile() is not ProfileItem activeProfile)
                return;

            ChangeSelectedProfile(activeProfile, refreshedProfile);
            RefreshDisplayProfileUI();
        }

        private void RefreshInstalledProfileContextMenu()
        {
            if (!DisplayMagician.ContextMenu.UpdateProfileContextMenu())
            {
                logger.Warn("DisplayProfileForm/RefreshInstalledProfileContextMenu: Failed to refresh the desktop profile context menu.");
            }
        }

        private void txt_profile_save_name_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode.Equals(Keys.Enter))
            {
                //MessageBox.Show("Click works!", "Click works", MessageBoxButtons.OK, MessageBoxIcon.Information);
                btn_save_or_rename.PerformClick();
            }
        }

        private void ResizeProfileAdvisoryPanel()
        {
            if (p_profile_advisory == null || lbl_profile_advisory == null || lbl_profile_advisory_title == null || p_middle == null || !p_profile_advisory.Visible || String.IsNullOrWhiteSpace(lbl_profile_advisory.Text))
                return;

            const int minimumHeight = 80;
            int maximumHeight = Math.Max(minimumHeight, p_middle.Top - p_profile_advisory.Top);
            int availableTextWidth = Math.Max(1, p_profile_advisory.ClientSize.Width - lbl_profile_advisory.Padding.Horizontal);
            Size requiredTitleSize = TextRenderer.MeasureText(lbl_profile_advisory_title.Text, lbl_profile_advisory_title.Font, new Size(availableTextWidth, Int32.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            Size requiredTextSize = TextRenderer.MeasureText(lbl_profile_advisory.Text, lbl_profile_advisory.Font, new Size(availableTextWidth, Int32.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl);
            int requiredTitleHeight = Math.Max(28, requiredTitleSize.Height + lbl_profile_advisory_title.Padding.Vertical);
            int requiredHeight = requiredTitleHeight + requiredTextSize.Height + lbl_profile_advisory.Padding.Vertical;

            lbl_profile_advisory_title.Height = requiredTitleHeight;
            p_profile_advisory.Height = Math.Min(maximumHeight, Math.Max(minimumHeight, requiredHeight));
        }



        private void ilv_saved_profiles_ItemHover(object sender, ItemHoverEventArgs e)
        {
            if (e.Item != null)
            {
                tt_selected.SetToolTip(ilv_saved_profiles, e.Item.Text);
            }
            else
            {
                tt_selected.RemoveAll();
            }
        }

        private Bitmap PickBitmapBasedOnBgColour(Color bgColour, Bitmap lightBitmap, Bitmap darkBitmap)
        {
            if ((bgColour.R * 0.299 + bgColour.G * 0.587 + bgColour.B * 0.114) > 186)
            {
                return darkBitmap;
            }
            else
            {
                return lightBitmap;
            }
        }

        private void btn_hotkey_Click(object sender, EventArgs e)
        {
            // Find the matching hotkeys so that we can load them in
            // and then show the hotkey form
            /*List<HotkeyKeyboard> _keyboardHotkeys = new List<HotkeyKeyboard>();
            _keyboardHotkeys.AddRange(Program.AppDirectInputManager.GetKeyboardHotkeysByUUID(_selectedProfile.UUID));
            List<HotkeyJoystick> _joystickHotkeys = new List<HotkeyJoystick>();
            _joystickHotkeys.AddRange(Program.AppDirectInputManager.GetJoystickHotkeysByUUID(_selectedProfile.UUID));*/

            string hotkeyHeading = $"Manage your '{_selectedProfile.Name}' Display Profile Hotkeys";
            string hotkeyDescription = $"Choose one or more Hotkeys so that you can apply this Display Profile using your keyboard, joystick or button box. " +
                "This must be a Hotkey that is unique across all your applications otherwise DisplayMagician might not see it. " +
                "Click Add to add it to the list or click the trashcan to remove it from the list. To see all your hotkeys " +
                "go to the Main Window and click the Settings button. ";
            HotkeyForm displayHotkeyForm = new HotkeyForm(HotkeyTask.ChangeDisplayProfile, _selectedProfile.UUID, hotkeyHeading, hotkeyDescription);
            //ilv_saved_shortcuts.SuspendLayout();
            //Program.HotkeyListener.SuspendOn(displayHotkeyForm);
            displayHotkeyForm.ShowDialog(this);
            if (displayHotkeyForm.Changed)
            {
                UpdateHotkeyText();

            }
        }
        private void lbl_hotkey_assigned_Click(object sender, EventArgs e)
        {
            btn_hotkey.PerformClick();
        }

        private void UpdateHotkeyText()
        {

            try
            {
                _shownKeyboardHotkeys = Program.AppProgramSettings.KeyboardHotkeys.Where(k => k.Task == HotkeyTask.ChangeDisplayProfile && k.UUID == _selectedProfile.UUID).ToList();
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"DisplayProfileForm/UpdateHotkeyText: Exception attempting to get the keyboard hotkeys from the settings file that match this taskmode ChangeDisplayProfile and UUID {_selectedProfile.UUID}.");
            }
            try
            {
                _shownJoystickHotkeys = Program.AppProgramSettings.JoystickHotkeys.Where(k => k.Task == HotkeyTask.ChangeDisplayProfile && k.UUID == _selectedProfile.UUID).ToList();
            }
            catch (Exception ex)
            {
                logger.Error(ex, $"DisplayProfileForm/UpdateHotkeyText: Exception attempting to get the joystick hotkeys from the settings file that match this taskmode ChangeDisplayProfile and UUID {_selectedProfile.UUID}.");
            }

            // We want the keyboard hotkeys to win if both are provided. Joystick and keyboard hotkeys do not mix and cannot be used together.
            List<string> hotkeyList = new List<string>();
            if (_shownKeyboardHotkeys.Count > 0)
            {
                foreach (HotkeyKeyboard kb in _shownKeyboardHotkeys)
                {
                    hotkeyList.Add(Program.AppDirectInputManager.GetNameOfKeyboardHotkey(kb));
                }
            }
            else if (_shownJoystickHotkeys.Count > 0)
            {
                foreach (HotkeyJoystick kb in _shownJoystickHotkeys)
                {
                    hotkeyList.Add(Program.AppDirectInputManager.GetNameOfJoystickHotkey(kb));
                }
            }
            string hotkeyText = string.Join(", ", hotkeyList);
            if (hotkeyList.Count > 0)
            {
                if (lbl_hotkey_assigned.InvokeRequired)
                {
                    lbl_hotkey_assigned.Invoke(new Action(() =>
                    {
                        lbl_hotkey_assigned.Text = $"Hotkeys: {hotkeyText}";
                        lbl_hotkey_assigned.Visible = true;
                    }));
                }
                else
                {
                    lbl_hotkey_assigned.Text = $"Hotkeys: {hotkeyText}";
                    lbl_hotkey_assigned.Visible = true;
                }
            }
            else
            {
                if (lbl_hotkey_assigned.InvokeRequired)
                {
                    lbl_hotkey_assigned.Invoke(new Action(() =>
                    {
                        lbl_hotkey_assigned.Text = "Hotkeys: None";
                        lbl_hotkey_assigned.Visible = false;
                    }));
                }
                else
                {
                    lbl_hotkey_assigned.Text = Properties.Resources.NoHotkeys;
                    lbl_hotkey_assigned.Visible = false;
                }

            }

        }

        private void btn_profile_settings_Click(object sender, EventArgs e)
        {
            ProfileItem original = _selectedProfile;
            if (original == null)
                return;

            bool isSavedProfile = ProfileRepository.ContainsProfile(original.UUID);
            ProfileItem updated = new ProfileItem();
            original.CopyTo(updated);
            using ProfileSettingsForm profileSettingsForm = new ProfileSettingsForm();
            profileSettingsForm.Profile = updated;
            profileSettingsForm.ShowDialog(this);
            if (!profileSettingsForm.ProfileSettingChanged)
                return;

            if (isSavedProfile && !ProfileRepository.UpdateSavedProfile(original, updated))
            {
                ShowProfileSaveFailed();
                return;
            }

            if (ReferenceEquals(_selectedProfile, original))
            {
                _selectedProfile = updated;
                dv_profile.Profile = updated;
            }
        }

        private void ShowProfileSaveFailed()
        {
            MessageBox.Show(this, "The display profile could not be saved. It may have changed in another instance. Reopen Display Profiles and try again.",
                "Display Profile Save Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void btn_help_Click(object sender, EventArgs e)
        {
            string targetURL = @"https://github.com/terrymacdonald/DisplayMagician/wiki/Initial-DisplayMagician-Setup";
            ProcessUtils.StartProcess(targetURL, "", ProcessPriority.Normal);
        }

        private void saveProfileToDesktopToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Save_Click(sender, e);
        }

        private void applyToolStripMenuItem_Click(object sender, EventArgs e)
        {
            btn_apply.PerformClick();
        }

        private void deleteProfileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            btn_delete.PerformClick();
        }

        private void sendToClipboardToolStripMenuItem_Click(object sender, EventArgs e)
        {
            string commandline = _selectedProfile.CreateCommand();
            Clipboard.SetText(commandline);
        }

        private void ilv_saved_profiles_ItemDoubleClick(object sender, ItemClickEventArgs e)
        {
            // This is the double click to apply
            _selectedProfile = ProfileRepository.GetProfile(e.Item.Text);

            // Apply the selected profile
            btn_apply.PerformClick();
        }

        private void btn_donate_Click(object sender, EventArgs e)
        {
            string targetURL = "https://github.com/sponsors/terrymacdonald?frequency=one-time";
            ProcessUtils.StartProcess(targetURL, "", ProcessPriority.Normal);
            // Update the settings to say that user has donated.
            Utils.UserHasDonated();
        }

        private void btn_update_Click(object sender, EventArgs e)
        {
            if (ProfileRepository.UserChangingProfiles)
            {
                logger.Error($"DisplayProfileForm/btn_update_Click: The User is currently changing profiles. We can't update the Display Profile settings until they're finished.");
                MessageBox.Show("The User is currently changing profiles. We can't update the Display Profile settings until they're finished.", "User changing profiles", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // check if the user really wants to update
            if (MessageBox.Show(this, $"Update '{_selectedProfile.Name}' with the current display layout and wallpaper? This cannot be undone.", "Update Display Profile?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
            {
                // Check there is a name
                if (String.IsNullOrWhiteSpace(txt_profile_save_name.Text))
                {
                    logger.Warn($"DisplayProfileForm/btn_update_Click: You need to provide a name for this profile before it can be updated.");
                    MessageBox.Show("You need to provide a name for this profile before it can be updated.", "Your profile needs a name", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // Check the name is valid
                if (!Program.IsValidFilename(txt_profile_save_name.Text))
                {
                    logger.Warn($"DisplayProfileForm/btn_update_Click: The profile name cannot contain the following characters: {Path.GetInvalidFileNameChars()}. Unable to save this profile.");
                    MessageBox.Show($"The profile name cannot contain the following characters: [{Path.GetInvalidFileNameChars()}]. Please change the profile name.", "Invalid characters in profile name", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // If we're saving the current profile as a new item
                // then we'll be in "save" mode
                if (_saveOrRenameMode == "rename")
                {
                    // We're in 'rename' mode!
                    // This also means we are going to have to get the latest current Profile and then overwrtite this data

                    // Replace the profile data with the current active profile data
                    ProfileItem updated = new ProfileItem();
                    _selectedProfile.CopyTo(updated);
                    if (!ProfileRepository.CopyCurrentLayoutToProfile(updated) || !ProfileRepository.UpdateSavedProfile(_selectedProfile, updated))
                    {
                        ShowProfileSaveFailed();
                        return;
                    }
                    _selectedProfile = updated;

                    ProfileRepository.RefreshDisplayDetectionState();

                    // Update the active profile so the UI knows which profile is currently in use
                    ProfileRepository.UpdateActiveProfile();

                    // Refresh the Profile UI
                    RefreshDisplayProfileUI();
                    if (Program.AppProgramSettings.InstallDesktopContextMenu)
                    {
                        RefreshInstalledProfileContextMenu();
                    }
                    logger.Trace($"DisplayProfileForm/btn_update_Click: Changing the selected profile in the imagelistview to Profile {_selectedProfile.Name}.");
                    ChangeSelectedProfile(_selectedProfile);

                    SharedLogger.logger.Debug($"DisplayProfileForm/btn_update_Click: The profile {_selectedProfile.Name} was successfully updated with the latest display settings");
                    MessageBox.Show($"The profile {_selectedProfile.Name} was successfully updated with the latest display settings.", "Profile updated", MessageBoxButtons.OK, MessageBoxIcon.Information);

                    // And finally refresh the profile in the display view
                    dv_profile.Profile = _selectedProfile;
                    dv_profile.Refresh();

                    // Disable the Apply button as the curretn settings should be the same as now
                    btn_apply.Visible = false;
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _initialLoadCancellationTokenSource?.Dispose();
                _profileAdaptor?.Dispose();
                components?.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
