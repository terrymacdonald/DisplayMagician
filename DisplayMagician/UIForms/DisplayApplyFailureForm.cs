using System;
using System.Windows.Forms;
using DisplayMagicianShared;

namespace DisplayMagician.UIForms
{
    internal enum DisplayApplyFailureAction
    {
        Retry,
        ContinueWithCurrentLayout,
        Cancel
    }

    internal partial class DisplayApplyFailureForm : DisplayMagicianForm
    {
        public DisplayApplyFailureAction SelectedAction { get; private set; } = DisplayApplyFailureAction.ContinueWithCurrentLayout;

        public DisplayApplyFailureForm(string profileName, ApplyProfileResult result)
        {
            InitializeComponent();

            bool unavailable = result == ApplyProfileResult.AdapterUnavailable;
            lbl_message.Text = (unavailable
                ? $"DisplayMagician couldn't match '{profileName}' to the available displays. This attempt made no changes."
                : $"DisplayMagician couldn't confirm that all settings in '{profileName}' were applied. Some settings may have changed.") +
                Environment.NewLine + Environment.NewLine +
                "Check that your displays are on and set to the correct inputs, then choose Try again, or Continue with the current display layout.";
            ActiveControl = btn_run_without_display_change;
        }

        private void btn_retry_Click(object sender, EventArgs e)
        {
            SelectedAction = DisplayApplyFailureAction.Retry;
            DialogResult = DialogResult.Retry;
            Close();
        }

        private void btn_run_without_display_change_Click(object sender, EventArgs e)
        {
            SelectedAction = DisplayApplyFailureAction.ContinueWithCurrentLayout;
            DialogResult = DialogResult.Ignore;
            Close();
        }

    }
}
