using System;
using System.Windows.Forms;
using DisplayMagicianShared;

namespace DisplayMagician.UIForms
{
    internal enum DisplayApplyFailureAction
    {
        Retry,
        RunWithoutChangingDisplays,
        Cancel
    }

    internal partial class DisplayApplyFailureForm : DisplayMagicianForm
    {
        public DisplayApplyFailureAction SelectedAction { get; private set; } = DisplayApplyFailureAction.Cancel;

        public DisplayApplyFailureForm(string profileName, ApplyProfileResult result)
        {
            InitializeComponent();

            bool unavailable = result == ApplyProfileResult.AdapterUnavailable;
            lbl_message.Text = (unavailable
                ? $"DisplayMagician couldn't match '{profileName}' to the available displays. This attempt made no changes."
                : $"DisplayMagician couldn't confirm that all settings in '{profileName}' were applied. Some settings may have changed.") +
                Environment.NewLine + Environment.NewLine +
                "If the layout looks right, choose Keep current layout. Otherwise, check that your displays are on and set to the correct inputs, then choose Try again.";

            btn_run_without_display_change.Visible = false;
            btn_cancel.Visible = false;
            btn_keep.Visible = true;
            btn_retry.Left = btn_keep.Left - btn_retry.Width - (btn_run_without_display_change.Left - btn_retry.Right);
            AcceptButton = CancelButton = btn_keep;
            ActiveControl = btn_keep;
        }

        public DisplayApplyFailureForm(string profileName, bool timedOut, int timeoutSeconds)
        {
            InitializeComponent();

            string result = timedOut ? $"did not finish within {timeoutSeconds} seconds" : "could not be applied";
            lbl_message.Text = $"The display profile '{profileName}' {result}.{Environment.NewLine}{Environment.NewLine}" +
                "Check your displays and inputs, then retry, run the shortcut using your current layout, or cancel." +
                (timedOut ? $"{Environment.NewLine}{Environment.NewLine}Windows does not provide a safe way to cancel an in-progress display change, so DisplayMagician will wait for it to finish before retrying or restoring your layout." : String.Empty);
        }

        private void btn_retry_Click(object sender, EventArgs e)
        {
            SelectedAction = DisplayApplyFailureAction.Retry;
            DialogResult = DialogResult.Retry;
            Close();
        }

        private void btn_run_without_display_change_Click(object sender, EventArgs e)
        {
            SelectedAction = DisplayApplyFailureAction.RunWithoutChangingDisplays;
            DialogResult = DialogResult.Ignore;
            Close();
        }

        private void btn_cancel_Click(object sender, EventArgs e)
        {
            SelectedAction = DisplayApplyFailureAction.Cancel;
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }
}
