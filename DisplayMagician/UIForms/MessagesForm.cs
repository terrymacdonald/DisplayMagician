using DisplayMagician.Messaging;
using Microsoft.Web.WebView2.Core;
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

        private Func<string, Task<bool>> _navigateMessage;
        private int _messageRenderVersion;
        private string _messageFallbackText;
        private readonly bool _selectNewestUnreadOnLoad;
        [System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "CA2213", Justification = "The Disposed handler releases this font after the grid and all rows using it have been disposed.")]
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

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            LoadMessagesIntoList();
            _isUpdatingList = true;
            if (dgv_messages.Rows.Count > 0)
                lbl_fallback.Text = Properties.Resources.LoadingMessages;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (dgv_messages.Rows.Count > 0)
                dgv_messages.Focus();
            try
            {
                _navigateMessage = await MessageContentRenderer.InitializeAsync(web_message);
                if (!IsDisposed && !Disposing)
                    web_message.CoreWebView2.ProcessFailed += WebMessage_ProcessFailed;
            }
            catch (Exception ex)
            {
                _navigateMessage = null;
                if (!IsDisposed && !Disposing)
                    logger.Warn(ex, "MessagesForm/OnShown: WebView2 could not start. Showing fallback text.");
            }
            finally
            {
                _isUpdatingList = false;
            }

            if (!IsDisposed && !Disposing && Visible)
                SelectInitialMessage(_selectNewestUnreadOnLoad);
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
            btn_update_now.Text = Properties.Resources.StartingUpdate;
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
            btn_update_now.Text = Properties.Resources.UpdateNow;
            lbl_update_status.Visible = !canInstall;
            if (!canInstall
                && Version.TryParse(message.ReleaseVersion, out Version releaseVersion)
                && Version.TryParse(Program.AppVersion, out Version currentVersion)
                && releaseVersion == currentVersion)
            {
                lbl_update_status.Text = Properties.Resources.CurrentVersionInstalled;
            }
            else
            {
                lbl_update_status.Text = Properties.Resources.NewerVersionInstalled;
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

        private async void RenderMessage(LocalMessage message)
        {
            int renderVersion = ++_messageRenderVersion;
            _messageFallbackText = null;
            web_message.Hide();
            lbl_fallback.Show();

            if (message == null)
            {
                lbl_fallback.Text = Properties.Resources.SelectMessage;
                return;
            }

            string fullPath = Path.Combine(Program.AppMessagesPath, message.MarkdownFileName ?? string.Empty);
            if (!File.Exists(fullPath))
            {
                logger.Warn($"MessagesForm/RenderMessage: Markdown file is missing (messageId={message.Id}, title={message.Title}, markdownFileName={message.MarkdownFileName}, fullPath={fullPath}).");
                lbl_fallback.Text = Properties.Resources.MessageMissing;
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
                lbl_fallback.Text = Properties.Resources.MessageLoadFailed;
                return;
            }

            _messageFallbackText = rawContent;
            if (_navigateMessage == null)
            {
                lbl_fallback.Text = rawContent;
                return;
            }

            lbl_fallback.Text = Properties.Resources.LoadingMessage;
            try
            {
                await Task.Yield();
                if (IsDisposed || Disposing || !Visible || renderVersion != _messageRenderVersion)
                    return;

                bool rendered = await _navigateMessage(htmlDoc).WaitAsync(TimeSpan.FromSeconds(15));
                if (IsDisposed || Disposing || !Visible || renderVersion != _messageRenderVersion)
                    return;

                if (rendered)
                {
                    web_message.Show();
                    lbl_fallback.Hide();
                }
                else
                {
                    lbl_fallback.Text = rawContent;
                    logger.Warn($"MessagesForm/RenderMessage: WebView2 could not display message {message.Id}. Showing fallback text.");
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed && !Disposing && renderVersion == _messageRenderVersion)
                {
                    lbl_fallback.Text = rawContent;
                    logger.Warn(ex, $"MessagesForm/RenderMessage: Could not display message {message.Id}. Showing fallback text.");
                }
            }
        }

        private void WebMessage_ProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            if (IsDisposed || Disposing ||
                e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited))
                return;

            _messageRenderVersion++;
            web_message.Hide();
            if (_messageFallbackText != null)
                lbl_fallback.Text = _messageFallbackText;
            lbl_fallback.Show();
            logger.Warn($"MessagesForm/WebMessage_ProcessFailed: {e.ProcessFailedKind} ({e.Reason}). Showing fallback text.");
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
