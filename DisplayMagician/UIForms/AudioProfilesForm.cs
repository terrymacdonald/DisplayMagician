using System;
using System.Drawing;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.VisualStyles;
using DisplayMagicianShared;

namespace DisplayMagician.UIForms
{
    public partial class AudioProfilesForm : DisplayMagicianForm
    {
        private AudioProfileItem _selectedAudioProfile;
        private int _audioProfileAdvisoryRefreshVersion;

        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public AudioProfilesForm()
        {
            InitializeComponent();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            Program.RefreshAudioAccessStatus();
            lb_audio_profiles.RefreshInUseProfile(allowModified: true);
            UpdateSelectionState();
        }

        private void AudioProfilesForm_Load(object sender, EventArgs e)
        {
            RefreshAudioProfilesList();
            SelectCurrentAudioProfile();
        }

        private void RefreshAudioProfilesList()
        {
            lb_audio_profiles.Items.Clear();
            foreach (AudioProfileItem audioProfile in AudioProfileRepository.AllAudioProfiles.OrderBy(p => p.Name))
            {
                lb_audio_profiles.Items.Add(audioProfile);
            }
            lb_audio_profiles.RefreshInUseProfile(allowModified: true);
        }

        private void SelectCurrentAudioProfile()
        {
            lb_audio_profiles.SelectedItem = lb_audio_profiles.InUseProfile;
            _selectedAudioProfile = lb_audio_profiles.SelectedItem as AudioProfileItem;
            UpdateSelectionState();
        }

        private void UpdateSelectionState()
        {
            bool hasSelection = _selectedAudioProfile != null;
            btn_update_audio_profile.Visible = hasSelection;
            btn_delete_audio_profile.Visible = hasSelection;
            btn_rename_audio_profile.Visible = hasSelection;
            btn_apply_audio_profile.Visible = hasSelection;
            bool canAccessAudioSettings = AudioProfileRepository.CanAccessAudioSettings;
            btn_create_audio_profile.Enabled = canAccessAudioSettings;
            btn_update_audio_profile.Enabled = hasSelection && canAccessAudioSettings;
            btn_apply_audio_profile.Enabled = hasSelection && canAccessAudioSettings;
            //gb_selected_audio_settings.Visible = hasSelection;

            if (hasSelection && _selectedAudioProfile.WindowsAudioConfig != null)
            {
                txt_audio_profile_settings.Text = _selectedAudioProfile.GenerateSettingsText();
            }
            else
            {
                txt_audio_profile_settings.Clear();
            }

            RefreshAudioProfileAdvisory();
        }

        private async void RefreshAudioProfileAdvisory()
        {
            int refreshVersion = ++_audioProfileAdvisoryRefreshVersion;
            AudioProfileItem selectedAudioProfile = _selectedAudioProfile;
            p_audio_profile_advisory.Visible = false;
            btn_open_microphone_settings.Visible = false;

            if (!AudioProfileRepository.CanAccessAudioSettings)
            {
                p_audio_profile_advisory.BackColor = System.Drawing.Color.FromArgb(194, 31, 31);
                lbl_audio_profile_advisory.ForeColor = System.Drawing.Color.White;
                lbl_audio_profile_advisory.Text = $"✖ Windows has denied microphone access, so DisplayMagician cannot read or apply audio profiles.{Environment.NewLine}Enable microphone access for DisplayMagician in Windows Settings, then return to DisplayMagician.";
                btn_open_microphone_settings.Visible = true;
                p_audio_profile_advisory.Visible = true;
                return;
            }

            if (selectedAudioProfile == null)
                return;

            List<string> unavailableAudioDeviceNames = await Task.Run(() => selectedAudioProfile.GetUnavailableAudioDeviceNames());
            if (IsDisposed || refreshVersion != _audioProfileAdvisoryRefreshVersion || selectedAudioProfile != _selectedAudioProfile)
                return;

            if (unavailableAudioDeviceNames.Count > 0)
            {
                p_audio_profile_advisory.BackColor = System.Drawing.Color.FromArgb(255, 193, 7);
                lbl_audio_profile_advisory.ForeColor = System.Drawing.Color.Black;
                lbl_audio_profile_advisory.Text = $"⚠ Your audio profile may not apply as expected.{Environment.NewLine}DisplayMagician could not detect the following: {String.Join(", ", unavailableAudioDeviceNames)}. This may be normal if an associated display or device is disconnected or powered off. You may still apply the profile but it may not apply as expected.";
                p_audio_profile_advisory.Visible = true;
            }
        }

