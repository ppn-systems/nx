// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// Thread-safe in-memory <see cref="IConversationMarkerStore"/>. It mirrors the SQL rules: the effective value is written when the
/// intent is recorded, a newer intent of the same conversation and kind bumps <see cref="MarkerPushRow.IntentVersion"/> and keeps
/// the <c>previous</c> value of the first intent, and every lookup is keyed by organization.
/// </summary>
public sealed class InMemoryConversationMarkerStore : IConversationMarkerStore
{
    private readonly Lock _gate = new();
    private readonly IConversationStore _conversations;
    private readonly IChannelAccountStore _accounts;
    private readonly Dictionary<(OrganizationId OrganizationId, Guid ConversationId), ConversationMarkerState> _states = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid ConversationId, ConversationMarkerKind Kind), MarkerPushRow> _pushes = [];

    /// <summary>Initializes a new <see cref="InMemoryConversationMarkerStore"/>.</summary>
    /// <param name="conversations">The conversation lookup.</param>
    /// <param name="accounts">The channel account lookup.</param>
    public InMemoryConversationMarkerStore(IConversationStore conversations, IChannelAccountStore accounts)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(accounts);
        _conversations = conversations;
        _accounts = accounts;
    }

    /// <summary>Gets a snapshot of the pending push rows (the outbox).</summary>
    public IReadOnlyList<MarkerPushRow> Pushes
    {
        get
        {
            lock (_gate)
            {
                return [.. _pushes.Values];
            }
        }
    }

    /// <inheritdoc />
    public async Task<ConversationMarkerRecordResult> RecordMarkerIntentAsync(
        OrganizationId organizationId,
        Guid conversationId,
        ConversationMarkerChange change,
        MemberId requestedBy,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        ConversationRecord? conversation = await _conversations.GetConversationAsync(organizationId, conversationId, ct).ConfigureAwait(false);
        if (conversation is null)
        {
            return ConversationMarkerRecordResult.ConversationNotFound;
        }

        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(organizationId, conversation.ChannelAccountId, ct).ConfigureAwait(false);
        if (account is null)
        {
            return ConversationMarkerRecordResult.ConversationNotFound;
        }

        if (string.IsNullOrEmpty(account.ExternalAccountUid))
        {
            return ConversationMarkerRecordResult.AccountNotLinked;
        }

        lock (_gate)
        {
            ConversationMarkerState old = _states.TryGetValue((organizationId, conversationId), out ConversationMarkerState? existing)
                ? existing
                : new ConversationMarkerState();
            DateTimeOffset? desiredUntil = change.Kind == ConversationMarkerKind.Mute && change.Enabled ? change.MuteUntil : null;

            ConversationMarkerState updated;
            bool previousEnabled = old.ManualUnread;
            DateTimeOffset? previousUntil = null;
            if (change.Kind == ConversationMarkerKind.Pin)
            {
                updated = old with { Pinned = change.Enabled };
                previousEnabled = old.Pinned;
            }
            else if (change.Kind == ConversationMarkerKind.Mute)
            {
                updated = old with { MutedUntil = desiredUntil };
                previousEnabled = old.MutedUntil is not null;
                previousUntil = old.MutedUntil;
            }
            else
            {
                updated = old with { ManualUnread = change.Enabled };
            }

            _states[(organizationId, conversationId)] = updated;

            (OrganizationId, Guid, ConversationMarkerKind) key = (organizationId, conversationId, change.Kind);
            _pushes[key] = _pushes.TryGetValue(key, out MarkerPushRow? current)
                ? current with
                {
                    ChannelAccountId = account.Id,
                    OwnerProviderUid = account.ExternalAccountUid,
                    DesiredEnabled = change.Enabled,
                    DesiredUntil = desiredUntil,
                    RequestedByMemberId = requestedBy,
                    IntentVersion = current.IntentVersion + 1,
                    Attempts = 0,
                }
                : new MarkerPushRow(
                    organizationId,
                    conversationId,
                    change.Kind,
                    account.Id,
                    account.ExternalAccountUid,
                    change.Enabled,
                    desiredUntil,
                    previousEnabled,
                    previousUntil,
                    requestedBy,
                    1,
                    0);
        }

        return ConversationMarkerRecordResult.Recorded;
    }

    /// <inheritdoc />
    public Task<ConversationMarkerState?> GetMarkerStateAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(_states.TryGetValue((organizationId, conversationId), out ConversationMarkerState? state) ? state : null);
        }
    }

    /// <summary>Counts the pending push rows of one organization.</summary>
    /// <param name="organizationId">The organization.</param>
    /// <returns>The number of rows.</returns>
    public int CountPushes(OrganizationId organizationId)
        => this.Pushes.Count(p => p.OrganizationId == organizationId);

    /// <summary>One pending push row as the SQL outbox would hold it (no provider thread id).</summary>
    public sealed record MarkerPushRow(
        OrganizationId OrganizationId,
        Guid ConversationId,
        ConversationMarkerKind Kind,
        Guid ChannelAccountId,
        string OwnerProviderUid,
        bool DesiredEnabled,
        DateTimeOffset? DesiredUntil,
        bool PreviousEnabled,
        DateTimeOffset? PreviousUntil,
        MemberId RequestedByMemberId,
        long IntentVersion,
        int Attempts);
}
