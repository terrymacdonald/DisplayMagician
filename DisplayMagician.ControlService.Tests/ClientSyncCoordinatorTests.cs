using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DisplayMagician.Contracts;
using Xunit;

namespace DisplayMagician.ControlService.Tests;

public sealed class ClientSyncCoordinatorTests
{
    [Fact]
    public async Task SyncAsync_DownloadsOneCombinedDocumentAndDeliversItsMessageSnapshotToRegisteredAgents()
    {
        string storageRoot = Path.Combine(Path.GetTempPath(), "DisplayMagicianTests", Guid.NewGuid().ToString("N"));
        try
        {
            ControlStateCoordinator stateCoordinator = new ControlStateCoordinator();
            AgentRegistration agent = new AgentRegistration { UserSid = "S-1-5-21-100", SessionId = 10, ProcessId = 1000, CommandPipeName = "test-agent-command" };
            stateCoordinator.RegisterAgent(agent, DateTime.UtcNow);
            RecordingAgentCommandClient commandClient = new RecordingAgentCommandClient();
            using HttpClient httpClient = new HttpClient(new StaticDocumentHandler(CreateDocument()));
            ClientSyncCoordinator coordinator = new ClientSyncCoordinator(httpClient, new MachineScheduleCoordinator(new MachineScheduleStore(new StoragePaths(storageRoot))), stateCoordinator, commandClient);

            ClientSyncResult result = await coordinator.SyncAsync(new ClientSyncRequest { IsManual = true }, agent.UserSid, agent.SessionId, CancellationToken.None);

            Assert.True(result.WasDue);
            Assert.Equal("4.1.2.3", result.StableUpdate!.Version);
            Assert.Equal("4.2.0.0", result.PrereleaseUpdate!.Version);
            Assert.True(commandClient.WasCalled);
            Assert.Equal(agent.CommandPipeName, commandClient.Agent!.CommandPipeName);
            Assert.Equal(ControlMessageType.ApplyClientSyncMessages, commandClient.Request!.MessageType);
            ClientSyncMessageManifest? manifest = JsonSerializer.Deserialize<ClientSyncMessageManifest>(commandClient.Request.Payload);
            Assert.NotNull(manifest);
            Assert.Single(manifest.Messages);
            Assert.Equal("published", manifest.Messages[0].Status);
        }
        finally
        {
            if (Directory.Exists(storageRoot))
            {
                Directory.Delete(storageRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task TestFeedReturnsUpdatesWithoutPublishingTestMessagesOrChangingTheSchedule()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("DisplayMagician-TestFeed-");
        try
        {
            StoragePaths paths = new StoragePaths(root.FullName);
            MachineScheduleCoordinator schedule = new MachineScheduleCoordinator(new MachineScheduleStore(paths));
            ControlStateCoordinator state = new ControlStateCoordinator();
            AgentRegistration agent = new AgentRegistration { UserSid = "S-1-5-21-101", SessionId = 10, ProcessId = 1000, CommandPipeName = "agent-command" };
            state.RegisterAgent(agent, DateTime.UtcNow);
            RecordingAgentCommandClient agentClient = new RecordingAgentCommandClient();
            StaticDocumentHandler document = new StaticDocumentHandler(CreateDocument());
            using HttpClient http = new HttpClient(document);
            ClientSyncCoordinator coordinator = new ClientSyncCoordinator(http, schedule, state, agentClient, paths);
            MachineScheduleState originalSchedule = schedule.GetState();

            ClientSyncResult test = await coordinator.SyncAsync(new ClientSyncRequest { UseTestUpdateFeed = true }, agent.UserSid, agent.SessionId, CancellationToken.None);

            Assert.True(test.WasDue);
            Assert.True(test.IsTestUpdateFeed);
            Assert.Equal("/sync/test-client-sync.json", document.RequestUri!.AbsolutePath);
            Assert.Equal("4.1.2.3", test.StableUpdate!.Version);
            Assert.False(agentClient.WasCalled);
            Assert.False(File.Exists(Path.Combine(paths.MachinePath, "ClientSyncMessageManifest.json")));
            MachineScheduleState finalSchedule = schedule.GetState();
            Assert.Equal(originalSchedule.NextClientSyncUtc, finalSchedule.NextClientSyncUtc);
            Assert.Equal(originalSchedule.ConsecutiveClientSyncFailures, finalSchedule.ConsecutiveClientSyncFailures);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task SyncAsync_TreatsAnHttpTimeoutAsARecoverableFailure()
    {
        string storageRoot = Path.Combine(Path.GetTempPath(), "DisplayMagicianTests", Guid.NewGuid().ToString("N"));
        try
        {
            using HttpClient httpClient = new HttpClient(new TimeoutHandler());
            ClientSyncCoordinator coordinator = new ClientSyncCoordinator(httpClient, new MachineScheduleCoordinator(new MachineScheduleStore(new StoragePaths(storageRoot))), new ControlStateCoordinator(), new RecordingAgentCommandClient());

            ClientSyncResult result = await coordinator.SyncAsync(new ClientSyncRequest { IsManual = true }, null, null, CancellationToken.None);

            Assert.False(result.WasDue);
        }
        finally
        {
            if (Directory.Exists(storageRoot))
            {
                Directory.Delete(storageRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task SendLatestManifestAsync_ReloadsPersistedManifestAfterServiceRestart()
    {
        string storageRoot = Path.Combine(Path.GetTempPath(), "DisplayMagicianTests", Guid.NewGuid().ToString("N"));
        try
        {
            StoragePaths paths = new StoragePaths(storageRoot);
            MachineScheduleCoordinator schedule = new MachineScheduleCoordinator(new MachineScheduleStore(paths));
            ControlStateCoordinator state = new ControlStateCoordinator();
            AgentRegistration agent = new AgentRegistration { UserSid = "S-1-5-21-100", SessionId = 10, ProcessId = 1000, CommandPipeName = "test-agent-command" };
            using HttpClient httpClient = new HttpClient(new StaticDocumentHandler(CreateDocument()));
            ClientSyncCoordinator first = new ClientSyncCoordinator(httpClient, schedule, state, new RecordingAgentCommandClient(), paths);
            await first.SyncAsync(new ClientSyncRequest { IsManual = true }, null, null, CancellationToken.None);
            RecordingAgentCommandClient reloadedClient = new RecordingAgentCommandClient();
            ClientSyncCoordinator reloaded = new ClientSyncCoordinator(httpClient, schedule, state, reloadedClient, paths);

            await reloaded.SendLatestManifestAsync(agent, CancellationToken.None);

            Assert.True(reloadedClient.WasCalled);
            Assert.Equal(ControlMessageType.ApplyClientSyncMessages, reloadedClient.Request!.MessageType);
        }
        finally
        {
            if (Directory.Exists(storageRoot)) Directory.Delete(storageRoot, recursive: true);
        }
    }

    [Fact]
    public async Task SyncAsync_TreatsAnUnavailableScheduleStoreAsARecoverableFailure()
    {
        string storageRoot = Path.GetTempFileName();
        try
        {
            using HttpClient httpClient = new HttpClient(new StaticDocumentHandler(CreateDocument()));
            ClientSyncCoordinator coordinator = new ClientSyncCoordinator(httpClient, new MachineScheduleCoordinator(new MachineScheduleStore(new StoragePaths(storageRoot))), new ControlStateCoordinator(), new RecordingAgentCommandClient());

            ClientSyncResult result = await coordinator.SyncAsync(new ClientSyncRequest(), null, null, CancellationToken.None);

            Assert.False(result.WasDue);
        }
        finally
        {
            File.Delete(storageRoot);
        }
    }

    private static string CreateDocument()
    {
        const string hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
        return $$"""
            {
              "schemaVersion": 1,
              "publishedUtc": "2026-09-21T12:00:00Z",
              "updates": {
                "stable": { "version": "4.1.2.3", "url": "https://downloads.displaymagician.com/stable.exe", "changelog": "https://displaymagician.com/stable", "mandatory": { "value": false, "mode": 0 }, "checksum": { "value": "{{hash}}", "hashingAlgorithm": "SHA256" } },
                "prerelease": { "version": "4.2.0.0", "url": "https://downloads.displaymagician.com/prerelease.exe", "changelog": "https://displaymagician.com/prerelease", "mandatory": { "value": false, "mode": 0 }, "checksum": { "value": "{{hash}}", "hashingAlgorithm": "SHA256" } }
              },
              "messages": [ { "id": "11111111-1111-1111-1111-111111111111", "status": "published", "title": "Test", "url": "/sync/messages/test.md", "format": "md", "sha256": "{{hash}}", "deletedUtc": null, "endUtc": null } ]
            }
            """;
    }

    private sealed class StaticDocumentHandler : HttpMessageHandler
    {
        private readonly string _document;
        public Uri? RequestUri { get; private set; }

        public StaticDocumentHandler(string document)
        {
            _document = document;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(_document, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromCanceled<HttpResponseMessage>(new CancellationToken(canceled: true));
        }
    }

    private sealed class RecordingAgentCommandClient : IAgentCommandClient
    {
        public bool WasCalled { get; private set; }
        public AgentRegistration? Agent { get; private set; }
        public ControlEnvelope? Request { get; private set; }

        public Task<ControlResponse> SendAsync(AgentRegistration agent, ControlEnvelope request, CancellationToken cancellationToken)
        {
            WasCalled = true;
            Agent = agent;
            Request = request;
            return Task.FromResult(new ControlResponse { IsSuccessful = true, MessageSync = new MessageSyncResult { IsSuccessful = true } });
        }
    }
}
