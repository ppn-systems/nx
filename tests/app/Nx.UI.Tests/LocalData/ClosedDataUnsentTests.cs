// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>What a store that could not write never held still survives a close, from the memory of the workspace.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ClosedDataUnsentTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000c1");

    [SingleThreadFact]
    public async Task WhatTheStoreCouldNotWrite_IsWrittenToTheNextOne()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 25, 8, 0, 0, TimeSpan.Zero));
        Guid clientMessageId = Guid.CreateVersion7();
        KeptMessage kept = new(
            new OutgoingMessage(s_room, clientMessageId, "chưa gửi"),
            new ChatMessageItem
            {
                MessageId = clientMessageId,
                ClientMessageId = clientMessageId,
                RoomId = s_room,
                RoomSeq = 0,
                SenderId = Guid.CreateVersion7(),
                SenderName = "Tôi",
                CreatedAtUtc = DateTimeOffset.UnixEpoch,
                Body = "chưa gửi",
                DeliveryState = MessageDeliveryState.NotConfirmed,
                IsKept = true,
            },
            1);
        bool isOnline = true;
        IWorkspaceSession full = Session(() => isOnline);
        _ = full.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(
            new Dictionary<Guid, RoomDraftState> { [s_room] = new("gõ dở", null, ComposerMode.PublicReply) }));
        _ = full.LoadKeptMessagesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<KeptMessage>>([kept]));
        _ = full.SaveDraftAsync(Arg.Any<Guid>(), Arg.Any<RoomDraftState>(), Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("full"));
        _ = full.SaveKeptMessageAsync(Arg.Any<KeptMessage>(), Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("full"));
        IWorkspaceSession next = Session(() => isOnline);
        Queue<IWorkspaceSession> restored = new([full, next]);
        AppShellViewModel shell = FakeWorkspaceShell.Create(
            new SingleThreadUIDispatcher(),
            time,
            startInWorkspace: false,
            connectionGateway: new Gateway(restored));
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await UntilAsync(() => shell.ActiveWorkspace?.Session == full).ConfigureAwait(true);

            isOnline = false;
            time.Advance(AppShellViewModel.OfflineCloseAfter + TimeSpan.FromSeconds(1));
            await UntilAsync(() => shell.ActiveWorkspace?.Session == next).ConfigureAwait(true);

            _ = next.Received().SaveDraftAsync(s_room, Arg.Is<RoomDraftState>(d => d.Text == "gõ dở"), Arg.Any<CancellationToken>());
            _ = next.Received(1).SaveKeptMessageAsync(Arg.Is<KeptMessage>(k => k.Message.ClientMessageId == clientMessageId), Arg.Any<CancellationToken>());
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        System.Diagnostics.Stopwatch waited = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(30), "The app did not get there.");
            await Task.Delay(10).ConfigureAwait(true);
        }
    }

    // Closed until asked to open, as a session of the real gateway is.
    private static IWorkspaceSession Session(Func<bool> isOnline)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ILocalDataWorkspaceSession>();
        ILocalDataWorkspaceSession data = (ILocalDataWorkspaceSession)session;
        bool isOpen = false;
        _ = data.IsLocalDataOpen.Returns(_ => isOpen);
        _ = data.HasAuthenticatedConnection.Returns(_ => isOnline());
        _ = data.OpenLocalDataAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            isOpen = true;
            return Task.FromResult(true);
        });
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = ClosedDataHarness.ServerKey,
            },
            OrganizationId = ClosedDataHarness.Organization("acme"),
            OrganizationName = "acme",
            MemberId = Guid.CreateVersion7(),
            DisplayName = "Tôi",
        });
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadKeptMessagesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<KeptMessage>>([]));
        return session;
    }

    private sealed class Gateway(Queue<IWorkspaceSession> restored) : IServerConnectionGateway, ISessionRestoreGateway
    {
        public Task<IReadOnlyList<string>> ListStoredAccountsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<string>>(["0123456789abcdef"]);

        public Task<AccountRestore> TakeStoredAccountAsync(string scopeKey, CancellationToken ct = default)
            => Task.FromResult(new AccountRestore(AccountRestoreStatus.NoStoredSignIn));

        public TimeSpan PauseBeforeRetry(int attempt) => TimeSpan.FromSeconds(1);

        public Task<AccountRestore> RestoreAccountAsync(string scopeKey, CancellationToken ct = default)
            => StoredAccounts.AsRestore(Task.FromResult<IWorkspaceSession?>(restored.Count > 0 ? restored.Dequeue() : null));

        public Task<IWorkspaceSession?> RestoreSessionAsync(Guid organizationId, CancellationToken ct = default)
            => Task.FromResult<IWorkspaceSession?>(null);

        public Task<ServerConnectionOutcome> ProbeServerAsync(string rawServerInput, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PinnedServerEndpoint> TrustAndPinHostAsync(PinnedServerEndpoint pendingServer, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<PasswordSignInOutcome> SignInWithPasswordAsync(PinnedServerEndpoint server, string organizationSlug, string email, string password, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
