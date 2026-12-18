// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;

namespace Nx.Application.Omnichannel.Messaging;

/// <summary>
/// Provider-visible omnichannel message actions (recall, reaction, typing, seen). Permissions are re-checked for every
/// operation. Typing and seen throttle state lives in this instance, so exactly one instance must exist per process.
/// </summary>
public sealed class MessageActionService : IMessageActionService
{
    /// <summary>Nx's conservative recall window; the exact provider window is unknown.</summary>
    public static readonly TimeSpan RecallWindow = TimeSpan.FromHours(24);

    /// <summary>Minimum spacing of typing signals per (conversation, member).</summary>
    public static readonly TimeSpan TypingThrottle = TimeSpan.FromSeconds(3);

    /// <summary>Minimum spacing of seen commands per conversation.</summary>
    public static readonly TimeSpan SeenThrottle = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan s_ephemeralLifetime = TimeSpan.FromSeconds(10);
    private const int MaxThrottleEntries = 20_000;

    private readonly IConversationStore _conversations;
    private readonly IMessageStore _messages;
    private readonly IMessageActionStore _actions;
    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;

    private readonly ConcurrentDictionary<(Guid ConversationId, Guid MemberId), DateTimeOffset> _typingSent = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _seenSent = new();

    /// <summary>Initializes a new <see cref="MessageActionService"/>.</summary>
    public MessageActionService(
        IConversationStore conversations,
        IMessageStore messages,
        IMessageActionStore actions,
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
    public async Task<OpStatus> RecallMessageAsync(RequestContext context, Guid conversationId, Guid messageId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty || messageId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        OmniConversationRecord? conversation = await _conversations.GetConversationAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null || !await _guard.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        OmniMessageRecord? message = await _messages.GetMessageAsync(context.OrganizationId, messageId, ct).ConfigureAwait(false);
        if (message is null || message.ConversationId != conversationId)
        {
            return OpStatus.NotFound;
        }

        // Only messages an agent sent from Nx can be recalled (notes, customer messages and phone-sent messages cannot).
        if (message.Direction != MessageDirection.Outbound || message.SenderMemberId is null)
        {
            return OpStatus.Invalid;
        }

        if (message.RecalledAt is not null)
        {
            return OpStatus.Ok;
        }

        if (message.SenderMemberId != context.MemberId.Value && !CallerAccessGuard.HasAssign(context))
        {
            return OpStatus.Forbidden;
        }

        if (message.DeliveryState != DeliveryState.Sent || !HasProviderIds(message))
        {
            return OpStatus.Conflict;
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (now - message.CreatedAt > RecallWindow)
        {
            return OpStatus.Invalid;
        }

        OpStatus account = await this.RequireActiveAccountAsync(context, conversation, ct).ConfigureAwait(false);
        if (account != OpStatus.Ok)
        {
            return account;
        }

        EnqueueActionResult? queued = await _actions
            .EnqueueRecallAsync(context.OrganizationId, conversationId, messageId, context.MemberId, now, ct)
            .ConfigureAwait(false);
        return queued is null ? OpStatus.NotFound : OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> ReactMessageAsync(
        RequestContext context,
        Guid conversationId,
        Guid messageId,
        Reaction reaction,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        // Zalo.Net exposes no way to remove a reaction, so "None" is refused.
        if (conversationId == Guid.Empty || messageId == Guid.Empty || !Enum.IsDefined(reaction) || reaction == Reaction.None)
        {
            return OpStatus.Invalid;
        }

        OmniConversationRecord? conversation = await _conversations.GetConversationAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null || !await _guard.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        if (!CallerAccessGuard.IsAssignee(conversation, context) && !CallerAccessGuard.HasAssign(context))
        {
            return OpStatus.Forbidden;
        }

        OmniMessageRecord? message = await _messages.GetMessageAsync(context.OrganizationId, messageId, ct).ConfigureAwait(false);
        if (message is null || message.ConversationId != conversationId)
        {
            return OpStatus.NotFound;
        }

        if (message.Direction == MessageDirection.InternalNote || message.RecalledAt is not null || !HasProviderIds(message))
        {
            return OpStatus.Invalid;
        }

        OpStatus account = await this.RequireActiveAccountAsync(context, conversation, ct).ConfigureAwait(false);
        if (account != OpStatus.Ok)
        {
            return account;
        }

        EnqueueActionResult? queued = await _actions
            .EnqueueReactionAsync(context.OrganizationId, conversationId, messageId, context.MemberId, reaction, _time.GetUtcNow(), ct)
            .ConfigureAwait(false);
        return queued is null ? OpStatus.NotFound : OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> SendTypingAsync(RequestContext context, Guid conversationId, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return gate;
        }

        if (conversationId == Guid.Empty)
        {
            return OpStatus.Invalid;
        }

        OmniConversationRecord? conversation = await _conversations.GetConversationAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null || !await _guard.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return OpStatus.NotFound;
        }

        if (!CallerAccessGuard.IsAssignee(conversation, context) && !CallerAccessGuard.HasAssign(context))
        {
            return OpStatus.Forbidden;
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (!TryAcquire(_typingSent, (conversationId, context.MemberId.Value), now, TypingThrottle))
        {
            // Throttled: dropped silently, typing is best-effort.
            return OpStatus.Ok;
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

        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = Guid.CreateVersion7(),
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = ConnectorCommandKind.Typing,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = BuildThreadPayload(conversation.ProviderThreadId, null),
                ExpiresAt = now.Add(s_ephemeralLifetime),
            },
            ct).ConfigureAwait(false);
        return OpStatus.Ok;
    }

    /// <inheritdoc />
    public async Task<OpStatus> MarkReadAsync(RequestContext context, Guid conversationId, long upToSeq, CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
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

        OmniConversationSummary? before = await _conversations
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
        OmniConversationRecord conversation,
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
                ResultJson = BuildThreadPayload(conversation.ProviderThreadId, lastInbound),
                ExpiresAt = now.Add(s_ephemeralLifetime),
            },
            ct).ConfigureAwait(false);
    }

    private async Task<OpStatus> RequireActiveAccountAsync(RequestContext context, OmniConversationRecord conversation, CancellationToken ct)
    {
        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return OpStatus.NotFound;
        }

        return account.State == ChannelAccountState.Active ? OpStatus.Ok : OpStatus.Unavailable;
    }

    internal static bool IsQuotable(OmniMessageRecord message, Guid conversationId)
        => message.ConversationId == conversationId
           && message.Direction != MessageDirection.InternalNote
           && message.RecalledAt is null
           && HasProviderIds(message);

    internal static bool HasProviderIds(OmniMessageRecord message)
        => !string.IsNullOrEmpty(message.ProviderMessageId) && !string.IsNullOrEmpty(message.ProviderCliMessageId);

    // Provider ids only (thread and message identifiers); never message text. AOT-safe: no reflection serializer.
    private static string BuildThreadPayload(string threadId, string? lastMessageId)
    {
        using System.IO.MemoryStream buffer = new();
        using (System.Text.Json.Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("threadId", threadId);
            if (lastMessageId is not null)
            {
                writer.WriteString("msgId", lastMessageId);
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
