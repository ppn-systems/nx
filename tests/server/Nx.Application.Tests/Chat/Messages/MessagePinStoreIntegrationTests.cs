// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Testcontainers evidence that a no-op pin never consumes a room seq, and that the under-lock post rule is the Domain rule.</summary>
[Trait("Category", "Integration")]
public sealed class MessagePinStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresMessagePinStore _pins = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _pins = new PostgresMessagePinStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SetMessagePinned_Success_AllocatesExactlyOneSeq()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("pin", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));

        MessageRecord? pinned = (await _pins.SetMessagePinnedAsync(organization, room, sent.Message!.Id, members[0], true, _db.Now).ConfigureAwait(true))?.Message;
        Assert.NotNull(pinned);
        _ = Assert.NotNull(pinned.PinnedAt);
        Assert.Equal(2L, pinned.ModSeq);
        Assert.Equal(2L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(2L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", sent.Message.Id.Value).ConfigureAwait(true));

        MessageRecord? unpinned = (await _pins.SetMessagePinnedAsync(organization, room, sent.Message.Id, members[0], false, _db.Now).ConfigureAwait(true))?.Message;
        Assert.NotNull(unpinned);
        Assert.Null(unpinned.PinnedAt);
        Assert.Equal(3L, unpinned.ModSeq);
        Assert.Equal(3L, await this.LastSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetMessagePinned_UnknownMessage_ReturnsNullAndLeavesLastSeq()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("pinu", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        _ = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);

        MessagePinResult? result = await _pins.SetMessagePinnedAsync(organization, room, MessageId.NewVersion7(), members[0], true, _db.Now).ConfigureAwait(true);

        Assert.Null(result);
        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetMessagePinned_RecalledMessage_ReturnsNullAndLeavesLastSeq()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("pinr", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);
        long modSeqBefore = await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", sent.Message!.Id.Value).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE message SET recalled_at = now() WHERE id = '{sent.Message.Id.Value}'").ConfigureAwait(true);

        Assert.Null(await _pins.SetMessagePinnedAsync(organization, room, sent.Message.Id, members[0], true, _db.Now).ConfigureAwait(true));
        Assert.Null(await _pins.SetMessagePinnedAsync(organization, room, sent.Message.Id, members[0], false, _db.Now).ConfigureAwait(true));

        Assert.Equal(1L, await this.LastSeqAsync(room).ConfigureAwait(true));
        Assert.Equal(modSeqBefore, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", sent.Message.Id.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetMessagePinned_MessageFromOtherRoom_ReturnsNullAndLeavesBothRooms()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("pino", 2).ConfigureAwait(true);
        RoomId roomA = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        RoomId roomB = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult inB = await _db.Timeline.AppendMessageAsync(organization, _db.Request(roomB, members[0])).ConfigureAwait(true);

        MessagePinResult? result = await _pins.SetMessagePinnedAsync(organization, roomA, inB.Message!.Id, members[0], true, _db.Now).ConfigureAwait(true);

        Assert.Null(result);
        Assert.Equal(0L, await this.LastSeqAsync(roomA).ConfigureAwait(true));
        Assert.Equal(1L, await this.LastSeqAsync(roomB).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetMessagePinned_UnknownRoom_ReturnsNullAndWritesNothing()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("pinx", 1).ConfigureAwait(true);

        MessagePinResult? result = await _pins.SetMessagePinnedAsync(organization, RoomId.NewVersion7(), MessageId.NewVersion7(), members[0], true, _db.Now).ConfigureAwait(true);

        Assert.Null(result);
    }

    [Fact]
    public async Task SetMessagePinned_AfterFailedPin_NextAppendGetsContiguousSeq()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("pinc", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        ChatStoreAppendResult first = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);

        Assert.Null(await _pins.SetMessagePinnedAsync(organization, room, MessageId.NewVersion7(), members[0], true, _db.Now).ConfigureAwait(true));
        ChatStoreAppendResult next = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1])).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, next.Status);
        Assert.Equal(first.Message!.RoomSeq + 1, next.Message!.RoomSeq);
    }

    [Fact]
    public async Task AppendMessage_PostForbiddenFromUndefinedPolicy_ReturnsPostForbiddenAndLeavesLastSeq()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("pinp", 3).ConfigureAwait(true);
        RoomId undefinedPolicy = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET post_policy = 2 WHERE id = '{undefinedPolicy.Value}'").ConfigureAwait(true);

        ChatStoreAppendResult byPolicy = await _db.Timeline.AppendMessageAsync(organization, _db.Request(undefinedPolicy, members[1])).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.PostForbidden, byPolicy.Status);
        Assert.Equal(0L, await this.LastSeqAsync(undefinedPolicy).ConfigureAwait(true));

        RoomId undefinedRole = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET post_policy = 1 WHERE id = '{undefinedRole.Value}'").ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET role = 4 WHERE room_id = '{undefinedRole.Value}' AND member_id = '{members[1].Value}'").ConfigureAwait(true);

        ChatStoreAppendResult byRole = await _db.Timeline.AppendMessageAsync(organization, _db.Request(undefinedRole, members[1])).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.PostForbidden, byRole.Status);
        Assert.Equal(0L, await this.LastSeqAsync(undefinedRole).ConfigureAwait(true));
    }

    private Task<long> LastSeqAsync(RoomId room) => _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value);
}