        private void lb_audio_profiles_SelectedIndexChanged(object sender, EventArgs e)
        {
            _selectedAudioProfile = lb_audio_profiles.SelectedItem as AudioProfileItem;
            UpdateSelectionState();
        }

        private void btn_create_audio_profile_Click(object sender, EventArgs e)
        {
            using (AudioProfileNameForm nameForm = new AudioProfileNameForm(AudioProfileNameFormMode.Create))
            {
                nameForm.StartPosition = FormStartPosition.CenterParent;
                if (nameForm.ShowDialog(this) != DialogResult.OK)
                    return;

                AudioProfileItem newAudioProfile = new AudioProfileItem { Name = nameForm.ProfileName };
                if (!newAudioProfile.CreateProfileFromCurrentAudioSettings())
                {
                    MessageBox.Show(this, "Windows has not allowed DisplayMagician to access audio settings. Enable microphone access in Windows Settings, then return to DisplayMagician.", "Audio Access Required", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                if (AudioProfileRepository.AddAudioProfile(newAudioProfile))
                {
                    RefreshAudioProfilesList();
                    lb_audio_profiles.SelectedItem = newAudioProfile;
                    _selectedAudioProfile = newAudioProfile;
                }
                else
                {
                    MessageBox.Show(this, "Unable to create the Audio Profile.", "Audio Profile", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void btn_update_audio_profile_Click(object sender, EventArgs e)
        {
            AudioProfileItem selected = lb_audio_profiles.SelectedItem as AudioProfileItem;
            if (selected == null)
                return;

            if (MessageBox.Show(this,
                $"Do you really want to overwrite the audio settings in the '{selected.Name}' Audio Profile with the audio settings currently in use? This cannot be undone.",
                "Update Audio Profile settings?",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }

            AudioProfileItem original = new AudioProfileItem();
            selected.CopyTo(original);
            if (selected.CreateProfileFromCurrentAudioSettings())
            {
                if (!AudioProfileRepository.SaveAudioProfiles())
                {
                    original.CopyTo(selected);
                    MessageBox.Show(this, "The audio profile change could not be saved.",
                        "Audio Profile Save Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                RefreshAudioProfilesList();
                lb_audio_profiles.SelectedItem = selected;
                _selectedAudioProfile = selected;
            }
            else
            {
                MessageBox.Show(this, "Unable to update the Audio Profile from current settings.", "Audio Profile", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btn_rename_audio_profile_Click(object sender, EventArgs e)
        {
            AudioProfileItem selected = lb_audio_profiles.SelectedItem as AudioProfileItem;
            if (selected == null)
                return;

            using (AudioProfileNameForm nameForm = new AudioProfileNameForm(AudioProfileNameFormMode.Rename, selected.Name))
            {
                nameForm.StartPosition = FormStartPosition.CenterParent;
                if (nameForm.ShowDialog(this) != DialogResult.OK)
                    return;

                if (AudioProfileRepository.RenameAudioProfile(selected, nameForm.ProfileName))
                {
                    RefreshAudioProfilesList();
                    lb_audio_profiles.SelectedItem = selected;
                    _selectedAudioProfile = selected;
                }
                else
                {
                    MessageBox.Show(this, "Unable to rename the Audio Profile.", "Audio Profile", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void btn_delete_audio_profile_Click(object sender, EventArgs e)
        {
            AudioProfileItem selected = lb_audio_profiles.SelectedItem as AudioProfileItem;
            if (selected == null)
                return;

            DialogResult result = MessageBox.Show(this,
                $"Delete the Audio Profile '{selected.Name}'? This cannot be undone.",
                "Delete Audio Profile",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (result != DialogResult.Yes)
                return;

            if (AudioProfileRepository.RemoveAudioProfile(selected))
            {
                RefreshAudioProfilesList();
                SelectCurrentAudioProfile();
            }
            else
            {
                MessageBox.Show(this, "Unable to delete the selected Audio Profile.", "Audio Profile", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async void btn_apply_audio_profile_Click(object sender, EventArgs e)
        {
            AudioProfileItem selected = lb_audio_profiles.SelectedItem as AudioProfileItem;
            if (selected == null)
                return;

            btn_apply_audio_profile.Enabled = false;
            try
            {
                int audioDeviceWaitMilliseconds = Program.AppProgramSettings.AudioDeviceWaitSecs * 1000;
                while (true)
                {
                    if (!Program.AppBackgroundTaskSemaphoreSlim.Wait(0))
                    {
                        MessageBox.Show(this, "Wait for the current shortcut or profile change to finish before applying an audio profile.",
                            "DisplayMagician Is Busy", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        return;
                    }

                    List<string> missingAudioDeviceNames = null;
                    bool applied;
                    try
                    {
                        applied = await Task.Run(() => selected.TrySetActive(audioDeviceWaitMilliseconds, 500, out missingAudioDeviceNames));
                        if (applied)
                            AudioProfileRepository.UpdateActiveAudioProfile();
                    }
                    finally
                    {
                        Program.AppBackgroundTaskSemaphoreSlim.Release();
                    }

                    if (IsDisposed)
                        return;
                    lb_audio_profiles.RefreshInUseProfile(allowModified: true);
                    if (applied)
                    {
                        logger.Trace($"AudioProfilesForm/btn_apply_audio_profile_Click: Applied '{selected.Name}' audio profile successfully.");
                        return;
                    }

                    logger.Warn($"AudioProfilesForm/btn_apply_audio_profile_Click: Could not apply '{selected.Name}' audio profile. Missing audio devices: {String.Join(", ", missingAudioDeviceNames ?? new List<string>())}.");
                    using (AudioApplyFailureForm failureForm = new AudioApplyFailureForm(selected.Name, missingAudioDeviceNames, AudioApplyFailureContext.AudioProfile))
                    {
                        if (failureForm.ShowDialog(this) != DialogResult.Retry || failureForm.SelectedAction != AudioApplyFailureAction.Retry)
                            return;
                    }
                }
            }
            finally
            {
                if (!IsDisposed)
                    btn_apply_audio_profile.Enabled = true;
            }
        }

        private void btn_open_microphone_settings_Click(object sender, EventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:privacy-microphone") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                logger.Warn(ex, "AudioProfilesForm/btn_open_microphone_settings_Click: Could not open Windows microphone privacy settings.");
                MessageBox.Show(this, "DisplayMagician could not open Windows microphone privacy settings. Open Settings > Privacy & security > Microphone and enable access for DisplayMagician.", "Audio Access", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void btn_back_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void groupbox_Paint(object sender, PaintEventArgs e)
        {
            base.OnPaint(e);

            GroupBox groupbox = sender as GroupBox;

            if (!groupbox.Enabled)
            {
                int x = groupbox.ClientRectangle.X + 3;
                int y = groupbox.ClientRectangle.Y;

                TextRenderer.DrawText(e.Graphics, groupbox.Text,
                    groupbox.Font, new Point(x, y), Color.Gray,
                    TextFormatFlags.LeftAndRightPadding);
            }
        }

        private void checkbox_Paint(object sender, PaintEventArgs e)
        {
            base.OnPaint(e);

            CheckBox checkbox = sender as CheckBox;

            if (!checkbox.Enabled)
            {
                int x = checkbox.ClientRectangle.X + CheckBoxRenderer.GetGlyphSize(
                    e.Graphics, CheckBoxState.UncheckedNormal).Width;
                int y = checkbox.ClientRectangle.Y + 1;

                TextRenderer.DrawText(e.Graphics, checkbox.Text,
                    checkbox.Font, new Point(x, y), Color.Gray,
                    TextFormatFlags.LeftAndRightPadding);
            }
        }

        private void label_Paint(object sender, PaintEventArgs e)
        {
            base.OnPaint(e);

            Label label = sender as Label;

            if (!label.Enabled)
            {
                int x = label.ClientRectangle.X - 3;
                int y = label.ClientRectangle.Y;

                TextRenderer.DrawText(e.Graphics, label.Text,
                    label.Font, new Point(x, y), Color.Gray,
                    TextFormatFlags.LeftAndRightPadding);
            }
        }
    }
}
