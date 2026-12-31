// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Board;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Board;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Board;
using Nx.Infrastructure.Persistence.Chat.Contacts;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Storage;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Reading;

/// <summary>
/// Every chat read that is one batch costs one round trip and one Sync: the pin and the query are one implicit transaction, with no
/// BEGIN and no ROLLBACK around them.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class ChatReadSessionRoundTripIntegrationTests : IAsyncLifetime
{
    private static readonly Dictionary<string, Func<Seed, Task>> s_reads = new(StringComparer.Ordinal)
    {
        ["direct-message switch"] = s => new PostgresDirectMessagePolicyStore(s.Data).GetAllowStrangerMessagesAsync(s.Organization, s.Member),
        ["friends"] = s => new PostgresFriendshipStore(s.Data).ListFriendsAsync(s.Organization, s.Member),
        ["incoming friend requests"] = s => new PostgresFriendshipStore(s.Data).ListIncomingFriendRequestsAsync(s.Organization, s.Member),
        ["outgoing friend requests"] = s => new PostgresFriendshipStore(s.Data).ListOutgoingFriendRequestsAsync(s.Organization, s.Member),
        ["room guard with membership"] = s => new PostgresRoomAccessStore(s.Data).GetRoomWithMembershipAsync(s.Organization, s.Room, s.Member),
        ["room guard with actor"] = s => new PostgresRoomAccessStore(s.Data).GetRoomActorAsync(s.Organization, s.Room, s.Member),
        ["cleared file"] = s => new PostgresRoomAccessStore(s.Data).IsFileClearedForMemberAsync(s.Organization, s.Room, s.Member, StorageObjectId.NewVersion7()),
        ["administered rooms"] = s => new PostgresRoomAdministrationStore(s.Data).ListRoomsAsync(
            s.Organization, new AdministeredRoomQuery(string.Empty, default, default, default, 20, DateTimeOffset.UnixEpoch)),
        ["board items"] = s => new PostgresRoomBoardStore(s.Data).ListRoomBoardItemsAsync(s.Organization, s.Room),
        ["board item"] = s => new PostgresRoomBoardStore(s.Data).GetRoomBoardItemAsync(s.Organization, s.Room, BoardItemId.NewVersion7()),
        ["due reminders"] = s => new PostgresRoomBoardStore(s.Data).ListDueRemindersAsync(s.Organization, DateTimeOffset.UnixEpoch, null, 10),
        ["invitations"] = s => new PostgresRoomInvitationStore(s.Data).ListPendingRoomInvitationsAsync(s.Organization, s.Member),
        ["member summaries"] = s => new PostgresRoomModerationStore(s.Data).ListRoomMemberSummariesAsync(s.Organization, s.Room),
        ["mutual groups"] = s => new PostgresRoomPreferenceStore(s.Data).ListMutualGroupsAsync(s.Organization, s.Member, s.Author),
        ["room"] = s => new PostgresRoomStore(s.Data).GetRoomAsync(s.Organization, s.Room),
        ["room member"] = s => new PostgresRoomStore(s.Data).GetRoomMemberAsync(s.Organization, s.Room, s.Member),
        ["live room member for file"] = s => new PostgresRoomStore(s.Data).GetLiveRoomMemberForFileAsync(s.Organization, s.Room, s.Member, StorageObjectId.NewVersion7()),
        ["room members"] = s => new PostgresRoomStore(s.Data).ListRoomMembersAsync(s.Organization, s.Room),
        ["read cursors"] = s => new PostgresRoomStore(s.Data).ListRoomReadCursorsAsync(s.Organization, s.Room),
        ["active room ids"] = s => new PostgresRoomStore(s.Data).ListActiveMemberRoomIdsAsync(s.Organization, s.Member),
        ["public channels"] = s => new PostgresRoomStore(s.Data).ListPublicChannelsAsync(s.Organization, s.Member, string.Empty, default, 20),
        ["room sync"] = s => new PostgresRoomTimelineStore(s.Data).SyncRoomsAsync(s.Organization, s.Member),
        ["send precheck"] = s => new PostgresRoomSendPrecheckStore(s.Data).GetSendPrecheckAsync(s.Organization, s.Room, s.Member, [s.Author]),
        ["poll for push"] = s => new PostgresPollStore(s.Data).ReadForPushAsync(s.Organization, s.Room, s.Poll),
        ["polls"] = s => new PostgresPollStore(s.Data).GetPollsAsync(s.Organization, s.Room, s.Member, [s.Poll], s.Now),
        ["attachment facts"] = s => new PostgresStorageObjectStore(s.Data).GetAttachmentSendFactsAsync(s.Organization, StorageObjectId.NewVersion7(), s.Member, Guid.CreateVersion7()),
    };

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private Seed _seed = null!;

    public static TheoryData<string> Reads { get; } = [.. s_reads.Keys];

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

        NpgsqlConnectionStringBuilder upstream = new(_harness.RuntimeConnectionString);
        _relay = new PgTurnCountingRelay(upstream.Host!, upstream.Port);
        _relay.Start();

        NpgsqlConnectionStringBuilder relayed = new(_harness.RuntimeConnectionString)
        {
            Host = "127.0.0.1",
            Port = _relay.Port,
            SslMode = SslMode.Disable,
            MaxPoolSize = 1,
            MinPoolSize = 1,

            // The pool's reset would be a message of its own in the same round trip, and would be counted as a second exchange.
            NoResetOnClose = true,
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);

        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("one-turn", 4).ConfigureAwait(false);
        RoomId room = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(false);
        ChatStoreAppendResult poll = await _harness.Timeline
            .AppendMessageAsync(organization, _harness.Request(room, members[0]) with { Poll = new PollDraft(["yes", "no"], false, false, null) })
            .ConfigureAwait(false);
        _seed = new Seed(_relayed, organization, room, members[0], members[1], poll.Message!.Id, _harness.Now);
    }

    public async Task DisposeAsync()
    {
        if (_relayed is not null)
        {
            await _relayed.DisposeAsync().ConfigureAwait(false);
        }

        if (_relay is not null)
        {
            await _relay.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Theory]
    [MemberData(nameof(Reads))]
    public async Task OneBatchRead_TakesOneRoundTripAndOneSync(string name)
    {
        (int turns, int exchanges) = await this.MeasureAsync(s_reads[name]).ConfigureAwait(true);

        Assert.Equal((1, 1), (turns, exchanges));
    }

    [Fact]
    public async Task VoterList_TakesOneRoundTripForThePollAndOneForTheVoters()
    {
        PollVoterPage? page = null;

        (int turns, int exchanges) = await this.MeasureAsync(async s => page = await new PostgresPollStore(s.Data)
            .ListVotersAsync(s.Organization, s.Room, s.Member, s.Poll, 0, Guid.Empty, 10, s.Now)
            .ConfigureAwait(false)).ConfigureAwait(true);

        Assert.Equal(PollStoreStatus.Updated, page!.Status);
        Assert.Equal((2, 2), (turns, exchanges));
    }

    // These two hydrate their rows with a further statement, so they keep the explicit transaction and its ROLLBACK.
    [Fact]
    public async Task SyncAndHistory_KeepTheirTransaction()
    {
        (int emptySync, _) = await this.MeasureAsync(s => new PostgresRoomTimelineStore(s.Data).SyncRoomDeltaAsync(s.Organization, s.Room, s.Member, long.MaxValue, 50)).ConfigureAwait(true);
        (int fullSync, _) = await this.MeasureAsync(s => new PostgresRoomTimelineStore(s.Data).SyncRoomDeltaAsync(s.Organization, s.Room, s.Member, 0L, 50)).ConfigureAwait(true);
        (int history, _) = await this.MeasureAsync(s => new PostgresRoomTimelineStore(s.Data).GetRoomHistoryBeforeAsync(s.Organization, s.Room, s.Member, long.MaxValue, 50)).ConfigureAwait(true);

        Assert.Equal((2, 3, 3), (emptySync, fullSync, history));
    }

    // Measured on the second call, so that opening the connection and loading its types is not counted.
    private async Task<(int Turns, int Exchanges)> MeasureAsync(Func<Seed, Task> read)
    {
        await read(_seed).ConfigureAwait(false);
        _relay.Reset();
        await read(_seed).ConfigureAwait(false);
        return (_relay.Turns, _relay.Exchanges);
    }

    private sealed record Seed(
        NpgsqlDataSource Data,
        OrganizationId Organization,
        RoomId Room,
        MemberId Author,
        MemberId Member,
        MessageId Poll,
        DateTimeOffset Now);
}
