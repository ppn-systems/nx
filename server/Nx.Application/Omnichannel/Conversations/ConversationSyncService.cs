// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Conversations;

/// <summary>Omnichannel conversation synchronization service. Permissions and visibility are re-checked for every operation.</summary>
public sealed class ConversationSyncService : IConversationSyncService
{
    private const int DefaultPageSize = 100;
    private const int MaxPageSize = 200;

    private readonly IConversationStore _conversations;
    private readonly IChannelMessageStore _messages;
    private readonly IGroupParticipantStore _participants;
    private readonly CallerAccessGuard _guard;

    /// <summary>Initializes a new <see cref="ConversationSyncService"/>.</summary>
    public ConversationSyncService(
        IConversationStore conversations,
        IChannelMessageStore messages,
        IGroupParticipantStore participants,
        CallerAccessGuard guard)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(participants);
        ArgumentNullException.ThrowIfNull(guard);

        _conversations = conversations;
        _messages = messages;
        _participants = participants;
        _guard = guard;
    }

    /// <inheritdoc />
    public async Task<SyncConversationsResult> SyncConversationsAsync(RequestContext context, int limit, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new SyncConversationsResult(gate, []);
        }

        IReadOnlyList<ConversationSummary> conversations = await _conversations
            .ListConversationsForMemberAsync(
                context.OrganizationId,
                context.MemberId,
                ClampPage(limit),
                !context.Permissions.SeesEveryConversation(),
                ct)
            .ConfigureAwait(false);
        return new SyncConversationsResult(OpStatus.Ok, conversations);
    }

    /// <inheritdoc />
    public async Task<GetConversationResult> GetConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new GetConversationResult(gate, null);
        }

        // The summary read does not check who may see the conversation, so the guard is asked first.
        if (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false) is null)
        {
            return new GetConversationResult(OpStatus.NotFound, null);
        }

        ConversationSummary? summary = await _conversations
            .GetConversationSummaryAsync(context.OrganizationId, context.MemberId, conversationId, ct)
            .ConfigureAwait(false);
        return new GetConversationResult(summary is null ? OpStatus.NotFound : OpStatus.Ok, summary);
    }

    /// <inheritdoc />
    public async Task<SyncConversationResult> SyncConversationAsync(
        RequestContext context,
        Guid conversationId,
        long afterModSeq,
        int limit,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new SyncConversationResult(gate, 0, false, []);
        }

        if (afterModSeq < 0)
        {
            return new SyncConversationResult(OpStatus.Invalid, 0, false, []);
        }

        ConversationRecord? conversation = (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false))?.Conversation;
        if (conversation is null)
        {
            return new SyncConversationResult(OpStatus.NotFound, 0, false, []);
        }

        int page = ClampPage(limit);
        if (afterModSeq == 0)
        {
            // A client without a cursor holds nothing that can be stale: it reads the newest page and stands at the
            // conversation's cursor, which was read before the rows, so a change in between is asked for again.
            IReadOnlyList<ChannelMessageRecord> newest = await _messages
                .GetOlderMessagesAsync(context.OrganizationId, conversationId, long.MaxValue, page, ct)
                .ConfigureAwait(false);
            return new SyncConversationResult(OpStatus.Ok, conversation.LastModSeq, false, newest);
        }

        IReadOnlyList<ChannelMessageRecord> rows = await _messages
            .GetChangedMessagesAsync(context.OrganizationId, conversationId, afterModSeq, page + 1, ct)
            .ConfigureAwait(false);

        bool limited = rows.Count > page;
        List<ChannelMessageRecord> messages = new(Math.Min(rows.Count, page));
        for (int i = 0; i < rows.Count && i < page; i++)
        {
            messages.Add(rows[i]);
        }

        long cursor = messages.Count > 0 ? messages[^1].ModSeq : afterModSeq;
        return new SyncConversationResult(OpStatus.Ok, cursor, limited, messages);
    }

    /// <inheritdoc />
    public async Task<GroupParticipantsResult> GetGroupParticipantsAsync(RequestContext context, Guid conversationId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new GroupParticipantsResult(gate, 0, false, []);
        }

        if (conversationId == Guid.Empty)
        {
            return new GroupParticipantsResult(OpStatus.Invalid, 0, false, []);
        }

        ConversationRecord? conversation = (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false))?.Conversation;
        if (conversation is null)
        {
            return new GroupParticipantsResult(OpStatus.NotFound, 0, false, []);
        }

        if (!ConversationOutboundPolicy.IsGroup(conversation.Kind))
        {
            return new GroupParticipantsResult(OpStatus.Invalid, 0, false, []);
        }

        IReadOnlyList<GroupParticipant> rows = await _participants
            .ListAsync(context.OrganizationId, conversationId, GroupParticipant.MaxListed + 1, ct)
            .ConfigureAwait(false);

        bool truncated = rows.Count > GroupParticipant.MaxListed;
        List<GroupParticipant> participants = new(Math.Min(rows.Count, GroupParticipant.MaxListed));
        for (int i = 0; i < rows.Count && i < GroupParticipant.MaxListed; i++)
        {
            participants.Add(rows[i]);
        }

        return new GroupParticipantsResult(OpStatus.Ok, conversation.GroupMemberCount, truncated, participants);
    }

    private static int ClampPage(int limit) => limit <= 0 ? DefaultPageSize : Math.Min(limit, MaxPageSize);
}
