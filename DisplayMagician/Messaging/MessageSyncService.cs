using System;
using System.Collections.Generic;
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
using Newtonsoft.Json.Linq;

namespace DisplayMagician.Messaging
{
    public sealed class MessageSyncService
    {
        private const int CurrentSchemaVersion = 1;
        private const int MaxStoredMessages = 50;
        private const int MaximumTextBytes = 1024 * 1024;
        internal const int MaximumImageBytes = 16 * 1024 * 1024;
        private static readonly TimeSpan DailyInterval = TimeSpan.FromHours(24);
        private static readonly HashSet<string> SupportedFormats = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "html",
            "md",
            "markdown"
        };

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
                lock (_storeLock)
                {
                    Directory.CreateDirectory(_messagesFolderPath);
                    if (!File.Exists(_storePath) && !File.Exists(_storePath + ".bak"))
                        SaveStore(new MessageStoreDocument());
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

        public Task<MessageSyncResult> SyncMessagesAsync(string appVersion, CancellationToken cancellationToken,
            MessageManifestDocument suppliedManifest = null, Uri suppliedManifestUri = null, bool authoritativeSnapshot = false) =>
            SyncMessagesAsync(appVersion, cancellationToken, suppliedManifest, suppliedManifestUri, authoritativeSnapshot, GetCurrentVendorIds);

        internal async Task<MessageSyncResult> SyncMessagesAsync(string appVersion, CancellationToken cancellationToken,
            MessageManifestDocument suppliedManifest, Uri suppliedManifestUri, bool authoritativeSnapshot,
            Func<(HashSet<string> VendorIds, bool DetectionComplete)> detectVendors)
        {
            MessageStoreDocument store = LoadStore();
            store.LastAttemptCheckUtc = DateTime.UtcNow;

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
            (HashSet<string> currentVendorIds, bool vendorDetectionComplete) = detectVendors();
            HashSet<string> deferredVendorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Uri manifestUri = suppliedManifestUri ?? new Uri(_manifestUrl, UriKind.Absolute);
            int newMessages = 0;
            bool hasDeferredMessages = manifest.HasDeferredEntries;
            List<string> pendingBodyDeletes = new List<string>();

            List<(MessageManifestEntry Entry, string Format)> eligible = new List<(MessageManifestEntry, string)>();
            foreach (MessageManifestEntry entry in manifest.Messages ?? new List<MessageManifestEntry>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryValidateEntry(entry, seenIds))
                {
                    hasDeferredMessages = true;
                    continue;
                }

                bool deleted = string.Equals(entry.Status, "deleted", StringComparison.OrdinalIgnoreCase);
                string format = entry.Format?.Trim();
                if (string.IsNullOrEmpty(format))
                    format = entry.Url?.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) == true
                        || entry.Url?.EndsWith(".html", StringComparison.OrdinalIgnoreCase) == true ? "html" : "md";
                // Use the stored spelling so cached formats stay lowercase.
                bool supported = SupportedFormats.TryGetValue(format, out string canonicalFormat);
                format = canonicalFormat == "markdown" ? "md" : canonicalFormat;

                MessageEligibility eligibility = deleted || !supported
                    ? MessageEligibility.Ineligible
                    : GetEligibility(entry, appVersion, currentVendorIds, vendorDetectionComplete);
                if (eligibility == MessageEligibility.VendorUnknown)
                {
                    // Preserve the cached body and read state until a normal sync can assess this vendor.
                    deferredVendorIds.Add(entry.Id);
                    continue;
                }

                if (eligibility == MessageEligibility.Ineligible)
                {
                    LocalMessage existing = store.Messages.FirstOrDefault(m => string.Equals(m.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        store.Messages.Remove(existing);
                        pendingBodyDeletes.Add(existing.MarkdownFileName);
                    }
                    continue;
                }

                eligible.Add((entry, format));
            }

            bool completeSnapshot = authoritativeSnapshot && !hasDeferredMessages;
            var orderedEntries = eligible.OrderByDescending(item => item.Entry.PublishedUtc ?? item.Entry.StartUtc ?? DateTime.MinValue)
                .ThenBy(item => item.Entry.Id, StringComparer.OrdinalIgnoreCase);
            List<(MessageManifestEntry Entry, string Format)> selected;
            if (completeSnapshot)
            {
                HashSet<string> eligibleIds = eligible.Select(item => item.Entry.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                eligibleIds.UnionWith(deferredVendorIds);
                foreach (LocalMessage message in store.Messages.Where(message => !eligibleIds.Contains(message.Id)).ToList())
                {
                    store.Messages.Remove(message);
                    pendingBodyDeletes.Add(message.MarkdownFileName);
                }
            }
            bool canPruneByRank = completeSnapshot && !store.Messages.Any(message => deferredVendorIds.Contains(message.Id));
            if (canPruneByRank)
            {
                selected = orderedEntries.Take(MaxStoredMessages).ToList();
            }
            else
            {
                // Preserve messages whose eligibility could not be evaluated or whose entries may have been omitted.
                HashSet<string> storedIds = store.Messages.Select(message => message.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                selected = orderedEntries.Where(item => storedIds.Contains(item.Entry.Id))
                    .Concat(orderedEntries.Where(item => !storedIds.Contains(item.Entry.Id)).Take(Math.Max(0, MaxStoredMessages - store.Messages.Count)))
                    .ToList();
            }

            foreach ((MessageManifestEntry entry, string format) in selected)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string messageKind = GetMessageKind(entry);

                LocalMessage existing = store.Messages.FirstOrDefault(m => m.Id.Equals(entry.Id, StringComparison.OrdinalIgnoreCase));
                string targetUrl = entry.Url;
                string safeFileName = BuildSafeFileName($"{entry.Id}-{entry.Sha256}", format);
                string fullPath = Path.Combine(_messagesFolderPath, safeFileName);
                try
                {
                    bool cached = await IsFileHashValidAsync(fullPath, entry.Sha256, MaximumTextBytes, cancellationToken).ConfigureAwait(false);
                    if (!cached && existing != null && !string.Equals(existing.MarkdownFileName, safeFileName, StringComparison.OrdinalIgnoreCase)
                        && await IsFileHashValidAsync(Path.Combine(_messagesFolderPath, existing.MarkdownFileName), entry.Sha256, MaximumTextBytes, cancellationToken).ConfigureAwait(false))
                    {
                        cached = true;
                        safeFileName = existing.MarkdownFileName;
                    }

                    byte[] downloadedBody = null;
                    if (!cached)
                    {
                        downloadedBody = await DownloadMarkdownAsync(manifestUri, targetUrl, cancellationToken).ConfigureAwait(false);
                        if (downloadedBody == null)
                        {
                            hasDeferredMessages = true;
                            continue;
                        }
                        if (!string.IsNullOrWhiteSpace(entry.Sha256)
                            && !string.Equals(ComputeSha256(downloadedBody), entry.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                        {
                            _logger.Warn($"MessageSyncService/SyncMessagesAsync: Body hash verification failed for message id={entry.Id}.");
                            hasDeferredMessages = true;
                            continue;
                        }
                    }

                    if (!await SyncDeclaredMessageMediaAsync(manifestUri, entry.Media, cancellationToken).ConfigureAwait(false))
                    {
                        hasDeferredMessages = true;
                        continue;
                    }
                    if (downloadedBody != null)
                        await WriteCachedFileAsync(fullPath, downloadedBody, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.Warn(ex, $"MessageSyncService/SyncMessagesAsync: Failed to cache message id={entry.Id}, path={fullPath}.");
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
            if (canPruneByRank && store.Messages.Count > MaxStoredMessages)
            {
                // Keep a cached older message until a newer replacement has successfully arrived.
                var priority = orderedEntries.Select((item, index) => (item.Entry.Id, Index: index))
                    .ToDictionary(item => item.Id, item => item.Index, StringComparer.OrdinalIgnoreCase);
                foreach (LocalMessage message in store.Messages.OrderBy(message => priority[message.Id]).Skip(MaxStoredMessages).ToList())
                {
                    store.Messages.Remove(message);
                    pendingBodyDeletes.Add(message.MarkdownFileName);
                }
            }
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

            HashSet<string> retainedBodies = store.Messages.Select(message => message.MarkdownFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string markdownFileName in pendingBodyDeletes.Distinct(StringComparer.OrdinalIgnoreCase).Where(name => !retainedBodies.Contains(name)))
            {
                TryDeleteMarkdownFile(markdownFileName);
            }

            if (canPruneByRank && !hasDeferredMessages)
                PruneUnusedMedia(selected.SelectMany(item => item.Entry.Media ?? new List<MessageManifestMedia>()));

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
                using CancellationTokenSource deadline = CreateDownloadDeadline(cancellationToken);
                using HttpResponseMessage response = await _httpClient.GetAsync(_manifestUrl, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.Warn($"MessageSyncService/DownloadManifestAsync: Manifest request failed (url={_manifestUrl}, statusCode={(int)response.StatusCode}, reason={response.ReasonPhrase}).");
                    return null;
                }

                byte[] bytes = await ReadBoundedContentAsync(response.Content, MaximumTextBytes, deadline.Token).ConfigureAwait(false);
                string json = DecodeMessageBody(bytes, response.Content.Headers.ContentType?.CharSet).TrimStart('\uFEFF');
                if (string.IsNullOrWhiteSpace(json))
                {
                    _logger.Warn($"MessageSyncService/DownloadManifestAsync: Manifest at {_manifestUrl} was empty.");
                    return null;
                }

                return JsonConvert.DeserializeObject<MessageManifestDocument>(json);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.Warn(ex, $"MessageSyncService/DownloadManifestAsync: Could not fetch or parse manifest (url={_manifestUrl}).");
                return null;
            }
        }

        private async Task<byte[]> DownloadMarkdownAsync(Uri manifestUri, string markdownUrl, CancellationToken cancellationToken)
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

                using CancellationTokenSource deadline = CreateDownloadDeadline(cancellationToken);
                using HttpResponseMessage response = await _httpClient.GetAsync(resolved, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.Warn($"MessageSyncService/DownloadMarkdownAsync: Markdown request failed (manifestUrl={manifestUri}, sourceMarkdownUrl={markdownUrl}, resolvedUrl={resolved}, statusCode={(int)response.StatusCode}, reason={response.ReasonPhrase}).");
                    return null;
                }

                byte[] bytes = await ReadBoundedContentAsync(response.Content, MaximumTextBytes, deadline.Token).ConfigureAwait(false);
                string markdown = DecodeMessageBody(bytes, response.Content.Headers.ContentType?.CharSet);
                if (string.IsNullOrWhiteSpace(markdown))
                {
                    _logger.Warn($"MessageSyncService/DownloadMarkdownAsync: Markdown content was empty (manifestUrl={manifestUri}, sourceMarkdownUrl={markdownUrl}, resolvedUrl={resolved}).");
                    return null;
                }

                return bytes;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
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

        private enum MessageEligibility
        {
            Ineligible,
            Eligible,
            VendorUnknown
        }

        private static MessageEligibility GetEligibility(MessageManifestEntry entry, string appVersion,
            HashSet<string> currentVendorIds, bool vendorDetectionComplete)
        {
            DateTime now = DateTime.UtcNow;
            if (!MatchesVersionRange(entry.MinVersion, entry.MaxVersion, appVersion)
                || (entry.StartUtc.HasValue && now < entry.StartUtc.Value)
                || (entry.EndUtc.HasValue && now > entry.EndUtc.Value))
                return MessageEligibility.Ineligible;

            HashSet<string> requiredVendors = (entry.Vendors ?? new List<string>()).Select(NormalizeVendorToken)
                .Where(vendor => !string.IsNullOrWhiteSpace(vendor)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (requiredVendors.Count == 0 || currentVendorIds.Overlaps(requiredVendors))
                return MessageEligibility.Eligible;

            return vendorDetectionComplete ? MessageEligibility.Ineligible : MessageEligibility.VendorUnknown;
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

                string mediaFilePath = Path.Combine(mediaFolderPath, GetMediaFileName(media.Sha256, extension));
                if (File.Exists(mediaFilePath) && await IsFileHashValidAsync(mediaFilePath, media.Sha256, MaximumImageBytes, cancellationToken).ConfigureAwait(false))
                {
                    continue;
                }

                Uri mediaUri = Uri.TryCreate(media.Url, UriKind.Absolute, out Uri absolute) ? absolute : new Uri(manifestUri, media.Url);
                try
                {
                    using CancellationTokenSource deadline = CreateDownloadDeadline(cancellationToken);
                    using HttpResponseMessage response = await _httpClient.GetAsync(mediaUri, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        _logger.Warn($"MessageSyncService/SyncDeclaredMessageMediaAsync: Media request failed (statusCode={(int)response.StatusCode}).");
                        return false;
                    }

                    byte[] mediaBytes = await ReadBoundedContentAsync(response.Content, MaximumImageBytes, deadline.Token).ConfigureAwait(false);
                    if (!string.Equals(ComputeSha256(mediaBytes), media.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        _logger.Warn("MessageSyncService/SyncDeclaredMessageMediaAsync: Static media hash verification failed.");
                        return false;
                    }

                    await WriteCachedFileAsync(mediaFilePath, mediaBytes, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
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

        [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308", Justification = "The cache and the case-sensitive media URL matcher require lowercase filenames.")]
        internal static string GetMediaFileName(string hash, string extension)
        {
            string suffix = extension.ToLowerInvariant();
            return hash.ToLowerInvariant() + (suffix == ".jpeg" ? ".jpg" : suffix);
        }

        private static bool TryGetMediaExtension(string contentType, out string extension)
        {
            extension = contentType?.ToUpperInvariant() switch
            {
                "IMAGE/PNG" => ".png",
                "IMAGE/JPEG" => ".jpg",
                "IMAGE/GIF" => ".gif",
                "IMAGE/WEBP" => ".webp",
                _ => null,
            };
            return extension != null;
        }

        private static string ComputeSha256(byte[] bytes)
        {
            using System.Security.Cryptography.SHA256 sha256 = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexStringLower(sha256.ComputeHash(bytes));
        }

        private static async Task<bool> IsFileHashValidAsync(string filePath, string expectedHash, int maximumBytes, CancellationToken cancellationToken)
        {
            if (!IsSha256(expectedHash?.Trim()) || !File.Exists(filePath))
                return false;

            using FileStream stream = File.OpenRead(filePath);
            if (stream.Length == 0 || stream.Length > maximumBytes)
                return false;

            using System.Security.Cryptography.SHA256 sha256 = System.Security.Cryptography.SHA256.Create();
            byte[] hash = await sha256.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
            return string.Equals(Convert.ToHexString(hash), expectedHash.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static CancellationTokenSource CreateDownloadDeadline(CancellationToken cancellationToken)
        {
            CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(30));
            return deadline;
        }

        internal static async Task<byte[]> ReadBoundedContentAsync(HttpContent content, int maximumBytes, CancellationToken cancellationToken)
        {
            if (content.Headers.ContentLength > maximumBytes)
                throw new InvalidDataException($"Message download exceeds the {maximumBytes}-byte limit.");

            using Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using MemoryStream result = new MemoryStream();
            byte[] buffer = new byte[8192];
            while (true)
            {
                int count = Math.Min(buffer.Length, maximumBytes + 1 - (int)result.Length);
                int read = await stream.ReadAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    return result.ToArray();
                if (result.Length + read > maximumBytes)
                    throw new InvalidDataException($"Message download exceeds the {maximumBytes}-byte limit.");
                result.Write(buffer, 0, read);
            }
        }

        private static async Task WriteCachedFileAsync(string path, byte[] bytes, CancellationToken cancellationToken)
        {
            string temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                await File.WriteAllBytesAsync(temporaryPath, bytes, cancellationToken).ConfigureAwait(false);
                File.Move(temporaryPath, path, overwrite: true);
            }
            finally
            {
                if (File.Exists(temporaryPath))
                    File.Delete(temporaryPath);
            }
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

        private static (HashSet<string> VendorIds, bool DetectionComplete) GetCurrentVendorIds()
        {
            try
            {
                List<string> vendors = WinLibrary.GetAllPCIVideoCardVendors(out bool detectionComplete);
                return (vendors.Select(NormalizeVendorToken).ToHashSet(StringComparer.OrdinalIgnoreCase), detectionComplete);
            }
            catch (Exception ex)
            {
                NLog.LogManager.GetCurrentClassLogger().Warn(ex, "MessageSyncService/GetCurrentVendorIds: GPU vendor detection is unavailable.");
                return (new HashSet<string>(StringComparer.OrdinalIgnoreCase), false);
            }
        }

        private void PruneUnusedMedia(IEnumerable<MessageManifestMedia> media)
        {
            HashSet<string> retainedMedia = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (MessageManifestMedia item in media)
            {
                if (IsSha256(item?.Sha256) && TryGetMediaExtension(item.ContentType, out string extension))
                    retainedMedia.Add(item.Sha256 + extension);
            }

            string folder = Path.Combine(_messagesFolderPath, "media");
            try
            {
                if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0
                    || (File.GetAttributes(_messagesFolderPath) & FileAttributes.ReparsePoint) != 0)
                    return;

                foreach (string path in Directory.EnumerateFiles(folder))
                {
                    string name = Path.GetFileName(path);
                    if (IsSha256(Path.GetFileNameWithoutExtension(name))
                        && (Path.GetExtension(name).ToUpperInvariant() is ".PNG" or ".JPG" or ".GIF" or ".WEBP")
                        && !retainedMedia.Contains(name) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                        File.Delete(path);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                _logger.Warn(ex, $"MessageSyncService/PruneUnusedMedia: Could not prune cached media in {folder}.");
            }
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
                    return AtomicFile.ReadWithBackup(_storePath, Encoding.UTF8, ReadStore, _ => true)
                        ?? new MessageStoreDocument();
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, $"MessageSyncService/LoadStore: Failed to load message store (storePath={_storePath}). Recreating in-memory store for this run.");
                    return new MessageStoreDocument();
                }
            }
        }

        private static MessageStoreDocument ReadStore(string json)
        {
            JObject document = JObject.Parse(json);
            int? version = document.GetValue("schemaVersion", StringComparison.OrdinalIgnoreCase)?.ToObject<int?>();
            if (version > CurrentSchemaVersion)
                throw new NotSupportedException($"Message index schema {version} is newer than supported schema {CurrentSchemaVersion}.");

            MessageStoreDocument store = document.ToObject<MessageStoreDocument>();
            if (store == null || document.GetValue("messages", StringComparison.OrdinalIgnoreCase) is not JArray
                || store.Messages == null || store.Messages.Any(message => message == null || !Guid.TryParse(message.Id, out _)
                    || string.IsNullOrWhiteSpace(message.MarkdownFileName) || Path.GetFileName(message.MarkdownFileName) != message.MarkdownFileName
                    || Path.GetExtension(message.MarkdownFileName).ToUpperInvariant() is not (".MD" or ".HTML" or ".HTM")))
                throw new InvalidDataException("The message index contains invalid message records.");
            foreach (LocalMessage message in store.Messages)
                message.Vendors ??= new List<string>();
            return store;
        }

        private bool SaveStore(MessageStoreDocument store)
        {
            lock (_storeLock)
            {
                try
                {
                    Directory.CreateDirectory(_messagesFolderPath);
                    string json = JsonConvert.SerializeObject(store, Formatting.Indented);
                    AtomicFile.WriteAllText(_storePath, json, Encoding.UTF8, data => ReadStore(data));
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
