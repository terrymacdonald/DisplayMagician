using DisplayMagician.Messaging;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DisplayMagician.UIForms
{
    public partial class MessagesForm : DisplayMagicianForm
    {
        private readonly NLog.Logger logger = NLog.LogManager.GetCurrentClassLogger();

        private WebView2 webView;
        private readonly bool _selectNewestUnreadOnLoad;
        private readonly Font _unreadFont;

        private List<LocalMessage> _messages = new List<LocalMessage>();
        private bool _isUpdatingList = false;

        public MessagesForm() : this(false)
        {
        }

        public MessagesForm(bool selectNewestUnreadOnLoad)
        {
            _selectNewestUnreadOnLoad = selectNewestUnreadOnLoad;
            InitializeComponent();
            _unreadFont = new Font(dgv_messages.Font, FontStyle.Bold);
            Disposed += (_, _) => _unreadFont.Dispose();
            dgv_messages.DefaultCellStyle.BackColor = Color.White;
            dgv_messages.DefaultCellStyle.ForeColor = Color.Black;
            dgv_messages.DefaultCellStyle.SelectionBackColor = SystemColors.Highlight;
            dgv_messages.DefaultCellStyle.SelectionForeColor = SystemColors.HighlightText;
            dgv_messages.ColumnHeadersDefaultCellStyle.BackColor = Color.Gainsboro;
            dgv_messages.ColumnHeadersDefaultCellStyle.ForeColor = Color.Black;
            dgv_messages.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.Gainsboro;
            dgv_messages.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.Black;
            dgv_messages.ColumnHeadersDefaultCellStyle.Font = new Font(dgv_messages.Font, FontStyle.Bold);
            col_title.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        }

        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            _isUpdatingList = true;
            try
            {
                LoadMessagesIntoList();
                await InitializeWebViewIfNeededAsync();
            }
            finally
            {
                _isUpdatingList = false;
            }

            if (!IsDisposed && !Disposing)
                SelectInitialMessage(_selectNewestUnreadOnLoad);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (dgv_messages.Rows.Count > 0)
                dgv_messages.Focus();
        }

        private async Task InitializeWebViewIfNeededAsync()
        {
            if (webView != null)
            {
                return;
            }

            try
            {
                webView = new WebView2
                {
                    Dock = DockStyle.Fill,
                    Visible = false,
                };
                message_content_panel.Controls.Add(webView);
                webView.BringToFront();
                await MessageContentRenderer.InitializeAsync(webView);
            }
            catch (Exception ex)
            {
                webView?.Dispose();
                webView = null;
                logger.Warn(ex, "MessagesForm/InitializeWebViewIfNeeded: WebView2 failed to initialise; fallback label will be used.");
            }
        }

        private void LoadMessagesIntoList()
        {
            bool wasUpdatingList = _isUpdatingList;
            _isUpdatingList = true;
            try
            {
                _messages = Program.GetStoredMessages()
                    .OrderByDescending(message => message.PublishedUtc ?? message.ReceivedUtc)
                    .ToList();
                dgv_messages.Rows.Clear();

                foreach (LocalMessage message in _messages)
                {
                    bool isReleaseAnnouncement = string.Equals(message.Kind, "releaseAnnouncement", StringComparison.OrdinalIgnoreCase);
                    DateTime displayUtc = message.PublishedUtc ?? message.ReceivedUtc;
                    DataGridViewRow row = new DataGridViewRow
                    {
                        Tag = message,
                        DefaultCellStyle = new DataGridViewCellStyle
                        {
                            BackColor = Color.White,
                            Font = message.IsRead ? null : _unreadFont,
                            ForeColor = Color.Black,
                            SelectionBackColor = SystemColors.Highlight,
                            SelectionForeColor = SystemColors.HighlightText,
                        },
                    };

                    row.CreateCells(
                        dgv_messages,
                        isReleaseAnnouncement ? $"Update: {message.Title}" : message.Title,
                        displayUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture));
                    row.Cells[0].ToolTipText = isReleaseAnnouncement
                        ? $"Release update {message.ReleaseVersion} ({message.ReleaseChannel})"
                        : message.Title;
                    dgv_messages.Rows.Add(row);
                }

                UpdateMessageCount();
            }
            finally
            {
                _isUpdatingList = wasUpdatingList;
            }
        }

        private void dgv_messages_SelectionChanged(object sender, EventArgs e)
        {
            if (!_isUpdatingList)
                OpenSelectedMessage();
        }

        private void OpenSelectedMessage()
        {
            DataGridViewRow row = dgv_messages.SelectedRows.Count == 1 ? dgv_messages.SelectedRows[0] : null;
            LocalMessage message = row?.Tag as LocalMessage;
            ConfigureReleaseHeader(message);
            RenderMessage(message);
            SetReadState(row, isRead: true);
        }

        private void btn_mark_read_Click(object sender, EventArgs e)
        {
            ApplyReadStateForSelection(isRead: true);
        }

        private void btn_mark_unread_Click(object sender, EventArgs e)
        {
            ApplyReadStateForSelection(isRead: false);
        }

        private async void btn_update_now_Click(object sender, EventArgs e)
        {
            LocalMessage selectedMessage = dgv_messages.SelectedRows.Count == 1
                ? dgv_messages.SelectedRows[0].Tag as LocalMessage
                : null;

            if (!IsApplicableReleaseAnnouncement(selectedMessage))
            {
                return;
            }

            btn_update_now.Enabled = false;
            btn_update_now.Text = "Starting update...";
            try
            {
                await Program.CheckForAnnouncementUpdateAsync(this, selectedMessage.ReleaseVersion, selectedMessage.ReleaseChannel);
            }
            finally
            {
                if (!IsDisposed)
                    ConfigureReleaseHeader(dgv_messages.SelectedRows.Count == 1 ? dgv_messages.SelectedRows[0].Tag as LocalMessage : null);
            }
        }

        private void ApplyReadStateForSelection(bool isRead)
        {
            if (_isUpdatingList)
            {
                return;
            }

            if (dgv_messages.SelectedRows.Count == 1)
                SetReadState(dgv_messages.SelectedRows[0], isRead);
        }

        private void SetReadState(DataGridViewRow row, bool isRead)
        {
            if (row?.Tag is not LocalMessage message || message.IsRead == isRead)
                return;

            if (!Program.TrySetMessageReadState(new[] { message.Id }, isRead))
            {
                logger.Warn($"MessagesForm/SetReadState: Could not change the read state of message '{message.Id}' to {isRead}.");
                return;
            }

            message.IsRead = isRead;
            row.DefaultCellStyle.Font = isRead ? null : _unreadFont;
            UpdateMessageCount();
            Program.RefreshMessageIndicators();
        }

        private void UpdateMessageCount()
        {
            int unreadCount = _messages.Count(message => !message.IsRead);
            lbl_count.Text = $"{_messages.Count} messages ({unreadCount} unread)";
        }

        private bool IsApplicableReleaseAnnouncement(LocalMessage message)
        {
            if (message == null
                || !string.Equals(message.Kind, "releaseAnnouncement", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(message.UpdateAction, "installIfAvailable", StringComparison.OrdinalIgnoreCase)
                || !Version.TryParse(message.ReleaseVersion, out Version releaseVersion)
                || !Version.TryParse(Program.AppVersion, out Version currentVersion))
            {
                return false;
            }

            bool allowedChannel = string.Equals(message.ReleaseChannel, "stable", StringComparison.OrdinalIgnoreCase)
                || (Program.AppProgramSettings.UpgradeToPreReleases && string.Equals(message.ReleaseChannel, "prerelease", StringComparison.OrdinalIgnoreCase));
            return allowedChannel && releaseVersion > currentVersion;
        }

        private void ConfigureReleaseHeader(LocalMessage message)
        {
            bool isReleaseAnnouncement = message != null
                && string.Equals(message.Kind, "releaseAnnouncement", StringComparison.OrdinalIgnoreCase);
            panel_release_header.Visible = isReleaseAnnouncement;
            if (!isReleaseAnnouncement)
            {
                return;
            }

            lbl_release_heading.Text = $"DisplayMagician update {message.ReleaseVersion} is available";
            bool canInstall = IsApplicableReleaseAnnouncement(message);
            btn_update_now.Visible = canInstall;
            btn_update_now.Enabled = canInstall;
            btn_update_now.Text = "&Update Now";
            lbl_update_status.Visible = !canInstall;
            if (!canInstall
                && Version.TryParse(message.ReleaseVersion, out Version releaseVersion)
                && Version.TryParse(Program.AppVersion, out Version currentVersion)
                && releaseVersion == currentVersion)
            {
                lbl_update_status.Text = "This version currently installed";
            }
            else
            {
                lbl_update_status.Text = "Newer version already installed";
            }
        }

        private void SelectInitialMessage(bool preferUnread = false)
        {
            bool wasUpdatingList = _isUpdatingList;
            _isUpdatingList = true;
            try
            {
                dgv_messages.ClearSelection();
                if (dgv_messages.Rows.Count > 0)
                {
                    int rowIndex = preferUnread ? _messages.FindIndex(message => !message.IsRead) : 0;
                    DataGridViewRow row = dgv_messages.Rows[Math.Max(0, rowIndex)];
                    dgv_messages.CurrentCell = row.Cells[0];
                    row.Selected = true;
                    dgv_messages.FirstDisplayedScrollingRowIndex = row.Index;
                }
            }
            finally
            {
                _isUpdatingList = wasUpdatingList;
            }

            OpenSelectedMessage();
        }

        private void RenderMessage(LocalMessage message)
        {
            if (message == null)
            {
                lbl_fallback.Text = "Select a message to view its content.";
                lbl_fallback.Visible = true;
                if (webView != null)
                {
                    webView.Visible = false;
                }
                return;
            }

            string fullPath = Path.Combine(Program.AppMessagesPath, message.MarkdownFileName ?? string.Empty);
            if (!File.Exists(fullPath))
            {
                logger.Warn($"MessagesForm/RenderMessage: Markdown file is missing (messageId={message.Id}, title={message.Title}, markdownFileName={message.MarkdownFileName}, fullPath={fullPath}).");
                lbl_fallback.Text = "This message content could not be found on disk.";
                lbl_fallback.Visible = true;
                if (webView != null)
                {
                    webView.Visible = false;
                }
                return;
            }

            string rawContent;
            string htmlDoc;
            try
            {
                rawContent = File.ReadAllText(fullPath);
                htmlDoc = MessageContentRenderer.CreateDocument(rawContent, message.Format);
            }
            catch (Exception ex)
            {
                logger.Warn(ex, $"MessagesForm/RenderMessage: Failed to read or parse content (messageId={message.Id}, title={message.Title}, markdownFileName={message.MarkdownFileName}, fullPath={fullPath}).");
                lbl_fallback.Text = "This message content could not be loaded.";
                lbl_fallback.Visible = true;
                if (webView != null)
                {
                    webView.Visible = false;
                }
                return;
            }

            if (webView != null)
            {
                try
                {
                    webView.Visible = true;
                    lbl_fallback.Visible = false;
                    webView.NavigateToString(htmlDoc);
                }
                catch (Exception ex)
                {
                    logger.Warn(ex, $"MessagesForm/RenderMessage: Failed to render HTML in WebView2 (messageId={message.Id}, title={message.Title}, markdownFileName={message.MarkdownFileName}, fullPath={fullPath}).");
                    webView.Visible = false;
                    lbl_fallback.Text = rawContent;
                    lbl_fallback.Visible = true;
                }
            }
            else
            {
                lbl_fallback.Text = rawContent;
                lbl_fallback.Visible = true;
            }
        }

        private void btn_back_Click(object sender, EventArgs e)
        {
            this.Close();
        }

        private async void btn_check_for_new_messages_Click(object sender, EventArgs e)
        {
            btn_check_for_new_messages.Enabled = false;
            try
            {
                await Program.CheckForNewMessagesAsync(this);
                if (!IsDisposed && !Disposing)
                {
                    LoadMessagesIntoList();
                    SelectInitialMessage();
                }
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                    btn_check_for_new_messages.Enabled = true;
            }
        }
    }
}
