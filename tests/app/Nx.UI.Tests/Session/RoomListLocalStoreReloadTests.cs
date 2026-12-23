// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>A stored room that changed while the list was asked for is not overwritten by that list.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "Every store is disposed through await using.")]
public sealed class RoomListLocalStoreReloadTests
{
    private static readonly Guid s_kept = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_removed = Guid.Parse("01930000-0000-7000-8000-00000000d002");
    private static readonly Guid s_changed = Guid.Parse("01930000-0000-7000-8000-00000000d003");
    private static readonly Guid s_added = Guid.Parse("01930000-0000-7000-8000-00000000d004");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AListAskedForEarlier_DoesNotUndoWhatWasWrittenMeanwhile(bool sqlite)
    {
        DirectoryInfo folder = Directory.CreateTempSubdirectory("nx-rooms-");
        try
        {
            ILocalWorkspaceStore store = sqlite
                ? await SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", Path.Combine(folder.FullName, "store.db")).ConfigureAwait(true)
                : new InMemoryLocalWorkspaceStore("0123456789abcdef");
            await using ConfiguredAsyncDisposable scope = store.ConfigureAwait(true);
            await store.ReplaceRoomsAsync([Room(s_kept, "a"), Room(s_removed, "b"), Room(s_changed, "c")]).ConfigureAwait(true);

            using IRoomListReplacement replacement = store.BeginRoomListReplacement();
            List<ConversationRoomItem> loaded = [Room(s_kept, "a2"), Room(s_removed, "b"), Room(s_changed, "c")];
            await store.RemoveRoomAsync(s_removed).ConfigureAwait(true);
            await store.UpsertRoomAsync(Room(s_changed, "mới")).ConfigureAwait(true);
            await store.UpsertRoomAsync(Room(s_added, "thêm")).ConfigureAwait(true);
            await replacement.ReplaceAsync(loaded).ConfigureAwait(true);

            Dictionary<Guid, string> titles = (await store.LoadRoomsAsync().ConfigureAwait(true)).ToDictionary(r => r.RoomId, r => r.Title);
            Assert.Equal(
                new Dictionary<Guid, string> { [s_kept] = "a2", [s_changed] = "mới", [s_added] = "thêm" },
                titles);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ARoomRemovedWhileTheServerListsIt_StaysOutOfTheStore()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        TaskCompletionSource<SyncRoomsOutcome> reply = new();
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(reply.Task);
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Forbidden, []));
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        await store.ReplaceRoomsAsync([Room(s_kept, "a"), Room(s_removed, "b")]).ConfigureAwait(true);
        SocketWorkspaceSession session = new(
            new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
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
            },
            socket,
            localStore: store);
        await using (session.ConfigureAwait(true))
        {
            Task<IReadOnlyList<ConversationRoomItem>> load = session.LoadRoomsAsync();

            await store.RemoveRoomAsync(s_removed).ConfigureAwait(true);
            reply.SetResult(new SyncRoomsOutcome(OpStatus.Ok, [Summary(s_kept), Summary(s_removed)]));
            _ = await load.ConfigureAwait(true);

            Assert.Equal(s_kept, Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).RoomId);
        }
    }

    private static ChatRoomSummarySnapshot Summary(Guid id)
        => new(id, RoomKind.PublicChannel, "kênh", string.Empty, Guid.Empty, 0, 1, RoomMemberRole.Member, 0, 0, 0, 0);

    private static ConversationRoomItem Room(Guid id, string title)
        => new()
        {
            RoomId = id,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = title,
        };
}
