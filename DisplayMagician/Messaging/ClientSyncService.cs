using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace DisplayMagician.Messaging
{
    public sealed class ClientSyncResult
    {
        public bool Success { get; set; }
        public bool WasDue { get; set; }
        public MessageSyncResult MessageResult { get; set; }
        public ClientSyncUpdate SelectedUpdate { get; set; }
        public string SelectedUpdateChannel { get; set; }
        public ClientSyncUpdates AvailableUpdates { get; set; }
        public bool UsesTestFeed { get; set; }
        public string ErrorMessage { get; set; }
    }

    public sealed class ClientSyncService
    {
        private const int SupportedSchemaVersion = 1;
        private const int MaximumDocumentBytes = 1024 * 1024;
        private static readonly Uri NormalSyncUri = new Uri("https://sync.displaymagician.com/sync/client-sync.json");
        private static readonly Uri TestSyncUri = new Uri("https://sync.displaymagician.com/sync/test-client-sync.json");
        private static readonly Regex Sha256Pattern = new Regex("^[a-fA-F0-9]{64}$", RegexOptions.Compiled);
        private readonly HttpClient _httpClient;
        private readonly NLog.Logger _logger;
        private readonly MessageSyncService _messageSyncService;
        private readonly ProgramSettings _settings;
        private readonly bool _testMode;
        private readonly SemaphoreSlim _syncGate = new SemaphoreSlim(1, 1);
        private Task<ClientSyncResult> _activeSyncTask;

        public ClientSyncService(HttpClient httpClient, NLog.Logger logger, MessageSyncService messageSyncService, ProgramSettings settings, bool testMode)
        {
            _httpClient = httpClient;
            _logger = logger;
            _messageSyncService = messageSyncService;
            _settings = settings;
            _testMode = testMode;
        }

        public Task<ClientSyncResult> RunAsync(bool manual, string appVersion, CancellationToken cancellationToken)
        {
            lock (_syncGate)
            {
                if (_activeSyncTask != null && !_activeSyncTask.IsCompleted)
                {
                    return _activeSyncTask;
                }

                _activeSyncTask = RunCoreAsync(manual, appVersion, cancellationToken);
                return _activeSyncTask;
            }
        }

        private async Task<ClientSyncResult> RunCoreAsync(bool manual, string appVersion, CancellationToken cancellationToken)
        {
            DateTime now = DateTime.UtcNow;
            if (!manual && _settings.NextClientSyncUtc.HasValue && now < _settings.NextClientSyncUtc.Value)
            {
                return new ClientSyncResult { Success = true, WasDue = false };
            }

            await _syncGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Uri syncUri = _testMode ? TestSyncUri : NormalSyncUri;
                ClientSyncDocument document = await DownloadDocumentAsync(syncUri, cancellationToken).ConfigureAwait(false);
                if (!TryValidateDocument(document, out string validationError))
                {
                    return HandleFailure(validationError);
                }

                MessageManifestDocument messageDocument = new MessageManifestDocument
                {
                    SchemaVersion = document.SchemaVersion,
                    GeneratedUtc = document.PublishedUtc,
                    Messages = document.Messages
                };
                MessageSyncResult messageResult = null;
                try
                {
                    messageResult = await _messageSyncService.SyncMessagesAsync(appVersion, cancellationToken, messageDocument,
                        new Uri("https://sync.displaymagician.com/"), authoritativeSnapshot: true).ConfigureAwait(false);
                }
                catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.Warn(ex, "ClientSyncService/RunCoreAsync: Could not process the message snapshot.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (messageResult?.Success != true || messageResult.HasDeferredMessages)
                    _logger.Warn("ClientSyncService/RunCoreAsync: Message processing was incomplete. The next check will use the regular sync schedule.");

                bool prerelease = _settings.UpgradeToPreReleases;
                ClientSyncUpdate selectedUpdate = prerelease ? document.Updates.Prerelease : document.Updates.Stable;
                ScheduleSuccess(DateTime.UtcNow);
                if (!_settings.SaveSettings())
                    _logger.Warn("ClientSyncService/RunCoreAsync: Could not persist the next scheduled sync. The current session will use the in-memory schedule.");

                return new ClientSyncResult
                {
                    Success = true, WasDue = true, MessageResult = messageResult,
                    SelectedUpdate = selectedUpdate, SelectedUpdateChannel = prerelease ? "prerelease" : "stable",
                    AvailableUpdates = document.Updates, UsesTestFeed = _testMode
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "ClientSyncService/RunCoreAsync: Combined static client sync failed.");
                return HandleFailure(ex.Message);
            }
            finally
            {
                _syncGate.Release();
            }
        }

        private async Task<ClientSyncDocument> DownloadDocumentAsync(Uri syncUri, CancellationToken cancellationToken)
        {
            using CancellationTokenSource downloadDeadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            downloadDeadline.CancelAfter(TimeSpan.FromSeconds(30));
            CancellationToken downloadToken = downloadDeadline.Token;

            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, syncUri);
            using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, downloadToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaximumDocumentBytes)
            {
                return null;
            }

            using Stream stream = await response.Content.ReadAsStreamAsync(downloadToken).ConfigureAwait(false);
            using MemoryStream document = new MemoryStream();
            byte[] buffer = new byte[8192];
            while (true)
            {
                int bytesToRead = Math.Min(buffer.Length, MaximumDocumentBytes + 1 - (int)document.Length);
                int bytesRead = await stream.ReadAsync(buffer.AsMemory(0, bytesToRead), downloadToken).ConfigureAwait(false);
                if (bytesRead == 0)
                    break;
                if (document.Length + bytesRead > MaximumDocumentBytes)
                    return null;

                document.Write(buffer, 0, bytesRead);
            }

            return document.Length == 0
                ? null
                : JsonConvert.DeserializeObject<ClientSyncDocument>(System.Text.Encoding.UTF8.GetString(document.GetBuffer(), 0, (int)document.Length));
        }

        private bool TryValidateDocument(ClientSyncDocument document, out string error)
        {
            error = null;
            if (document == null || document.SchemaVersion != SupportedSchemaVersion || document.Updates?.Stable == null || document.Updates.Prerelease == null)
            {
                error = "The client sync document has an unsupported schema.";
                return false;
            }

            if (!IsValidUpdate(document.Updates.Stable) || !IsValidUpdate(document.Updates.Prerelease))
            {
                error = "The client sync document contains an invalid update.";
                return false;
            }

            if ((document.Messages ?? new List<MessageManifestEntry>()).Any(entry => !IsValidMessageEntry(entry)))
            {
                error = "The client sync document contains an invalid message entry.";
                return false;
            }

            return true;
        }

        private static bool IsValidMessageEntry(MessageManifestEntry entry)
        {
            if (entry == null || !Guid.TryParse(entry.Id, out _))
            {
                return false;
            }
            if (string.Equals(entry.Status, "deleted", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.Equals(entry.Status, "published", StringComparison.OrdinalIgnoreCase)
                || !Sha256Pattern.IsMatch(entry.Sha256 ?? string.Empty)
                || !(string.Equals(entry.Format, "html", StringComparison.OrdinalIgnoreCase) || string.Equals(entry.Format, "md", StringComparison.OrdinalIgnoreCase))
                || !IsStaticArtifactUrl(entry.Url, "/sync/messages/"))
            {
                return false;
            }
            return (entry.Media ?? new List<MessageManifestMedia>()).All(media => media != null
                && Sha256Pattern.IsMatch(media.Sha256 ?? string.Empty)
                && IsStaticArtifactUrl(media.Url, "/sync/media/")
                && (media.ContentType == "image/png" || media.ContentType == "image/jpeg" || media.ContentType == "image/gif" || media.ContentType == "image/webp"));
        }

        private static bool IsStaticArtifactUrl(string value, string expectedPathPrefix)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Contains("..", StringComparison.Ordinal) || value.Contains('@'))
            {
                return false;
            }
            if (value.StartsWith("/", StringComparison.Ordinal))
            {
                return value.StartsWith(expectedPathPrefix, StringComparison.Ordinal);
            }
            return Uri.TryCreate(value, UriKind.Absolute, out Uri uri)
                && uri.Scheme == Uri.UriSchemeHttps
                && string.Equals(uri.Host, "sync.displaymagician.com", StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrEmpty(uri.UserInfo)
                && uri.AbsolutePath.StartsWith(expectedPathPrefix, StringComparison.Ordinal);
        }

        private static bool IsValidUpdate(ClientSyncUpdate update)
        {
            return update != null
                && Version.TryParse(update.Version, out Version version) && version.Build >= 0 && version.Revision >= 0
                && IsHttpsUrl(update.Url) && IsHttpsUrl(update.Changelog)
                && update.Mandatory != null && update.Mandatory.Mode >= 0 && update.Mandatory.Mode <= 2
                && update.Checksum != null && string.Equals(update.Checksum.HashingAlgorithm, "SHA256", StringComparison.OrdinalIgnoreCase)
                && Sha256Pattern.IsMatch(update.Checksum.Value ?? string.Empty);
        }

        private static bool IsHttpsUrl(string value)
        {
            return Uri.TryCreate(value, UriKind.Absolute, out Uri uri) && uri.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(uri.UserInfo);
        }

        private ClientSyncResult HandleFailure(string errorMessage)
        {
            int failures = Math.Min(_settings.ConsecutiveClientSyncFailures + 1, 6);
            _settings.ConsecutiveClientSyncFailures = failures;
            _settings.NextClientSyncUtc = DateTime.UtcNow.AddHours(Math.Min(Math.Pow(2, failures - 1), 24));
            _settings.SaveSettings();
            _logger.Warn($"ClientSyncService/HandleFailure: Combined static client sync failed. {errorMessage}");
            return new ClientSyncResult { Success = false, WasDue = true, ErrorMessage = errorMessage };
        }

        private void ScheduleSuccess(DateTime now)
        {
            _settings.LastSuccessfulClientSyncUtc = now;
            _settings.ConsecutiveClientSyncFailures = 0;
            _settings.NextClientSyncUtc = now.AddMinutes((24 * 60) + GetStableJitterMinutes(_settings.InstallId));
        }

        private static int GetStableJitterMinutes(string installId)
        {
            unchecked
            {
                int hash = 17;
                foreach (char character in installId ?? string.Empty)
                {
                    hash = (hash * 31) + character;
                }
                return (int)((uint)hash % (12 * 60 + 1));
            }
        }
    }
}
