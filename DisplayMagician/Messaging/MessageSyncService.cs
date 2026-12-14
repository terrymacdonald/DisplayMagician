using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DisplayMagicianShared;
using DisplayMagicianShared.Windows;
using Newtonsoft.Json;

namespace DisplayMagician.Messaging
{
    public sealed class MessageSyncService
    {
        private sealed class DownloadedMessageBody
        {
            public DownloadedMessageBody(byte[] bytes, string content)
            {
                Bytes = bytes;
                Content = content;
            }

            public byte[] Bytes { get; }
            public string Content { get; }
        }

        private const int CurrentSchemaVersion = 1;
        private const int MaxStoredMessages = 50;
        private static readonly TimeSpan DailyInterval = TimeSpan.FromHours(24);
        private static readonly HashSet<string> SupportedFormats = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "html",
            "md",
            "markdown"
        };
        private static readonly Regex MessageMediaUrlPattern = new Regex(@"(?<url>(?:https?://[^\s\""'<>\)\]]+)?/messages/media/(?<id>[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}))", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly HttpClient _httpClient;
        private readonly NLog.Logger _logger;
        private readonly string _manifestUrl;
        private readonly string _messagesFolderPath;
        private readonly string _storePath;
        private readonly object _storeLock = new object();

        public MessageSyncService(HttpClient httpClient, NLog.Logger logger, string manifestUrl, string messagesFolderPath)
        {
            _httpClient = httpClient;
            _logger = logger;
            _manifestUrl = manifestUrl;
            _messagesFolderPath = messagesFolderPath;
            _storePath = Path.Combine(_messagesFolderPath, "MessagesIndex.json");
        }

        public void EnsureStorage()
        {
            try
            {
                Directory.CreateDirectory(_messagesFolderPath);
                if (!File.Exists(_storePath))
                {
                    SaveStore(new MessageStoreDocument());
                    _logger.Info($"MessageSyncService/EnsureStorage: Created new message index store at {_storePath}.");
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, $"MessageSyncService/EnsureStorage: Failed to initialise message store (messagesFolderPath={_messagesFolderPath}, storePath={_storePath}).");
            }
        }

        public bool IsDailyCheckDue()
        {
            MessageStoreDocument store = LoadStore();
            if (!store.LastSuccessfulCheckUtc.HasValue)
            {
                return true;
            }

            return (DateTime.UtcNow - store.LastSuccessfulCheckUtc.Value) >= DailyInterval;
        }

        public int GetUnreadCount()
        {
            MessageStoreDocument store = LoadStore();
            return store.Messages.Count(m => !m.IsRead);
        }

        public List<LocalMessage> GetMessages()
        {
            MessageStoreDocument store = LoadStore();
            return store.Messages
                .OrderByDescending(m => m.ReceivedUtc)
                .ThenByDescending(m => m.PublishedUtc ?? DateTime.MinValue)
                .ToList();
        }

        public bool SetReadState(IEnumerable<string> ids, bool isRead)
        {
            if (ids == null)
            {
                return false;
            }

            HashSet<string> idSet = new HashSet<string>(ids.Where(i => !string.IsNullOrWhiteSpace(i)), StringComparer.OrdinalIgnoreCase);
            if (idSet.Count == 0)
            {
                return false;
            }

            lock (_storeLock)
            {
                MessageStoreDocument store = LoadStore();
                bool changed = false;
                foreach (LocalMessage message in store.Messages)
                {
                    if (idSet.Contains(message.Id) && message.IsRead != isRead)
                    {
                        message.IsRead = isRead;
                        changed = true;
                    }
                }

                return changed && SaveStore(store);
            }
        }

        public async Task<MessageSyncResult> SyncMessagesAsync(string appVersion, CancellationToken cancellationToken, MessageManifestDocument suppliedManifest = null, Uri suppliedManifestUri = null, bool authoritativeSnapshot = false)
        {
            MessageStoreDocument store;
            lock (_storeLock)
            {
                store = LoadStore();
                store.LastAttemptCheckUtc = DateTime.UtcNow;
                SaveStore(store);
            }

            _logger.Trace($"MessageSyncService/SyncMessagesAsync: Starting sync (manifestUrl={_manifestUrl}, appVersion={appVersion}, existingMessages={store.Messages.Count}).");

            MessageManifestDocument manifest = suppliedManifest ?? await DownloadManifestAsync(cancellationToken).ConfigureAwait(false);
            if (manifest == null)
            {
                _logger.Warn($"MessageSyncService/SyncMessagesAsync: Manifest download/parsing returned null (manifestUrl={_manifestUrl}).");
                return new MessageSyncResult { Success = false, UnreadCount = store.Messages.Count(m => !m.IsRead) };
            }

            if (manifest.SchemaVersion > CurrentSchemaVersion)
            {
                _logger.Warn($"MessageSyncService/SyncMessagesAsync: Unsupported message schema version {manifest.SchemaVersion} (supported up to schema version {CurrentSchemaVersion}, manifestUrl={_manifestUrl}).");
                return new MessageSyncResult { Success = false, UnreadCount = store.Messages.Count(m => !m.IsRead) };
            }

            HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> currentVendorIds = GetCurrentVendorIds();
            Uri manifestUri = suppliedManifestUri ?? new Uri(_manifestUrl, UriKind.Absolute);
            int newMessages = 0;
            bool hasDeferredMessages = manifest.HasDeferredEntries;
            List<string> pendingBodyDeletes = new List<string>();

            if (authoritativeSnapshot && !manifest.HasDeferredEntries)
            {
                HashSet<string> snapshotIds = new HashSet<string>(
                    (manifest.Messages ?? new List<MessageManifestEntry>())
                        .Where(entry => entry != null && Guid.TryParse(entry.Id, out _))
                        .Select(entry => entry.Id),
                    StringComparer.OrdinalIgnoreCase);

                foreach (LocalMessage localMessage in store.Messages.Where(message => !snapshotIds.Contains(message.Id)).ToList())
                {
                    store.Messages.Remove(localMessage);
                    pendingBodyDeletes.Add(localMessage.MarkdownFileName);
                    _logger.Info($"MessageSyncService/SyncMessagesAsync: Removed message id={localMessage.Id} because it is absent from the authoritative client sync snapshot.");
                }
            }

            foreach (MessageManifestEntry entry in manifest.Messages ?? new List<MessageManifestEntry>())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!TryValidateEntry(entry, seenIds))
                {
                    continue;
                }

                // Process retraction and message deletion directly in metadata flow
                if (entry.Status != null && entry.Status.Equals("deleted", StringComparison.OrdinalIgnoreCase))
                {
                    LocalMessage localToRemove = store.Messages.FirstOrDefault(m => m.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
                    if (localToRemove != null)
                    {
                        store.Messages.Remove(localToRemove);
                        pendingBodyDeletes.Add(localToRemove.MarkdownFileName);
                        _logger.Info($"MessageSyncService/SyncMessagesAsync: Retracted and deleted message id={entry.Id} based on manifest tombstone.");
                    }
                    continue;
                }

                // Explicit testing of message format for future compatibility
                string format = entry.Format;
                if (string.IsNullOrWhiteSpace(format))
                {
                    string urlToCheck = entry.Url;
                    if (!string.IsNullOrWhiteSpace(urlToCheck))
                    {
                        if (urlToCheck.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || urlToCheck.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
                        {
                            format = "html";
                        }
                        else
                        {
                            format = "md";
                        }
                    }
                    else
                    {
                        format = "md";
                    }
                }
                format = format.ToLowerInvariant();
                if (format == "markdown")
                {
                    format = "md";
                }

                if (!SupportedFormats.Contains(format))
                {
                    _logger.Warn($"MessageSyncService/SyncMessagesAsync: Skipping message id={entry.Id} due to unsupported format '{format}'. Supported formats are (html, md, markdown).");
                    continue;
                }

                string messageKind = GetMessageKind(entry);

                LocalMessage existing = store.Messages.FirstOrDefault(m => m.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
                if (existing != null)
                {
                    // Check if the local content matches the manifest before skipping a download.
                    string checkPath = Path.Combine(_messagesFolderPath, existing.MarkdownFileName);
                    if (File.Exists(checkPath) && string.Equals(existing.Sha256?.Trim(), entry.Sha256?.Trim(), StringComparison.OrdinalIgnoreCase)
                        && await IsFileHashValidAsync(checkPath, entry.Sha256, cancellationToken).ConfigureAwait(false))
                    {
                        try
                        {
                            if (!await SyncDeclaredMessageMediaAsync(manifestUri, entry.Media, cancellationToken).ConfigureAwait(false))
                            {
                                hasDeferredMessages = true;
                                continue;
                            }

                            UpdateLocalMessageMetadata(existing, entry, format, messageKind);
                        }
                        catch (Exception ex)
                        {
                            _logger.Warn(ex, $"MessageSyncService/SyncMessagesAsync: Failed to backfill media for existing message id={entry.Id}.");
                            hasDeferredMessages = true;
                        }

                        _logger.Trace($"MessageSyncService/SyncMessagesAsync: Skipping existing valid message id={entry.Id}.");
                        continue;
                    }

                }

                if (!IsEligibleForClient(entry, appVersion, currentVendorIds))
                {
                    if (existing != null)
                    {
                        store.Messages.Remove(existing);
                        pendingBodyDeletes.Add(existing.MarkdownFileName);
                    }
                    continue;
                }

                string targetUrl = entry.Url;
                DownloadedMessageBody downloadedBody = await DownloadMarkdownAsync(manifestUri, targetUrl, cancellationToken).ConfigureAwait(false);
                string content = downloadedBody?.Content;

                // Compute and verify hash if provided in manifest
                bool isHashValid = true;
                if (downloadedBody != null && !string.IsNullOrWhiteSpace(entry.Sha256))
                {
                    try
                    {
                        string computedHash = ComputeSha256(downloadedBody.Bytes);
                        if (!computedHash.Equals(entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            isHashValid = false;
                            _logger.Warn($"MessageSyncService/SyncMessagesAsync: Hash mismatch for message id={entry.Id}. Expected: '{entry.Sha256}', Computed: '{computedHash}'.");
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.Warn(ex, $"MessageSyncService/SyncMessagesAsync: Exception while calculating SHA-256 for message id={entry.Id}.");
                        isHashValid = false;
                    }
                }

                if (content == null || !isHashValid)
                {
                    hasDeferredMessages = true;
                    continue;
                }

                string safeFileName = BuildSafeFileName($"{entry.Id}-{entry.Sha256}", format);
                string fullPath = Path.Combine(_messagesFolderPath, safeFileName);
                string temporaryPath = fullPath + ".tmp";
                try
                {
                    await File.WriteAllBytesAsync(temporaryPath, downloadedBody.Bytes, cancellationToken).ConfigureAwait(false);
                    if (!await SyncDeclaredMessageMediaAsync(manifestUri, entry.Media, cancellationToken).ConfigureAwait(false))
                    {
                        File.Delete(temporaryPath);
                        hasDeferredMessages = true;
                        continue;
                    }

                    File.Copy(temporaryPath, fullPath, true);
                    File.Delete(temporaryPath);
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, $"MessageSyncService/SyncMessagesAsync: Failed to write message file (messageId={entry.Id}, markdownPath={fullPath}, sourceUrl={targetUrl}).");
                    try
                    {
                        if (File.Exists(temporaryPath))
                        {
                            File.Delete(temporaryPath);
                        }
                    }
                    catch (Exception cleanupException)
                    {
                        _logger.Warn(cleanupException, $"MessageSyncService/SyncMessagesAsync: Failed to remove temporary message file (messageId={entry.Id}, temporaryPath={temporaryPath}).");
                    }
                    hasDeferredMessages = true;
                    continue;
                }

                if (existing != null)
                {
                    if (!string.Equals(existing.MarkdownFileName, safeFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        pendingBodyDeletes.Add(existing.MarkdownFileName);
                    }
                    UpdateLocalMessageMetadata(existing, entry, format, messageKind);
                    existing.MarkdownFileName = safeFileName;
                    existing.DownloadAttempts = 0;
                    existing.IsFaulty = false;
                }
                else
                {
                    store.Messages.Add(new LocalMessage
                    {
                        Id = entry.Id,
                        Title = string.IsNullOrWhiteSpace(entry.Title) ? "DisplayMagician Message" : entry.Title,
                        MarkdownFileName = safeFileName,
                        SourceMarkdownUrl = targetUrl,
                        PublishedUtc = entry.PublishedUtc,
                        ReceivedUtc = DateTime.UtcNow,
                        IsRead = false,
                        Vendors = entry.Vendors ?? new List<string>(),
                        Format = format,
                        Sha256 = entry.Sha256,
                        ShowOnStartup = entry.ShowOnStartup,
                        Kind = messageKind,
                        ReleaseVersion = messageKind == "releaseAnnouncement" ? entry.ReleaseVersion : null,
                        ReleaseChannel = messageKind == "releaseAnnouncement" ? entry.ReleaseChannel : null,
                        GithubReleaseId = messageKind == "releaseAnnouncement" ? entry.GithubReleaseId : null,
                        UpdateAction = messageKind == "releaseAnnouncement" ? entry.UpdateAction : null,
                        DownloadAttempts = 0,
                        IsFaulty = false
                    });
                    newMessages++;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            PruneToMaxMessages(store, pendingBodyDeletes);
            if (!hasDeferredMessages)
                store.LastSuccessfulCheckUtc = DateTime.UtcNow;

            lock (_storeLock)
            {
                // Preserve read status changes made while the network requests were in progress.
                MessageStoreDocument currentStore = LoadStore();
                var currentMessages = currentStore.Messages.ToLookup(message => message.Id, StringComparer.OrdinalIgnoreCase);
                foreach (LocalMessage message in store.Messages)
                {
                    LocalMessage current = currentMessages[message.Id].FirstOrDefault();
                    if (current != null)
                        message.IsRead = current.IsRead;
                }

                if (!SaveStore(store))
                {
                    return new MessageSyncResult
                    {
                        Success = false,
                        UnreadCount = currentStore.Messages.Count(m => !m.IsRead)
                    };
                }
            }

            foreach (string markdownFileName in pendingBodyDeletes.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                TryDeleteMarkdownFile(markdownFileName);
            }

            _logger.Info($"MessageSyncService/SyncMessagesAsync: Sync finished (newMessages={newMessages}, totalMessages={store.Messages.Count}, unread={store.Messages.Count(m => !m.IsRead)}).");

            return new MessageSyncResult
            {
                Success = true,
                HasDeferredMessages = hasDeferredMessages,
                NewMessagesCount = newMessages,
                UnreadCount = store.Messages.Count(m => !m.IsRead)
            };
        }

        private async Task<MessageManifestDocument> DownloadManifestAsync(CancellationToken cancellationToken)
        {
            try
            {
                using HttpResponseMessage response = await _httpClient.GetAsync(_manifestUrl, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.Warn($"MessageSyncService/DownloadManifestAsync: Manifest request failed (url={_manifestUrl}, statusCode={(int)response.StatusCode}, reason={response.ReasonPhrase}).");
                    return null;
                }

                string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json))
                {
                    _logger.Warn($"MessageSyncService/DownloadManifestAsync: Manifest at {_manifestUrl} was empty.");
                    return null;
                }

                return JsonConvert.DeserializeObject<MessageManifestDocument>(json);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, $"MessageSyncService/DownloadManifestAsync: Could not fetch or parse manifest (url={_manifestUrl}).");
                return null;
            }
        }

        private async Task<DownloadedMessageBody> DownloadMarkdownAsync(Uri manifestUri, string markdownUrl, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(markdownUrl))
            {
                _logger.Warn($"MessageSyncService/DownloadMarkdownAsync: Markdown URL was empty in manifest entry.");
                return null;
            }

            try
            {
                Uri resolved = Uri.TryCreate(markdownUrl, UriKind.Absolute, out Uri absolute)
                    ? absolute
                    : new Uri(manifestUri, markdownUrl);

                using HttpResponseMessage response = await _httpClient.GetAsync(resolved, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.Warn($"MessageSyncService/DownloadMarkdownAsync: Markdown request failed (manifestUrl={manifestUri}, sourceMarkdownUrl={markdownUrl}, resolvedUrl={resolved}, statusCode={(int)response.StatusCode}, reason={response.ReasonPhrase}).");
                    return null;
                }

                byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                string markdown = DecodeMessageBody(bytes, response.Content.Headers.ContentType?.CharSet);
                if (string.IsNullOrWhiteSpace(markdown))
                {
                    _logger.Warn($"MessageSyncService/DownloadMarkdownAsync: Markdown content was empty (manifestUrl={manifestUri}, sourceMarkdownUrl={markdownUrl}, resolvedUrl={resolved}).");
                    return null;
                }

                return new DownloadedMessageBody(bytes, markdown);
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, $"MessageSyncService/DownloadMarkdownAsync: Failed to fetch markdown (manifestUrl={manifestUri}, sourceMarkdownUrl={markdownUrl}).");
                return null;
            }
        }

        private static string DecodeMessageBody(byte[] bytes, string characterSet)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(characterSet))
                {
                    return Encoding.GetEncoding(characterSet).GetString(bytes);
                }
            }
            catch (ArgumentException)
            {
            }

            return Encoding.UTF8.GetString(bytes);
        }

        private bool TryValidateEntry(MessageManifestEntry entry, HashSet<string> seenIds)
        {
            if (entry == null)
            {
                _logger.Warn($"MessageSyncService/TryValidateEntry: Skipping null manifest message entry.");
                return false;
            }

            if (string.IsNullOrWhiteSpace(entry.Id))
            {
                _logger.Warn($"MessageSyncService/TryValidateEntry: Skipping manifest entry with missing id (title={entry.Title ?? string.Empty}).");
                return false;
            }

            if (!Guid.TryParse(entry.Id, out _))
            {
                _logger.Warn($"MessageSyncService/TryValidateEntry: Skipping non-UUID message id '{entry.Id}'.");
                return false;
            }

            if (!seenIds.Add(entry.Id))
            {
                _logger.Warn($"MessageSyncService/TryValidateEntry: Duplicate message id '{entry.Id}' in manifest. Keeping first instance.");
                return false;
            }

            return true;
        }

        private bool IsEligibleForClient(MessageManifestEntry entry, string appVersion, HashSet<string> currentVendorIds)
        {
            if (!MatchesVersionRange(entry.MinVersion, entry.MaxVersion, appVersion))
            {
                return false;
            }

            if (entry.StartUtc.HasValue && DateTime.UtcNow < entry.StartUtc.Value)
            {
                return false;
            }

            if (entry.EndUtc.HasValue && DateTime.UtcNow > entry.EndUtc.Value)
            {
                return false;
            }

            if (entry.Vendors == null || entry.Vendors.Count == 0)
            {
                return true;
            }

            HashSet<string> requiredVendors = new HashSet<string>(entry.Vendors.Select(NormalizeVendorToken), StringComparer.OrdinalIgnoreCase);
            requiredVendors.RemoveWhere(v => string.IsNullOrWhiteSpace(v));
            if (requiredVendors.Count == 0)
            {
                return true;
            }

            return currentVendorIds.Overlaps(requiredVendors);
        }

        private static bool MatchesVersionRange(string minVersionText, string maxVersionText, string currentVersionText)
        {
            Version current = ParseVersion(currentVersionText);
            if (current == null)
            {
                return true;
            }

            Version min = ParseVersion(minVersionText);
            if (min != null && current < min)
            {
                return false;
            }

            Version max = ParseVersion(maxVersionText);
            if (max != null && current > max)
            {
                return false;
            }

            return true;
        }

        private async Task SyncMessageMediaAsync(Uri manifestUri, string content, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return;
            }

            string mediaFolderPath = Path.Combine(_messagesFolderPath, "media");
            Directory.CreateDirectory(mediaFolderPath);
            foreach (Match match in MessageMediaUrlPattern.Matches(content))
            {
                string mediaId = match.Groups["id"].Value;
                if (Directory.EnumerateFiles(mediaFolderPath, mediaId + ".*").Any())
                {
                    continue;
                }

                try
                {
                    string mediaUrl = match.Groups["url"].Value;
                    Uri mediaUri = Uri.TryCreate(mediaUrl, UriKind.Absolute, out Uri absolute)
                        ? absolute
                        : new Uri(manifestUri, mediaUrl);
                    using HttpResponseMessage response = await _httpClient.GetAsync(mediaUri, cancellationToken).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        _logger.Warn($"MessageSyncService/SyncMessageMediaAsync: Media request failed (mediaUrl={mediaUri}, statusCode={(int)response.StatusCode}, reason={response.ReasonPhrase}).");
                        continue;
                    }

                    string extension = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() switch
                    {
                        "image/jpeg" => ".jpg",
                        "image/gif" => ".gif",
                        "image/webp" => ".webp",
                        "image/svg+xml" => ".svg",
                        _ => ".png",
                    };
                    byte[] mediaBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                    string mediaFilePath = Path.Combine(mediaFolderPath, mediaId + extension);
                    await File.WriteAllBytesAsync(mediaFilePath, mediaBytes, cancellationToken).ConfigureAwait(false);
                    _logger.Trace($"MessageSyncService/SyncMessageMediaAsync: Stored media locally (mediaUrl={mediaUri}, mediaPath={mediaFilePath}).");
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, $"MessageSyncService/SyncMessageMediaAsync: Failed to download media id={mediaId}.");
                }
            }
        }

        private async Task<bool> SyncDeclaredMessageMediaAsync(Uri manifestUri, IEnumerable<MessageManifestMedia> mediaEntries, CancellationToken cancellationToken)
        {
            if (mediaEntries == null)
            {
                return true;
            }

            string mediaFolderPath = Path.Combine(_messagesFolderPath, "media");
            Directory.CreateDirectory(mediaFolderPath);
            foreach (MessageManifestMedia media in mediaEntries)
            {
                if (media == null || !IsSha256(media.Sha256) || !TryGetMediaExtension(media.ContentType, out string extension))
                {
                    _logger.Warn("MessageSyncService/SyncDeclaredMessageMediaAsync: Skipping invalid static media entry.");
                    return false;
                }

                string mediaFilePath = Path.Combine(mediaFolderPath, media.Sha256.ToLowerInvariant() + extension);
                if (File.Exists(mediaFilePath) && await IsFileHashValidAsync(mediaFilePath, media.Sha256, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                Uri mediaUri = Uri.TryCreate(media.Url, UriKind.Absolute, out Uri absolute) ? absolute : new Uri(manifestUri, media.Url);
                try
                {
                    using HttpResponseMessage response = await _httpClient.GetAsync(mediaUri, cancellationToken).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        _logger.Warn($"MessageSyncService/SyncDeclaredMessageMediaAsync: Media request failed (statusCode={(int)response.StatusCode}).");
                        return false;
                    }

                    byte[] mediaBytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                    if (!string.Equals(ComputeSha256(mediaBytes), media.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.Warn("MessageSyncService/SyncDeclaredMessageMediaAsync: Static media hash verification failed.");
                        return false;
                    }

                    string temporaryPath = mediaFilePath + ".tmp";
                    await File.WriteAllBytesAsync(temporaryPath, mediaBytes, cancellationToken).ConfigureAwait(false);
                    File.Copy(temporaryPath, mediaFilePath, true);
                    File.Delete(temporaryPath);
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "MessageSyncService/SyncDeclaredMessageMediaAsync: Failed to download static media.");
                    return false;
                }
            }

            return true;
        }

        private static void UpdateLocalMessageMetadata(LocalMessage message, MessageManifestEntry entry, string format, string messageKind)
        {
            message.Title = string.IsNullOrWhiteSpace(entry.Title) ? message.Title : entry.Title;
            message.SourceMarkdownUrl = entry.Url;
            message.PublishedUtc = entry.PublishedUtc;
            message.Vendors = entry.Vendors ?? new List<string>();
            message.Format = format;
            message.Sha256 = entry.Sha256;
            message.ShowOnStartup = entry.ShowOnStartup;
            message.Kind = messageKind;
            message.ReleaseVersion = messageKind == "releaseAnnouncement" ? entry.ReleaseVersion : null;
            message.ReleaseChannel = messageKind == "releaseAnnouncement" ? entry.ReleaseChannel : null;
            message.GithubReleaseId = messageKind == "releaseAnnouncement" ? entry.GithubReleaseId : null;
            message.UpdateAction = messageKind == "releaseAnnouncement" ? entry.UpdateAction : null;
        }

        private static bool IsSha256(string value) => !string.IsNullOrWhiteSpace(value) && Regex.IsMatch(value, "^[a-fA-F0-9]{64}$");

        private static bool TryGetMediaExtension(string contentType, out string extension)
        {
            extension = contentType?.ToLowerInvariant() switch
            {
                "image/png" => ".png",
                "image/jpeg" => ".jpg",
                "image/gif" => ".gif",
                "image/webp" => ".webp",
                _ => null,
            };
            return extension != null;
        }

        private static string ComputeSha256(byte[] bytes)
        {
            using System.Security.Cryptography.SHA256 sha256 = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha256.ComputeHash(bytes)).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static async Task<bool> IsFileHashValidAsync(string filePath, string expectedHash, CancellationToken cancellationToken)
        {
            byte[] bytes = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
            return string.Equals(ComputeSha256(bytes), expectedHash, StringComparison.OrdinalIgnoreCase);
        }

        private string GetMessageKind(MessageManifestEntry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.Kind) || entry.Kind.Equals("standard", StringComparison.OrdinalIgnoreCase))
            {
                return "standard";
            }

            if (!entry.Kind.Equals("releaseAnnouncement", StringComparison.OrdinalIgnoreCase))
            {
                _logger.Warn($"MessageSyncService/GetMessageKind: Treating message id={entry.Id} as a standard message because it uses unknown kind '{entry.Kind}'.");
                return "standard";
            }

            if (ParseVersion(entry.ReleaseVersion) == null
                || (entry.ReleaseChannel != "stable" && entry.ReleaseChannel != "prerelease")
                || !entry.GithubReleaseId.HasValue
                || entry.GithubReleaseId.Value <= 0
                || !string.Equals(entry.UpdateAction, "installIfAvailable", StringComparison.Ordinal))
            {
                _logger.Warn($"MessageSyncService/GetMessageKind: Treating release announcement id={entry.Id} as a standard message because its release metadata is invalid.");
                return "standard";
            }

            return "releaseAnnouncement";
        }

        private static Version ParseVersion(string versionText)
        {
            if (string.IsNullOrWhiteSpace(versionText))
            {
                return null;
            }

            string normalized = versionText.Trim();
            int separatorIndex = normalized.IndexOfAny(new[] { '-', '+' });
            if (separatorIndex > 0)
            {
                normalized = normalized.Substring(0, separatorIndex);
            }

            return Version.TryParse(normalized, out Version version)
                ? version
                : null;
        }

        private static string NormalizeVendorToken(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return string.Empty;
            }

            string normalized = token.Trim().ToUpperInvariant();
            return normalized switch
            {
                "INTEL" => "8086",
                "NVIDIA" => "10DE",
                "AMD" => "1002",
                _ => normalized
            };
        }

        private static string BuildSafeFileName(string id, string format)
        {
            StringBuilder sb = new StringBuilder(id.Length + 5);
            foreach (char c in id)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            }

            if (format.Equals("html", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(".html");
            }
            else
            {
                sb.Append(".md");
            }
            return sb.ToString();
        }

        private static HashSet<string> GetCurrentVendorIds()
        {
            HashSet<string> vendorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string vendor in WinLibrary.GetAllPCIVideoCardVendors())
                {
                    vendorIds.Add(NormalizeVendorToken(vendor));
                }
            }
            catch (Exception ex)
            {
                NLog.LogManager.GetCurrentClassLogger().Warn(ex, "MessageSyncService/GetCurrentVendorIds: Failed to detect GPU vendor IDs. Vendor-filtered messages may be skipped.");
            }

            return vendorIds;
        }

        private void PruneToMaxMessages(MessageStoreDocument store, ICollection<string> pendingBodyDeletes)
        {
            if (store.Messages.Count <= MaxStoredMessages)
            {
                return;
            }

            List<LocalMessage> ordered = store.Messages
                .OrderBy(m => m.ReceivedUtc)
                .ThenBy(m => m.PublishedUtc ?? DateTime.MaxValue)
                .ToList();

            while (ordered.Count > MaxStoredMessages)
            {
                LocalMessage toRemove = ordered[0];
                ordered.RemoveAt(0);
                pendingBodyDeletes.Add(toRemove.MarkdownFileName);
            }

            int removedCount = store.Messages.Count - ordered.Count;
            if (removedCount > 0)
            {
                _logger.Info($"MessageSyncService/PruneToMaxMessages: Pruned {removedCount} old message(s) to enforce max={MaxStoredMessages}.");
            }

            store.Messages = ordered
                .OrderByDescending(m => m.ReceivedUtc)
                .ToList();
        }

        private void TryDeleteMarkdownFile(string markdownFileName)
        {
            if (string.IsNullOrWhiteSpace(markdownFileName))
            {
                return;
            }

            string fullPath = Path.Combine(_messagesFolderPath, markdownFileName);
            try
            {
                if (File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, $"MessageSyncService/TryDeleteMarkdownFile: Failed to delete markdown file (fullPath={fullPath}).");
            }
        }

        private MessageStoreDocument LoadStore()
        {
            lock (_storeLock)
            {
                try
                {
                    Directory.CreateDirectory(_messagesFolderPath);
                    if (!File.Exists(_storePath))
                    {
                        return new MessageStoreDocument();
                    }

                    string json = File.ReadAllText(_storePath);
                    if (string.IsNullOrWhiteSpace(json))
                    {
                        return new MessageStoreDocument();
                    }

                    MessageStoreDocument store = JsonConvert.DeserializeObject<MessageStoreDocument>(json);
                    return store ?? new MessageStoreDocument();
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, $"MessageSyncService/LoadStore: Failed to load message store (storePath={_storePath}). Recreating in-memory store for this run.");
                    return new MessageStoreDocument();
                }
            }
        }

        private bool SaveStore(MessageStoreDocument store)
        {
            lock (_storeLock)
            {
                try
                {
                    Directory.CreateDirectory(_messagesFolderPath);
                    string json = JsonConvert.SerializeObject(store, Formatting.Indented);
                    AtomicFile.WriteAllText(_storePath, json, Encoding.UTF8);
                    return true;
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, $"MessageSyncService/SaveStore: Failed to persist message store (storePath={_storePath}, messageCount={store?.Messages?.Count ?? 0}).");
                    return false;
                }
            }
        }
    }
}
