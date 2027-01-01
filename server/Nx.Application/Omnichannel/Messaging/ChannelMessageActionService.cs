// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Application.Omnichannel.Messaging;

/// <summary>
/// Provider-visible omnichannel message actions (reaction, recall, seen). Permissions are re-checked for every
/// operation. Seen throttle state lives in this instance, so exactly one instance must exist per process.
/// </summary>
public sealed class ChannelMessageActionService : IChannelMessageActionService
{
    /// <summary>Minimum spacing of seen commands per conversation.</summary>
    public static readonly TimeSpan SeenThrottle = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan s_ephemeralLifetime = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_recallLifetime = TimeSpan.FromSeconds(60);
    private const int MaxThrottleEntries = 20_000;

    private readonly IConversationStore _conversations;
    private readonly IChannelMessageStore _messages;
    private readonly IReactionJobStore _actions;
    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _seenSent = new();

    /// <summary>Initializes a new <see cref="ChannelMessageActionService"/>.</summary>
    public ChannelMessageActionService(
        IConversationStore conversations,
        IChannelMessageStore messages,
        IReactionJobStore actions,
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        CallerAccessGuard guard,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);

        _conversations = conversations;
        _messages = messages;
        _actions = actions;
        _accounts = accounts;
        _commands = commands;
        _guard = guard;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ReactMessageAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        Reaction reaction,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        // Zalo.Net exposes no way to remove a reaction, so "None" is refused.
        if (conversationId == Guid.Empty || messageId == Guid.Empty || !Enum.IsDefined(reaction) || reaction == Reaction.None)
        {
            return OpStatus.Invalid;
        }

