using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using DisplayMagician.ConfigurationDefinitions;
using DisplayMagician.Contracts;
using DisplayMagician.GameLibraries;
using DisplayMagician.Processes;
using DisplayMagician.UserAgent;
using DisplayMagician.UserAgent.Messaging;
using Xunit;
using AgentAudioRepository = DisplayMagician.UserAgent.Runtime.AudioProfileRepository;
using AgentAudioProfile = DisplayMagician.UserAgent.Runtime.AudioProfileItem;
using AgentProfileRepository = DisplayMagician.UserAgent.Runtime.ProfileRepository;
using AgentProfile = DisplayMagician.UserAgent.Runtime.ProfileItem;
using AgentMessageSync = DisplayMagician.Messaging.MessageSyncService;

namespace DisplayMagician.UserAgent.Tests;

[CollectionDefinition("Agent repository state", DisableParallelization = true)]
public sealed class AgentRepositoryStateCollection { }

[Collection("Agent repository state")]
public sealed class AgentReliabilityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DisplayMagician-AgentReliability", Guid.NewGuid().ToString("N"));
    private readonly List<(FieldInfo Field, object? Value)> _originalState = new List<(FieldInfo, object?)>();

    public AgentReliabilityTests()
    {
        foreach (Type type in new[] { typeof(AgentProfileRepository), typeof(AgentAudioRepository), typeof(AgentProfile), typeof(AgentAudioProfile) })
            foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(field => !field.IsInitOnly && !field.IsLiteral))
                _originalState.Add((field, field.GetValue(null)));
        AgentProfileRepository.ConfigureStoragePath(_root);
        AgentAudioRepository.ConfigureStoragePath(_root);
        typeof(AgentProfileRepository).GetField("_userAgentRepositoryConnection", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, null);
        typeof(AgentAudioRepository).GetField("_userAgentRepositoryConnection", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, null);
        AgentProfileRepository.ProfilesLoaded = true;
        AgentAudioRepository.AudioProfilesLoaded = true;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AgentRestartClosesInterruptedOperationsAndPreservesLiveWork(bool recoveryRequired)
    {
        Guid interruptedId = Guid.NewGuid();
        OperationStatusOutbox original = new OperationStatusOutbox(_root);
        original.Enqueue(new OperationStatusUpdate { OperationId = interruptedId, OperationType = DisplayOperationType.StartShortcut, Phase = OperationPhase.WaitingForGameToClose });
        OperationStatusOutbox restarted = new OperationStatusOutbox(_root);
        Guid liveId = Guid.NewGuid();
        restarted.Enqueue(new OperationStatusUpdate { OperationId = liveId, OperationType = DisplayOperationType.ApplyAudioProfile, Phase = OperationPhase.Requested });

        restarted.CompleteInterruptedOperations(recoveryRequired);
        restarted.CompleteInterruptedOperations(recoveryRequired);

        Assert.Equal(liveId, Assert.Single(restarted.GetActive()).OperationId);
        OperationStatusUpdate terminal = Assert.Single(restarted.GetPending(), update => update.OperationId == interruptedId && update.IsTerminal);
        Assert.Equal(OperationPhase.Failed, terminal.Phase);
        Assert.Equal(recoveryRequired ? ControlErrorCode.RecoveryRequired : ControlErrorCode.ExecutionFailed, terminal.ErrorCode);
        Assert.Contains(new OperationStatusOutbox(_root).GetPending(), update => update.UpdateId == terminal.UpdateId);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ShortcutCompletionIncludesBothRestorationResults(bool displayRestores, bool audioRestores)
    {
        ShortcutStore store = new ShortcutStore(_root);
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = 0,
            Json = "{\"Shortcuts\":[{\"UUID\":\"test\",\"Category\":2,\"ProfileUUID\":\"target-display\",\"AudioProfileUUID\":\"target-audio\"}]}" });
        using FakeProfileOperations profiles = new FakeProfileOperations { DisplayRestores = displayRestores, AudioRestores = audioRestores };
        ShortcutRecoveryStore recovery = new ShortcutRecoveryStore(_root);
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), profiles, recovery);

        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("test", 0, CancellationToken.None);

        Assert.Equal(2, profiles.RestoreCalls);
        Assert.Equal(displayRestores && audioRestores ? ShortcutRunOutcome.Completed : ShortcutRunOutcome.Failed, result.Outcome);
        Assert.Equal(!(displayRestores && audioRestores), result.RequiresRecovery);
        Assert.Equal(result.RequiresRecovery, recovery.HasPendingRecovery());
        if (result.RequiresRecovery)
        {
            string original = File.ReadAllText(Path.Combine(_root, "Settings", "ShortcutRecovery.json"));
            await runner.ApplyShortcutProfilesAsync("test", 0, CancellationToken.None);
            Assert.Equal(original, File.ReadAllText(Path.Combine(_root, "Settings", "ShortcutRecovery.json")));
            Assert.Equal(2, profiles.RestoreCalls);
        }
    }

    [Fact]
    public void FailedProfileWritesRollBackCreationRenameDeletionAndSettings()
    {
        AgentProfile display = new AgentProfile { Name = "Original display" };
        AgentAudioProfile audio = new AgentAudioProfile { Name = "Original audio" };
        AgentProfileRepository.AllProfiles.Add(display);
        AgentAudioRepository.AllAudioProfiles.Add(audio);
        // A directory in place of the JSON file forces a real filesystem write failure.
        Directory.CreateDirectory(AgentProfileRepository.ProfileStorageFileName);
        Directory.CreateDirectory(AgentAudioRepository.AudioProfileStorageFileName);

        Assert.False(AgentProfileRepository.RenameProfile(display, "Changed display"));
        Assert.False(AgentAudioRepository.RenameAudioProfile(audio, "Changed audio"));
        Assert.Equal("Original display", display.Name);
        Assert.Equal("Original audio", audio.Name);
        Assert.False(AgentProfileRepository.RemoveProfile(display));
        Assert.False(AgentAudioRepository.RemoveAudioProfile(audio));
        Assert.Same(display, Assert.Single(AgentProfileRepository.AllProfiles));
        Assert.Same(audio, Assert.Single(AgentAudioRepository.AllAudioProfiles));
        Assert.False(AgentProfileRepository.AddProfile(new AgentProfile { Name = "New display", ProfileDisplayIdentifiers = new List<string> { "different-layout" } }));
        Assert.False(AgentAudioRepository.AddAudioProfile(new AgentAudioProfile { Name = "New audio", ApplyProfileDelay = 1 }));
        Assert.Same(display, Assert.Single(AgentProfileRepository.AllProfiles));
        Assert.Same(audio, Assert.Single(AgentAudioRepository.AllAudioProfiles));
        int originalCount = display.ApplyProfileCount;
        Assert.False(AgentProfileRepository.UpdateProfileSettings(display, new DisplayProfileSettings { ApplyProfileCount = originalCount + 1, ForceExplorerRestart = !display.ForceExplorerRestart }));
        Assert.Equal(originalCount, display.ApplyProfileCount);
    }

    [Fact]
    public void ShortcutStateCaptureRefreshesPreviouslyCachedProfileIdentities()
    {
        AgentProfile cachedDisplay = new AgentProfile { Name = "Stale display cache" };
        AgentAudioProfile cachedAudio = new AgentAudioProfile { Name = "Stale audio cache" };
        AgentProfileRepository.CurrentProfile = cachedDisplay;
        AgentAudioRepository.CurrentAudioProfile = cachedAudio;

        UserProfileOperationState state = new UserProfileOperationService().CaptureCurrentProfileState();

        // Neither cache entry belongs to the saved collections. A fresh hardware read
        // cannot legitimately retain either cached identity, including on a headless host.
        Assert.NotEqual(cachedDisplay.UUID, state.DisplayProfileId);
        Assert.NotEqual(cachedAudio.UUID, state.AudioProfileId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActiveAudioOperationBlocksStopAndOverlappingWorkUntilCompletion(bool failAudio)
    {
        AgentRegistration registration = new AgentRegistration { UserSid = "test-user", SessionId = 1, IsReady = true };
        using FakeProfileOperations profiles = new FakeProfileOperations { BlockAudio = true, FailAudio = failAudio };
        FakeServiceClient client = new FakeServiceClient();
        ProfileCommandHandler handler = new ProfileCommandHandler(registration, client, new UnlockedSession(), _root, profiles);
        AgentAudioProfile audio = new AgentAudioProfile { Name = "Audio target" };
        AgentAudioRepository.AudioProfilesLoaded = true;
        AgentAudioRepository.AllAudioProfiles.Add(audio);
        AgentProfile display = new AgentProfile { Name = "Display target" };
        AgentProfileRepository.ProfilesLoaded = true;
        AgentProfileRepository.AllProfiles.Add(display);
        ControlEnvelope apply = new ControlEnvelope { MessageType = ControlMessageType.ApplyAudioProfile,
            Payload = JsonSerializer.Serialize(new ApplyAudioProfileRequest { ProfileId = audio.UUID }) };
        try
        {
            Assert.True((await handler.HandleAsync(apply, CancellationToken.None)).IsSuccessful);
            await profiles.AudioStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(AgentOperationState.Running, registration.OperationState);
            Assert.False((await handler.HandleAsync(new ControlEnvelope { MessageType = ControlMessageType.StopAgentIfIdle }, CancellationToken.None)).IsSuccessful);
            Assert.False(handler.StopRequested);
            Assert.Equal(ControlErrorCode.DisplayControlBusy, (await handler.HandleAsync(apply, CancellationToken.None)).ErrorCode);
            Assert.Equal(ControlErrorCode.DisplayControlBusy, (await handler.HandleAsync(new ControlEnvelope
            {
                MessageType = ControlMessageType.ApplyProfile,
                Payload = JsonSerializer.Serialize(new ApplyProfileRequest { ProfileId = display.UUID, OperationId = Guid.NewGuid() })
            }, CancellationToken.None)).ErrorCode);
            Assert.Equal(ControlErrorCode.DisplayControlBusy, (await handler.HandleAsync(new ControlEnvelope
            {
                MessageType = ControlMessageType.StartShortcut,
                Payload = JsonSerializer.Serialize(new StartShortcutRequest { ShortcutId = "test", OperationId = Guid.NewGuid() })
            }, CancellationToken.None)).ErrorCode);
        }
        finally
        {
            profiles.ReleaseAudio.Set();
            await client.IdleReported.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        Assert.Equal(AgentOperationState.Idle, registration.OperationState);
        OperationStatusUpdate terminal = Assert.Single(new OperationStatusOutbox(_root).GetPending(), update => update.OperationType == DisplayOperationType.ApplyAudioProfile && update.IsTerminal);
        Assert.Equal(!failAudio, terminal.IsSuccessful);
        Assert.True((await handler.HandleAsync(new ControlEnvelope { MessageType = ControlMessageType.StopAgentIfIdle }, CancellationToken.None)).IsSuccessful);
        Assert.Equal(ControlErrorCode.DisplayControlBusy, (await handler.HandleAsync(apply, CancellationToken.None)).ErrorCode);
    }

    [Theory]
    [InlineData(false, false, ShortcutPermanence.Permanent, true, false)]
    [InlineData(false, true, ShortcutPermanence.Permanent, false, false)]
    [InlineData(true, true, ShortcutPermanence.Temporary, true, false)]
    [InlineData(true, true, ShortcutPermanence.Permanent, false, false)]
    [InlineData(true, true, ShortcutPermanence.Temporary, true, true)]
    public async Task SteamBigPictureRestoresProfilesOnFailedLaunchOrWhenTemporary(
        bool alreadyOpen, bool launchSucceeded, ShortcutPermanence permanence, bool shouldRestore, bool closeBigPicture)
    {
        ShortcutStore store = new ShortcutStore(_root);
        store.Commit(new RepositoryCommitRequest
        {
            Repository = RepositoryKind.Shortcuts,
            ExpectedRevision = store.GetSnapshot().Revision,
            Json = JsonSerializer.Serialize(new
            {
                Shortcuts = new[] { new
                {
                    UUID = "big-picture", Category = 1, GameLibrary = SupportedGameLibraryType.Steam,
                    GameAppId = ShortcutDefinition.SteamBigPictureGameId,
                    ProfileUUID = "tv-display", AudioProfileUUID = "tv-audio",
                    DisplayPermanence = permanence, AudioPermanence = permanence
                } }
            })
        });

        ShortcutRecoveryStore recovery = new ShortcutRecoveryStore(_root);
        using FakeProfileOperations profiles = new FakeProfileOperations { EndpointRecoveryStore = recovery };
        using CancellationTokenSource cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        bool isOpen = alreadyOpen;
        int dispatches = 0;
        int exitScans = 0;
        SteamBigPicture bigPicture = new SteamBigPicture(Path.Combine(_root, "steam.exe"), requireVisible =>
        {
            if (requireVisible || !closeBigPicture)
                return isOpen;

            // Steam briefly loses its caption while recreating the window, then opens it hidden.
            return ++exitScans switch { 2 => true, 3 => null, _ => false };
        }, () =>
        {
            dispatches++;
            Assert.True(recovery.GetPending()?.RequiresDisplayRestore);
            isOpen = launchSucceeded;
            return launchSucceeded;
        });
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), profiles, recovery, null, () => bigPicture);
        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("big-picture", 0, cancellation.Token, (status, _) =>
        {
            if (status.Phase == OperationPhase.WaitingForGameToClose)
            {
                Assert.Equal(shouldRestore, recovery.GetPending() != null);
                if (!closeBigPicture)
                    cancellation.Cancel();
            }
            return Task.CompletedTask;
        });

        Assert.Equal(alreadyOpen ? 0 : 1, dispatches);
        ShortcutRunOutcome expected = closeBigPicture ? ShortcutRunOutcome.Completed : launchSucceeded ? ShortcutRunOutcome.Cancelled : ShortcutRunOutcome.Failed;
        Assert.Equal(expected, result.Outcome);
        Assert.Equal(shouldRestore ? new[] { "endpoint", "display", "audio" } : Array.Empty<string>(), profiles.RecoveryOrder.ToArray());
        Assert.False(recovery.HasPendingRecovery());
    }

    [Theory]
    [InlineData(false, ShortcutPermanence.Temporary, false)]
    [InlineData(true, ShortcutPermanence.Temporary, false)]
    [InlineData(true, ShortcutPermanence.Permanent, false)]
    [InlineData(false, ShortcutPermanence.Temporary, true)]
    public async Task DetectedGameRunsInsideSteamBigPictureAndRestoresTheRightProfiles(
        bool closeBigPictureFirst, ShortcutPermanence bigPicturePermanence, bool cancelBigPicture)
    {
        Directory.CreateDirectory(_root);
        string ping = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ping.exe");
        string gamePath = Path.Combine(_root, $"dm-game-{Guid.NewGuid():N}.exe");
        string startPath = Path.Combine(_root, $"dm-helper-{Guid.NewGuid():N}.exe");
        string stopPath = Path.Combine(_root, $"dm-stop-{Guid.NewGuid():N}.exe");
        foreach (string path in new[] { gamePath, startPath, stopPath }) File.Copy(ping, path);
        const string arguments = "-n 60 127.0.0.1";

        ShortcutStore store = new ShortcutStore(_root);
        store.Commit(new RepositoryCommitRequest
        {
            Repository = RepositoryKind.Shortcuts, ExpectedRevision = store.GetSnapshot().Revision,
            Json = JsonSerializer.Serialize(new
            {
                Shortcuts = new object[]
                {
                    new { UUID = "bpm", Category = ShortcutCategory.Game, GameLibrary = SupportedGameLibraryType.Steam,
                        GameAppId = ShortcutDefinition.SteamBigPictureGameId, ProfileUUID = "tv-display", AudioProfileUUID = "tv-audio",
                        DisplayPermanence = bigPicturePermanence, AudioPermanence = bigPicturePermanence },
                    new { UUID = "game", Category = ShortcutCategory.Game, GameLibrary = SupportedGameLibraryType.Steam, GameAppId = "570",
                        GameLaunchMode = GameLaunchMode.DetectGameRunning, ProfileUUID = "game-display", AudioProfileUUID = "game-audio",
                        DisplayPermanence = ShortcutPermanence.Permanent, AudioPermanence = ShortcutPermanence.Permanent,
                        StartPrograms = new[] { new { Executable = startPath, Arguments = arguments, CloseOnFinish = true } },
                        StopPrograms = new[] { new { Executable = stopPath } } }
                }
            })
        });

        bool bigPictureOpen = true;
        SteamBigPicture bigPicture = new SteamBigPicture(Path.Combine(_root, "steam.exe"), _ => Volatile.Read(ref bigPictureOpen), () => false);
        Guid bigPictureId = Guid.NewGuid();
        TaskCompletionSource bigPictureReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource bigPictureClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<OperationStatusUpdate> gameWaiting = new TaskCompletionSource<OperationStatusUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
        FakeServiceClient client = new FakeServiceClient
        {
            ObserveStatus = status =>
            {
                if (status.Phase != OperationPhase.WaitingForGameToClose) return;
                if (status.OperationId != bigPictureId) gameWaiting.TrySetResult(status);
                else if (status.Message.Contains("active game")) bigPictureClosed.TrySetResult();
                else bigPictureReady.TrySetResult();
            }
        };
        AgentRegistration registration = new AgentRegistration { UserSid = "test-user", SessionId = 1 };
        using FakeProfileOperations profiles = new FakeProfileOperations();
        ProfileCommandHandler handler = new ProfileCommandHandler(registration, client, new UnlockedSession(), _root, profiles, () => bigPicture);
        List<Game> previousGames = GameLibrary.AllInstalledGamesInAllLibraries;
        bool previousLoaded = GameLibrary.GamesLoaded;
        GameLibrary.AllInstalledGamesInAllLibraries = new List<Game> { new SteamGame("570", "Detected game", gamePath, gamePath) };
        GameLibrary.GamesLoaded = true;

        using Process game = Process.Start(new ProcessStartInfo(gamePath, arguments) { UseShellExecute = false, CreateNoWindow = true })!;
        using Process stoppedProgram = Process.Start(new ProcessStartInfo(stopPath, arguments) { UseShellExecute = false, CreateNoWindow = true })!;
        Task<bool>? gameRun = null;
        try
        {
            ControlEnvelope start = new ControlEnvelope { MessageType = ControlMessageType.StartShortcut,
                Payload = JsonSerializer.Serialize(new StartShortcutRequest { ShortcutId = "bpm", OperationId = bigPictureId }) };
            Assert.True((await handler.HandleAsync(start, CancellationToken.None)).IsSuccessful);
            await bigPictureReady.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(("tv-display", "tv-audio"), (profiles.DisplayId, profiles.AudioId));

            ProcessIdentity identity = new ProcessIdentity(game.Id, game.StartTime.ToUniversalTime());
            Assert.False(await handler.RunDetectedShortcutAsync("game", identity, CancellationToken.None));
            client.DisplayLease = new DisplayControlLease { ActiveOperationId = bigPictureId, OwnerUserSid = registration.UserSid, OwnerSessionId = registration.SessionId };
            gameRun = handler.RunDetectedShortcutAsync("game", identity, CancellationToken.None);
            OperationStatusUpdate gameStatus = await gameWaiting.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotEqual(Guid.Empty, gameStatus.OperationId);
            Assert.Equal(AgentOperationState.Running, registration.OperationState);
            Assert.False(client.IdleReported.Task.IsCompleted);
            Assert.Equal(("game-display", "game-audio"), (profiles.DisplayId, profiles.AudioId));
            Assert.True(stoppedProgram.HasExited);
            Assert.True(ProcessTreeMonitor.IsExecutableRunning(startPath));

            if (closeBigPictureFirst)
            {
                Volatile.Write(ref bigPictureOpen, false);
                await bigPictureClosed.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Assert.False(gameRun.IsCompleted);
                Assert.Equal(("game-display", "game-audio"), (profiles.DisplayId, profiles.AudioId));
                Assert.False(await handler.RunDetectedShortcutAsync("game", identity, CancellationToken.None));
            }

            if (cancelBigPicture)
            {
                ControlEnvelope cancel = new ControlEnvelope { MessageType = ControlMessageType.CancelOperation,
                    Payload = JsonSerializer.Serialize(new CancelOperationRequest { OperationId = bigPictureId }) };
                Assert.True((await handler.HandleAsync(cancel, CancellationToken.None)).IsSuccessful);
            }
            else
            {
                game.Kill();
            }
            Assert.True(await gameRun.WaitAsync(TimeSpan.FromSeconds(15)));
            Assert.False(ProcessTreeMonitor.IsExecutableRunning(startPath));
            if (!closeBigPictureFirst && !cancelBigPicture)
            {
                Assert.Equal(("tv-display", "tv-audio"), (profiles.DisplayId, profiles.AudioId));
                Assert.Equal(AgentOperationState.Running, registration.OperationState);
                Assert.False(registration.IsRecoveryRequired);
                Volatile.Write(ref bigPictureOpen, false);
            }

            await client.IdleReported.Task.WaitAsync(TimeSpan.FromSeconds(15));
            if (cancelBigPicture) Assert.False(game.HasExited);
            Assert.Equal(bigPicturePermanence == ShortcutPermanence.Temporary ? ("original-display", "original-audio") : ("tv-display", "tv-audio"),
                (profiles.DisplayId, profiles.AudioId));
            Assert.False(registration.IsRecoveryRequired);
            Assert.False(handler.ShortcutRunner.IsRecoveryRequired);
        }
        finally
        {
            Volatile.Write(ref bigPictureOpen, false);
            if (!game.HasExited) game.Kill();
            if (!stoppedProgram.HasExited) stoppedProgram.Kill();
            try
            {
                if (gameRun != null) await gameRun.WaitAsync(TimeSpan.FromSeconds(15));
                if (registration.OperationState != AgentOperationState.Idle) await client.IdleReported.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally
            {
                foreach (Process process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(startPath)))
                {
                    using (process) if (!process.HasExited) process.Kill();
                }
                GameLibrary.AllInstalledGamesInAllLibraries = previousGames;
                GameLibrary.GamesLoaded = previousLoaded;
            }
        }
    }

    [Fact]
    public async Task RestartRecoversTheSteamBigPictureGameBeforeRestoringTheDesktop()
    {
        ShortcutRecoveryStore recovery = new ShortcutRecoveryStore(_root);
        ShortcutRecoveryStore gameRecovery = recovery.ForSteamBigPictureGame();
        gameRecovery.Save(new ShortcutRecoveryRecord
        {
            SchemaVersion = 3, ShortcutId = "game", DisplayProfileId = "tv-display", DisplayProfileSnapshotJson = "{}", RequiresDisplayRestore = true
        });
        recovery.Save(new ShortcutRecoveryRecord
        {
            SchemaVersion = 3, ShortcutId = "bpm", DisplayProfileId = "desktop-display", DisplayProfileSnapshotJson = "{}", RequiresDisplayRestore = true
        });

        ShortcutStore store = new ShortcutStore(_root);
        using FakeProfileOperations unavailable = new FakeProfileOperations { DisplayRestores = false };
        ShortcutRunner firstAttempt = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), unavailable, recovery);
        Assert.False(await firstAttempt.RestorePendingRecoveryAsync(0, CancellationToken.None));
        Assert.Single(unavailable.RecoveryOrder);
        Assert.True(gameRecovery.HasPendingRecovery());
        Assert.True(recovery.HasPendingRecovery());

        using FakeProfileOperations available = new FakeProfileOperations();
        ShortcutRunner retry = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), available, recovery);
        Assert.True(await retry.RestorePendingRecoveryAsync(0, CancellationToken.None));
        Assert.Equal(new[] { "tv-display", "desktop-display" }, available.RestoredDisplayProfiles);
        Assert.Equal("desktop-display", available.DisplayId);
        Assert.False(retry.IsRecoveryRequired);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MessageSyncPreservesReadStateChangedDuringDownload(bool newReadState)
    {
        string directory = Path.Combine(_root, "Messages");
        Directory.CreateDirectory(directory);
        string id = Guid.NewGuid().ToString("D");
        File.WriteAllText(Path.Combine(directory, "message.md"), "old content");
        File.WriteAllText(Path.Combine(directory, "MessagesIndex.json"), Newtonsoft.Json.JsonConvert.SerializeObject(new DisplayMagician.Messaging.MessageStoreDocument
        {
            Messages = new List<DisplayMagician.Messaging.LocalMessage> { new DisplayMagician.Messaging.LocalMessage
                { Id = id, MarkdownFileName = "message.md", Sha256 = "old", IsRead = !newReadState } }
        }));
        using BlockingDownload download = new BlockingDownload();
        using HttpClient http = new HttpClient(download);
        AgentMessageSync sync = new AgentMessageSync(http, NLog.LogManager.GetCurrentClassLogger(), "https://example.invalid/manifest.json", directory);
        UserMessageStore messages = new UserMessageStore(_root, sync);
        Task<DisplayMagician.Messaging.MessageSyncResult> pending = sync.SyncMessagesAsync("4.0", CancellationToken.None,
            new DisplayMagician.Messaging.MessageManifestDocument { Messages = new List<DisplayMagician.Messaging.MessageManifestEntry>
                { new DisplayMagician.Messaging.MessageManifestEntry { Id = id, Title = "Updated", Url = "/message.md", Format = "md" } } });
        try
        {
            await download.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(messages.SetReadState(new[] { id }, newReadState));
        }
        finally { download.Response.TrySetResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("new content") }); }
        Assert.True((await pending).Success);
        MessageView message = Assert.Single(messages.GetMessages().Messages);
        Assert.Equal(newReadState, message.IsRead);
        Assert.Equal("new content", message.Content);
    }

    [Fact]
    public void MessageMediaReturnsOnlyVerifiedChunksFromTheUserCache()
    {
        string messagesPath = Path.Combine(_root, "Messages");
        string mediaPath = Directory.CreateDirectory(Path.Combine(messagesPath, "media")).FullName;
        byte[] image = new byte[ControlProtocol.MessageMediaChunkLength + 1];
        image[^1] = 42;
        string name = Convert.ToHexString(SHA256.HashData(image)).ToLowerInvariant() + ".png";
        string cachedImage = Path.Combine(mediaPath, name);
        File.WriteAllBytes(cachedImage, image);
        using HttpClient http = new HttpClient();
        UserMessageStore store = new UserMessageStore(_root, new AgentMessageSync(http, NLog.LogManager.GetCurrentClassLogger(), "https://example.invalid/manifest.json", messagesPath));

        var first = store.ReadMediaChunk(new MessageMediaRequest { FileName = name });
        var last = store.ReadMediaChunk(new MessageMediaRequest { FileName = name, Offset = ControlProtocol.MessageMediaChunkLength });

        Assert.True(first.IsSuccessful);
        Assert.Equal(image.Length, first.MessageMedia!.TotalLength);
        Assert.Equal(ControlProtocol.MessageMediaChunkLength, Base64Url.DecodeFromChars(first.MessageMedia.Base64UrlData).Length);
        Assert.True(last.IsSuccessful);
        Assert.Equal((byte)42, Assert.Single(Base64Url.DecodeFromChars(last.MessageMedia!.Base64UrlData)));
        Assert.Equal(ControlErrorCode.InvalidRequest, store.ReadMediaChunk(new MessageMediaRequest { FileName = "../" + name }).ErrorCode);
        Assert.Equal(ControlErrorCode.InvalidRequest, store.ReadMediaChunk(new MessageMediaRequest { FileName = name, Offset = 1 }).ErrorCode);

        image[^1] = 0;
        File.WriteAllBytes(cachedImage, image);
        Assert.Equal(ControlErrorCode.ValidationFailed, store.ReadMediaChunk(new MessageMediaRequest { FileName = name }).ErrorCode);
    }

    [Fact]
    public async Task TemporaryAudioSnapshotsArePersistedBeforeApplyAndRestoredBeforeTheDisplay()
    {
        ShortcutStore store = new ShortcutStore(_root);
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = 0,
            Json = "{\"Shortcuts\":[{\"UUID\":\"test\",\"Category\":2,\"ProfileUUID\":\"target-display\",\"AudioProfileUUID\":\"target-audio\"}]}" });
        ShortcutRecoveryStore recovery = new ShortcutRecoveryStore(_root);
        using FakeProfileOperations profiles = new FakeProfileOperations { EndpointRecoveryStore = recovery, DisplayRestores = false };
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), profiles, recovery);

        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("test", 0, CancellationToken.None);

        Assert.True(result.RequiresRecovery);
        Assert.Equal(new[] { "endpoint", "display", "audio" }, profiles.RecoveryOrder);
        ShortcutRecoveryRecord pending = Assert.IsType<ShortcutRecoveryRecord>(recovery.GetPending());
        Assert.Equal(3, pending.SchemaVersion);
        Assert.Empty(pending.AudioEndpointSnapshotJson);

        using FakeProfileOperations restarted = new FakeProfileOperations();
        ShortcutRunner restartedRunner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), restarted, recovery);
        Assert.True(await restartedRunner.RestorePendingRecoveryAsync(0, CancellationToken.None));
        Assert.Equal(new[] { "display", "audio" }, restarted.RecoveryOrder);
        Assert.False(recovery.HasPendingRecovery());
    }

    public void Dispose()
    {
        foreach (var entry in _originalState) entry.Field.SetValue(null, entry.Value);
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private sealed class FakeProfileOperations : UserProfileOperationService, IDisposable
    {
        public bool DisplayRestores { get; init; } = true;
        public bool AudioRestores { get; init; } = true;
        public bool BlockAudio { get; init; }
        public bool FailAudio { get; init; }
        public ShortcutRecoveryStore? EndpointRecoveryStore { get; init; }
        public List<string> RecoveryOrder { get; } = new List<string>();
        public List<string> RestoredDisplayProfiles { get; } = new List<string>();
        public int RestoreCalls { get; private set; }
        public string DisplayId { get; private set; } = "original-display";
        public string AudioId { get; private set; } = "original-audio";
        public TaskCompletionSource<bool> AudioStarted { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public ManualResetEventSlim ReleaseAudio { get; } = new ManualResetEventSlim();
        internal override UserProfileOperationState CaptureCurrentProfileState(bool captureDisplaySnapshot, bool captureAudioSnapshot)
            => new UserProfileOperationState(DisplayId, AudioId)
            { DisplayProfileSnapshotJson = captureDisplaySnapshot ? "{}" : "", AudioProfileSnapshotJson = captureAudioSnapshot ? "{}" : "" };
        internal override Task<ApplyDisplayProfileOperationResult> ApplyDisplayProfileAsync(string profileId, CancellationToken cancellationToken, string? snapshotJson)
        {
            if (snapshotJson != null)
            {
                RestoreCalls++;
                RecoveryOrder.Add("display");
                RestoredDisplayProfiles.Add(profileId);
            }
            if (snapshotJson == null || DisplayRestores) DisplayId = profileId;
            return Task.FromResult(new ApplyDisplayProfileOperationResult(snapshotJson == null || DisplayRestores, false));
        }
        internal override ApplyAudioProfileOperationResult ApplyAudioProfile(string profileId, int deviceWaitMilliseconds, string? snapshotJson, Action<string>? saveEndpointSnapshot = null)
        {
            if (snapshotJson != null) { RestoreCalls++; RecoveryOrder.Add("audio"); }
            else if (EndpointRecoveryStore != null)
            {
                Assert.NotNull(saveEndpointSnapshot);
                saveEndpointSnapshot("endpoint snapshot");
                Assert.Equal("endpoint snapshot", EndpointRecoveryStore.GetPending()?.AudioEndpointSnapshotJson);
            }
            if (BlockAudio) { AudioStarted.TrySetResult(true); if (!ReleaseAudio.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Test did not release audio operation."); }
            if (FailAudio) throw new InvalidOperationException("Simulated audio execution failure.");
            if (snapshotJson == null || AudioRestores) AudioId = profileId;
            return new ApplyAudioProfileOperationResult(snapshotJson == null || AudioRestores, Array.Empty<string>());
        }
        internal override bool RestoreAudioEndpoints(string snapshotJson)
        {
            Assert.Equal("endpoint snapshot", snapshotJson);
            RecoveryOrder.Add("endpoint");
            return true;
        }
        public void Dispose() => ReleaseAudio.Dispose();
    }

    private sealed class FakeServiceClient : ControlServiceClient
    {
        public Action<OperationStatusUpdate>? ObserveStatus { get; init; }
        public DisplayControlLease? DisplayLease { get; set; }
        public TaskCompletionSource<bool> IdleReported { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        internal override Task<ControlResponse> GetServiceStatusAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ControlResponse { IsSuccessful = true, ServiceStatus = new ControlServiceStatus { DisplayControlLease = DisplayLease } });
        public override Task<OperationStatus> PublishOperationStatusAsync(AgentRegistration registration, OperationStatusUpdate update, CancellationToken cancellationToken)
        {
            if (ObserveStatus == null) return base.PublishOperationStatusAsync(registration, update, cancellationToken);
            ObserveStatus(update);
            return Task.FromResult(new OperationStatus { OperationId = update.OperationId });
        }
        public override Task<ControlResponse> ReportAgentOperationStateAsync(AgentRegistration registration, AgentOperationState operationState, CancellationToken cancellationToken)
        {
            if (operationState == AgentOperationState.Idle) IdleReported.TrySetResult(true);
            return Task.FromResult(new ControlResponse { IsSuccessful = true });
        }
    }

    private sealed class UnlockedSession : IInteractiveSessionStateProvider
    {
        public InteractiveSessionState GetState(int sessionId) => InteractiveSessionState.Unlocked;
    }

    private sealed class BlockingDownload : HttpMessageHandler
    {
        public TaskCompletionSource<bool> Started { get; } = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<HttpResponseMessage> Response { get; } = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Started.TrySetResult(true); return Response.Task.WaitAsync(cancellationToken); }
    }
}
