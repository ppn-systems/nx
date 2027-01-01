// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms.Invitations;

/// <summary>What the invitation store writes and refuses.</summary>
[Trait("Category", "Integration")]
public sealed class RoomInvitationCreateStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync().ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task Invitee_WhoIsNotAMember_IsInvitedOnce()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        (RoomInvitationCreateStatus first, RoomInvitationId id) = await InviteAsync(s, s.Room, s.Invitee).ConfigureAwait(true);
        (RoomInvitationCreateStatus second, RoomInvitationId none) = await InviteAsync(s, s.Room, s.Invitee).ConfigureAwait(true);

        Assert.Equal(RoomInvitationCreateStatus.Created, first);
        Assert.Equal(RoomInvitationCreateStatus.AlreadyInvited, second);
        Assert.True(none.IsEmpty);
        Assert.Equal([id], await PendingAsync(s, s.Invitee).ConfigureAwait(true));
    }

    [Fact]
    public async Task Member_IsNotInvited()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        await AssertRefusedAsync(s, s.Room, s.Owner, RoomInvitationCreateStatus.AlreadyMember).ConfigureAwait(true);
    }

    [Fact]
    public async Task ArchivedRoom_TakesNoInvitation()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        await AssertRefusedAsync(s, s.ArchivedRoom, s.Invitee, RoomInvitationCreateStatus.RoomArchived).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomOfAnotherOrganization_IsNotFound()
    {
        Scenario s = await this.SeedAsync().ConfigureAwait(true);

        await AssertRefusedAsync(s, s.OtherRoom, s.Invitee, RoomInvitationCreateStatus.RoomNotFound).ConfigureAwait(true);
        Assert.Empty(await s.Store.ListPendingRoomInvitationsAsync(s.OtherOrganization, s.Invitee).ConfigureAwait(true));
    }

    private async Task<Scenario> SeedAsync()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("cra", 2).ConfigureAwait(false);
        (OrganizationId other, List<MemberId> others) = await _db.SeedOrganizationAsync("crb", 1).ConfigureAwait(false);
        MemberId owner = members[0];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner]).ConfigureAwait(false);
        RoomId archived = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, owner, [owner]).ConfigureAwait(false);
        _ = await _db.Moderation.DeleteRoomAsync(organization, archived, default, _db.Now).ConfigureAwait(false);
        RoomId otherRoom = await _db.CreateChannelAsync(other, RoomKind.PrivateChannel, others[0], [others[0]]).ConfigureAwait(false);
        return new Scenario(new PostgresRoomInvitationStore(_db.Runtime), organization, room, archived, owner, members[1], other, otherRoom);
    }

    private static Task<(RoomInvitationCreateStatus Status, RoomInvitationId InvitationId)> InviteAsync(Scenario s, RoomId room, MemberId invitee)
        => s.Store.CreateRoomInvitationAsync(s.Organization, RoomInvitationId.NewVersion7(), room, s.Owner, invitee, DateTimeOffset.UtcNow);

    private static async Task<List<RoomInvitationId>> PendingAsync(Scenario s, MemberId invitee)
    {
        List<RoomInvitationId> ids = [];
        foreach (RoomInvitationRecord record in await s.Store.ListPendingRoomInvitationsAsync(s.Organization, invitee).ConfigureAwait(false))
        {
            ids.Add(record.Id);
        }

        return ids;
    }

    private static async Task AssertRefusedAsync(Scenario s, RoomId room, MemberId invitee, RoomInvitationCreateStatus expected)
    {
        (RoomInvitationCreateStatus status, RoomInvitationId id) = await InviteAsync(s, room, invitee).ConfigureAwait(false);

        Assert.Equal(expected, status);
        Assert.True(id.IsEmpty);
        Assert.Empty(await PendingAsync(s, invitee).ConfigureAwait(false));
    }

    private sealed record Scenario(
        IRoomInvitationStore Store,
        OrganizationId Organization,
        RoomId Room,
        RoomId ArchivedRoom,
        MemberId Owner,
        MemberId Invitee,
        OrganizationId OtherOrganization,
        RoomId OtherRoom);
}
