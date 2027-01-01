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
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Onboarding;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell.Scopes;

/// <summary>Who owns a session when attaches overlap or fail.</summary>
[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; each shell is disposed by the test.")]
public sealed class OverlappingAttachTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task LaterAttachFinishingFirst_WhileTheOldScopeCloses_KeepsTheLaterOne()
    {
        ConnectedSessionProbe old = new();
        ConnectedSessionProbe earlier = new();
        ConnectedSessionProbe later = new();
        TaskCompletionSource closing = HoldClose(old);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);

            Task first = shell.AttachSessionAsync(earlier.Session);
            await shell.AttachSessionAsync(later.Session).ConfigureAwait(true);
            closing.SetResult();
            await first.ConfigureAwait(true);

            Assert.Same(later.Session, shell.ActiveWorkspace?.Session);
            Assert.Equal(1, old.Disposals);
            Assert.Equal(1, earlier.Disposals);
            Assert.Equal(0, earlier.Subscriptions);
            Assert.Equal(0, later.Disposals);
            Assert.NotEqual(0, later.Subscriptions);
        }

        Assert.Equal(1, old.Disposals);
        Assert.Equal(1, earlier.Disposals);
        Assert.Equal(1, later.Disposals);
        Assert.Equal(0, later.Subscriptions);
    }

    [Fact]
    public async Task EarlierAttachFinishingFirst_WhileTheLaterOneStarts_IsNeverShown()
    {
        ConnectedSessionProbe earlier = new();
        ConnectedSessionProbe later = new();
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = HoldLoad(earlier);
        TaskCompletionSource closing = HoldClose(earlier);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task first = shell.AttachSessionAsync(earlier.Session);
            Task second = shell.AttachSessionAsync(later.Session);
            load.SetResult([]);
            await first.ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingChooseServer);

            closing.SetResult();
            await second.ConfigureAwait(true);

            Assert.Same(later.Session, shell.ActiveWorkspace?.Session);
            Assert.Equal(1, earlier.Disposals);
            Assert.Equal(0, earlier.Subscriptions);
            Assert.Equal(0, later.Disposals);
        }

        Assert.Equal(1, earlier.Disposals);
        Assert.Equal(1, later.Disposals);
    }

    [Fact]
    public async Task AttachesOfDifferentAccounts_StayIndependent()
    {
        ConnectedSessionProbe one = new();
        ConnectedSessionProbe other = new("fedcba9876543210");
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = HoldLoad(one);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Task first = shell.AttachSessionAsync(one.Session);
            await shell.AttachSessionAsync(other.Session).ConfigureAwait(true);
            load.SetResult([]);
            await first.ConfigureAwait(true);

            Assert.Equal(2, shell.Servers.Count);
            Assert.Equal(0, one.Disposals);
            Assert.Equal(0, other.Disposals);
        }

        Assert.Equal(1, one.Disposals);
        Assert.Equal(1, other.Disposals);
    }

    [Fact]
    public async Task LaterAttachShownWhileAFailedOneCloses_StaysActive()
    {
        ConnectedSessionProbe other = new("fedcba9876543210");
        ConnectedSessionProbe old = new();
        ConnectedSessionProbe broken = new(state: WorkspaceConnectionState.Connected);
        ConnectedSessionProbe later = new();
        BreakLoad(broken);
        TaskCompletionSource closing = HoldClose(broken);
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            // The account is on screen already, so the failed attach closes the active one; a second server is there to fall back to.
            await shell.AttachSessionAsync(other.Session).ConfigureAwait(true);
            await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);
            Task first = shell.AttachSessionAsync(broken.Session);
            await shell.AttachSessionAsync(later.Session).ConfigureAwait(true);
            closing.SetResult();
            _ = await Assert.ThrowsAsync<InvalidOperationException>(() => first).ConfigureAwait(true);

            Assert.Same(later.Session, shell.ActiveWorkspace?.Session);
            Assert.False(shell.IsShowingChooseServer);
            Assert.Equal(1, broken.Disposals);
        }
    }

    [Fact]
    public async Task ShellDisposedDuringOverlappingAttaches_DisposesEverySessionOnce()
    {
        ConnectedSessionProbe old = new();
        ConnectedSessionProbe earlier = new();
        ConnectedSessionProbe later = new();
        TaskCompletionSource closing = HoldClose(old);
        AppShellViewModel shell = this.CreateShell();
        await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);
        Task first = shell.AttachSessionAsync(earlier.Session);
        await shell.AttachSessionAsync(later.Session).ConfigureAwait(true);
        closing.SetResult();
        await first.ConfigureAwait(true);

        await shell.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(1, old.Disposals);
        Assert.Equal(1, earlier.Disposals);
        Assert.Equal(1, later.Disposals);
        Assert.Equal(0, old.Subscriptions + earlier.Subscriptions + later.Subscriptions);
    }

    [Fact]
    public async Task ShellDisposedWhileTheReplacedScopeCloses_DisposesOldAndNewOnce()
    {
        ConnectedSessionProbe old = new();
        ConnectedSessionProbe replacement = new();
        TaskCompletionSource closing = HoldClose(old);
        AppShellViewModel shell = this.CreateShell();
        await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);

        Task attach = shell.AttachSessionAsync(replacement.Session);
        await shell.DisposeAsync().ConfigureAwait(true);
        closing.SetResult();
        await attach.ConfigureAwait(true);

        Assert.Equal(1, old.Disposals);
        Assert.Equal(1, replacement.Disposals);
        Assert.Equal(0, old.Subscriptions + replacement.Subscriptions);
    }

    [Fact]
    public async Task RestoreWhoseLoadThrows_DisposesTheSessionOnce()
    {
        ConnectedSessionProbe broken = new(state: WorkspaceConnectionState.Connected);
        BreakLoad(broken);
        AppShellViewModel shell = this.CreateShell(RestoreGateway(broken));
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Equal(1, broken.Disposals);
            Assert.Equal(0, broken.Subscriptions);
        }

        Assert.Equal(1, broken.Disposals);
    }

    [Fact]
    public async Task LoadThatThrowsAfterThePrivacyGate_DisposesTheSessionOnce()
    {
        ConnectedSessionProbe broken = new(state: WorkspaceConnectionState.Connected);
        BreakLoad(broken);
        PrivacyNoticeGateViewModelTests.FakeClient client = new()
        {
            Status = new PrivacyNoticeStatus(PrivacyNoticeContent.CurrentVersion, PrivacyNoticeContent.CurrentVersion),
        };
        AppShellViewModel shell = this.CreateShell(
            RestoreGateway(broken),
            new PrivacyNoticeGateViewModelTests.MemoryAckStore(),
            new PrivacyNoticeGateViewModelTests.Source(client));
        await using (shell.ConfigureAwait(true))
        {
            // Not acknowledged locally: the session is held, the server confirms, and the gate attaches it.
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.Equal(1, broken.Disposals);
            Assert.Equal(0, broken.Subscriptions);
        }

        Assert.Equal(1, broken.Disposals);
    }

    private static TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> HoldLoad(ConnectedSessionProbe probe)
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> load = new();
        _ = probe.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(load.Task);
        return load;
    }

    private static TaskCompletionSource HoldClose(ConnectedSessionProbe probe)
    {
        TaskCompletionSource closing = new();
        probe.DisposalGate = closing.Task;
        return closing;
    }

    private static void BreakLoad(ConnectedSessionProbe probe)
        => _ = probe.Session.LoadRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<ConversationRoomItem>>(new InvalidOperationException("load")));

    private static IServerConnectionGateway RestoreGateway(ConnectedSessionProbe probe)
    {
        IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
        ((ISessionRestoreGateway)gateway).HasOneStoredAccount(() => Task.FromResult<IWorkspaceSession?>(probe.Session));
        return gateway;
    }

    private AppShellViewModel CreateShell(
        IServerConnectionGateway? gateway = null,
        IPrivacyAckStore? ackStore = null,
        IPrivacyNoticeClientSource? clients = null)
        => new(
            new FakeSynchronousUIDispatcher(),
            gateway ?? new FakeServerConnectionGateway(),
            new LocalizationService(),
            new FakeUserPreferencesStore(),
            new FakeStorageUsageService(_time),
            new FakeStartupRegistrationService(),
            new FakeNotificationSoundPlayer(),
            new FakeScreenCaptureService(),
            new FakeClipboardService(),
            new FakeFilePickerService(),
            _time,
            privacyAckStore: ackStore,
            privacyNoticeClients: clients);
}
