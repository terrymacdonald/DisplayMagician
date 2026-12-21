using Markdig;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace DisplayMagician.UIForms
{
    public partial class ShortcutErrorForm : DisplayMagicianForm
    {
        private static readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();
        private string _markdown;
        private bool _browserFailed;

        public ShortcutErrorForm()
        {
            InitializeComponent();
        }

        /// <summary>Validation errors written as Markdown list items.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public List<string> Errors
        {
            get;
            set;
        }

        internal static string InlineCode(string value)
        {
            // A longer delimiter keeps any backticks in a file name inside the code span.
            string delimiter = new string('`', value.Count(character => character == '`') + 1);
            return $"{delimiter} {value.ReplaceLineEndings(" ")} {delimiter}";
        }

        private void ShortcutErrorForm_Load(object sender, EventArgs e)
        {
            ActiveControl = btn_save;
            if (Errors is not { Count: > 0 })
                return;

            _markdown = "**Fix these issues before saving the shortcut.**\n\n"
                + string.Join("\n", Errors.Select(error => "- " + error.ReplaceLineEndings("\n  ")));
            txt_errors.Text = Markdown.ToPlainText(_markdown).ReplaceLineEndings();
        }

        private async void ShortcutErrorForm_Shown(object sender, EventArgs e)
        {
            if (_markdown == null)
                return;

            try
            {
                string html = MessageContentRenderer.CreateDocument(_markdown, "md");
                var navigate = await MessageContentRenderer.InitializeAsync(web_errors);
                if (IsDisposed || Disposing || !Visible)
                    return;

                web_errors.CoreWebView2.ProcessFailed += WebErrors_ProcessFailed;
                bool rendered = await navigate(html).WaitAsync(TimeSpan.FromSeconds(15));
                if (IsDisposed || Disposing || !Visible || _browserFailed)
                    return;

                if (rendered)
                {
                    web_errors.Show();
                    txt_errors.Hide();
                }
                else
                    logger.Warn("ShortcutErrorForm/ShortcutErrorForm_Shown: WebView2 could not display the shortcut errors. Showing text.");
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing && !_browserFailed)
                    logger.Warn(ex, "ShortcutErrorForm/ShortcutErrorForm_Shown: Could not display Markdown shortcut errors. Showing text.");
            }
        }

        private void WebErrors_ProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            if (IsDisposed || Disposing || _browserFailed ||
                e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited))
                return;

            _browserFailed = true;
            web_errors.Hide();
            txt_errors.Show();
            logger.Warn($"ShortcutErrorForm/WebErrors_ProcessFailed: {e.ProcessFailedKind} ({e.Reason}). Showing text.");
        }
    }
}
