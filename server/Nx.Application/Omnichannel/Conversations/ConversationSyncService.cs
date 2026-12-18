// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;

namespace Nx.Application.Omnichannel.Conversations;

/// <summary>Omnichannel conversation synchronization service. Permissions and visibility are re-checked for every operation.</summary>
public sealed class ConversationSyncService : IConversationSyncService
{
    private const int DefaultPageSize = 100;
    private const int MaxPageSize = 200;

    private readonly IConversationStore _conversations;
    private readonly IMessageStore _messages;
    private readonly CallerAccessGuard _guard;

    /// <summary>Initializes a new <see cref="ConversationSyncService"/>.</summary>
    public ConversationSyncService(
        IConversationStore conversations,
        IMessageStore messages,
        CallerAccessGuard guard)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(guard);

        _conversations = conversations;
        _messages = messages;
        _guard = guard;
    }

    /// <inheritdoc />
    public async Task<SyncOmniConversationsResult> SyncConversationsAsync(RequestContext context, int limit, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new SyncOmniConversationsResult(gate, []);
        }

        IReadOnlyList<OmniConversationSummary> conversations = await _conversations
            .ListConversationsForMemberAsync(
                context.OrganizationId,
                context.MemberId,
                ClampPage(limit),
                _guard.AppliesVisibility(context),
                ct)
            .ConfigureAwait(false);
        return new SyncOmniConversationsResult(OpStatus.Ok, conversations);
    }

    /// <inheritdoc />
    public async Task<SyncOmniConversationResult> SyncConversationAsync(
        RequestContext context,
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new SyncOmniConversationResult(gate, conversationId, 0, false, []);
        }

        if (afterSeq < 0)
        {
            return new SyncOmniConversationResult(OpStatus.Invalid, conversationId, 0, false, []);
        }

        OmniConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null || !await _guard.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return new SyncOmniConversationResult(OpStatus.NotFound, conversationId, 0, false, []);
        }

        int page = ClampPage(limit);
        IReadOnlyList<OmniMessageRecord> rows = await _messages
            .GetConversationMessagesAsync(context.OrganizationId, conversationId, afterSeq, page + 1, ct)
            .ConfigureAwait(false);

        bool limited = rows.Count > page;
        List<OmniMessageRecord> messages = new(Math.Min(rows.Count, page));
        for (int i = 0; i < rows.Count && i < page; i++)
        {
            messages.Add(rows[i]);
        }

        return new SyncOmniConversationResult(OpStatus.Ok, conversationId, conversation.LastSeq, limited, messages);
    }

    private static int ClampPage(int limit) => limit <= 0 ? DefaultPageSize : Math.Min(limit, MaxPageSize);
}
