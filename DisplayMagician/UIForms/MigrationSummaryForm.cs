using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Microsoft.Web.WebView2.Core;

namespace DisplayMagician.UIForms
{
    public partial class MigrationSummaryForm : DisplayMagicianForm
    {
        #region Class Variables

        private readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        #endregion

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
            rtb_summary.Text = string.Join(Environment.NewLine + Environment.NewLine, Notices.Select(notice =>
                string.IsNullOrWhiteSpace(notice.Title) ? notice.Message : $"{notice.Title}{Environment.NewLine}{notice.Message}"));
            ActiveControl = btn_close;
        }

        private async void MigrationSummaryForm_Shown(object sender, EventArgs e)
        {
            try
            {
                string markdown = string.Join("\n\n", Notices.Select(notice =>
                    string.IsNullOrWhiteSpace(notice.Title) ? notice.Message : $"**{notice.Title}**\n\n{notice.Message}"));
                string html = MessageContentRenderer.CreateDocument(markdown, "md");
                await MessageContentRenderer.InitializeAsync(web_summary, html);
                if (IsDisposed || Disposing || !Visible)
                    return;

                web_summary.CoreWebView2.ProcessFailed += WebSummary_ProcessFailed;
                web_summary.NavigationCompleted += WebSummary_NavigationCompleted;
                web_summary.NavigateToString(html);
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing)
                    logger.Warn(ex, "MigrationSummaryForm/MigrationSummaryForm_Shown: Could not render the migration summary. Showing text.");
            }
        }

        private void WebSummary_NavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (IsDisposed || Disposing || !Visible)
                return;

            web_summary.NavigationCompleted -= WebSummary_NavigationCompleted;
            if (!e.IsSuccess)
            {
                logger.Warn($"MigrationSummaryForm/WebSummary_NavigationCompleted: Navigation failed with {e.WebErrorStatus}. Showing text.");
                return;
            }

            web_summary.Show();
            rtb_summary.Hide();
        }

        private void WebSummary_ProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            if (IsDisposed || Disposing ||
                e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited))
                return;

            web_summary.NavigationCompleted -= WebSummary_NavigationCompleted;
            web_summary.Hide();
            rtb_summary.Show();
            logger.Warn($"MigrationSummaryForm/WebSummary_ProcessFailed: {e.ProcessFailedKind} ({e.Reason}). Showing text.");
        }

        #endregion
    }
}