        ConversationRecord? conversation = (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false))?.Conversation;
        if (conversation is null)
        {
            return OpStatus.NotFound;
        }

        if (!CallerAccessGuard.IsAssignee(conversation, context) && !CallerAccessGuard.HasAssign(context))
        {
            return OpStatus.Forbidden;
        }

        ChannelMessageRecord? message = await _messages.GetMessageAsync(context.OrganizationId, messageId, ct).ConfigureAwait(false);
        if (message is null || message.ConversationId != conversationId)
        {
            return OpStatus.NotFound;
        }

        if (message.Direction == MessageDirection.InternalNote || message.RecalledAt is not null || !OutboundMessageRules.HasProviderIds(message))
        {
            return OpStatus.Invalid;
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        if (account.State != ChannelAccountState.Active)
        {
            return OpStatus.Unavailable;
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(conversation.Kind, ChannelCapabilitiesTable.For(account.Kind), AgentOutboundAction.Reaction))
        {
            return OpStatus.Invalid;
        }

        EnqueueReactionResult? queued = await _actions
            .EnqueueReactionAsync(context.OrganizationId, conversationId, messageId, context.MemberId, reaction, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return queued is null ? OpStatus.NotFound : OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> RecallMessageAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty || messageId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        ConversationRecord? conversation = (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false))?.Conversation;
        if (conversation is null)
        {
            return OpStatus.NotFound;
        }

        ChannelMessageRecord? message = await _messages.GetMessageAsync(context.OrganizationId, messageId, ct).ConfigureAwait(false);
        if (message is null || message.ConversationId != conversationId)
        {
            return OpStatus.NotFound;
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(conversation.Kind, ChannelCapabilitiesTable.For(account.Kind), AgentOutboundAction.Recall))
        {
            return OpStatus.Invalid;
        }

        DateTimeOffset now = _time.GetUtcNow();
        RecallDecision decision = OutboundRecallPolicy.Decide(
            new RecallSubject(
                message.Direction,
                message.SenderMemberId,
                message.DeliveryState,
                OutboundMessageRules.HasProviderIds(message),
                message.CreatedAt,
                message.RecalledAt),
            ChannelCapabilitiesTable.For(account.Kind),
            context.MemberId.Value,
            CallerAccessGuard.HasAssign(context),
            now);
        if (decision == RecallDecision.AlreadyRecalled)
        {
            return OpStatus.Ok;
        }

        if (decision != RecallDecision.Allowed)
        {
            return Map(decision);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return OpStatus.Unavailable;
        }

        // Provider ids only (thread, message, client message); never the message body.
        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = ConnectorCommandKind.Recall,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = BuildThreadPayload(conversation.ProviderThreadId, conversation.Kind, message.ProviderMessageId, message.ProviderCliMessageId),
                ExpiresAt = now.Add(s_recallLifetime),
            },
            ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    private static OpStatus Map(RecallDecision decision)
        => decision switch
        {
            RecallDecision.Allowed or RecallDecision.AlreadyRecalled => OpStatus.Ok,
            RecallDecision.NotAuthorised => OpStatus.Forbidden,
            RecallDecision.NotDelivered => OpStatus.Conflict,
            RecallDecision.ChannelUnsupported or RecallDecision.NotRecallable or RecallDecision.WindowExpired => OpStatus.Invalid,
            _ => OpStatus.Invalid,
        };

    /// <inheritdoc />
    public async Task<OpStatus> MarkReadAsync(RequestContext context, Guid conversationId, long upToSeq, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty || upToSeq < 0)
        {
            return OpStatus.Invalid;
        }

        if (!await _guard.CanSeeConversationAsync(context, conversationId, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        ConversationSummary? before = await _conversations
            .GetConversationSummaryAsync(context.OrganizationId, context.MemberId, conversationId, ct)
            .ConfigureAwait(false);
        long? stored = await _conversations
            .MarkConversationReadAsync(context.OrganizationId, conversationId, context.MemberId, upToSeq, ct)
            .ConfigureAwait(false);
        if (stored is not { } position)
        {
            return OpStatus.NotFound;
        }

        if (before is not null)
        {
            await this.TryEnqueueSeenAsync(context, before.Conversation, before.LastReadSeq, position, ct).ConfigureAwait(false);
        }

        return OpStatus.Ok;
    }

    // "Seen" is sent only on a real open by a handling agent (assignee or assign holder), when the read position moved past an
    // inbound message, and at most once per SeenThrottle per conversation. It is never sent on inbound receipt.
    private async Task TryEnqueueSeenAsync(
        RequestContext context,
        ConversationRecord conversation,
        long previousReadSeq,
        long newReadSeq,
        CancellationToken ct)
    {
        if (newReadSeq <= previousReadSeq || (!CallerAccessGuard.IsAssignee(conversation, context) && !CallerAccessGuard.HasAssign(context)))
        {
            return;
        }

        string? lastInbound = await _messages
            .GetLatestInboundProviderMessageIdAsync(context.OrganizationId, conversation.Id, previousReadSeq, newReadSeq, ct)
            .ConfigureAwait(false);
        if (string.IsNullOrEmpty(lastInbound))
        {
            return;
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is not { State: ChannelAccountState.Active })
        {
            return;
        }

        // The shared policy decides; a group seen is sent under the same conditions as a direct one (assignee or assign holder, real advance past an inbound message, throttle).
        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(conversation.Kind, ChannelCapabilitiesTable.For(account.Kind), AgentOutboundAction.Seen))
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (!TryAcquire(_seenSent, conversation.Id, now, SeenThrottle))
        {
            return;
        }

        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = ConnectorCommandKind.Seen,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = BuildThreadPayload(conversation.ProviderThreadId, conversation.Kind, lastInbound),
                ExpiresAt = now.Add(s_ephemeralLifetime),
            },
            ct).ConfigureAwait(false);
    }

    // Provider ids only (thread and message identifiers); never message text. AOT-safe: no reflection serializer.
    private static string BuildThreadPayload(string threadId, ChannelConversationKind kind, string? lastMessageId, string? cliMessageId = null)
    {
        using System.IO.MemoryStream buffer = new();
        using (System.Text.Json.Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("threadId", threadId);
            writer.WriteNumber("kind", (byte)kind);
            if (lastMessageId is not null)
            {
                writer.WriteString("msgId", lastMessageId);
            }

            if (cliMessageId is not null)
            {
                writer.WriteString("cliMsgId", cliMessageId);
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static bool TryAcquire<TKey>(ConcurrentDictionary<TKey, DateTimeOffset> map, TKey key, DateTimeOffset now, TimeSpan spacing)
        where TKey : notnull
    {
        if (map.Count > MaxThrottleEntries)
        {
            map.Clear();
        }

        while (true)
        {
            if (map.TryGetValue(key, out DateTimeOffset last))
            {
                if (now - last < spacing)
                {
                    return false;
                }

                if (map.TryUpdate(key, now, last))
                {
                    return true;
                }
            }
            else if (map.TryAdd(key, now))
            {
                return true;
            }
        }
    }
}
