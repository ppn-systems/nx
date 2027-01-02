// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Board;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Server.TestDoubles.Seeding;
using Xunit;

namespace Nx.Application.Tests.Push;

/// <summary>
/// A chat message and a reminder write a push row only for a member with an active push device of the same organization.
/// The stores run as a superuser, which bypasses row-level security, so only the predicates of the statement keep the
/// organizations apart.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PushRowDeviceIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task MessageWithMentions_QueuesOnlyForTheMemberWithAnActiveDevice_AndStoresEveryMention()
    {
        Seeded seeded = await this.SeedAsync("msg").ConfigureAwait(true);
        PostgresRoomTimelineStore timeline = new(_db.Admin);
        MemberId[] mentioned = [seeded.Active, seeded.Without, seeded.Invalidated, seeded.Elsewhere];

        ChatStoreAppendResult result = await timeline.AppendMessageAsync(
            seeded.Organization,
            _db.Request(seeded.Room, seeded.Sender, mentions: mentioned)).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        Assert.Equal([seeded.Active.Value], await this.QueuedAsync(seeded.Room).ConfigureAwait(true));
        List<object?[]> mentions = await _db.AdminRowsAsync(
            "SELECT member_id FROM message_mention WHERE room_id = $1 ORDER BY member_id", seeded.Room.Value).ConfigureAwait(true);
        Assert.Equal(mentioned.Select(static m => m.Value).Order(), mentions.Select(static r => (Guid)r[0]!));
        foreach (MemberId member in mentioned)
        {
            Assert.Equal(1, await _db.AdminScalarAsync<int>(
                "SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", seeded.Room.Value, member.Value).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Reminder_QueuesOnlyForTheMemberWithAnActiveDevice()
    {
        Seeded seeded = await this.SeedAsync("rem").ConfigureAwait(true);
        PostgresRoomBoardStore board = new(_db.Admin);
        (RoomBoardItemRecord? item, _) = await board.CreateRoomBoardItemAsync(seeded.Organization, new RoomBoardItemRecord
        {
            OrganizationId = seeded.Organization,
            Id = BoardItemId.NewVersion7(),
            RoomId = seeded.Room,
            AuthorId = seeded.Sender,
            Kind = RoomBoardItemKind.Reminder,
            Title = "title",
            Content = "content",
            DueAt = _db.Now,
            CreatedAt = _db.Now,
            UpdatedAt = _db.Now,
        }).ConfigureAwait(true);

        MessageRecord? line = await board.FireReminderAsync(seeded.Organization, new DueReminder(item!.Id, seeded.Room, _db.Now), _db.Now).ConfigureAwait(true);

        Assert.NotNull(line);
        Assert.Equal([seeded.Active.Value], await this.QueuedAsync(seeded.Room).ConfigureAwait(true));
    }

    // The statement runs under the room lock, so it must not grow with the devices of the whole organization.
    [Fact]
    public async Task FanOut_ProbesTheDevicesOfEachRecipient_NotThoseOfTheOrganization()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("plan", 1).ConfigureAwait(true);
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, status)
                SELECT '{organization.Value}', gen_random_uuid(), 'm', 1, 2 FROM generate_series(1, 3000);
            INSERT INTO push_device (organization_id, id, member_id, provider, platform, token)
                SELECT organization_id, gen_random_uuid(), id, 1, 1, 'tok-' || id FROM member WHERE organization_id = '{organization.Value}';
            ANALYZE member;
            ANALYZE push_device;
            """).ConfigureAwait(true);
        Guid[] recipients = [.. Enumerable.Range(0, 199).Select(static _ => Guid.CreateVersion7())];

        List<object?[]> rows = await _db.AdminRowsAsync(
            "EXPLAIN " + RoomMessageAppendSql.FanOutMessage.TrimEnd().TrimEnd(';'),
            organization.Value,
            Guid.CreateVersion7(),
            1L,
            _db.Now,
            new[] { members[0].Value },
            recipients,
            recipients,
            new short[recipients.Length]).ConfigureAwait(true);
        string plan = string.Join('\n', rows.Select(static r => (string)r[0]!));

        Assert.Contains("member_id = u.member_id", plan, StringComparison.Ordinal);
        Assert.DoesNotContain("Seq Scan on push_device", plan, StringComparison.Ordinal);
    }

    // A private channel of the sender and one member of each kind. The last has a device, but only in another organization,
    // where a member of the same id exists.
    private async Task<Seeded> SeedAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync(slug, 5).ConfigureAwait(false);
        (OrganizationId other, _) = await _db.SeedOrganizationAsync(slug + "-b", 1).ConfigureAwait(false);
        Seeded seeded = new(organization, default, m[0], m[1], m[2], m[3], m[4]);
        _ = await _db.AddDeviceAsync(organization, seeded.Active).ConfigureAwait(false);
        Guid invalidated = await _db.AddDeviceAsync(organization, seeded.Invalidated).ConfigureAwait(false);
        await _db.ExecAdminAsync($"UPDATE push_device SET invalidated_at = now() WHERE id = '{invalidated}'").ConfigureAwait(false);
        await PostgresSeed.MemberAsync(_db.Admin, other.Value, seeded.Elsewhere.Value, "m", OrganizationRole.Guest, MemberStatus.Active).ConfigureAwait(false);
        _ = await _db.AddDeviceAsync(other, seeded.Elsewhere).ConfigureAwait(false);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, seeded.Sender, m).ConfigureAwait(false);
        return seeded with { Room = room };
    }

    private async Task<List<Guid>> QueuedAsync(RoomId room)
    {
        List<object?[]> rows = await _db.AdminRowsAsync("SELECT member_id FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(false);
        return [.. rows.Select(static r => (Guid)r[0]!)];
    }

    private sealed record Seeded(
        OrganizationId Organization,
        RoomId Room,
        MemberId Sender,
        MemberId Active,
        MemberId Without,
        MemberId Invalidated,
        MemberId Elsewhere);
}
