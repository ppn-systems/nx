// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Npgsql;
using Nx.Abstractions.Chat.Board;
using Nx.Abstractions.Chat.Messages;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Chat.Board;
using Nx.Application.Chat.Rooms;
using Nx.Application.Storage;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Storage;
using Nx.Domain.Chat.Board;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence.Chat.Board;
using Nx.Infrastructure.Persistence.Chat.Contacts;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Infrastructure.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>
/// Real-PostgreSQL evidence that the statements with no access guard before them leave a deleted room out, run as the
/// runtime role under row-level security.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DeletedRoomStoreIntegrationTests : IAsyncLifetime
{
    private SendPathHarness _db = null!;
    private PostgresRoomPreferenceStore _preferences = null!;
    private PostgresConversationLabelStore _labels = null!;
    private PostgresStorageObjectStore _objects = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _preferences = new PostgresRoomPreferenceStore(_db.Runtime);
        _labels = new PostgresConversationLabelStore(_db.Runtime);
        _objects = new PostgresStorageObjectStore(_db.Runtime);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SearchAllRooms_LeavesOutADeletedRoom_EvenWithMoreThanAPageOfNewerHits()
    {
        Seeded a = await this.SeedAsync("srcha").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("srchb").ConfigureAwait(true);
        PostgresMessageSearchStore search = new(_db.Runtime);
        for (int i = 0; i < 4; i++)
        {
            _ = await this.AppendAsync(a, a.Deleted, $"report newer {i}").ConfigureAwait(true);
        }

        await this.DeleteAsync(a).ConfigureAwait(true);

        IReadOnlyList<MessageRecord> hits = await search.SearchMessagesAllRoomsAsync(a.Organization, a.Member, "report", null, null, null, 3).ConfigureAwait(true);
        Assert.Equal([a.LiveMessage], hits.Select(m => m.Id));
        // The other organization's rooms of the same shape are untouched.
        IReadOnlyList<MessageRecord> other = await search.SearchMessagesAllRoomsAsync(b.Organization, b.Member, "report", null, null, null, 30).ConfigureAwait(true);
        Assert.Equal([b.DeletedMessage, b.LiveMessage], other.Select(m => m.Id));
    }

    [Fact]
    public async Task Download_OfAFileOfADeletedRoom_IsRefused()
    {
        Seeded a = await this.SeedAsync("dla").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("dlb").ConfigureAwait(true);
        StorageObjectId deleted = await this.CommitFileAsync(a, a.Deleted, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        StorageObjectId avatar = await this.CommitFileAsync(a, a.Deleted, StorageObjectPurpose.RoomAvatar).ConfigureAwait(true);
        StorageObjectId live = await this.CommitFileAsync(a, a.Live, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.DownloadAsync(a.Organization, a.Member, deleted).ConfigureAwait(true));

        await this.DeleteAsync(a).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, await this.DownloadAsync(a.Organization, a.Member, deleted).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await this.DownloadAsync(a.Organization, a.Member, avatar).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await this.DownloadAsync(a.Organization, a.Member, live).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await this.DownloadAsync(b.Organization, b.Member, live).ConfigureAwait(true));
        Assert.Null(await _db.Rooms.GetLiveRoomMemberAsync(b.Organization, a.Live, a.Member).ConfigureAwait(true));
    }

    [Fact]
    public async Task PreferencesAndHistory_OfADeletedRoom_AreNotWritten()
    {
        Seeded a = await this.SeedAsync("pref").ConfigureAwait(true);
        await this.DeleteAsync(a).ConfigureAwait(true);
        DateTimeOffset now = _db.Now;

        Assert.False(await _preferences.SetRoomPreferenceAsync(a.Organization, a.Deleted, a.Member, true, now, null, true).ConfigureAwait(true));
        Assert.False(await _preferences.SetRoomNotifyLevelAsync(a.Organization, a.Deleted, a.Member, NotifyLevel.None).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.NotFound, await _preferences.ClearRoomHistoryAsync(a.Organization, a.Deleted, a.Member, 1).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.NotFound, await _preferences.HideMessageForMemberAsync(a.Organization, a.Deleted, a.Member, a.DeletedMessage, now).ConfigureAwait(true));
        Assert.Equal(
            0L,
            await _db.AdminScalarAsync<long>(
                "SELECT count(*) FROM room_member WHERE room_id = $1 AND (is_pinned OR is_hidden OR notify_level <> 0 OR cleared_before_seq <> 0)",
                a.Deleted.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_hidden WHERE room_id = $1", a.Deleted.Value).ConfigureAwait(true));

        // The same writes reach a live room.
        Assert.True(await _preferences.SetRoomPreferenceAsync(a.Organization, a.Live, a.Member, true, now, null, false).ConfigureAwait(true));
        Assert.True(await _preferences.SetRoomNotifyLevelAsync(a.Organization, a.Live, a.Member, NotifyLevel.None).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.HideMessageForMemberAsync(a.Organization, a.Live, a.Member, a.LiveMessage, now).ConfigureAwait(true));
        Assert.Equal(HistoryHideOutcome.Changed, await _preferences.ClearRoomHistoryAsync(a.Organization, a.Live, a.Member, 1).ConfigureAwait(true));
    }

    [Fact]
    public async Task LabelsAndRoomBinding_LeaveOutADeletedRoom()
    {
        Seeded a = await this.SeedAsync("lbla").ConfigureAwait(true);
        LabelId label = LabelId.NewVersion7();
        ConversationLabelRecord record = new()
        {
            OrganizationId = a.Organization,
            MemberId = a.Member,
            Id = label,
            Name = "work",
            RoomIds = [a.Live, a.Deleted],
            UpdatedAt = _db.Now,
        };
        Assert.Equal(OpStatus.Ok, (await _labels.UpsertMemberLabelAsync(record, isCreate: true).ConfigureAwait(true)).Status);

        await this.DeleteAsync(a).ConfigureAwait(true);

        Assert.Equal([a.Live], Assert.Single(await _labels.ListMemberLabelsAsync(a.Organization, a.Member).ConfigureAwait(true)).RoomIds);
        Assert.Equal(OpStatus.NotFound, await _labels.SetRoomMemberLabelsAsync(a.Organization, a.Member, a.Deleted, [label]).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await _labels.SetRoomMemberLabelsAsync(a.Organization, a.Member, a.Live, [label]).ConfigureAwait(true));
        Assert.Equal([a.Live], await _db.Rooms.ListActiveMemberRoomIdsAsync(a.Organization, a.Member).ConfigureAwait(true));

        // Saving the label again drops the deleted room.
        Assert.Equal(OpStatus.Ok, (await _labels.UpsertMemberLabelAsync(record, isCreate: false).ConfigureAwait(true)).Status);
        List<object?[]> rows = await _db.AdminRowsAsync("SELECT room_id FROM conversation_room_label WHERE label_id = $1", label.Value).ConfigureAwait(true);
        Assert.Equal([a.Live.Value], rows.Select(row => (Guid)row[0]!));
    }

    [Fact]
    public async Task Guard_AnswersNotFoundFromTheStoredRoom_AndOverseeStillReadsIt()
    {
        Seeded a = await this.SeedAsync("guard").ConfigureAwait(true);
        RequestContext context = _db.Context(a.Organization, a.Member);
        Assert.Equal(OpStatus.Ok, (await CallerRoomAccessGuard.RequireRoomMemberAsync(_db.RoomAccess, context, a.Deleted).ConfigureAwait(true)).Status);

        await this.DeleteAsync(a).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, (await CallerRoomAccessGuard.RequireRoomMemberAsync(_db.RoomAccess, context, a.Deleted).ConfigureAwait(true)).Status);
        OverseeReadOutcome oversee = await new PostgresRoomOverseeStore(_db.Runtime)
            .ReadOverseeHistoryAsync(a.Organization, a.Outsider, a.Deleted, long.MaxValue, 50, _db.Now)
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, oversee.Status);
        Assert.Equal([a.DeletedMessage], oversee.Messages.Select(m => m.Id));
    }

    [Fact]
    public async Task ClosedRoom_StillSearchesAndDownloads()
    {
        Seeded a = await this.SeedAsync("closed").ConfigureAwait(true);
        StorageObjectId file = await this.CommitFileAsync(a, a.Live, StorageObjectPurpose.ChatAttachment).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room SET closed_at = now() WHERE id = '{a.Live.Value}'").ConfigureAwait(true);

        IReadOnlyList<MessageRecord> hits = await new PostgresMessageSearchStore(_db.Runtime)
            .SearchMessagesAllRoomsAsync(a.Organization, a.Member, "report", null, null, null, 30)
            .ConfigureAwait(true);
        Assert.Contains(hits, m => m.Id == a.LiveMessage);
        Assert.Equal(OpStatus.Ok, await this.DownloadAsync(a.Organization, a.Member, file).ConfigureAwait(true));
        Assert.Equal([a.Live, a.Deleted], (await _db.Rooms.ListActiveMemberRoomIdsAsync(a.Organization, a.Member).ConfigureAwait(true)).Order(Comparer<RoomId>.Create((x, y) => x.Value.CompareTo(y.Value))));
    }

    [Fact]
    public async Task Polls_OfADeletedRoom_AreRefusedAsMissing_AndStaySilent()
    {
        Seeded a = await this.SeedAsync("pollsvc").ConfigureAwait(true);
        IChatRealtimeNotifier notifier = Substitute.For<IChatRealtimeNotifier>();
        IPollRealtimeNotifier pollNotifier = Substitute.For<IPollRealtimeNotifier>();
        RoomPollService polls = new(
            _db.CreateMessaging(), _db.RoomAccess, new PostgresPollStore(_db.Runtime), notifier, pollNotifier, _db.Time, NullLogger.Instance);
        RequestContext owner = _db.Context(a.Organization, a.Owner);
        CreatePollCommand command = new() { RoomId = a.Deleted, ClientMessageId = Guid.CreateVersion7(), Question = "lunch?", Options = ["yes", "no"] };
        SendMessageResult created = await polls.CreatePollAsync(owner, command).ConfigureAwait(true);
        MessageId poll = created.MessageId;
        Assert.Equal(OpStatus.Ok, created.Status);
        Assert.Equal(OpStatus.Ok, (await polls.VoteAsync(owner, a.Deleted, poll, 1).ConfigureAwait(true)).Status);
        _ = Assert.Single((await polls.GetPollsAsync(owner, a.Deleted, [poll]).ConfigureAwait(true)).Polls);
        _ = Assert.Single((await polls.ListVotersAsync(owner, a.Deleted, poll, 0, Guid.Empty, 30).ConfigureAwait(true)).Voters);

        await this.DeleteAsync(a).ConfigureAwait(true);
        notifier.ClearReceivedCalls();
        pollNotifier.ClearReceivedCalls();

        // The same key again is a retry of the create, which would otherwise answer with the first message.
        Assert.Equal(OpStatus.NotFound, (await polls.CreatePollAsync(owner, command).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await polls.VoteAsync(owner, a.Deleted, poll, 2).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await polls.ClosePollAsync(owner, a.Deleted, poll).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, (await polls.GetPollsAsync(owner, a.Deleted, [poll]).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, (await polls.ListVotersAsync(owner, a.Deleted, poll, 0, Guid.Empty, 30).ConfigureAwait(true)).Status);
        Assert.Empty(notifier.ReceivedCalls());
        Assert.Empty(pollNotifier.ReceivedCalls());
    }

    // What a vote or a close that passed the guard meets when the deletion committed first, and what the delayed push reads.
    [Fact]
    public async Task PollStore_AfterTheDeletion_VotesClosesAndPushesNothing()
    {
        Seeded a = await this.SeedAsync("pollst").ConfigureAwait(true);
        PostgresPollStore store = new(_db.Runtime);
        MessageId live = await this.AppendPollAsync(a, a.Live).ConfigureAwait(true);
        MessageId deleted = await this.AppendPollAsync(a, a.Deleted).ConfigureAwait(true);
        Assert.NotNull(await store.ReadForPushAsync(a.Organization, a.Deleted, deleted).ConfigureAwait(true));

        await this.DeleteAsync(a).ConfigureAwait(true);

        Assert.Equal(PollStoreStatus.NotFound, (await store.VoteAsync(a.Organization, a.Deleted, deleted, a.Member, 1, _db.Now).ConfigureAwait(true)).Status);
        Assert.Equal(PollStoreStatus.NotFound, (await store.CloseAsync(a.Organization, a.Deleted, deleted, a.Owner, OrganizationRole.Member, _db.Now).ConfigureAwait(true)).Status);
        Assert.Null(await store.ReadForPushAsync(a.Organization, a.Deleted, deleted).ConfigureAwait(true));
        Assert.NotNull(await store.ReadForPushAsync(a.Organization, a.Live, live).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM poll_vote WHERE message_id = $1", deleted.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM poll WHERE message_id = $1 AND closed_at IS NULL", deleted.Value).ConfigureAwait(true));
    }

    private async Task<MessageId> AppendPollAsync(Seeded seeded, RoomId room)
    {
        ChatStoreAppendResult result = await _db.Timeline
            .AppendMessageAsync(seeded.Organization, _db.Request(room, seeded.Owner, "lunch?") with { Poll = new PollDraft(["yes", "no"], false, false, null) })
            .ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        return result.Message!.Id;
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task JoinOrAdd_RacingTheDeletion_WritesNoMemberUnderADeletedRoom(bool add, bool deletionFirst)
    {
        Seeded a = await this.SeedAsync("race").ConfigureAwait(true);
        IChatRealtimeNotifier notifier = Substitute.For<IChatRealtimeNotifier>();
        RoomMembershipService service = new(
            _db.Rooms,
            _db.RoomAccess,
            new PostgresMemberDirectory(_db.Runtime),
            Substitute.For<IConnectionGroupMembership>(),
            notifier,
            _db.Time);
        EffectivePermissionSet permissions = EffectivePermissionSet.FromDefinitions(SystemRoleCatalog.CreateSystemRoles(a.Organization, _db.Now));
        RequestContext context = new() { OrganizationId = a.Organization, MemberId = add ? a.Owner : a.Outsider, Permissions = permissions };
        Task<OpStatus> Enter() => add
            ? service.AddRoomMembersAsync(context, a.Deleted, [a.Outsider])
            : service.JoinPublicChannelAsync(context, a.Deleted);

        // The room row is held on a connection of its own while both writers queue for it. The queue is first come, first
        // served, so the order they are started in is the order they commit in.
        Task delete;
        Task<OpStatus> enter;
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand hold = new($"SELECT 1 FROM room WHERE id = '{a.Deleted.Value}' FOR UPDATE", holder, tx))
                {
                    _ = await hold.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                if (deletionFirst)
                {
                    delete = this.DeleteAsync(a);
                    await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                    enter = Enter();
                }
                else
                {
                    enter = Enter();
                    await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                    delete = this.DeleteAsync(a);
                }

                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await tx.CommitAsync().ConfigureAwait(true);
            }
        }

        await Task.WhenAll(delete, enter).WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(true);

        // The deletion keeps the member rows, so a newcomer who got in first keeps theirs.
        Assert.Equal(deletionFirst ? OpStatus.NotFound : OpStatus.Ok, await enter.ConfigureAwait(true));
        Assert.Equal(deletionFirst ? 0L : 1L, await _db.AdminScalarAsync<long>(
            "SELECT count(*) FROM room_member WHERE room_id = $1 AND member_id = $2", a.Deleted.Value, a.Outsider.Value).ConfigureAwait(true));
        Assert.Equal(deletionFirst ? 2 : 3, await _db.AdminScalarAsync<int>(
            "SELECT member_count FROM room WHERE id = $1", a.Deleted.Value).ConfigureAwait(true));
        // Nobody is told of a room that was deleted first. A newcomer who got in first is told of it, and the room
        // that its members changed; nothing else is pushed.
        if (deletionFirst)
        {
            Assert.Empty(notifier.ReceivedCalls());
            return;
        }

        Assert.Equal(
            [nameof(IChatRealtimeNotifier.PublishRoomListChangedAsync), nameof(IChatRealtimeNotifier.PublishRoomMembersChangedAsync)],
            notifier.ReceivedCalls().Select(static call => call.GetMethodInfo().Name));
        await notifier.Received(1).PublishRoomListChangedAsync(
            a.Organization, a.Outsider, a.Deleted, RoomListChangeKind.Joined, ct: Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await notifier.Received(1).PublishRoomMembersChangedAsync(a.Organization, a.Deleted, context.ConnectionKey, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private async Task WaitForLockWaitersAsync(int count)
    {
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(60));
        while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND usename = 'nx_runtime'").ConfigureAwait(true) < count)
        {
            cts.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    private sealed record Seeded(OrganizationId Organization, MemberId Owner, MemberId Member, MemberId Outsider, RoomId Live, MessageId LiveMessage, RoomId Deleted, MessageId DeletedMessage);

    // Two public channels with the same two members and one hit each, and one outsider; the one named Deleted is deleted by the test.
    private async Task<Seeded> SeedAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync(slug, 3).ConfigureAwait(true);
        RoomId live = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        RoomId deleted = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        Seeded seeded = new(organization, members[0], members[1], members[2], live, default, deleted, default);
        MessageId liveMessage = await this.AppendAsync(seeded, live, "report live").ConfigureAwait(true);
        MessageId deletedMessage = await this.AppendAsync(seeded, deleted, "report deleted").ConfigureAwait(true);
        return seeded with { LiveMessage = liveMessage, DeletedMessage = deletedMessage };
    }

    private async Task<MessageId> AppendAsync(Seeded seeded, RoomId room, string body)
    {
        ChatStoreAppendResult result = await _db.Timeline
            .AppendMessageAsync(seeded.Organization, _db.Request(room, seeded.Owner, body: body))
            .ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        return result.Message!.Id;
    }

    private async Task DeleteAsync(Seeded seeded)
        => Assert.NotEmpty(await _db.Moderation.DeleteRoomAsync(seeded.Organization, seeded.Deleted, default, _db.Now).ConfigureAwait(true));

    private async Task<StorageObjectId> CommitFileAsync(Seeded seeded, RoomId room, StorageObjectPurpose purpose)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _objects.CreatePendingObjectAsync(seeded.Organization, new StorageObjectRecord
        {
            OrganizationId = seeded.Organization,
            Id = id,
            UploaderId = seeded.Owner,
            RoomId = room,
            Purpose = purpose,
            ObjectKey = $"key/{id.Value:N}",
            OriginalFileName = "a.png",
            ContentType = "image/png",
            SizeBytes = 3,
            Status = StorageObjectStatus.Pending,
            CreatedAt = _db.Now,
        }).ConfigureAwait(true);
        Assert.True(await _objects.CommitObjectAsync(seeded.Organization, id, seeded.Owner, _db.Now).ConfigureAwait(true));
        return id;
    }

    private async Task<OpStatus> DownloadAsync(OrganizationId organization, MemberId member, StorageObjectId id)
    {
        StorageService service = new(
            _objects,
            _db.Rooms,
            _db.RoomAccess,
            new PostgresMemberDirectory(_db.Runtime),
            new HmacKeccakStorageTicketSigner("deleted-room-test-storage-secret-2026"),
            TimeProvider.System,
            "http://127.0.0.1:8080",
            TestDependencies.MediaAccess(),
            null,
            TestDependencies.Quota());
        return (await service.RequestDownloadAsync(_db.Context(organization, member), id).ConfigureAwait(true)).Status;
    }
}
