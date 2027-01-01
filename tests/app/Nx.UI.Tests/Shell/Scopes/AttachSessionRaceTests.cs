// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell.Scopes;

/// <summary>What can happen to a scope while its first load is still running.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; each shell is disposed by the test.")]
public sealed class AttachSessionRaceTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task SessionEndedDuringTheLoad_ActivatesNothing_AndShowsTheNotice()
    {
        ConnectedSessionProbe probe = new();
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = HoldLoad(probe);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task attach = shell.AttachSessionAsync(probe.Session);
            probe.EndSession();
            load.SetResult([]);
            await attach.ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
            Assert.Equal(1, probe.Disposals);
            Assert.Equal(0, probe.Subscriptions);
        }
    }

    [Fact]
    public async Task SessionEndedWhileTheSameAccountSignsInAgain_LeavesNoDisposedWorkspaceActive()
    {
        ConnectedSessionProbe old = new();
        ConnectedSessionProbe replacement = new();
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = HoldLoad(replacement);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);

            Task attach = shell.AttachSessionAsync(replacement.Session);
            replacement.EndSession();
            load.SetResult([]);
            await attach.ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
        }
    }

    [Fact]
    public async Task SessionEndedWhileAddingAServer_KeepsTheOtherOne_AndShowsTheNotice()
    {
        ConnectedSessionProbe first = new();
        ConnectedSessionProbe added = new("fedcba9876543210");
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = HoldLoad(added);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(first.Session).ConfigureAwait(true);
            shell.IsShowingChooseServer = true;

            Task attach = shell.AttachSessionAsync(added.Session);
            added.EndSession();
            load.SetResult([]);
            await attach.ConfigureAwait(true);

            Assert.Same(first.Session, shell.ActiveWorkspace?.Session);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
        }
    }

    [Fact]
    public async Task SecondAttachFinishingFirst_StaysActive()
    {
        ConnectedSessionProbe first = new();
        ConnectedSessionProbe second = new();
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = HoldLoad(first);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task slow = shell.AttachSessionAsync(first.Session);
            await shell.AttachSessionAsync(second.Session).ConfigureAwait(true);
            load.SetResult([]);
            await slow.ConfigureAwait(true);

            Assert.Same(second.Session, shell.ActiveWorkspace?.Session);
            Assert.False(shell.IsShowingChooseServer);
            Assert.Equal(1, first.Disposals);
            Assert.Equal(0, second.Disposals);
        }
    }

    [Fact]
    public async Task ReplacedLoadThatIsCanceled_LeavesTheReplacementAlone()
    {
        ConnectedSessionProbe first = new();
        ConnectedSessionProbe second = new();
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = HoldLoad(first);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task slow = shell.AttachSessionAsync(first.Session);
            await shell.AttachSessionAsync(second.Session).ConfigureAwait(true);
            load.SetException(new TaskCanceledException());
            await slow.ConfigureAwait(true);

            Assert.Same(second.Session, shell.ActiveWorkspace?.Session);
            Assert.False(shell.IsShowingChooseServer);
            Assert.Equal(0, second.Disposals);
        }
    }

    [Fact]
    public async Task ShownServerEndingBehindTheChooseServerScreen_ShowsNoNotice()
    {
        ConnectedSessionProbe background = new("fedcba9876543210");
        ConnectedSessionProbe active = new();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(background.Session).ConfigureAwait(true);
            await shell.AttachSessionAsync(active.Session).ConfigureAwait(true);
            shell.IsShowingChooseServer = true;

            background.EndSession();

            Assert.Equal(1, background.Disposals);
            Assert.False(shell.ChooseServer.HasError);
        }
    }

    [Fact]
    public async Task ShellDisposedDuringTheLoad_ActivatesNothing()
    {
        ConnectedSessionProbe probe = new();
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = HoldLoad(probe);
        AppShellViewModel shell = this.CreateShell();

        Task attach = shell.AttachSessionAsync(probe.Session);
        await shell.DisposeAsync().ConfigureAwait(true);
        load.SetResult([]);
        await attach.ConfigureAwait(true);

        Assert.Null(shell.ActiveWorkspace);
        Assert.True(shell.IsShowingChooseServer);
        Assert.Equal(1, probe.Disposals);
        Assert.Equal(0, probe.Subscriptions);
    }

    [Fact]
    public async Task ShellDisposedWhileTheReplacedScopeCloses_DisposesTheNewSessionWithoutAttachingIt()
    {
        ConnectedSessionProbe old = new();
        ConnectedSessionProbe replacement = new();
        TaskCompletionSource closing = new();
#pragma warning disable CA2012 // NSubstitute records the call; the returned task is awaited once by the scope.
        _ = old.Session.DisposeAsync().Returns(_ => new ValueTask(closing.Task));
#pragma warning restore CA2012
        AppShellViewModel shell = this.CreateShell();
        await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);

        Task attach = shell.AttachSessionAsync(replacement.Session);
        await shell.DisposeAsync().ConfigureAwait(true);
        closing.SetResult();
        await attach.ConfigureAwait(true);

        Assert.Equal(1, replacement.Disposals);
        Assert.Equal(0, replacement.Subscriptions);
    }

    [Fact]
    public async Task LoadThatThrows_LeavesNoScopeBehind()
    {
        ConnectedSessionProbe old = new();
        ConnectedSessionProbe broken = new(state: WorkspaceConnectionState.Connected);
        _ = broken.Session.LoadRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<ConversationRoomItem>>(new InvalidOperationException("load")));
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);

            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => shell.AttachSessionAsync(broken.Session)).ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingChooseServer);
            Assert.False(shell.ChooseServer.HasError);
            Assert.Equal(1, broken.Disposals);
            Assert.Equal(0, broken.Subscriptions);
            _ = ((ISessionConnectionWorkspaceSession)broken.Session).DidNotReceive().SignOutAsync(Arg.Any<CancellationToken>());
        }
    }

    private static TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> HoldLoad(ConnectedSessionProbe probe)
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = new();
        _ = probe.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(load.Task);
        return load;
    }

    private AppShellViewModel CreateShell()
        => FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false, localization: new LocalizationService());
}
