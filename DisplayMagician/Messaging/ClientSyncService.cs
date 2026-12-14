using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using DisplayMagicianShared;
using System.Text;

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
        private readonly string _testSchedulePath;
        private readonly TestSchedule _testSchedule;
        private readonly SemaphoreSlim _syncGate = new SemaphoreSlim(1, 1);
        private Task<ClientSyncResult> _activeSyncTask;

        public ClientSyncService(HttpClient httpClient, NLog.Logger logger, MessageSyncService messageSyncService, ProgramSettings settings, bool testMode)
        {
            _httpClient = httpClient;
            _logger = logger;
            _messageSyncService = messageSyncService;
            _settings = settings;
            _testMode = testMode;
            if (_testMode)
            {
                _testSchedulePath = Path.Combine(Program.TestSyncPath, "Schedule.json");
                try
                {
                    if (File.Exists(_testSchedulePath))
                    {
                        TestSchedule saved = JsonConvert.DeserializeObject<TestSchedule>(File.ReadAllText(_testSchedulePath));
                        if (saved?.SchemaVersion == 1)
                            _testSchedule = saved;
                        else
                            _logger.Warn($"ClientSyncService/ClientSyncService: Invalid test schedule at {_testSchedulePath}.");
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
                {
                    _logger.Warn(ex, $"ClientSyncService/ClientSyncService: Could not read test schedule at {_testSchedulePath}.");
                }
                _testSchedule ??= new TestSchedule();
            }
        }

        internal DateTime? NextSyncUtc
        {
            get
            {
                lock (_syncGate)
                    return _testMode ? _testSchedule.NextSyncUtc : _settings.NextClientSyncUtc;
            }
        }

        private sealed class TestSchedule
        {
            public int SchemaVersion { get; set; } = 1;
            public DateTime? NextSyncUtc { get; set; }
            public DateTime? LastSuccessfulSyncUtc { get; set; }
            public int ConsecutiveFailures { get; set; }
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
            if (!manual && now < NextSyncUtc)
            {
                return new ClientSyncResult { Success = true, WasDue = false };
            }

            await _syncGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                Uri syncUri = _testMode ? TestSyncUri : NormalSyncUri;
                JObject payload = await DownloadDocumentAsync(syncUri, cancellationToken).ConfigureAwait(false);
                // Deserialize the update envelope independently so an invalid message cannot hide a valid update.
                ClientSyncDocument document = payload == null ? null : new ClientSyncDocument
                {
                    SchemaVersion = payload.GetValue("schemaVersion", StringComparison.OrdinalIgnoreCase)?.ToObject<int>() ?? 0,
                    PublishedUtc = payload.GetValue("publishedUtc", StringComparison.OrdinalIgnoreCase)?.ToObject<DateTime?>(),
                    Updates = payload.GetValue("updates", StringComparison.OrdinalIgnoreCase)?.ToObject<ClientSyncUpdates>()
                };
                if (!TryValidateDocument(document, out string validationError))
                {
                    return HandleFailure(validationError);
                }

                MessageSyncResult messageResult = null;
                try
                {
                    MessageManifestDocument messageDocument = ReadMessages(document, payload.GetValue("messages", StringComparison.OrdinalIgnoreCase));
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

        private async Task<JObject> DownloadDocumentAsync(Uri syncUri, CancellationToken cancellationToken)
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
                : JObject.Parse(Encoding.UTF8.GetString(document.GetBuffer(), 0, (int)document.Length));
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

            return true;
        }

        private MessageManifestDocument ReadMessages(ClientSyncDocument document, JToken entries)
        {
            var messages = new MessageManifestDocument { SchemaVersion = document.SchemaVersion, GeneratedUtc = document.PublishedUtc };
            if (entries is not JArray array)
            {
                _logger.Warn("ClientSyncService/ReadMessages: The feed does not contain a message array.");
                messages.HasDeferredEntries = true;
                return messages;
            }

            var ids = new HashSet<Guid>();
            var duplicates = new HashSet<Guid>();
            foreach (JObject record in array.OfType<JObject>())
            {
                JToken id = record.GetValue("id", StringComparison.OrdinalIgnoreCase);
                if (id?.Type == JTokenType.String && Guid.TryParse(id.Value<string>(), out Guid parsed) && !ids.Add(parsed))
                    duplicates.Add(parsed);
            }

            for (int index = 0; index < array.Count; index++)
            {
                try
                {
                    MessageManifestEntry entry = array[index] is JObject record ? record.ToObject<MessageManifestEntry>() : null;
                    if (IsValidMessageEntry(entry) && !duplicates.Contains(Guid.Parse(entry.Id)))
                    {
                        messages.Messages.Add(entry);
                        continue;
                    }
                    _logger.Warn($"ClientSyncService/ReadMessages: Invalid or duplicate message at index {index} was deferred.");
                }
                catch (JsonException ex)
                {
                    _logger.Warn(ex, $"ClientSyncService/ReadMessages: Invalid message at index {index} was deferred.");
                }
                messages.HasDeferredEntries = true;
            }
            return messages;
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
            int priorFailures = _testMode ? _testSchedule.ConsecutiveFailures : _settings.ConsecutiveClientSyncFailures;
            int failures = Math.Clamp(priorFailures, 0, 5) + 1;
            DateTime next = DateTime.UtcNow.AddHours(Math.Min(Math.Pow(2, failures - 1), 24));
            SaveSchedule(next, failures);
            _logger.Warn($"ClientSyncService/HandleFailure: Combined static client sync failed. {errorMessage}");
            return new ClientSyncResult { Success = false, WasDue = true, ErrorMessage = errorMessage };
        }

        private void ScheduleSuccess(DateTime now)
        {
            DateTime next = now.AddMinutes((24 * 60) + GetStableJitterMinutes(_settings.InstallId));
            SaveSchedule(next, failures: 0, lastSuccess: now);
        }

        private void SaveSchedule(DateTime next, int failures, DateTime? lastSuccess = null)
        {
            if (!_testMode)
            {
                lock (_syncGate)
                {
                    _settings.NextClientSyncUtc = next;
                    _settings.ConsecutiveClientSyncFailures = failures;
                    if (lastSuccess.HasValue)
                        _settings.LastSuccessfulClientSyncUtc = lastSuccess;
                }
                if (!_settings.SaveSettings())
                    _logger.Warn("ClientSyncService/SaveSchedule: Could not persist the scheduled sync. The current session will use the in-memory schedule.");
                return;
            }

            lock (_syncGate)
            {
                _testSchedule.NextSyncUtc = next;
                _testSchedule.ConsecutiveFailures = failures;
                if (lastSuccess.HasValue)
                    _testSchedule.LastSuccessfulSyncUtc = lastSuccess;
            }
            try
            {
                AtomicFile.WriteAllText(_testSchedulePath, JsonConvert.SerializeObject(_testSchedule, Formatting.Indented), Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException)
            {
                _logger.Warn(ex, $"ClientSyncService/SaveSchedule: Could not persist the test schedule at {_testSchedulePath}.");
            }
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
