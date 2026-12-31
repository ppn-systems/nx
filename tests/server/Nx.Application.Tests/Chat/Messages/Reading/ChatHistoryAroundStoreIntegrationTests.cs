// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>The history page around a message, against the real statement under the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class ChatHistoryAroundStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Around_AMessageFarBack_HoldsItAndReadsBelowABoundAboveIt()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("arf1", 2, 60).ConfigureAwait(true);
        MessageId target = await this.IdOfAsync(room, 10).ConfigureAwait(true);

        (long bound, bool hasMore, IReadOnlyList<MessageRecord> page) = await _db.Timeline
            .GetRoomHistoryAroundAsync(organization, room, members[1], target, lead: 4, limit: 8).ConfigureAwait(true);

        Assert.Equal(14L, bound);
        Assert.True(hasMore);
        Assert.Equal([6L, 7L, 8L, 9L, 10L, 11L, 12L, 13L], [.. page.Select(static m => m.RoomSeq)]);
    }

    [Fact]
    public async Task Around_AMessageTheMemberCannotRead_GivesNoRowsAndNoBound()
    {
        (OrganizationId organization, List<MemberId> members, RoomId room) = await this.SeedRoomAsync("arx1", 3, 6).ConfigureAwait(true);
        (OrganizationId other, List<MemberId> otherMembers, RoomId otherRoom) = await this.SeedRoomAsync("arx2", 2, 3).ConfigureAwait(true);
        RoomId second = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(second, members[0], body: "elsewhere")).ConfigureAwait(true);
        MessageId cleared = await this.IdOfAsync(room, 2).ConfigureAwait(true);
        MessageId hidden = await this.IdOfAsync(room, 4).ConfigureAwait(true);
        MessageId expired = await this.IdOfAsync(room, 5).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET cleared_before_seq = 2 WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"INSERT INTO message_hidden (organization_id, room_id, message_id, member_id, hidden_at) SELECT organization_id, room_id, id, '{members[1].Value}', now() FROM message WHERE id = '{hidden.Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET expires_at = now() - interval '1 minute' WHERE id = '{expired.Value}'").ConfigureAwait(true);

        MessageId[] unreadable =
        [
            MessageId.NewVersion7(),
            await this.IdOfAsync(second, 1).ConfigureAwait(true),
            await this.IdOfAsync(otherRoom, 1).ConfigureAwait(true),
            cleared,
            hidden,
            expired,
        ];
        foreach (MessageId id in unreadable)
        {
            await this.AssertNothingAsync(organization, room, members[1], id).ConfigureAwait(true);
        }

        // Neither as the other organization nor as somebody who is not in the room.
        MessageId readable = await this.IdOfAsync(room, 6).ConfigureAwait(true);
        await this.AssertNothingAsync(other, room, otherMembers[0], readable).ConfigureAwait(true);
        await this.AssertNothingAsync(organization, room, MemberId.NewVersion7(), readable).ConfigureAwait(true);
        (long bound, _, IReadOnlyList<MessageRecord> page) = await _db.Timeline
            .GetRoomHistoryAroundAsync(organization, room, members[1], readable, 25, 50).ConfigureAwait(true);
        Assert.Equal(31L, bound);
        Assert.Equal([3L, 6L], [.. page.Select(static m => m.RoomSeq)]);
    }

    [Fact]
    public async Task Around_AMessageBelowTheHistoryFloor_GivesNothing_AndARecalledOneHasNoBody()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("arh1", 4).ConfigureAwait(true);
        (MemberId admin, MemberId owner, MemberId added) = (members[0], members[1], members[3]);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner, members[2]]).ConfigureAwait(true);
        MessageId old = (await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, "before")).ConfigureAwait(true)).Message!.Id;
        PostgresRoomAdministrationStore administration = new(_db.Runtime);
        Assert.Equal(OpStatus.Ok, (await administration.AddMembersAsync(organization, room, admin, [added], _db.Now).ConfigureAwait(true)).Status);
        MessageId recalled = (await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, owner, "taken back")).ConfigureAwait(true)).Message!.Id;
        await _db.ExecAdminAsync($"UPDATE message SET body = NULL, recalled_at = now() WHERE id = '{recalled.Value}'").ConfigureAwait(true);

        await this.AssertNothingAsync(organization, room, added, old).ConfigureAwait(true);
        (_, _, IReadOnlyList<MessageRecord> page) = await _db.Timeline
            .GetRoomHistoryAroundAsync(organization, room, added, recalled, 25, 50).ConfigureAwait(true);

        MessageRecord tombstone = Assert.Single(page, m => m.Id == recalled);
        _ = Assert.NotNull(tombstone.RecalledAt);
        Assert.True(string.IsNullOrEmpty(tombstone.Body));
    }

    private async Task AssertNothingAsync(OrganizationId organization, RoomId room, MemberId member, MessageId target)
    {
        (long bound, bool hasMore, IReadOnlyList<MessageRecord> page) = await _db.Timeline
            .GetRoomHistoryAroundAsync(organization, room, member, target, 25, 50).ConfigureAwait(true);
        Assert.Equal(0L, bound);
        Assert.False(hasMore);
        Assert.Empty(page);
    }

    private async Task<(OrganizationId Organization, List<MemberId> Members, RoomId Room)> SeedRoomAsync(string slug, int members, int messages)
    {
        (OrganizationId organization, List<MemberId> ids) = await _db.SeedOrganizationAsync(slug, members).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, ids[0], ids).ConfigureAwait(true);
        for (int i = 1; i <= messages; i++)
        {
            _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, ids[0], body: $"m{i}")).ConfigureAwait(true);
        }

        return (organization, ids, room);
    }

    private async Task<MessageId> IdOfAsync(RoomId room, long seq)
        => new(await _db.AdminScalarAsync<Guid>("SELECT id FROM message WHERE room_id = $1 AND seq = $2", room.Value, seq).ConfigureAwait(true));
}
