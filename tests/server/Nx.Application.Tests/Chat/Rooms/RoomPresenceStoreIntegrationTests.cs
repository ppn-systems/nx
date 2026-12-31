// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Organizations;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>PostgreSQL checks for migration 0011 and the per-member read positions that back read receipts.</summary>
[Trait("Category", "Integration")]
public sealed class RoomPresenceStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Migration0011_AddsChatReceiptsEnabled_DefaultTrue()
    {
        (OrganizationId organization, List<MemberId> _) = await _db.SeedOrganizationAsync("rcpt", 1).ConfigureAwait(true);

        bool enabled = await _db.AdminScalarAsync<bool>("SELECT chat_receipts_enabled FROM organization WHERE id = $1", organization.Value).ConfigureAwait(true);
        OrganizationRecord? loaded = await _db.Identity.Organizations.GetOrganizationAsync(organization).ConfigureAwait(true);

        Assert.True(enabled);
        Assert.True(loaded!.ChatReceiptsEnabled);
    }

    [Fact]
    public async Task OrganizationUpsert_RoundTripsChatReceiptsEnabledFalse()
    {
        (OrganizationId organization, List<MemberId> _) = await _db.SeedOrganizationAsync("rcpt", 1).ConfigureAwait(true);
        OrganizationRecord current = (await _db.Identity.Organizations.GetOrganizationAsync(organization).ConfigureAwait(true))!;

        await _db.Identity.Organizations.UpsertOrganizationAsync(current with { ChatReceiptsEnabled = false }).ConfigureAwait(true);

        OrganizationRecord reloaded = (await _db.Identity.Organizations.GetOrganizationAsync(organization).ConfigureAwait(true))!;
        Assert.False(reloaded.ChatReceiptsEnabled);
    }

    [Fact]
    public async Task ListRoomMembers_ReturnsPerMemberLastReadSeqOnlyForOwnOrganization()
    {
        (OrganizationId organizationA, List<MemberId> membersA) = await _db.SeedOrganizationAsync("rcpa", 3).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> _) = await _db.SeedOrganizationAsync("rcpb", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, membersA[0], membersA).ConfigureAwait(true);

        IReadOnlyList<RoomMemberRecord> own = await _db.Rooms.ListRoomMembersAsync(organizationA, room).ConfigureAwait(true);
        IReadOnlyList<RoomMemberRecord> foreign = await _db.Rooms.ListRoomMembersAsync(organizationB, room).ConfigureAwait(true);

        Assert.Equal(3, own.Count);
        Assert.All(own, static m => Assert.Equal(0L, m.LastReadSeq));
        Assert.Equal(membersA.OrderBy(static m => m.Value), own.Select(static m => m.MemberId).OrderBy(static m => m.Value));
        Assert.Empty(foreign);
    }

    [Fact]
    public async Task ListRoomReadCursors_ReturnsEachMembersPositionOnlyForOwnOrganization()
    {
        (OrganizationId organizationA, List<MemberId> membersA) = await _db.SeedOrganizationAsync("rcca", 3).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> _) = await _db.SeedOrganizationAsync("rccb", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, membersA[0], membersA).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET last_read_seq = 7 WHERE organization_id = '{organizationA.Value}' AND room_id = '{room.Value}' AND member_id = '{membersA[1].Value}';").ConfigureAwait(true);

        IReadOnlyList<RoomReadCursor> own = await _db.Rooms.ListRoomReadCursorsAsync(organizationA, room).ConfigureAwait(true);
        IReadOnlyList<RoomReadCursor> foreign = await _db.Rooms.ListRoomReadCursorsAsync(organizationB, room).ConfigureAwait(true);

        Assert.Equal(
            membersA.Select(m => new RoomReadCursor(m, m == membersA[1] ? 7L : 0L)).OrderBy(static c => c.MemberId.Value),
            own.OrderBy(static c => c.MemberId.Value));
        Assert.Empty(foreign);
    }
}
