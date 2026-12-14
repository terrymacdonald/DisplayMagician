using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DisplayMagician.UIForms
{
    public partial class UpgradeForm : DisplayMagicianForm
    {
        private readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        public UpgradeForm()
        {
            InitializeComponent();
            //wb_changelog.Navigate(_changelogWebsite);
            lnk_changelog.Text = ChangelogURL;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Remind { get; set;  } = false;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IgnoreVersion { get; private set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool IsMandatoryUpdate { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string ChangelogURL { get; set; } = "https://github.com/terrymacdonald/DisplayMagician/releases";

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string ReleaseNotesHtml { get; set; } = string.Empty;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string ReleaseNotesFormat { get; set; } = "md";

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string ReleaseHeading { get; set; } = "DisplayMagician update available";

        private void btn_skip_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Remind = false;
            IgnoreVersion = true;
            this.Close();
        }

        private void btn_upgrade_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.OK;
            Remind = false;
            this.Close();
        }

        private void btn_remind_later_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Remind = true;
            this.Close();
        }

        private async void UpgradeForm_Load(object sender, EventArgs e)
        {
            if (IsMandatoryUpdate)
            {
                btn_remind_later.Visible = false;
                btn_skip.Visible = false;
            }

            lnk_changelog.Text = ChangelogURL;
            lbl_release_heading.Text = ReleaseHeading;
            if (!string.IsNullOrWhiteSpace(ReleaseNotesHtml))
            {
                try
                {
                    await MessageContentRenderer.InitializeAsync(web_release_notes);
                    if (IsDisposed)
                        return;
                    web_release_notes.NavigateToString(MessageContentRenderer.CreateDocument(ReleaseNotesHtml, ReleaseNotesFormat));
                    web_release_notes.Show();
                    rtb_message.Hide();
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, "UpgradeForm/UpgradeForm_Load: WebView2 failed to render release notes; showing fallback text.");
                    rtb_message.Text = "The release notes could not be displayed. You can use the changelog link below for more information.";
                    rtb_message.Show();
                }
            }
            else
            {
                rtb_message.Text = "Release notes for this update are not available locally. You can use the changelog link below for more information.";
                rtb_message.Show();
            }

            CenterToParent();
        }

        private void lnk_changelog_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            MessageContentRenderer.OpenExternalLink(ChangelogURL);
        }
    }
}
