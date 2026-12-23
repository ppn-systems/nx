// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests;

/// <summary>
/// Proves on PostgreSQL, relative to the already deferred <c>GetRoomAsync</c>, that reaction, edit and recall pay the pin once
/// and send their independent statements in batches instead of one round trip per statement.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class ChatMutationRoundTripIntegrationTests : IAsyncLifetime
{
    private const string ThumbsUp = "\U0001F44D";
    private const string Heart = "\u2764\uFE0F";

    private readonly ITestOutputHelper _output;

    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresRoomStore _rooms = null!;
    private PostgresMessageReactionStore _reactions = null!;
    private PostgresMessageMutationStore _mutations = null!;
    private PostgresMessagePinStore _pins = null!;

    public ChatMutationRoundTripIntegrationTests(ITestOutputHelper output) => _output = output;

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
        _rooms = new PostgresRoomStore(_relayed);
        _reactions = new PostgresMessageReactionStore(_relayed);
        _mutations = new PostgresMessageMutationStore(_relayed);
        _pins = new PostgresMessagePinStore(_relayed);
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
    public async Task SetReaction_Updated_TakesAtMostGetRoomTurnsPlusTwo()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-set").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        int baseline = await this.BaselineAsync(organization, room).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageReactionResult result = await _reactions.SetReactionAsync(organization, room, message.Id, members[1], i == 0 ? ThumbsUp : Heart, _harness.Now).ConfigureAwait(false);
            Assert.Equal(MessageReactionStatus.Updated, result.Status);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {baseline}, SetReaction = {turns}");

        Assert.True(turns <= baseline + 2, $"SetReaction took {turns} turns, GetRoom took {baseline}");
    }

    [Fact]
    public async Task RemoveReaction_Updated_TakesAtMostGetRoomTurnsPlusTwo()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-rem").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        int baseline = await this.BaselineAsync(organization, room).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageReactionResult result = i == 0
                ? await _reactions.SetReactionAsync(organization, room, message.Id, members[1], ThumbsUp, _harness.Now).ConfigureAwait(false)
                : await _reactions.RemoveReactionAsync(organization, room, message.Id, members[1], _harness.Now).ConfigureAwait(false);
            Assert.Equal(MessageReactionStatus.Updated, result.Status);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {baseline}, RemoveReaction = {turns}");

        Assert.True(turns <= baseline + 2, $"RemoveReaction took {turns} turns, GetRoom took {baseline}");
    }

    [Fact]
    public async Task SetReaction_NoOp_TakesAtMostGetRoomTurnsPlusOne()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-noop").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        int baseline = await this.BaselineAsync(organization, room).ConfigureAwait(true);
        long lastSeqAfterFirst = 0;

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageReactionResult result = await _reactions.SetReactionAsync(organization, room, message.Id, members[1], ThumbsUp, _harness.Now).ConfigureAwait(false);
            if (i == 0)
            {
                Assert.Equal(MessageReactionStatus.Updated, result.Status);
                lastSeqAfterFirst = await _harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(false);
            }
            else
            {
                Assert.Equal(MessageReactionStatus.NoOp, result.Status);
            }
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {baseline}, NoOp SetReaction = {turns}");

        long lastSeqAfterSecond = await _harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true);
        Assert.Equal(lastSeqAfterFirst, lastSeqAfterSecond);
        Assert.True(turns <= baseline + 1, $"NoOp SetReaction took {turns} turns, GetRoom took {baseline}");
    }

    [Fact]
    public async Task EditMessage_TakesAtMostGetRoomTurnsPlusTwo()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-edit").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        int baseline = await this.BaselineAsync(organization, room).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageMutationResult result = await _mutations.EditMessageAsync(organization, room, message.Id, members[0], "edit-" + i, _harness.Now).ConfigureAwait(false);
            Assert.Equal(MessageMutationStatus.Updated, result.Status);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {baseline}, EditMessage = {turns}");

        Assert.True(turns <= baseline + 2, $"EditMessage took {turns} turns, GetRoom took {baseline}");
    }

    [Fact]
    public async Task RecallMessage_NoMentionsNoAttachment_TakesAtMostGetRoomTurnsPlusThree()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-recall").ConfigureAwait(true);
        MessageRecord[] messages =
        [
            await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true),
            await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true),
        ];
        int baseline = await this.BaselineAsync(organization, room).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageMutationResult result = await _mutations
                .RecallMessageAsync(organization, room, messages[i].Id, members[0], canRecallOwn: true, canRemoveOthers: false, ChatDomainPolicy.AuthorRecallWindow, _harness.Now)
                .ConfigureAwait(false);
            Assert.Equal(MessageMutationStatus.Updated, result.Status);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {baseline}, RecallMessage = {turns}");

        // begin, allocate+pin, lock, recall batch, outbox delete, commit.
        Assert.True(turns <= baseline + 3, $"RecallMessage took {turns} turns, GetRoom took {baseline}");
    }

    [Fact]
    public async Task ReactionAndEdit_ResultsMatchTheStoredState()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-state").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);

        MessageReactionResult reacted = await _reactions.SetReactionAsync(organization, room, message.Id, members[1], ThumbsUp, _harness.Now).ConfigureAwait(true);
        Assert.Equal(MessageReactionStatus.Updated, reacted.Status);
        MessageRecord afterReaction = Assert.IsType<MessageRecord>(reacted.Message);
        Assert.Equal(await _harness.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", message.Id.Value).ConfigureAwait(true), afterReaction.ModSeq);
        MessageReactionSummary chip = Assert.Single(afterReaction.Reactions);
        Assert.Equal(1, chip.Count);
        Assert.False(chip.ReactedByMe);

        MessageMutationResult edited = await _mutations.EditMessageAsync(organization, room, message.Id, members[0], "edited body", _harness.Now).ConfigureAwait(true);
        Assert.Equal(MessageMutationStatus.Updated, edited.Status);
        MessageRecord afterEdit = Assert.IsType<MessageRecord>(edited.Message);
        Assert.Equal(await _harness.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", message.Id.Value).ConfigureAwait(true), afterEdit.ModSeq);
        Assert.Equal(await _harness.AdminScalarAsync<string>("SELECT body FROM message WHERE id = $1", message.Id.Value).ConfigureAwait(true), afterEdit.Body);
        Assert.Equal("edited body", afterEdit.Body);
        _ = Assert.Single(afterEdit.Reactions);
    }

    [Fact]
    public async Task PinMessage_Updated_TakesAtMostGetRoomTurnsPlusOne()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-pin").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        int baseline = await this.BaselineAsync(organization, room).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageRecord? result = (await _pins.SetMessagePinnedAsync(organization, room, message.Id, members[0], isPinned: true, _harness.Now).ConfigureAwait(false))?.Message;
            Assert.NotNull(result);
            _ = Assert.NotNull(result.PinnedAt);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {baseline}, Pin = {turns}");

        Assert.True(turns <= baseline + 1, $"Pin took {turns} turns, GetRoom took {baseline}");
    }

    [Fact]
    public async Task UnpinMessage_Updated_TakesAtMostGetRoomTurnsPlusOne()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-unpin").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        int baseline = await this.BaselineAsync(organization, room).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageRecord? result = (await _pins.SetMessagePinnedAsync(organization, room, message.Id, members[0], isPinned: i == 0, _harness.Now).ConfigureAwait(false))?.Message;
            Assert.NotNull(result);
            Assert.Equal(i == 0, result.PinnedAt is not null);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {baseline}, Unpin = {turns}");

        Assert.True(turns <= baseline + 1, $"Unpin took {turns} turns, GetRoom took {baseline}");
    }

    [Fact]
    public async Task PinMessage_UnknownMessage_TakesAtMostGetRoomTurnsPlusOneAndConsumesNoSeq()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-pin-miss").ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        MessageId unknown = new(Guid.CreateVersion7());
        int baseline = await this.BaselineAsync(organization, room).ConfigureAwait(true);
        long before = 0;
        long after = 0;

        int turns = await this.MeasureSecondAsync(async i =>
        {
            if (i == 1)
            {
                before = await _harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(false);
            }

            MessageRecord? result = (await _pins.SetMessagePinnedAsync(organization, room, unknown, members[0], isPinned: true, _harness.Now).ConfigureAwait(false))?.Message;
            Assert.Null(result);
        }).ConfigureAwait(true);
        after = await _harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true);
        _output.WriteLine($"turns: GetRoom = {baseline}, PinMiss = {turns}");

        Assert.True(turns <= baseline + 1, $"Pin miss took {turns} turns, GetRoom took {baseline}");
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task PinMessage_ResultMatchesTheStoredState()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-pin-state").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        MessageReactionResult reacted = await _reactions.SetReactionAsync(organization, room, message.Id, members[1], ThumbsUp, _harness.Now).ConfigureAwait(true);
        Assert.Equal(MessageReactionStatus.Updated, reacted.Status);

        MessageRecord? pinned = (await _pins.SetMessagePinnedAsync(organization, room, message.Id, members[0], isPinned: true, _harness.Now).ConfigureAwait(true))?.Message;

        MessageRecord result = Assert.IsType<MessageRecord>(pinned);
        Assert.Equal(await _harness.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", message.Id.Value).ConfigureAwait(true), result.ModSeq);
        _ = Assert.NotNull(result.PinnedAt);
        MessageReactionSummary chip = Assert.Single(result.Reactions);
        Assert.Equal(1, chip.Count);
        Assert.False(chip.ReactedByMe);
    }

    private async Task<(OrganizationId Organization, RoomId Room, List<MemberId> Members)> SeedAsync(string slug)
    {
        (OrganizationId organization, List<MemberId> pool) = await _harness.SeedOrganizationAsync(slug, 4).ConfigureAwait(false);
        RoomId room = await _harness.CreateChannelAsync(organization, RoomKind.PrivateChannel, pool[0], pool).ConfigureAwait(false);
        return (organization, room, pool);
    }

    private async Task<MessageRecord> AppendAsync(OrganizationId organization, RoomId room, MemberId sender)
    {
        ChatStoreAppendResult result = await _harness.Timeline.AppendMessageAsync(organization, _harness.Request(room, sender)).ConfigureAwait(false);
        return result.Message!;
    }

    private async Task<int> BaselineAsync(OrganizationId organization, RoomId room)
    {
        _ = await _rooms.GetRoomAsync(organization, room).ConfigureAwait(false);
        _relay.Reset();
        _ = await _rooms.GetRoomAsync(organization, room).ConfigureAwait(false);
        Assert.True(_relay.Turns > 0);
        return _relay.Turns;
    }

    /// <summary>Runs <paramref name="call"/> once as a warm-up (<c>0</c>) and once measured (<c>1</c>); each case alternates state so the measured call is a real change.</summary>
    private async Task<int> MeasureSecondAsync(Func<int, Task> call)
    {
        await call(0).ConfigureAwait(false);
        _relay.Reset();
        await call(1).ConfigureAwait(false);
        return _relay.Turns;
    }
}
