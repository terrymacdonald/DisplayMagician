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
    public partial class LoadingForm : DisplayMagicianForm
    {
        private string _title = "DisplayMagician is loading...";
        private string _description = "If you have installed a lot of games over time or have a lot of games installed now, this may take a while!";

        public LoadingForm()
        {
            InitializeComponent();
        }


        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Title
        {
            get
            {
                return _title;
            }
            set
            {
                _title = value;
                lbl_title.Text = _title;
                this.Text = _title;
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public string Description
        {
            get
            {
                return _description;
            }
            set
            {
                _description = value;
                lbl_description.Text = _description;
            }
        }


        private void LoadingForm_Load(object sender, EventArgs e)
        {
            // Centre after WinForms has scaled the splash, before its first paint.
            // The update progress dialog uses the same form and centres on its owner.
            if (this == Program.AppSplashScreen)
                this.CenterOnPrimaryScreen();
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_DISPLAYCHANGE = 0x007E;
            const int WM_DPICHANGED = 0x02E0;
            base.WndProc(ref m);

            if ((m.Msg == WM_DISPLAYCHANGE || m.Msg == WM_DPICHANGED) && this == Program.AppSplashScreen && Visible && IsHandleCreated)
            {
                // Let Windows finish applying the new bounds before measuring the working area.
                BeginInvoke(() =>
                {
                    if (!IsDisposed && !Disposing && Visible)
                        this.CenterOnPrimaryScreen();
                });
            }
        }

    }
}
