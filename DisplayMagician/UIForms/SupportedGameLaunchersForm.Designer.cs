namespace DisplayMagician.UIForms
{
    partial class SupportedGameLaunchersForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && components != null)
                components.Dispose();
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code
        private void InitializeComponent()
        {
            System.Windows.Forms.DataGridViewCellStyle dataGridViewCellStyle1 = new System.Windows.Forms.DataGridViewCellStyle();
            System.Windows.Forms.DataGridViewCellStyle dataGridViewCellStyle2 = new System.Windows.Forms.DataGridViewCellStyle();
            lbl_description = new System.Windows.Forms.Label();
            dgv_launchers = new System.Windows.Forms.DataGridView();
            col_launcher = new System.Windows.Forms.DataGridViewTextBoxColumn();
            col_detection = new System.Windows.Forms.DataGridViewTextBoxColumn();
            col_games = new System.Windows.Forms.DataGridViewTextBoxColumn();
            lbl_note = new System.Windows.Forms.Label();
            btn_close = new System.Windows.Forms.Button();
            ((System.ComponentModel.ISupportInitialize)dgv_launchers).BeginInit();
            SuspendLayout();
            // 
            // lbl_description
            // 
            lbl_description.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            lbl_description.Location = new System.Drawing.Point(16, 16);
            lbl_description.Name = "lbl_description";
            lbl_description.Size = new System.Drawing.Size(628, 44);
            lbl_description.TabIndex = 0;
            lbl_description.Text = "DisplayMagician supports the launchers below. Detection and game counts reflect the current discovery results; opening this window does not rescan games.";
            // 
            // dgv_launchers
            // 
            dgv_launchers.AllowUserToAddRows = false;
            dgv_launchers.AllowUserToDeleteRows = false;
            dgv_launchers.AllowUserToResizeRows = false;
            dgv_launchers.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            dgv_launchers.AutoSizeColumnsMode = System.Windows.Forms.DataGridViewAutoSizeColumnsMode.Fill;
            dgv_launchers.AutoSizeRowsMode = System.Windows.Forms.DataGridViewAutoSizeRowsMode.AllCells;
            dgv_launchers.BackgroundColor = System.Drawing.Color.White;
            dataGridViewCellStyle1.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleLeft;
            dataGridViewCellStyle1.BackColor = System.Drawing.Color.Gainsboro;
            dataGridViewCellStyle1.Font = new System.Drawing.Font("Microsoft Sans Serif", 9F);
            dataGridViewCellStyle1.ForeColor = System.Drawing.Color.Black;
            dataGridViewCellStyle1.SelectionBackColor = System.Drawing.SystemColors.Highlight;
            dataGridViewCellStyle1.SelectionForeColor = System.Drawing.SystemColors.HighlightText;
            dataGridViewCellStyle1.WrapMode = System.Windows.Forms.DataGridViewTriState.True;
            dgv_launchers.ColumnHeadersDefaultCellStyle = dataGridViewCellStyle1;
            dgv_launchers.ColumnHeadersHeightSizeMode = System.Windows.Forms.DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            dgv_launchers.Columns.AddRange(new System.Windows.Forms.DataGridViewColumn[] { col_launcher, col_detection, col_games });
            dataGridViewCellStyle2.Alignment = System.Windows.Forms.DataGridViewContentAlignment.MiddleLeft;
            dataGridViewCellStyle2.BackColor = System.Drawing.Color.White;
            dataGridViewCellStyle2.Font = new System.Drawing.Font("Microsoft Sans Serif", 9F);
            dataGridViewCellStyle2.ForeColor = System.Drawing.Color.Black;
            dataGridViewCellStyle2.SelectionBackColor = System.Drawing.SystemColors.Highlight;
            dataGridViewCellStyle2.SelectionForeColor = System.Drawing.SystemColors.HighlightText;
            dataGridViewCellStyle2.WrapMode = System.Windows.Forms.DataGridViewTriState.False;
            dgv_launchers.DefaultCellStyle = dataGridViewCellStyle2;
            dgv_launchers.EnableHeadersVisualStyles = false;
            dgv_launchers.Location = new System.Drawing.Point(16, 68);
            dgv_launchers.MultiSelect = false;
            dgv_launchers.Name = "dgv_launchers";
            dgv_launchers.ReadOnly = true;
            dgv_launchers.RowHeadersVisible = false;
            dgv_launchers.SelectionMode = System.Windows.Forms.DataGridViewSelectionMode.FullRowSelect;
            dgv_launchers.Size = new System.Drawing.Size(628, 224);
            dgv_launchers.TabIndex = 0;
            // 
            // col_launcher
            // 
            col_launcher.FillWeight = 45F;
            col_launcher.HeaderText = "Supported launcher";
            col_launcher.Name = "col_launcher";
            col_launcher.ReadOnly = true;
            col_launcher.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            // 
            // col_detection
            // 
            col_detection.FillWeight = 28F;
            col_detection.HeaderText = "Launcher detection";
            col_detection.Name = "col_detection";
            col_detection.ReadOnly = true;
            col_detection.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            // 
            // col_games
            // 
            col_games.FillWeight = 27F;
            col_games.HeaderText = "Discovered games";
            col_games.Name = "col_games";
            col_games.ReadOnly = true;
            col_games.SortMode = System.Windows.Forms.DataGridViewColumnSortMode.NotSortable;
            // 
            // lbl_note
            // 
            lbl_note.Anchor = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            lbl_note.Location = new System.Drawing.Point(16, 304);
            lbl_note.Name = "lbl_note";
            lbl_note.Size = new System.Drawing.Size(628, 48);
            lbl_note.TabIndex = 1;
            lbl_note.Text = "Not detected does not mean unsupported. A count of zero does not prove no games are installed. Use Refresh Games List in the shortcut editor to scan again. Other games can be added as executables.";
            // 
            // btn_close
            // 
            btn_close.Anchor = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            btn_close.DialogResult = System.Windows.Forms.DialogResult.OK;
            btn_close.FlatStyle = System.Windows.Forms.FlatStyle.Flat;
            btn_close.Location = new System.Drawing.Point(544, 366);
            btn_close.Name = "btn_close";
            btn_close.Size = new System.Drawing.Size(100, 30);
            btn_close.TabIndex = 1;
            btn_close.Text = "&Close";
            btn_close.UseVisualStyleBackColor = true;
            // 
            // SupportedGameLaunchersForm
            // 
            AcceptButton = btn_close;
            AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            BackColor = System.Drawing.Color.Black;
            CancelButton = btn_close;
            ClientSize = new System.Drawing.Size(660, 412);
            Controls.Add(lbl_description);
            Controls.Add(dgv_launchers);
            Controls.Add(lbl_note);
            Controls.Add(btn_close);
            ForeColor = System.Drawing.Color.White;
            MaximizeBox = false;
            MinimizeBox = false;
            MinimumSize = new System.Drawing.Size(640, 420);
            Name = "SupportedGameLaunchersForm";
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "Supported Game Launchers";
            ((System.ComponentModel.ISupportInitialize)dgv_launchers).EndInit();
            ResumeLayout(false);
        }
        #endregion

        private System.Windows.Forms.Label lbl_description;
        private System.Windows.Forms.DataGridView dgv_launchers;
        private System.Windows.Forms.DataGridViewTextBoxColumn col_launcher;
        private System.Windows.Forms.DataGridViewTextBoxColumn col_detection;
        private System.Windows.Forms.DataGridViewTextBoxColumn col_games;
        private System.Windows.Forms.Label lbl_note;
        private System.Windows.Forms.Button btn_close;
    }
}
