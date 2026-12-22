// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore;

/// <summary>Group flags persist, legacy cached rooms load as non-group and the raw provider id is never stored.</summary>
public sealed class GroupConversationLocalStoreTests : IAsyncLifetime
{
    private const string ScopeKey = "0123456789abcdef";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nx-grp-" + Guid.NewGuid().ToString("N"));

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(this._dir))
            {
                Directory.Delete(this._dir, recursive: true);
            }
        }
        catch (IOException)
        {
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task Room_RoundTrips_IsGroupAndMemberCount()
    {
        Guid roomId = Guid.NewGuid();
        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(this._dir, "a", "workspace.db")).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertRoomAsync(
                new ConversationRoomItem
                {
                    RoomId = roomId,
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    ExternalChannel = ChannelKind.ZaloPersonal,
                    Title = "Nhóm lớp",
                    IsGroup = true,
                    GroupMemberCount = 7,
                }).ConfigureAwait(true);

            ConversationRoomItem loaded = Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true));

            Assert.True(loaded.IsGroup);
            Assert.Equal(7, loaded.GroupMemberCount);
        }
    }

    [Fact]
    public void LegacyRoomJson_LoadsAsNonGroup()
    {
        const string Json = """{"RoomId":"01930000-0000-7000-8000-00000000f502","Section":1,"Kind":3,"Title":"Khách"}""";

        ConversationRoomItem? room = JsonSerializer.Deserialize<ConversationRoomItem>(Json);

        Assert.NotNull(room);
        Assert.False(room.IsGroup);
        Assert.Equal(0, room.GroupMemberCount);
    }

    [Fact]
    public async Task StoredMessage_HoldsNoRawProviderSenderId()
    {
        Guid roomId = Guid.NewGuid();
        ChatMessageItem item = new()
        {
            MessageId = Guid.NewGuid(),
            RoomId = roomId,
            RoomSeq = 1,
            SenderId = Nx.UI.Core.Text.GroupSenderIdentity.ToSenderId("provider-secret-id"),
            SenderName = "Anh An",
            Body = "xin chào",
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = DateTimeOffset.UtcNow,
        };

        string json = JsonSerializer.Serialize(item, LocalStoreJsonContext.Default.ChatMessageItem);

        Assert.DoesNotContain("SenderProviderUserId", json, StringComparison.Ordinal);
        Assert.DoesNotContain("provider-secret-id", json, StringComparison.Ordinal);

        SqliteLocalWorkspaceStore store = await SqliteLocalWorkspaceStore.OpenAsync(ScopeKey, Path.Combine(this._dir, "b", "workspace.db")).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await store.UpsertMessagesAsync(roomId, [new StoredMessage(item, 0, 0)]).ConfigureAwait(true);
            ChatMessageItem loaded = Assert.Single(await store.LoadMessagesAsync(roomId, 10).ConfigureAwait(true));
            Assert.Equal("Anh An", loaded.SenderName);
            Assert.Equal(item.SenderId, loaded.SenderId);
        }

        Assert.Equal(5, Nx.UI.Storage.LocalStore.LocalStoreSchema.CurrentVersion);
    }
}
