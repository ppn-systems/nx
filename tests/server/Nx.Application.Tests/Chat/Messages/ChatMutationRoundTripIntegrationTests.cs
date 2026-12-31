// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;
using Xunit.Abstractions;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>
/// Proves on PostgreSQL that reaction, edit, recall and pin pay the tenant pin once and send their independent statements in
/// batches instead of one round trip per statement.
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
    public async Task SetReaction_Updated_TakesAtMostFourTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-set").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageReactionResult result = await _reactions.SetReactionAsync(organization, room, message.Id, members[1], i == 0 ? ThumbsUp : Heart, _harness.Now).ConfigureAwait(false);
            Assert.Equal(MessageReactionStatus.Updated, result.Status);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: SetReaction = {turns}");

        Assert.True(turns <= 4, $"SetReaction took {turns} turns");
    }

    [Fact]
    public async Task RemoveReaction_Updated_TakesAtMostFourTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-rem").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageReactionResult result = i == 0
                ? await _reactions.SetReactionAsync(organization, room, message.Id, members[1], ThumbsUp, _harness.Now).ConfigureAwait(false)
                : await _reactions.RemoveReactionAsync(organization, room, message.Id, members[1], _harness.Now).ConfigureAwait(false);
            Assert.Equal(MessageReactionStatus.Updated, result.Status);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: RemoveReaction = {turns}");

        Assert.True(turns <= 4, $"RemoveReaction took {turns} turns");
    }

    [Fact]
    public async Task SetReaction_NoOp_TakesAtMostThreeTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-noop").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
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
        _output.WriteLine($"turns: NoOp SetReaction = {turns}");

        long lastSeqAfterSecond = await _harness.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true);
        Assert.Equal(lastSeqAfterFirst, lastSeqAfterSecond);
        Assert.True(turns <= 3, $"NoOp SetReaction took {turns} turns");
    }

    [Fact]
    public async Task EditMessage_TakesAtMostFourTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-edit").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageMutationResult result = await _mutations.EditMessageAsync(organization, room, message.Id, members[0], "edit-" + i, _harness.Now).ConfigureAwait(false);
            Assert.Equal(MessageMutationStatus.Updated, result.Status);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: EditMessage = {turns}");

        Assert.True(turns <= 4, $"EditMessage took {turns} turns");
    }

    [Fact]
    public async Task RecallMessage_NoMentionsNoAttachment_TakesAtMostFiveTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-recall").ConfigureAwait(true);
        MessageRecord[] messages =
        [
            await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true),
            await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true),
        ];

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageMutationResult result = await _mutations
                .RecallMessageAsync(organization, room, messages[i].Id, members[0], canRecallOwn: true, canRemoveOthers: false, ChatDomainPolicy.AuthorRecallWindow, _harness.Now)
                .ConfigureAwait(false);
            Assert.Equal(MessageMutationStatus.Updated, result.Status);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: RecallMessage = {turns}");

        // begin, allocate+pin, lock, recall batch, outbox delete, commit.
        Assert.True(turns <= 5, $"RecallMessage took {turns} turns");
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
    public async Task PinMessage_Updated_TakesAtMostThreeTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-pin").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageRecord? result = (await _pins.SetMessagePinnedAsync(organization, room, message.Id, members[0], isPinned: true, _harness.Now).ConfigureAwait(false))?.Message;
            Assert.NotNull(result);
            _ = Assert.NotNull(result.PinnedAt);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: Pin = {turns}");

        Assert.True(turns <= 3, $"Pin took {turns} turns");
    }

    [Fact]
    public async Task UnpinMessage_Updated_TakesAtMostThreeTurns()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-unpin").ConfigureAwait(true);
        MessageRecord message = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);

        int turns = await this.MeasureSecondAsync(async i =>
        {
            MessageRecord? result = (await _pins.SetMessagePinnedAsync(organization, room, message.Id, members[0], isPinned: i == 0, _harness.Now).ConfigureAwait(false))?.Message;
            Assert.NotNull(result);
            Assert.Equal(i == 0, result.PinnedAt is not null);
        }).ConfigureAwait(true);
        _output.WriteLine($"turns: Unpin = {turns}");

        Assert.True(turns <= 3, $"Unpin took {turns} turns");
    }

    [Fact]
    public async Task PinMessage_UnknownMessage_TakesAtMostThreeTurnsAndConsumesNoSeq()
    {
        (OrganizationId organization, RoomId room, List<MemberId> members) = await this.SeedAsync("mr-pin-miss").ConfigureAwait(true);
        _ = await this.AppendAsync(organization, room, members[0]).ConfigureAwait(true);
        MessageId unknown = new(Guid.CreateVersion7());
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
        _output.WriteLine($"turns: PinMiss = {turns}");

        Assert.True(turns <= 3, $"Pin miss took {turns} turns");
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

    /// <summary>Runs <paramref name="call"/> once as a warm-up (<c>0</c>) and once measured (<c>1</c>); each case alternates state so the measured call is a real change.</summary>
    private async Task<int> MeasureSecondAsync(Func<int, Task> call)
    {
        await call(0).ConfigureAwait(false);
        _relay.Reset();
        await call(1).ConfigureAwait(false);
        return _relay.Turns;
    }
}
