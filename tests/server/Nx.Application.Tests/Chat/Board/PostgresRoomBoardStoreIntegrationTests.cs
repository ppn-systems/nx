// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Board;
using Xunit;

namespace Nx.Application.Tests.Chat.Board;

/// <summary>The limit of a room's board on PostgreSQL under the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresRoomBoardStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresRoomBoardStore _store = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresRoomBoardStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task FullBoard_RefusesNewItemsOnly_AndCountsOneRoom()
    {
        (OrganizationId organization, MemberId owner, RoomId room) = await this.SeedRoomAsync("brda").ConfigureAwait(true);
        RoomId neighbor = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, owner, [owner]).ConfigureAwait(true);
        List<RoomBoardItemRecord> stored = [];
        for (int i = 0; i < ChatDomainPolicy.MaxBoardItemsPerRoom; i++)
        {
            RoomBoardItemRecord item = this.Item(organization, room, owner, i % 2 == 0 ? RoomBoardItemKind.Note : RoomBoardItemKind.Reminder);
            (RoomBoardItemRecord? saved, bool full) = await _store.CreateRoomBoardItemAsync(organization, item).ConfigureAwait(true);
            Assert.Equal((item.Id, false), (saved!.Id, full));
            stored.Add(item);
        }

        RoomBoardItemRecord extra = this.Item(organization, room, owner);
        Assert.Equal((null, true), await _store.CreateRoomBoardItemAsync(organization, extra).ConfigureAwait(true));
        Assert.Equal(ChatDomainPolicy.MaxBoardItemsPerRoom, (await _store.ListRoomBoardItemsAsync(organization, room).ConfigureAwait(true)).Count);

        // An item of this board sent for another room is "not there", and nothing is stored.
        Assert.Null(await _store.UpdateRoomBoardItemAsync(organization, stored[0] with { RoomId = neighbor }, keepDueAt: false).ConfigureAwait(true));
        (RoomBoardItemRecord? elsewhere, _) = await _store.CreateRoomBoardItemAsync(organization, this.Item(organization, neighbor, owner)).ConfigureAwait(true);
        Assert.NotNull(elsewhere);
        Assert.Null(await _store.UpdateRoomBoardItemAsync(organization, elsewhere! with { RoomId = room }, keepDueAt: false).ConfigureAwait(true));

        RoomBoardItemRecord? changed = await _store
            .UpdateRoomBoardItemAsync(organization, stored[0] with { Title = "changed", DueAt = _db.Now }, keepDueAt: false).ConfigureAwait(true);
        Assert.Equal("changed", changed!.Title);

        Assert.True(await _store.DeleteRoomBoardItemAsync(organization, room, stored[1].Id).ConfigureAwait(true));
        (RoomBoardItemRecord? afterDelete, bool afterDeleteFull) = await _store.CreateRoomBoardItemAsync(organization, extra).ConfigureAwait(true);
        Assert.Equal((extra.Id, false), (afterDelete!.Id, afterDeleteFull));
    }

    [Fact]
    public async Task RoomAboveTheLimit_KeepsEveryItem_AndTakesChanges()
    {
        (OrganizationId organization, MemberId owner, RoomId room) = await this.SeedRoomAsync("brdo").ConfigureAwait(true);
        const int Held = ChatDomainPolicy.MaxBoardItemsPerRoom + 5;
        await _db.ExecAdminAsync(
            "INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title) "
            + $"SELECT '{organization.Value}', gen_random_uuid(), '{room.Value}', '{owner.Value}', 1, 'old ' || n FROM generate_series(1, {Held}) n").ConfigureAwait(true);

        IReadOnlyList<RoomBoardItemRecord> items = await _store.ListRoomBoardItemsAsync(organization, room).ConfigureAwait(true);
        RoomBoardItemRecord? changed = await _store.UpdateRoomBoardItemAsync(organization, items[0] with { Title = "changed" }, keepDueAt: false).ConfigureAwait(true);

        Assert.Equal(Held, items.Count);
        Assert.Equal("changed", changed!.Title);
        Assert.Equal((null, true), await _store.CreateRoomBoardItemAsync(organization, this.Item(organization, room, owner)).ConfigureAwait(true));
    }

    [Fact]
    public async Task AnotherOrganizationsItems_AreNotCounted()
    {
        (OrganizationId organizationA, MemberId ownerA, RoomId roomA) = await this.SeedRoomAsync("brdx").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId ownerB, _) = await this.SeedRoomAsync("brdy").ConfigureAwait(true);
        // The same room id in the other organization, filled to the limit there.
        await _db.ExecAdminAsync(
            "INSERT INTO room SELECT (jsonb_populate_record(r, "
            + $"jsonb_build_object('organization_id', '{organizationB.Value}', 'created_by', '{ownerB.Value}'))).* "
            + $"FROM room r WHERE r.organization_id = '{organizationA.Value}' AND r.id = '{roomA.Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync(
            "INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title) "
            + $"SELECT '{organizationB.Value}', gen_random_uuid(), '{roomA.Value}', '{ownerB.Value}', 1, 'b ' || n FROM generate_series(1, {ChatDomainPolicy.MaxBoardItemsPerRoom}) n").ConfigureAwait(true);

        // One short of the limit in this organization: the other's items, under the same room id, take no place.
        await _db.ExecAdminAsync(
            "INSERT INTO room_board_item (organization_id, id, room_id, author_id, kind, title) "
            + $"SELECT '{organizationA.Value}', gen_random_uuid(), '{roomA.Value}', '{ownerA.Value}', 1, 'a ' || n FROM generate_series(1, {ChatDomainPolicy.MaxBoardItemsPerRoom - 1}) n").ConfigureAwait(true);

        RoomBoardItemRecord last = this.Item(organizationA, roomA, ownerA);
        (RoomBoardItemRecord? saved, bool full) = await _store.CreateRoomBoardItemAsync(organizationA, last).ConfigureAwait(true);

        Assert.Equal((last.Id, false), (saved!.Id, full));
        Assert.Equal((null, true), await _store.CreateRoomBoardItemAsync(organizationA, this.Item(organizationA, roomA, ownerA)).ConfigureAwait(true));
        Assert.Equal(ChatDomainPolicy.MaxBoardItemsPerRoom, (await _store.ListRoomBoardItemsAsync(organizationA, roomA).ConfigureAwait(true)).Count);
    }

    private async Task<(OrganizationId Organization, MemberId Owner, RoomId Room)> SeedRoomAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0]]).ConfigureAwait(true);
        return (organization, members[0], room);
    }

    private RoomBoardItemRecord Item(OrganizationId organization, RoomId room, MemberId author, RoomBoardItemKind kind = RoomBoardItemKind.Note)
        => new()
        {
            OrganizationId = organization,
            Id = BoardItemId.NewVersion7(),
            RoomId = room,
            AuthorId = author,
            AuthorName = "A",
            Kind = kind,
            Title = "t",
            Content = string.Empty,
            CreatedAt = _db.Now,
            UpdatedAt = _db.Now,
        };
}
