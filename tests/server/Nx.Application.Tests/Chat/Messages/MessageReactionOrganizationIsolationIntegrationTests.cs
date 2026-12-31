// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Cross-organization fail-closed evidence for reactions: organization A ids are invisible to organization B, and forced RLS hides organization A rows.</summary>
[Trait("Category", "Integration")]
public sealed class MessageReactionOrganizationIsolationIntegrationTests : IAsyncLifetime
{
    private const string Like = "\U0001F44D";

    private SendPathHarness _db = null!;
    private PostgresMessageReactionStore _store = null!;
    private RoomReactionService _service = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresMessageReactionStore(_db.Runtime);
        _service = new RoomReactionService(_db.RoomAccess, _store, new NoNotifier(), _db.Time, NullLogger.Instance);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task SetReaction_MessageIdFromOtherOrganization_ReturnsNotFoundAndWritesNothing()
    {
        (_, RoomId roomA, MessageId messageA, MemberId memberA, OrganizationId organizationB, MemberId memberB) = await this.SeedAsync().ConfigureAwait(true);
        long headBefore = await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", roomA.Value).ConfigureAwait(true);

        MessageReactionResult store = await _store.SetReactionAsync(organizationB, roomA, messageA, memberA, Like, _db.Now).ConfigureAwait(true);
        OpStatus service = await _service.SetReactionAsync(_db.Context(organizationB, memberB), roomA, messageA, Like).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.NotFound, store.Status);
        Assert.Equal(OpStatus.NotFound, service);
        await this.AssertUntouchedAsync(roomA, messageA, headBefore).ConfigureAwait(true);
    }

    [Fact]
    public async Task RemoveReaction_MessageIdFromOtherOrganization_ReturnsNotFoundAndDeletesNothing()
    {
        (OrganizationId organizationA, RoomId roomA, MessageId messageA, MemberId memberA, OrganizationId organizationB, MemberId memberB) = await this.SeedAsync().ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organizationA, roomA, messageA, memberA, Like, _db.Now).ConfigureAwait(true);
        long headBefore = await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", roomA.Value).ConfigureAwait(true);

        MessageReactionResult store = await _store.RemoveReactionAsync(organizationB, roomA, messageA, memberA, _db.Now).ConfigureAwait(true);
        OpStatus service = await _service.RemoveReactionAsync(_db.Context(organizationB, memberB), roomA, messageA).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.NotFound, store.Status);
        Assert.Equal(OpStatus.NotFound, service);
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE message_id = $1", messageA.Value).ConfigureAwait(true));
        Assert.Equal(headBefore, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", roomA.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetReaction_MemberFromOtherOrganizationSameRoomId_ReturnsNotFound()
    {
        (OrganizationId organizationA, RoomId roomA, MessageId messageA, _, _, MemberId memberB) = await this.SeedAsync().ConfigureAwait(true);
        long headBefore = await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", roomA.Value).ConfigureAwait(true);

        // Bound to organization A but acting as a member that only exists in organization B: the room_member join finds no row.
        MessageReactionResult store = await _store.SetReactionAsync(organizationA, roomA, messageA, memberB, Like, _db.Now).ConfigureAwait(true);

        Assert.Equal(MessageReactionStatus.NotFound, store.Status);
        await this.AssertUntouchedAsync(roomA, messageA, headBefore).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReactionTable_ForcedRls_OrganizationBSessionSeesZeroOfOrganizationAReactions()
    {
        (OrganizationId organizationA, RoomId roomA, MessageId messageA, MemberId memberA, OrganizationId organizationB, _) = await this.SeedAsync().ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organizationA, roomA, messageA, memberA, Like, _db.Now).ConfigureAwait(true);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_db.Runtime, organizationB).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM message_reaction", session.Connection, session.Transaction);
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(true))!);
        }

        NpgsqlConnection bare = await _db.Runtime.OpenConnectionAsync().ConfigureAwait(true);
        await using (bare.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM message_reaction", bare);
            try
            {
                Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(true))!);
            }
            catch (PostgresException)
            {
                // Failing closed is equally acceptable.
            }
        }

        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction").ConfigureAwait(true));
    }

    [Fact]
    public async Task AggregateQueryByMessageIds_OtherOrganizationSession_ReturnsNoRows()
    {
        (OrganizationId organizationA, RoomId roomA, MessageId messageA, MemberId memberA, OrganizationId organizationB, _) = await this.SeedAsync().ConfigureAwait(true);
        _ = await _store.SetReactionAsync(organizationA, roomA, messageA, memberA, Like, _db.Now).ConfigureAwait(true);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_db.Runtime, organizationB).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            // Organization A's id parameter under an organization B session: the predicate and forced RLS both exclude the rows.
            Assert.Equal(0, await CountRowsAsync(session, organizationA, messageA).ConfigureAwait(true));
            // Organization B's own id parameter: RLS alone excludes the rows.
            Assert.Equal(0, await CountRowsAsync(session, organizationB, messageA).ConfigureAwait(true));
        }

        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction WHERE message_id = $1", messageA.Value).ConfigureAwait(true));
    }

    private static async Task<int> CountRowsAsync(OrganizationDbSession session, OrganizationId organizationId, MessageId messageId)
    {
        using NpgsqlCommand cmd = new(MessageHydrationSql.ListReactionAggregatesForMessages, session.Connection, session.Transaction);
        _ = cmd.Parameters.AddWithValue(organizationId.Value);
        _ = cmd.Parameters.AddWithValue(new[] { messageId.Value });
        _ = cmd.Parameters.AddWithValue(Guid.Empty);
        int rows = 0;
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                rows++;
            }
        }

        return rows;
    }

    private async Task AssertUntouchedAsync(RoomId roomA, MessageId messageA, long headBefore)
    {
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_reaction").ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", messageA.Value).ConfigureAwait(true));
        Assert.Equal(headBefore, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", roomA.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT coalesce(max(last_seq), 0) FROM room WHERE id <> $1", roomA.Value).ConfigureAwait(true));
    }

    private async Task<(OrganizationId OrganizationA, RoomId RoomA, MessageId MessageA, MemberId MemberA, OrganizationId OrganizationB, MemberId MemberB)> SeedAsync()
    {
        (OrganizationId organizationA, List<MemberId> membersA) = await _db.SeedOrganizationAsync("rxisoa", 2).ConfigureAwait(false);
        (OrganizationId organizationB, List<MemberId> membersB) = await _db.SeedOrganizationAsync("rxisob", 2).ConfigureAwait(false);
        RoomId roomA = await _db.CreateChannelAsync(organizationA, RoomKind.PublicChannel, membersA[0], membersA).ConfigureAwait(false);
        _ = await _db.CreateChannelAsync(organizationB, RoomKind.PublicChannel, membersB[0], membersB).ConfigureAwait(false);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organizationA, _db.Request(roomA, membersA[0], "organization-a-private-text")).ConfigureAwait(false);
        return (organizationA, roomA, sent.Message!.Id, membersA[1], organizationB, membersB[0]);
    }

    private sealed class NoNotifier : IChatRealtimeNotifier
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(OrganizationId organizationId, MemberId memberId, RoomId roomId, RoomListChangeKind changeKind, long lastReadSeq = 0, int mentionCount = 0, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(OrganizationId organizationId, MemberId memberId, IReadOnlyList<ConversationLabelRecord> labels, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishContactsChangedAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default) => Task.CompletedTask;
    }
}
