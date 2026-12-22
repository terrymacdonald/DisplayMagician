using Markdig;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace DisplayMagician.UIForms
{
    public partial class ShortcutErrorForm : DisplayMagicianForm
    {
        public ShortcutErrorForm()
        {
            InitializeComponent();
        }

        /// <summary>Validation errors written as Markdown list items.</summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2227", Justification = "The caller supplies the current validation results.")]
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
        }

        private async void ShortcutErrorForm_Shown(object sender, EventArgs e)
        {
            if (Errors is not { Count: > 0 })
                return;

            string markdown = "**Fix these issues before saving the shortcut.**\n\n"
                + string.Join("\n", Errors.Select(error => "- " + error.ReplaceLineEndings("\n  ")));
            await MessageContentRenderer.ShowMarkdownAsync(web_errors, txt_errors, markdown, Markdown.ToPlainText(markdown).ReplaceLineEndings());
        }
    }
}
