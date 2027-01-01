// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using Nx.Contracts.Common;
using Nx.Contracts.Chat.Rooms;
using System.Collections.Generic;
using Nx.Shell.Services.Connection;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Sessions;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.SignIn;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using System.Runtime.CompilerServices;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>The store of a session that opens: what waits for it, and what ends it.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class ClosedSessionWiringTests : IDisposable
{
    private readonly ClosedDataHarness _app = new();

    public void Dispose() => _app.Dispose();

    [Fact]
    public async Task StoredMemberNames_AreAskedForOnceTheStoreIsOpen()
    {
        CustomerStoreGate gate = new(local: null, "0123456789abcdef", _app.Time, isClosedAtStart: true);
        Task<IReadOnlyList<MemberNameEntry>> names = gate.LoadMemberNamesAsync();
        DiskLocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef", _app.Time);
        MemberNameEntry stored = new(Guid.CreateVersion7(), "Lan", false);
        await store.SaveMemberNamesAsync([stored]).ConfigureAwait(true);

        Assert.False(names.IsCompleted);
        gate.Open(store);

        Assert.Equal(stored, Assert.Single(await names.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true)));
    }

    [Fact]
    public async Task AGateNothingWasAskedOf_HoldsNoStore_UntilOneIsPutIn()
    {
        CustomerStoreGate gate = new(local: null, "0123456789abcdef", _app.Time, isClosedAtStart: true);
        await using ConfiguredAsyncDisposable scope = gate.ConfigureAwait(true);

        Assert.Equal("0123456789abcdef", gate.ScopeKey);
        Assert.Null(Inner(gate));
        gate.Open(MemoryStore.Open("0123456789abcdef", _app.Time));
        Assert.NotNull(Inner(gate));
    }

    [Fact]
    public async Task AWriteBeforeTheStoreIsOpen_IsHeldInMemory_AndNotCarriedIntoIt()
    {
        CustomerStoreGate gate = new(local: null, "0123456789abcdef", _app.Time, isClosedAtStart: true);
        await using ConfiguredAsyncDisposable scope = gate.ConfigureAwait(true);
        Guid room = Guid.CreateVersion7();

        await gate.SaveDraftAsync(room, new RoomDraftState("nhap", null, ComposerMode.PublicReply)).ConfigureAwait(true);

        Assert.NotNull(Inner(gate));
        Assert.Equal("nhap", (await gate.LoadDraftsAsync().ConfigureAwait(true))[room].Text);
        gate.Open(MemoryStore.Open("0123456789abcdef", _app.Time));
        Assert.Empty(await gate.LoadDraftsAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task AGateThatWasClosedBeforeAnythingWasAsked_OpensNoStore()
    {
        CustomerStoreGate gate = new(local: null, "0123456789abcdef", _app.Time, isClosedAtStart: true);
        await gate.DisposeAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<ObjectDisposedException>(() => gate.LoadDraftsAsync()).ConfigureAwait(true);

        Assert.Null(Inner(gate));
    }

    // The store behind the gate, if there is one yet.
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_inner")]
    private static extern ref ILocalWorkspaceStore? Inner(CustomerStoreGate gate);

    [Fact]
    public async Task ADisposeWhileTheStoreOpens_WaitsForIt_AndReleasesItsKey()
    {
        TaskCompletionSource<OpenedLocalData> opening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SocketWorkspaceSession session = await this.SessionAsync((_, _) =>
        {
            _ = asked.TrySetResult();
            return opening.Task;
        }).ConfigureAwait(true);
        Task<bool> open = session.OpenLocalDataAsync();
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Task dispose = session.DisposeAsync().AsTask();
        await Task.Delay(100).ConfigureAwait(true);
        Assert.False(dispose.IsCompleted);

        IDisposable lease = Substitute.For<IDisposable>();
        opening.SetResult(new OpenedLocalData(MemoryStore.Open("0123456789abcdef"), lease));
        _ = await open.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        await dispose.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        lease.Received(1).Dispose();
    }

    // Nothing is held while the data is closed, so the push finds nothing: the next sync of the room removes the rows.
    [Fact]
    public async Task AClearForEverybodyThatArrivesWhileClosed_IsAppliedAfterTheOpen()
    {
        Guid room = ClosedDataHarness.Room;
        DiskLocalWorkspaceStore stored = MemoryStore.Open("0123456789abcdef");
        await stored.UpsertMessagesAsync(room, [Stored(room, 1), Stored(room, 2), Stored(room, 3)]).ConfigureAwait(true);
        Action<ChatRoomListPush>? push = null;
        _ = _app.Socket.Rooms.SubscribeRoomListChanged(Arg.Do<Action<ChatRoomListPush>>(callback => push = callback)).Returns(Substitute.For<IDisposable>());
        _ = _app.Socket.Messages.SyncRoomAsync(default, default, default, default, default)
            .ReturnsForAnyArgs(new SyncRoomOutcome(OpStatus.Ok, false, []) { ClearedUpToSeq = 2 });
        SocketWorkspaceSession session = await this.SessionAsync((_, _) => Task.FromResult(new OpenedLocalData(stored, null))).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            push!(new ChatRoomListPush(room, RoomListChangeKind.HistoryHidden, 0, 0));
            Assert.Equal(3, (await stored.LoadMessagesAsync(room, 10).ConfigureAwait(true)).Count);

            Assert.True(await session.OpenLocalDataAsync().WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
            _ = await session.LoadMessagesAsync(room).ConfigureAwait(true);

            Assert.Equal(3, Assert.Single(await stored.LoadMessagesAsync(room, 10).ConfigureAwait(true)).RoomSeq);
        }
    }

    private static StoredMessage Stored(Guid room, long seq)
    {
        Guid id = Guid.CreateVersion7();
        return new StoredMessage(
            new ChatMessageItem
            {
                MessageId = id,
                ClientMessageId = id,
                RoomId = room,
                RoomSeq = seq,
                SenderId = Guid.CreateVersion7(),
                SenderName = "Lan",
                CreatedAtUtc = DateTimeOffset.UnixEpoch,
                Body = "tin",
            },
            seq);
    }

    // A session of a stored sign-in that has not opened its data.
    private async Task<SocketWorkspaceSession> SessionAsync(Func<byte[], CancellationToken, Task<OpenedLocalData>> openLocalData)
    {
        SessionServer server = new(ClosedDataHarness.ServerKey, "chat.example.test:443", "wss://chat.example.test/ws/");
        Guid organization = ClosedDataHarness.Organization("acme");
        SessionVaultEntry entry = new(
            new SessionVaultKey(ClosedDataHarness.ServerKey, "acme", Guid.CreateVersion7()),
            server.HostKey,
            server.WebSocketUrl,
            organization,
            "Tôi",
            "me@example.test",
            "token-acme",
            1);
        InMemorySessionTokenVault vault = new();
        await vault.WriteAsync(entry).ConfigureAwait(true);
        SessionLifecycle lifecycle = new(new SocketSessionTransport(_app.Socket), vault, server, TimeProvider.System);
        SocketWorkspaceSession session = new(
            new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint { HostKey = server.HostKey, WebSocketUrl = server.WebSocketUrl, ServerPublicKeyHex = ClosedDataHarness.ServerKey },
                OrganizationId = organization,
                OrganizationName = "acme",
                OrganizationSlug = "acme",
                MemberId = entry.Key.MemberId,
                DisplayName = "Tôi",
                EffectivePermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            },
            _app.Socket,
            lifecycle: lifecycle,
            openLocalData: openLocalData);
        lifecycle.Resume(entry);
        return session;
    }
}
