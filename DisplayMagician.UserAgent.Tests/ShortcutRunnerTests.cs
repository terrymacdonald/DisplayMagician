using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Reflection;
using DisplayMagician.ConfigurationDefinitions;
using DisplayMagician.Contracts;
using DisplayMagician.Processes;
using DisplayMagician.UserAgent;
using Xunit;

namespace DisplayMagician.UserAgent.Tests;

public sealed class ShortcutRunnerTests
{
    [Fact]
    public async Task TrackingFailureProducesAFailedResultInsteadOfNormalCompletion()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-TrackingFailure-{Guid.NewGuid():N}");
        try
        {
            ShortcutStore store = new ShortcutStore(root);
            store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = 0, Json = "{\"Shortcuts\":[{\"UUID\":\"tracking-failure\",\"Category\":2}]}" });
            ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));
            ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("tracking-failure", 0, CancellationToken.None, (status, _) =>
            {
                if (status.Phase == OperationPhase.StartingPrograms) throw new ProcessTrackingException("Tracking could not be verified after three failed scans.");
                return Task.CompletedTask;
            });
            Assert.Equal(ShortcutRunOutcome.Failed, result.Outcome);
            Assert.Contains("three failed scans", result.Message);
            Assert.False(runner.IsRecoveryRequired);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void StopProgram_StopsOnlyTheConfiguredPathWhenExecutablesShareAName()
    {
        string root = Path.Combine(Path.GetTempPath(), "DisplayMagicianProcessTests", Guid.NewGuid().ToString("N"));
        string firstDirectory = Path.Combine(root, "first");
        string secondDirectory = Path.Combine(root, "second");
        Directory.CreateDirectory(firstDirectory);
        Directory.CreateDirectory(secondDirectory);
        string firstPath = Path.Combine(firstDirectory, "dm-path-test.exe");
        string secondPath = Path.Combine(secondDirectory, "dm-path-test.exe");
        string ping = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ping.exe");
        File.Copy(ping, firstPath);
        File.Copy(ping, secondPath);
        using Process first = Process.Start(new ProcessStartInfo(firstPath, "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        using Process second = Process.Start(new ProcessStartInfo(secondPath, "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            MethodInfo stop = typeof(ShortcutRunner).GetMethod("StopProgram", BindingFlags.NonPublic | BindingFlags.Static)!;
            object cleanup = Activator.CreateInstance(stop.GetParameters()[2].ParameterType)!;
            object?[] arguments = { new ShortcutStopProgramDefinition { ExecutablePath = firstPath }, 0, cleanup, null };
            bool result = (bool)stop.Invoke(null, arguments)!;

            Assert.True(result);
            Assert.Equal(true, arguments[3]);
            Assert.True(first.HasExited);
            Assert.False(second.HasExited);
            Assert.False(ProcessTreeMonitor.IsExecutableRunning(firstPath));
            Assert.True(ProcessTreeMonitor.IsExecutableRunning(secondPath));
        }
        finally
        {
            if (!first.HasExited) { first.Kill(); first.WaitForExit(5000); }
            if (!second.HasExited) { second.Kill(); second.WaitForExit(5000); }
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ApplyShortcutProfilesAsync_WaitsOnlyWhenAStopProgramActuallyStops()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ProgramDelay-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string executable = Path.Combine(root, $"dm-delay-{Guid.NewGuid():N}.exe");
        File.Copy(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ping.exe"), executable);
        using Process program = Process.Start(new ProcessStartInfo(executable, "-n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            ShortcutStore store = new ShortcutStore(root);
            store.Commit(new RepositoryCommitRequest
            {
                Repository = RepositoryKind.Shortcuts,
                ExpectedRevision = 0,
                Json = JsonSerializer.Serialize(new
                {
                    Shortcuts = new[]
                    {
                        new { UUID = "program-delay", Category = 2, StopPrograms = new[] { new { Executable = executable, WaitAfterStopSecs = 60 } } }
                    }
                })
            });
            ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));
            using CancellationTokenSource duringDelay = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            TaskCompletionSource delayStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<ShortcutRunResult> run = runner.ApplyShortcutProfilesAsync("program-delay", 0, duringDelay.Token, (status, _) =>
            {
                if (status.Phase == OperationPhase.StartingPrograms && status.Message.Contains(Path.GetFileName(executable)))
                    delayStarted.TrySetResult();
                return Task.CompletedTask;
            });

            Task finishedFirst = await Task.WhenAny(run, delayStarted.Task);
            Assert.Same(delayStarted.Task, finishedFirst);
            Assert.False(run.IsCompleted);
            duringDelay.Cancel();
            Assert.Equal(ShortcutRunOutcome.Cancelled, (await run).Outcome);
            Assert.True(program.HasExited);

            using CancellationTokenSource alreadyStopped = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            ShortcutRunResult secondRun = await runner.ApplyShortcutProfilesAsync("program-delay", 0, alreadyStopped.Token);
            Assert.Equal(ShortcutRunOutcome.Completed, secondRun.Outcome);
        }
        finally
        {
            if (!program.HasExited) { program.Kill(); program.WaitForExit(5000); }
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task PrepareRunAsync_ReturnsTheAgentOwnedShortcutDefinition()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        ShortcutStore store = new ShortcutStore(root);
        RepositorySnapshot snapshot = store.GetSnapshot();
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = snapshot.Revision, Json = "{\"Shortcuts\":[{\"UUID\":\"runner-shortcut\",\"Name\":\"Runner shortcut\",\"Category\":0}]}" });
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));

        ShortcutRunResult result = await runner.PrepareRunAsync("runner-shortcut", CancellationToken.None);

        Assert.Equal(ShortcutRunOutcome.Prepared, result.Outcome);
        Assert.NotEqual(Guid.Empty, result.OperationId);
        Assert.Equal("Runner shortcut", result.Shortcut!.Name);
    }

    [Fact]
    public async Task ApplyShortcutProfilesAsync_ReturnsCompletedAfterANoGameShortcutFinishes()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        ShortcutStore store = new ShortcutStore(root);
        RepositorySnapshot snapshot = store.GetSnapshot();
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = snapshot.Revision, Json = "{\"Shortcuts\":[{\"UUID\":\"runner-shortcut\",\"Name\":\"Runner shortcut\",\"Category\":2}]}" });
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));

        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("runner-shortcut", 0, CancellationToken.None);

        Assert.Equal(ShortcutRunOutcome.Completed, result.Outcome);
        Assert.NotEqual(Guid.Empty, result.OperationId);
    }

    [Fact]
    public async Task ApplyShortcutProfilesAsync_ReturnsCancelledWhenRequestedBeforeExecution()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        ShortcutStore store = new ShortcutStore(root);
        RepositorySnapshot snapshot = store.GetSnapshot();
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = snapshot.Revision, Json = "{\"Shortcuts\":[{\"UUID\":\"runner-shortcut\",\"Name\":\"Runner shortcut\",\"Category\":2}]}" });
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));
        using CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();
        cancellationTokenSource.Cancel();
        Guid operationId = Guid.NewGuid();

        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("runner-shortcut", 0, cancellationTokenSource.Token, operationId: operationId);

        Assert.Equal(ShortcutRunOutcome.Cancelled, result.Outcome);
        Assert.Equal(operationId, result.OperationId);
    }

    [Fact]
    public async Task ApplyShortcutProfilesAsync_FailsWhenARequiredStartProgramCannotRun()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        ShortcutStore store = new ShortcutStore(root);
        RepositorySnapshot snapshot = store.GetSnapshot();
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = snapshot.Revision, Json = "{\"Shortcuts\":[{\"UUID\":\"runner-shortcut\",\"Name\":\"Runner shortcut\",\"Category\":2,\"StartPrograms\":[{\"Executable\":\"C:\\\\missing-start-program.exe\"}]}]}" });
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));

        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("runner-shortcut", 0, CancellationToken.None);

        Assert.Equal(ShortcutRunOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task ApplyShortcutProfilesAsync_FailsBeforeSideEffectsWhenRequiredExecutableArgumentsAreMissing()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        ShortcutStore store = new ShortcutStore(root);
        RepositorySnapshot snapshot = store.GetSnapshot();
        string executablePath = Environment.ProcessPath!;
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = snapshot.Revision, Json = $"{{\"Shortcuts\":[{{\"UUID\":\"runner-shortcut\",\"Name\":\"Runner shortcut\",\"Category\":0,\"Executable\":\"{executablePath.Replace("\\", "\\\\")}\",\"ExecutableArgumentsRequired\":true}}]}}" });
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));

        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("runner-shortcut", 0, CancellationToken.None);

        Assert.Equal(ShortcutRunOutcome.Failed, result.Outcome);
    }

    [Fact]
    public async Task ApplyShortcutProfilesAsync_RestoresAutomaticDetectionAfterAManualRunFails()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        ShortcutStore store = new ShortcutStore(root);
        RepositorySnapshot snapshot = store.GetSnapshot();
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = snapshot.Revision, Json = "{\"Shortcuts\":[{\"UUID\":\"automatic-shortcut\",\"Name\":\"Automatic shortcut\",\"Category\":1,\"GameLaunchMode\":1,\"GameLibrary\":1,\"GameAppId\":\"missing-game\",\"ProfileUUID\":\"missing-profile\"}]}" });
        AutomaticGameDetectionRegistry registry = new AutomaticGameDetectionRegistry();
        registry.ReplaceAutomaticDetections(store.GetShortcutDefinitions());
        ShortcutRunner runner = new ShortcutRunner(store, registry, new UserProfileOperationService(), new ShortcutRecoveryStore(root));

        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("automatic-shortcut", 0, CancellationToken.None);

        Assert.Equal(ShortcutRunOutcome.Failed, result.Outcome);
        Assert.True(registry.IsAutomaticDetectionRegistered("automatic-shortcut"));
    }

    [Fact]
    public async Task RestorePendingRecoveryAsync_FailsClosedWhenTheRecoveryRecordIsUnreadable()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        try
        {
            string settingsPath = Path.Combine(root, "Settings");
            Directory.CreateDirectory(settingsPath);
            File.WriteAllText(Path.Combine(settingsPath, "ShortcutRecovery.json"), "not valid json");
            ShortcutRunner runner = new ShortcutRunner(new ShortcutStore(root), new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));

            bool restored = await runner.RestorePendingRecoveryAsync(0, CancellationToken.None);

            Assert.False(restored);
            Assert.True(runner.IsRecoveryRequired);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task ApplyShortcutProfilesAsync_RejectsUwpApplicationShortcutWithoutAnAppUserModelId()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        ShortcutStore store = new ShortcutStore(root);
        RepositorySnapshot snapshot = store.GetSnapshot();
        store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = snapshot.Revision, Json = "{\"Shortcuts\":[{\"UUID\":\"application-shortcut\",\"Category\":3,\"ApplicationLibrary\":2}]}" });
        ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));

        ShortcutRunResult result = await runner.ApplyShortcutProfilesAsync("application-shortcut", 0, CancellationToken.None);

        Assert.Equal(ShortcutRunOutcome.Failed, result.Outcome);
    }

    [Fact]
    public void BuildPreGameProgramActions_InterleavesStartAndStopProgramsByPriority()
    {
        ShortcutDefinition shortcut = new ShortcutDefinition
        {
            StartPrograms = new[]
            {
                new ShortcutStartProgramDefinition { Priority = 30, ExecutablePath = "start-last.exe" },
                new ShortcutStartProgramDefinition { Priority = 20, ExecutablePath = "start-middle.exe" }
            },
            StopPrograms = new[]
            {
                new ShortcutStopProgramDefinition { Priority = 10, ExecutablePath = "stop-first.exe" },
                new ShortcutStopProgramDefinition { Priority = 25, ExecutablePath = "stop-before-last.exe" }
            }
        };

        var actions = ShortcutRunner.BuildPreGameProgramActions(shortcut);

        Assert.Collection(actions,
            action => { Assert.Equal(10, action.Priority); Assert.NotNull(action.StopProgram); },
            action => { Assert.Equal(20, action.Priority); Assert.NotNull(action.StartProgram); },
            action => { Assert.Equal(25, action.Priority); Assert.NotNull(action.StopProgram); },
            action => { Assert.Equal(30, action.Priority); Assert.NotNull(action.StartProgram); });
    }

    [Fact]
    public async Task ApplyDetectedGameShortcutAsync_PublishesTheSharedOperationStatusWithTheSuppliedOperationId()
    {
        string root = Path.Combine(Path.GetTempPath(), $"DisplayMagician-ShortcutRunner-{Guid.NewGuid():N}");
        try
        {
            ShortcutStore store = new ShortcutStore(root);
            RepositorySnapshot snapshot = store.GetSnapshot();
            store.Commit(new RepositoryCommitRequest { Repository = RepositoryKind.Shortcuts, ExpectedRevision = snapshot.Revision, Json = "{\"Shortcuts\":[{\"UUID\":\"detected-shortcut\",\"Name\":\"Detected shortcut\",\"Category\":2}]}" });
            ShortcutRunner runner = new ShortcutRunner(store, new AutomaticGameDetectionRegistry(), new UserProfileOperationService(), new ShortcutRecoveryStore(root));
            Guid operationId = Guid.NewGuid();
            List<OperationStatusUpdate> statuses = new List<OperationStatusUpdate>();

            ShortcutRunResult result = await runner.ApplyDetectedGameShortcutAsync("detected-shortcut", new ProcessIdentity(1, DateTime.UtcNow), 0, CancellationToken.None, (status, _) =>
            {
                statuses.Add(status);
                return Task.CompletedTask;
            }, operationId);

            Assert.Equal(ShortcutRunOutcome.Completed, result.Outcome);
            Assert.Equal(operationId, result.OperationId);
            Assert.All(statuses, status => Assert.Equal(operationId, status.OperationId));
            Assert.Contains(statuses, status => status.Phase == OperationPhase.Validating);
            Assert.Contains(statuses, status => status.Phase == OperationPhase.StartingPrograms);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}
