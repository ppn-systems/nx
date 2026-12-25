// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Services;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Connection;

[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class SessionRestoreShellTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task RestoreLastSession_NoEntry_StaysOnChooseServer()
    {
        RestoreGateway gateway = new(null);
        AppShellViewModel shell = this.CreateShell(gateway);
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.Equal(1, gateway.RestoreCalls);
            Assert.True(shell.IsShowingChooseServer);
            Assert.Null(shell.ActiveWorkspace);
        }
    }

    [Fact]
    public async Task RestoreLastSession_RunsGatewayOffTheCallingThread()
    {
        using ManualResetEventSlim release = new(false);
        BlockingGateway gateway = new(release);
        AppShellViewModel shell = this.CreateShell(gateway);
        await using (shell.ConfigureAwait(true))
        {
            // If the gateway's blocking vault read ran inline, this call would not return until the wait times out.
            Task restore = shell.RestoreLastSessionAsync();
            Assert.False(restore.IsCompleted);

            release.Set();
            await restore.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            Assert.True(shell.IsShowingChooseServer);
        }
    }

    [Fact]
    public async Task RestoreLastSession_WithSession_AttachesWorkspace()
    {
        IWorkspaceSession session = CreateSession("0123456789abcdef");
        AppShellViewModel shell = this.CreateShell(new RestoreGateway(session));
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.False(shell.IsShowingChooseServer);
            Assert.NotNull(shell.ActiveWorkspace);
            Assert.Same(session, shell.ActiveWorkspace.Session);
        }
    }

    [Fact]
    public async Task RestoreLastSession_GatewayWithoutRestoreCapability_DoesNothing()
    {
        AppShellViewModel shell = this.CreateShell(new PlainGateway());
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);

            Assert.True(shell.IsShowingChooseServer);
            Assert.Null(shell.ActiveWorkspace);
        }
    }

    [Fact]
    public async Task SessionEnded_ShowsChooseServerWithNeutralNotice_AndDoesNotCallSignOut()
    {
        IWorkspaceSession session = CreateSession("0123456789abcdef");
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        AppShellViewModel shell = this.CreateShell(new RestoreGateway(session));
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            Assert.NotNull(shell.ActiveWorkspace);

            // HasError is the last state RemoveScopeAsync produces, so everything asserted below is settled once it is set.
            TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
            void Handler(object? sender, PropertyChangedEventArgs e)
            {
                if (shell.ChooseServer.HasError)
                {
                    _ = ended.TrySetResult();
                }
            }

            shell.ChooseServer.PropertyChanged += Handler;
            try
            {
                if (shell.ChooseServer.HasError)
                {
                    _ = ended.TrySetResult();
                }

                connection.SessionEnded += Raise.Event<Action>();
                await ended.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            }
            finally
            {
                shell.ChooseServer.PropertyChanged -= Handler;
            }

            Assert.Null(shell.ActiveWorkspace);

            Assert.True(shell.IsShowingChooseServer);
            Assert.True(shell.ChooseServer.HasError);
            Assert.Equal(shell.L.SessionEndedTitle, shell.ChooseServer.ErrorTitle);
            Assert.Equal(shell.L.SessionEndedMessage, shell.ChooseServer.ErrorMessage);
            _ = connection.DidNotReceive().SignOutAsync(Arg.Any<CancellationToken>());
            _ = ((IPushRegistrationWorkspaceSession)session).DidNotReceive().UnregisterPushAsync(Arg.Any<CancellationToken>());
            await session.Received(1).DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ExplicitSignOut_UnregistersPush_ThenSignsOut_ThenDisposes()
    {
        IWorkspaceSession session = CreateSession("fedcba9876543210");
        AppShellViewModel shell = this.CreateShell(new RestoreGateway(session));
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

#pragma warning disable CA2012 // Recorded by NSubstitute only; never executed.
            Received.InOrder(() =>
            {
                _ = ((IPushRegistrationWorkspaceSession)session).UnregisterPushAsync(Arg.Any<CancellationToken>());
                _ = ((ISessionConnectionWorkspaceSession)session).SignOutAsync(Arg.Any<CancellationToken>());
                _ = session.DisposeAsync();
            });
#pragma warning restore CA2012
            Assert.True(shell.IsShowingChooseServer);
            Assert.False(shell.ChooseServer.HasError);
        }
    }

    private AppShellViewModel CreateShell(IServerConnectionGateway gateway)
        => ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), _time, startInWorkspace: false, connectionGateway: gateway, localization: new LocalizationService());

    private static IWorkspaceSession CreateSession(string scopeKey)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, IPushRegistrationWorkspaceSession, ISessionConnectionWorkspaceSession>();
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = scopeKey,
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);
        _ = ((ISessionConnectionWorkspaceSession)session).SignOutAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _ = ((IPushRegistrationWorkspaceSession)session).UnregisterPushAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        return session;
    }

    private class PlainGateway : IServerConnectionGateway
    {
        public Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PasswordSignInOutcome> SignInWithPasswordAsync(
            PinnedServerEndpoint server,
            string organizationSlug,
            string email,
            string password,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class BlockingGateway(ManualResetEventSlim release) : PlainGateway, ISessionRestoreGateway
    {
        public Task<IReadOnlyList<string>> ListStoredAccountsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(["stored-account"]);

        public Task<AccountRestore> TakeStoredAccountAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(new AccountRestore(AccountRestoreStatus.NoStoredSignIn));

        public TimeSpan PauseBeforeRetry(int attempt) => TimeSpan.FromSeconds(1);

        public Task<AccountRestore> RestoreAccountAsync(string scopeKey, CancellationToken ct = default)
        {
            _ = release.Wait(TimeSpan.FromSeconds(10), ct);
            return StoredAccounts.AsRestore(Task.FromResult<IWorkspaceSession?>(null));
        }

        public Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default)
            => Task.FromResult<IWorkspaceSession?>(null);
    }

    private sealed class RestoreGateway(IWorkspaceSession? session) : PlainGateway, ISessionRestoreGateway
    {
        public int RestoreCalls { get; private set; }

        public Task<IReadOnlyList<string>> ListStoredAccountsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(["stored-account"]);

        public Task<AccountRestore> TakeStoredAccountAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(new AccountRestore(AccountRestoreStatus.NoStoredSignIn));

        public TimeSpan PauseBeforeRetry(int attempt) => TimeSpan.FromSeconds(1);

        public Task<AccountRestore> RestoreAccountAsync(string scopeKey, CancellationToken ct = default)
        {
            this.RestoreCalls++;
            return StoredAccounts.AsRestore(Task.FromResult(session));
        }

        public Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default)
            => Task.FromResult<IWorkspaceSession?>(null);
    }
}
