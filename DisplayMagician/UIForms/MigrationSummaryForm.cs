using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace DisplayMagician.UIForms
{
    public partial class MigrationSummaryForm : DisplayMagicianForm
    {
        #region Properties

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal IReadOnlyList<ConfigMigrationRunner.MigrationNotice> Notices { get; set; } =
            Array.Empty<ConfigMigrationRunner.MigrationNotice>();

        #endregion

        #region Constructors

        public MigrationSummaryForm()
        {
            InitializeComponent();
        }

        #endregion

        #region Methods

        private void MigrationSummaryForm_Load(object sender, EventArgs e)
        {
            ActiveControl = btn_close;
        }

        private async void MigrationSummaryForm_Shown(object sender, EventArgs e)
        {
            string text = string.Join(Environment.NewLine + Environment.NewLine, Notices.Select(notice =>
                string.IsNullOrWhiteSpace(notice.Title) ? notice.Message : $"{notice.Title}{Environment.NewLine}{notice.Message}"));
            string markdown = string.Join("\n\n", Notices.Select(notice =>
                string.IsNullOrWhiteSpace(notice.Title) ? notice.Message : $"**{notice.Title}**\n\n{notice.Message}"));
            await MessageContentRenderer.ShowMarkdownAsync(web_summary, rtb_summary, markdown, text);
        }

        #endregion
    }
}
