// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// In-memory <see cref="IGroupParticipantStore"/> over an <see cref="InMemoryOmnichannelStore"/>. It mirrors the SQL rules: group conversations
/// only, inbound only, sender id and name both present, latest name per sender, newest first.
/// </summary>
public sealed class InMemoryGroupParticipantStore : IGroupParticipantStore
{
    private readonly InMemoryOmnichannelStore _store;

    /// <summary>Initializes a new <see cref="InMemoryGroupParticipantStore"/>.</summary>
    public InMemoryGroupParticipantStore(InMemoryOmnichannelStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<GroupParticipant>> ListAsync(
        OrganizationId organizationId,
        Guid conversationId,
        int limit,
        CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        ConversationRecord? conversation = await _store.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null || conversation.Kind != ChannelConversationKind.Group)
        {
            return [];
        }

        IReadOnlyList<ChannelMessageRecord> messages = await _store
            .GetOlderMessagesAsync(organizationId, conversationId, long.MaxValue, int.MaxValue, ct)
            .ConfigureAwait(false);

        Dictionary<string, ChannelMessageRecord> latest = new(StringComparer.Ordinal);
        foreach (ChannelMessageRecord message in messages.OrderBy(static m => m.Seq))
        {
            if (message.Direction != MessageDirection.Inbound
                || string.IsNullOrEmpty(message.SenderProviderUserId)
                || string.IsNullOrEmpty(message.SenderDisplayName))
            {
                continue;
            }

            latest[message.SenderProviderUserId] = message;
        }

        return
        [
            .. latest.Values
                .OrderByDescending(static m => m.CreatedAt)
                .ThenBy(static m => m.SenderProviderUserId, StringComparer.Ordinal)
                .Take(limit)
                .Select(static m => new GroupParticipant(m.SenderProviderUserId, m.SenderDisplayName, m.CreatedAt)),
        ];
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> FilterKnownSendersAsync(
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<string> providerUserIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(providerUserIds);

        ConversationRecord? conversation = await _store.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null || conversation.Kind != ChannelConversationKind.Group)
        {
            return [];
        }

        IReadOnlyList<ChannelMessageRecord> messages = await _store
            .GetOlderMessagesAsync(organizationId, conversationId, long.MaxValue, int.MaxValue, ct)
            .ConfigureAwait(false);

        HashSet<string> known = new(StringComparer.Ordinal);
        foreach (ChannelMessageRecord message in messages)
        {
            if (message.Direction == MessageDirection.Inbound
                && !string.IsNullOrEmpty(message.SenderProviderUserId)
                && !string.IsNullOrEmpty(message.SenderDisplayName))
            {
                _ = known.Add(message.SenderProviderUserId);
            }
        }

        return [.. providerUserIds.Distinct(StringComparer.Ordinal).Where(known.Contains)];
    }
}
