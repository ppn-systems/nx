// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Notifications;

/// <summary>Mentions stay strictly intra-organization against a real PostgreSQL with forced row level security.</summary>
[Trait("Category", "Integration")]
public sealed class MentionOrganizationIsolationIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync(withDevices: true).ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SendMessage_MentionIdFromOtherOrganization_ReturnsInvalidAndWritesNothing()
    {
        (OrganizationId organizationA, List<MemberId> a) = await _db.SeedOrganizationAsync("mia", 3).ConfigureAwait(true);
        (_, List<MemberId> b) = await _db.SeedOrganizationAsync("mib", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, a[0], [a[0], a[1], a[2]]).ConfigureAwait(true);
        long lastSeqBefore = await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true);

        SendMessageResult result = await _db.CreateMessaging().SendMessageAsync(
            _db.Context(organizationA, a[0]),
            new SendMessageCommand
            {
                RoomId = room,
                ClientMessageId = Guid.CreateVersion7(),
                Body = "hello",
                MentionIds = [a[1], b[0]],
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, result.Status);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(lastSeqBefore, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT coalesce(sum(mention_count), 0) FROM room_member WHERE room_id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task MessageMention_ForcedRls_OrganizationBSessionSeesZeroOfOrganizationAMentions()
    {
        (OrganizationId organizationA, List<MemberId> a) = await _db.SeedOrganizationAsync("mra", 2).ConfigureAwait(true);
        (OrganizationId organizationB, _) = await _db.SeedOrganizationAsync("mrb", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, a[0], [a[0], a[1]]).ConfigureAwait(true);
        ChatStoreAppendResult appended = await _db.Timeline.AppendMessageAsync(organizationA, _db.Request(room, a[0], mentions: [a[1]])).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, appended.Status);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE room_id = $1", room.Value).ConfigureAwait(true));

        OrganizationDbSession asB = await OrganizationDbSession.OpenAsync(_db.Runtime, organizationB).ConfigureAwait(true);
        await using (asB.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM message_mention;", asB.Connection, asB.Transaction);
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(true))!);
        }

        OrganizationDbSession asA = await OrganizationDbSession.OpenAsync(_db.Runtime, organizationA).ConfigureAwait(true);
        await using (asA.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM message_mention;", asA.Connection, asA.Transaction);
            Assert.Equal(1L, (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(true))!);
        }

        // No organization GUC on the connection: the policy fails closed instead of returning rows.
        NpgsqlConnection bare = await _db.Runtime.OpenConnectionAsync().ConfigureAwait(true);
        await using (bare.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM message_mention;", bare);
            _ = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteScalarAsync).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SyncRooms_MentionAndAllMentionCounts_AreScopedToCallerAndOrganization()
    {
        (OrganizationId organizationA, List<MemberId> a) = await _db.SeedOrganizationAsync("msa", 3).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> b) = await _db.SeedOrganizationAsync("msb", 2).ConfigureAwait(true);
        RoomId roomA = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, a[0], [a[0], a[1], a[2]]).ConfigureAwait(true);
        RoomId roomB = await _db.CreateChannelAsync(organizationB, RoomKind.PrivateChannel, b[0], [b[0], b[1]]).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, (await _db.Timeline.AppendMessageAsync(organizationA, _db.Request(roomA, a[0], mentions: [a[1]])).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.Appended, (await _db.Timeline.AppendMessageAsync(organizationA, _db.Request(roomA, a[0], mentionAll: true)).ConfigureAwait(true)).Status);

        RoomSummaryRecord mentioned = Assert.Single(await _db.Timeline.SyncRoomsAsync(organizationA, a[1]).ConfigureAwait(true));
        Assert.Equal(1, mentioned.MentionCount);
        Assert.Equal(1, mentioned.AllMentionCountCapped);

        RoomSummaryRecord bystander = Assert.Single(await _db.Timeline.SyncRoomsAsync(organizationA, a[2]).ConfigureAwait(true));
        Assert.Equal(0, bystander.MentionCount);
        Assert.Equal(1, bystander.AllMentionCountCapped);

        RoomSummaryRecord sender = Assert.Single(await _db.Timeline.SyncRoomsAsync(organizationA, a[0]).ConfigureAwait(true));
        Assert.Equal(0, sender.MentionCount);
        Assert.Equal(0, sender.AllMentionCountCapped);

        // The other organization sees only its own room with zero counts, and an organization-A member id under organization B sees nothing.
        RoomSummaryRecord other = Assert.Single(await _db.Timeline.SyncRoomsAsync(organizationB, b[1]).ConfigureAwait(true));
        Assert.Equal(roomB, other.RoomId);
        Assert.Equal(0, other.MentionCount);
        Assert.Equal(0, other.AllMentionCountCapped);
        Assert.Empty(await _db.Timeline.SyncRoomsAsync(organizationB, a[1]).ConfigureAwait(true));
    }
}
