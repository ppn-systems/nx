// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Notifications;

/// <summary>PostgreSQL integration tests for the per-member notification level (store, sync reads and send-path effect).</summary>
[Trait("Category", "Integration")]
public sealed class RoomNotifyLevelIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresRoomPreferenceStore _prefs = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync(withDevices: true).ConfigureAwait(false);
        _prefs = new PostgresRoomPreferenceStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SetRoomNotifyLevel_UpdatesOnlyTheCallersRow()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("nl-own", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, m[0], m).ConfigureAwait(true);

        Assert.True(await _prefs.SetRoomNotifyLevelAsync(organization, room, m[1], NotifyLevel.Mentions).ConfigureAwait(true));

        Assert.Equal(NotifyLevel.Mentions, await this.StoredLevelAsync(organization, room, m[1]).ConfigureAwait(true));
        Assert.Equal(NotifyLevel.Default, await this.StoredLevelAsync(organization, room, m[0]).ConfigureAwait(true));
        Assert.Equal(NotifyLevel.Default, await this.StoredLevelAsync(organization, room, m[2]).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetRoomNotifyLevel_FromOtherOrganization_ReturnsNotFoundAndChangesNothing()
    {
        (OrganizationId organizationA, List<MemberId> a) = await _db.SeedOrganizationAsync("nl-a", 2).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> b) = await _db.SeedOrganizationAsync("nl-b", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PublicChannel, a[0], a).ConfigureAwait(true);

        Assert.False(await _prefs.SetRoomNotifyLevelAsync(organizationB, room, b[0], NotifyLevel.None).ConfigureAwait(true));
        Assert.False(await _prefs.SetRoomNotifyLevelAsync(organizationB, room, a[1], NotifyLevel.None).ConfigureAwait(true));

        Assert.Equal(NotifyLevel.Default, await this.StoredLevelAsync(organizationA, room, a[0]).ConfigureAwait(true));
        Assert.Equal(NotifyLevel.Default, await this.StoredLevelAsync(organizationA, room, a[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task SyncRooms_ReturnsEachMembersOwnNotifyLevel()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("nl-sync", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], m).ConfigureAwait(true);
        _ = await _prefs.SetRoomNotifyLevelAsync(organization, room, m[0], NotifyLevel.All).ConfigureAwait(true);
        _ = await _prefs.SetRoomNotifyLevelAsync(organization, room, m[1], NotifyLevel.None).ConfigureAwait(true);

        Assert.Equal(NotifyLevel.All, await this.SyncedLevelAsync(organization, room, m[0]).ConfigureAwait(true));
        Assert.Equal(NotifyLevel.None, await this.SyncedLevelAsync(organization, room, m[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task SyncRooms_NewMember_ReportsDefault()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("nl-new", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, m[0], m).ConfigureAwait(true);

        Assert.Equal(NotifyLevel.Default, await this.SyncedLevelAsync(organization, room, m[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListMutualGroups_CarriesCallersNotifyLevel()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("nl-mut", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], m).ConfigureAwait(true);
        _ = await _prefs.SetRoomNotifyLevelAsync(organization, room, m[0], NotifyLevel.Mentions).ConfigureAwait(true);

        IReadOnlyList<RoomSummaryRecord> groups = await _prefs.ListMutualGroupsAsync(organization, m[0], m[1]).ConfigureAwait(true);

        Assert.Equal(NotifyLevel.Mentions, groups.Single(g => g.RoomId == room).NotifyLevel);
    }

    [Fact]
    public async Task SetRoomPreference_AfterLevelChange_KeepsNotifyLevel()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("nl-pref", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, m[0], m).ConfigureAwait(true);
        _ = await _prefs.SetRoomNotifyLevelAsync(organization, room, m[1], NotifyLevel.None).ConfigureAwait(true);

        Assert.True(await _prefs.SetRoomPreferenceAsync(organization, room, m[1], true, _db.Now, _db.Now.AddHours(1), true).ConfigureAwait(true));

        Assert.Equal(NotifyLevel.None, await this.StoredLevelAsync(organization, room, m[1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_AfterSettingMentions_PlainChannelMessageWritesNoOutboxRowForThatMember()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("nl-men", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], m).ConfigureAwait(true);
        _ = await _prefs.SetRoomNotifyLevelAsync(organization, room, m[1], NotifyLevel.Mentions).ConfigureAwait(true);

        long seq = await this.AppendAsync(organization, _db.Request(room, m[0])).ConfigureAwait(true);

        List<(Guid Member, short Reason)> rows = await this.OutboxAsync(room, seq).ConfigureAwait(true);
        Assert.DoesNotContain(rows, r => r.Member == m[1].Value);
        Assert.Contains(rows, r => r.Member == m[2].Value && r.Reason == (short)NotificationReason.ChannelMessage);
    }

    [Fact]
    public async Task AppendMessage_AfterSettingAllOnPublicChannel_PlainMessageWritesChannelMessageOutboxRow()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("nl-all", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, m[0], m).ConfigureAwait(true);
        _ = await _prefs.SetRoomNotifyLevelAsync(organization, room, m[1], NotifyLevel.All).ConfigureAwait(true);

        long seq = await this.AppendAsync(organization, _db.Request(room, m[0])).ConfigureAwait(true);

        List<(Guid Member, short Reason)> rows = await this.OutboxAsync(room, seq).ConfigureAwait(true);
        Assert.Contains(rows, r => r.Member == m[1].Value && r.Reason == (short)NotificationReason.ChannelMessage);
        Assert.DoesNotContain(rows, r => r.Member == m[2].Value);
    }

    [Fact]
    public async Task AppendMessage_AfterSettingNone_DirectMentionStillWritesDirectMentionOutboxRow()
    {
        (OrganizationId organization, List<MemberId> m) = await _db.SeedOrganizationAsync("nl-none", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, m[0], m).ConfigureAwait(true);
        _ = await _prefs.SetRoomNotifyLevelAsync(organization, room, m[1], NotifyLevel.None).ConfigureAwait(true);

        long plain = await this.AppendAsync(organization, _db.Request(room, m[0])).ConfigureAwait(true);
        long mention = await this.AppendAsync(organization, _db.Request(room, m[0], mentions: [m[1]])).ConfigureAwait(true);

        Assert.DoesNotContain(await this.OutboxAsync(room, plain).ConfigureAwait(true), r => r.Member == m[1].Value);
        Assert.Contains(
            await this.OutboxAsync(room, mention).ConfigureAwait(true),
            r => r.Member == m[1].Value && r.Reason == (short)NotificationReason.DirectMention);
    }

    private async Task<long> AppendAsync(OrganizationId organization, ChatStoreAppendRequest request)
    {
        ChatStoreAppendResult result = await _db.Timeline.AppendMessageAsync(organization, request).ConfigureAwait(false);
        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        return result.Message!.RoomSeq;
    }

    private async Task<List<(Guid Member, short Reason)>> OutboxAsync(RoomId room, long seq)
    {
        List<object?[]> rows = await _db.AdminRowsAsync(
            "SELECT member_id, reason FROM notification_outbox WHERE room_id = $1 AND seq = $2",
            room.Value,
            seq).ConfigureAwait(false);
        return [.. rows.Select(static r => ((Guid)r[0]!, (short)r[1]!))];
    }

    private async Task<NotifyLevel> StoredLevelAsync(OrganizationId organization, RoomId room, MemberId member)
        => (NotifyLevel)await _db.AdminScalarAsync<short>(
            "SELECT notify_level FROM room_member WHERE organization_id = $1 AND room_id = $2 AND member_id = $3",
            organization.Value,
            room.Value,
            member.Value).ConfigureAwait(false);

    private async Task<NotifyLevel> SyncedLevelAsync(OrganizationId organization, RoomId room, MemberId member)
    {
        IReadOnlyList<RoomSummaryRecord> rooms = await _db.Timeline.SyncRoomsAsync(organization, member).ConfigureAwait(false);
        return rooms.Single(r => r.RoomId == room).NotifyLevel;
    }
}
