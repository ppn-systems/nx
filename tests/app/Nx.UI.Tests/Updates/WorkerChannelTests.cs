// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Application;
using Nx.Install.Domain;
using Xunit;

namespace Nx.UI.Tests.Updates;

/// <summary>The window and the worker over a real pipe, both in this process.</summary>
public sealed class WorkerChannelTests
{
    private readonly List<InstallProgress> _reports = [];
    private InstallCommand? _served;

    private delegate Task Operation(IProgress<InstallProgress> progress, Func<CancellationToken, Task<bool>>? tryStart, CancellationToken cancellationToken);

    [Fact]
    public async Task Worker_GetsTheCommandAndItsProgressReachesTheWindow()
    {
        InstallProgress sent = new(InstallStage.Downloading, 0.25, 10, 40, 5.5, 2);

        await this.RunAsync(
            new InstallCommand(InstallOperation.Install) { TargetVersion = "1.2.3", DesktopShortcut = false },
            (progress, tryStart, _) =>
            {
                Assert.Null(tryStart);
                progress.Report(sent);
                return Task.CompletedTask;
            }).ConfigureAwait(true);

        Assert.Equal([sent], _reports);
        Assert.True(_served!.Worker);
        Assert.True(WorkerChannel.IsPipeName(_served.PipeName));
        Assert.Equal(("1.2.3", false), (_served.TargetVersion, _served.DesktopShortcut));
    }

    [Fact]
    public async Task Failure_OfTheWorkerReachesTheWindowWithItsKindAndDetail()
    {
        InstallFailedException failed = await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            (_, _, _) => throw new InstallFailedException(InstallFailure.VersionNotOffered, "9.9\t9\n"))).ConfigureAwait(true);

        Assert.Equal((InstallFailure.VersionNotOffered, "9.9 9 "), (failed.Failure, failed.Message));
    }

    [Fact]
    public async Task NetworkFailure_OfTheWorkerStaysANetworkFailure()
    {
        InstallFailedException failed = await Assert.ThrowsAsync<InstallFailedException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            (_, _, _) => throw new HttpRequestException("down"))).ConfigureAwait(true);

        Assert.Equal((InstallFailure.Network, "down"), (failed.Failure, failed.Message));
    }

    [Fact]
    public async Task Cancel_ReachesTheWorkerAndTheWindowSeesACancellation()
    {
        using CancellationTokenSource cancel = new();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.RunAsync(
            new InstallCommand(InstallOperation.Install),
            async (_, _, token) =>
            {
                await cancel.CancelAsync().ConfigureAwait(false);
                await Task.Delay(TimeSpan.FromSeconds(30), token).ConfigureAwait(false);
            },
            cancellationToken: cancel.Token)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Update_AsksTheWindowWhetherTheNewVersionStarts(bool starts)
    {
        bool? answered = null;

        await this.RunAsync(
            new InstallCommand(InstallOperation.ApplyStaged),
            async (_, tryStart, token) => answered = await tryStart!(token).ConfigureAwait(false),
            _ => Task.FromResult(starts)).ConfigureAwait(true);

        Assert.Equal(starts, answered);
    }

    [Fact]
    public async Task Update_WhoseNewVersionCannotBeStartedAtAll_IsAnsweredNo()
    {
        bool? answered = null;

        await this.RunAsync(
            new InstallCommand(InstallOperation.ApplyStaged),
            async (_, tryStart, token) => answered = await tryStart!(token).ConfigureAwait(false),
            static _ => throw new System.ComponentModel.Win32Exception(193)).ConfigureAwait(true);

        Assert.False(answered);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Update_WhoseWindowGoesWithoutAnswering_StartedOnlyWhenTheAppIsSeenRunning(bool running)
    {
        string name = WorkerChannel.NewPipeName();
        NamedPipeServerStream window = new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Task connected = window.WaitForConnectionAsync();
        bool? answered = null;
        Task<int> worker = Task.Run(() => WorkerChannel.ServeAsync(
            new InstallCommand(InstallOperation.ApplyStaged) { PipeName = name },
            async (_, tryStart, token) => answered = await tryStart!(token).ConfigureAwait(false),
            () => running));
        await connected.ConfigureAwait(true);
        using (StreamReader reader = new(window, Encoding.UTF8, false, 1024, leaveOpen: true))
        {
            Assert.Equal("V", await reader.ReadLineAsync().ConfigureAwait(true));
        }

        await window.DisposeAsync().ConfigureAwait(true);
        _ = await worker.ConfigureAwait(true);

        Assert.Equal(running, answered);
    }

    [Fact]
    public async Task RefusedPrompt_IsSaidSo()
    {
        InstallFailedException refused = await Assert.ThrowsAsync<InstallFailedException>(() => WorkerChannel.RunElevatedAsync(
            new InstallCommand(InstallOperation.Install),
            static _ => null,
            new Recorder(_reports),
            tryStart: null,
            CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(InstallFailure.ElevationRefused, refused.Failure);
    }

    [Fact]
    public async Task WorkerThatEndsBeforeItConnects_IsAFailure()
    {
        InstallFailedException failed = await Assert.ThrowsAsync<InstallFailedException>(() => WorkerChannel.RunElevatedAsync(
            new InstallCommand(InstallOperation.Install),
            static _ => new Worker(Task.FromResult(1)),
            new Recorder(_reports),
            tryStart: null,
            CancellationToken.None)).ConfigureAwait(true);

        Assert.Equal(InstallFailure.Unexpected, failed.Failure);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("lsass")]
    [InlineData("ppn-install-../../x")]
    [InlineData("ppn-install-0123456789abcdef0123456789abcdef\\x")]
    public async Task Worker_ConnectsOnlyToAPipeAWindowCouldHaveNamed(string? name)
    {
        bool ran = false;

        int code = await WorkerChannel.ServeAsync(
            new InstallCommand(InstallOperation.Install) { PipeName = name },
            (_, _, _) =>
            {
                ran = true;
                return Task.CompletedTask;
            },
            static () => false).ConfigureAwait(true);

        Assert.Equal(WorkerChannel.Failed, code);
        Assert.False(ran);
    }

    private Task RunAsync(
        InstallCommand command,
        Operation operation,
        Func<CancellationToken, Task<bool>>? tryStart = null,
        CancellationToken cancellationToken = default) =>
        WorkerChannel.RunElevatedAsync(
            command,
            line =>
            {
                _served = InstallCommand.Parse(line.Split(' '));
                _served = _served with { TargetVersion = _served.TargetVersion?.Trim('"'), PipeName = _served.PipeName?.Trim('"') };
                return new Worker(Task.Run(() => WorkerChannel.ServeAsync(_served, (p, t, c) => operation(p, t, c), static () => false)));
            },
            new Recorder(_reports),
            tryStart,
            cancellationToken);

    private sealed class Worker(Task<int> exit) : IWorkerProcess
    {
        public Task<int> WaitForExitAsync() => exit;

        public void Dispose()
        {
        }
    }

    private sealed class Recorder(List<InstallProgress> reports) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value) => reports.Add(value);
    }
}
