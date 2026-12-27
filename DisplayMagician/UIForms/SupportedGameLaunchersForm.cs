using System;
using System.Globalization;
using DisplayMagician.GameLibraries;

namespace DisplayMagician.UIForms
{
    public partial class SupportedGameLaunchersForm : DisplayMagicianForm
    {
        public SupportedGameLaunchersForm()
        {
            InitializeComponent();
            // Apply after Designer initialization to prevent inheriting the form's white foreground.
            dgv_launchers.ForeColor = System.Drawing.Color.Black;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            foreach (GameLibrary library in GameLibrary.GetSupportedLibraries())
            {
                dgv_launchers.Rows.Add(GameLibrary.GetLibraryDisplayName(library.GameLibraryType),
                    library.IsGameLibraryInstalled ? "Detected" : "Not detected",
                    GameLibrary.GamesLoaded ? library.InstalledGameCount.ToString(CultureInfo.CurrentCulture) : "Not scanned");
            }
        }

        private void dgv_launchers_SelectionChanged(object sender, EventArgs e)
        {
            dgv_launchers.ClearSelection();
        }
    }
}
