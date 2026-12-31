// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Messages;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat;
using Nx.Domain.Chat.Contacts;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages;

/// <summary>Cross-organization fail-closed evidence: a message id of organization A is invisible to organization B's edit and recall.</summary>
[Trait("Category", "Integration")]
public sealed class MessageActionOrganizationIsolationIntegrationTests : IAsyncLifetime
{
    private const string Body = "organization-a-private-text";

    private SendPathHarness _db = null!;
    private PostgresMessageMutationStore _store = null!;
    private RoomMessageActionService _service = null!;

    public async Task InitializeAsync()
    {
        _db = await SendPathHarness.StartAsync().ConfigureAwait(false);
        _store = new PostgresMessageMutationStore(_db.Runtime);
        _service = new RoomMessageActionService(_db.RoomAccess, _store, new NoNotifier(), _db.Time, NullLogger.Instance);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task EditMessage_MessageIdFromOtherOrganization_ReturnsNotFoundAndDoesNotChangeRow()
    {
        (OrganizationId organizationA, RoomId roomA, MessageId messageA, MemberId authorA, OrganizationId organizationB, MemberId memberB) = await this.SeedAsync().ConfigureAwait(true);
        long headBefore = await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", roomA.Value).ConfigureAwait(true);

        MessageMutationResult store = await _store.EditMessageAsync(organizationB, roomA, messageA, authorA, "hijack", _db.Now).ConfigureAwait(true);
        OpStatus service = await _service.EditMessageAsync(this.Context(organizationB, memberB), roomA, messageA, "hijack").ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.NotFound, store.Status);
        Assert.Equal(OpStatus.NotFound, service);
        await this.AssertUntouchedAsync(roomA, messageA, headBefore).ConfigureAwait(true);
        Assert.NotEqual(organizationA, organizationB);
    }

    [Fact]
    public async Task RecallMessage_MessageIdFromOtherOrganization_ReturnsNotFoundAndDoesNotChangeRow()
    {
        (_, RoomId roomA, MessageId messageA, MemberId authorA, OrganizationId organizationB, MemberId memberB) = await this.SeedAsync().ConfigureAwait(true);
        long headBefore = await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", roomA.Value).ConfigureAwait(true);

        MessageMutationResult store = await _store
            .RecallMessageAsync(organizationB, roomA, messageA, authorA, true, true, ChatDomainPolicy.AuthorRecallWindow, _db.Now)
            .ConfigureAwait(true);
        OpStatus service = await _service.RecallMessageAsync(this.Context(organizationB, memberB), roomA, messageA).ConfigureAwait(true);

        Assert.Equal(MessageMutationStatus.NotFound, store.Status);
        Assert.Equal(OpStatus.NotFound, service);
        await this.AssertUntouchedAsync(roomA, messageA, headBefore).ConfigureAwait(true);
    }

    private async Task AssertUntouchedAsync(RoomId roomA, MessageId messageA, long headBefore)
    {
        Assert.Equal(Body, await _db.AdminScalarAsync<string>("SELECT body FROM message WHERE id = $1", messageA.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT mod_seq FROM message WHERE id = $1", messageA.Value).ConfigureAwait(true));
        Assert.Equal(headBefore, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", roomA.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE recalled_at IS NOT NULL OR edited_at IS NOT NULL").ConfigureAwait(true));
        // Organization B's own room was never touched: its head is still 0.
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT coalesce(max(last_seq), 0) FROM room WHERE id <> $1", roomA.Value).ConfigureAwait(true));
    }

    private async Task<(OrganizationId OrganizationA, RoomId RoomA, MessageId MessageA, MemberId AuthorA, OrganizationId OrganizationB, MemberId MemberB)> SeedAsync()
    {
        (OrganizationId organizationA, List<MemberId> membersA) = await _db.SeedOrganizationAsync("isoa", 2).ConfigureAwait(false);
        (OrganizationId organizationB, List<MemberId> membersB) = await _db.SeedOrganizationAsync("isob", 2).ConfigureAwait(false);
        RoomId roomA = await _db.CreateChannelAsync(organizationA, RoomKind.PublicChannel, membersA[0], membersA).ConfigureAwait(false);
        _ = await _db.CreateChannelAsync(organizationB, RoomKind.PublicChannel, membersB[0], membersB).ConfigureAwait(false);
        ChatStoreAppendResult sent = await _db.Timeline.AppendMessageAsync(organizationA, _db.Request(roomA, membersA[0], Body)).ConfigureAwait(false);
        return (organizationA, roomA, sent.Message!.Id, membersA[0], organizationB, membersB[0]);
    }

    private RequestContext Context(OrganizationId organization, MemberId member) => _db.Context(organization, member);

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
