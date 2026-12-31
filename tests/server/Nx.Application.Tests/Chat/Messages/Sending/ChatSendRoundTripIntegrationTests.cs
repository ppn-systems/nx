// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>
/// Proves on PostgreSQL that a chat send costs a constant number of client-to-server turns that does not depend on room size or
/// mention count, and that the room lock is taken only after the pre-lock idempotency lookup.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class ChatSendRoundTripIntegrationTests : IAsyncLifetime
{
    // The idempotency lookup (with the tenant pin), the locked read, the write and the commit.
    private const int TurnsPerPlainSend = 4;

    private readonly ITestOutputHelper _output;

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresRoomTimelineStore _timeline = null!;

    public ChatSendRoundTripIntegrationTests(ITestOutputHelper output) => _output = output;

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
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);
        _timeline = new PostgresRoomTimelineStore(_relayed);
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

    [Fact]
    public async Task AppendMessage_TurnCount_IsIndependentOfMembersAndMentions()
    {
        (OrganizationId organization, List<MemberId> pool) = await _harness.SeedOrganizationAsync("rt-ind", 60).ConfigureAwait(true);
        RoomId small = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, pool[0], [.. pool.Take(5)]).ConfigureAwait(true);
        RoomId large = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, pool[0], pool).ConfigureAwait(true);

        _ = await this.WarmAsync(organization, small, pool[0]).ConfigureAwait(true);
        _ = await this.WarmAsync(organization, large, pool[0]).ConfigureAwait(true);

        int smallTurns = await this.MeasureAsync(organization, _harness.Request(small, pool[0])).ConfigureAwait(true);
        int largeTurns = await this.MeasureAsync(organization, _harness.Request(large, pool[0], mentions: [.. pool.Skip(1).Take(20)])).ConfigureAwait(true);
        _output.WriteLine($"turns: 5 members/no mention = {smallTurns}, 60 members/20 mentions = {largeTurns}");

        Assert.True(smallTurns > 0);
        Assert.Equal(smallTurns, largeTurns);
        Assert.Equal(2L, await _harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", large.Value).ConfigureAwait(true));
        Assert.Equal(20L, await _harness.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE room_id = $1", large.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_TurnCount_IsFour_AndReplyAddsNone()
    {
        (OrganizationId organization, List<MemberId> pool) = await _harness.SeedOrganizationAsync("rt-six", 8).ConfigureAwait(true);
        RoomId room = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, pool[0], pool).ConfigureAwait(true);
        MessageId target = await this.WarmAsync(organization, room, pool[1]).ConfigureAwait(true);

        int plain = await this.MeasureAsync(organization, _harness.Request(room, pool[0])).ConfigureAwait(true);
        int reply = await this.MeasureAsync(organization, _harness.Request(room, pool[0], replyTo: target)).ConfigureAwait(true);
        _output.WriteLine($"turns: plain = {plain}, reply = {reply}");

        Assert.Equal(TurnsPerPlainSend, plain);
        Assert.Equal(plain, reply);
    }

    [Fact]
    public async Task AppendMessage_DuplicatePreLookup_StillReturnsBeforeTakingTheLock()
    {
        (OrganizationId organization, List<MemberId> pool) = await _harness.SeedOrganizationAsync("rt-dup", 4).ConfigureAwait(true);
        RoomId room = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, pool[0], pool).ConfigureAwait(true);
        _ = await this.WarmAsync(organization, room, pool[0]).ConfigureAwait(true);

        Guid clientId = Guid.CreateVersion7();
        ChatStoreAppendResult first = await _timeline.AppendMessageAsync(organization, _harness.Request(room, pool[0], "once", clientId)).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, first.Status);
        long lastSeq = await _harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true);

        _relay.Reset();
        ChatStoreAppendResult second = await _timeline.AppendMessageAsync(organization, _harness.Request(room, pool[0], "again", clientId)).ConfigureAwait(true);
        int turns = _relay.Turns;
        _output.WriteLine($"turns: duplicate = {turns}");

        Assert.Equal(ChatStoreAppendStatus.Duplicate, second.Status);
        // The lookup (with the pin), its mentions and the rollback.
        Assert.Equal(3, turns);
        Assert.Equal(lastSeq, await _harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
    }

    // Without a client id there is no lookup to carry the pin, so it goes on its own.
    [Fact]
    public async Task AppendMessage_WithoutAClientMessageId_PinsOnItsOwnAndAppends()
    {
        (OrganizationId organization, List<MemberId> pool) = await _harness.SeedOrganizationAsync("rt-noid", 4).ConfigureAwait(true);
        RoomId room = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, pool[0], pool).ConfigureAwait(true);
        _ = await this.WarmAsync(organization, room, pool[0]).ConfigureAwait(true);

        int turns = await this.MeasureAsync(organization, _harness.Request(room, pool[0]) with { ClientMessageId = null }).ConfigureAwait(true);

        Assert.Equal(TurnsPerPlainSend, turns);
    }

    private async Task<MessageId> WarmAsync(OrganizationId organization, RoomId room, MemberId sender)
    {
        ChatStoreAppendResult warm = await _timeline.AppendMessageAsync(organization, _harness.Request(room, sender, "warm-up")).ConfigureAwait(false);
        Assert.Equal(ChatStoreAppendStatus.Appended, warm.Status);
        return warm.Message!.Id;
    }

    private async Task<int> MeasureAsync(OrganizationId organization, ChatStoreAppendRequest request)
    {
        _relay.Reset();
        ChatStoreAppendResult result = await _timeline.AppendMessageAsync(organization, request).ConfigureAwait(false);
        int turns = _relay.Turns;
        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        return turns;
    }
}
