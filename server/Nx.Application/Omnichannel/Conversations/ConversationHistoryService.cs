// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Application.Omnichannel.Conversations;

/// <summary>
/// Loads older history of a conversation. Rows Nx already stores below the client's lowest sequence are answered first; provider data is
/// requested only when nothing older is stored. The fetch gate lives in this instance, so exactly one instance must exist per process
/// (one organization lives on one node).
/// </summary>
public sealed class ConversationHistoryService : IConversationHistoryService
{
    /// <summary>Minimum spacing of provider fetches per conversation; never shorter than <see cref="CommandLifetime"/> so a second command cannot be queued while the first is alive.</summary>
    public static readonly TimeSpan FetchSpacing = TimeSpan.FromSeconds(60);

    /// <summary>Lifetime of a queued fetch command; inside it a refused call reports the fetch as still in flight.</summary>
    public static readonly TimeSpan CommandLifetime = TimeSpan.FromSeconds(45);

    private const int MaxLimit = 100;
    private const int MaxGateEntries = 20_000;

    private readonly IChannelMessageStore _messages;
    private readonly IChannelAccountStore _accounts;
    private readonly IConnectorCommandStore _commands;
    private readonly CallerAccessGuard _guard;
    private readonly TimeProvider _time;

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastFetch = new();

    /// <summary>Initializes a new <see cref="ConversationHistoryService"/>.</summary>
    public ConversationHistoryService(
        IChannelMessageStore messages,
        IChannelAccountStore accounts,
        IConnectorCommandStore commands,
        CallerAccessGuard guard,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(time);

        _messages = messages;
        _accounts = accounts;
        _commands = commands;
        _guard = guard;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<LoadOlderHistoryResult> LoadOlderAsync(
        RequestContext context,
        Guid conversationId,
        long beforeSeq,
        int limit,
        CancellationToken ct)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return Empty(gate, ConversationHistoryLoadState.Unavailable);
        }

        if (conversationId == Guid.Empty || limit < 1)
        {
            return Empty(OpStatus.Invalid, ConversationHistoryLoadState.Unavailable);
        }

        ConversationRecord? conversation = (await _guard.FindVisibleAsync(context, conversationId, ct).ConfigureAwait(false))?.Conversation;
        if (conversation is null)
        {
            return Empty(OpStatus.NotFound, ConversationHistoryLoadState.Unavailable);
        }

        IReadOnlyList<ChannelMessageRecord> older = await _messages
            .GetOlderMessagesAsync(context.OrganizationId, conversationId, beforeSeq, Math.Min(limit, MaxLimit), ct)
            .ConfigureAwait(false);
        if (older.Count > 0)
        {
            return new LoadOlderHistoryResult(OpStatus.Ok, ConversationHistoryLoadState.Messages, Guid.Empty, older);
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return Empty(OpStatus.NotFound, ConversationHistoryLoadState.Unavailable);
        }

        if (!ChannelCapabilitiesTable.For(account.Kind).AcceptsHistoryPaging(conversation.Kind) || account.State != ChannelAccountState.Active)
        {
            return Empty(OpStatus.Ok, ConversationHistoryLoadState.Unavailable);
        }

        ProviderMessageAnchor? anchor = await _messages
            .GetOldestProviderMessageAnchorAsync(context.OrganizationId, conversationId, ct)
            .ConfigureAwait(false);
        if (anchor is not { } pivot)
        {
            return Empty(OpStatus.Ok, ConversationHistoryLoadState.Unavailable);
        }

        DateTimeOffset now = _time.GetUtcNow();
        if (!this.TryAcquire(conversationId, now, out DateTimeOffset previous))
        {
            ConversationHistoryLoadState state = now - previous < CommandLifetime
                ? ConversationHistoryLoadState.Fetching
                : ConversationHistoryLoadState.Throttled;
            return Empty(OpStatus.Ok, state);
        }

        Guid commandId = Guid.CreateVersion7();
        _ = await _commands.CreateConnectorCommandAsync(
            new ConnectorCommandRecord
            {
                OrganizationId = context.OrganizationId,
                Id = commandId,
                ChannelKind = account.Kind,
                ChannelAccountId = account.Id,
                Kind = ConnectorCommandKind.LoadOlderHistory,
                State = ConnectorCommandState.Pending,
                RequestedByMemberId = context.MemberId,
                ResultJson = BuildRequest(conversation.ProviderThreadId, conversation.Kind, pivot),
                ExpiresAt = now.Add(CommandLifetime),
            },
            ct).ConfigureAwait(false);
        return new LoadOlderHistoryResult(OpStatus.Ok, ConversationHistoryLoadState.Fetching, commandId, []);
    }

    private static LoadOlderHistoryResult Empty(OpStatus status, ConversationHistoryLoadState state)
        => new(status, state, Guid.Empty, []);

    // Provider ids and a timestamp only; never message text. AOT-safe: no reflection serializer.
    private static string BuildRequest(string threadId, ChannelConversationKind kind, ProviderMessageAnchor anchor)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("threadId", threadId);
            writer.WriteNumber("kind", (byte)kind);
            writer.WriteString("beforeMsgId", anchor.ProviderMessageId);
            writer.WriteNumber("beforeTsMs", anchor.CreatedAt.ToUnixTimeMilliseconds());
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    // True and records the time when a fetch may start; false (with the previous acquire time) inside FetchSpacing.
    private bool TryAcquire(Guid conversationId, DateTimeOffset now, out DateTimeOffset previous)
    {
        if (_lastFetch.Count > MaxGateEntries)
        {
            _lastFetch.Clear();
        }

        DateTimeOffset seen = default;
        bool acquired = false;
        _ = _lastFetch.AddOrUpdate(
            conversationId,
            _ =>
            {
                acquired = true;
                return now;
            },
            (_, last) =>
            {
                if (now - last >= FetchSpacing)
                {
                    acquired = true;
                    return now;
                }

                seen = last;
                return last;
            });
        previous = seen;
        return acquired;
    }
}
