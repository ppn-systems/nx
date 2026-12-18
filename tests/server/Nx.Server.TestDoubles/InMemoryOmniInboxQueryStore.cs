// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Server.TestDoubles;

/// <summary>
/// In-memory <see cref="IOmniInboxQueryStore"/> over an <see cref="InMemoryOmnichannelStore"/> for service tests. It records the
/// arguments of the last query and implements the contact and bulk-read behaviour faithfully; SQL filter semantics are covered
/// by the PostgreSQL integration tests, so <see cref="QueryAsync"/> only orders by the latest message.
/// </summary>
public sealed class InMemoryOmniInboxQueryStore : IOmniInboxQueryStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly Dictionary<(OrganizationId OrgId, Guid Id), OmniContactProfile> _contacts = [];
    private readonly Dictionary<(OrganizationId OrgId, Guid Id), Guid> _merged = [];

    /// <summary>Initializes a new <see cref="InMemoryOmniInboxQueryStore"/>.</summary>
    public InMemoryOmniInboxQueryStore(InMemoryOmnichannelStore conversations)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        _conversations = conversations;
    }

    /// <summary>Gets the visibility flag of the last query.</summary>
    public bool? LastApplyVisibility { get; private set; }

    /// <summary>Gets the domain query of the last query.</summary>
    public OmniInboxQuery? LastQuery { get; private set; }

    /// <summary>Seeds a contact.</summary>
    public void SeedContact(OrganizationId organizationId, OmniContactProfile contact)
    {
        ArgumentNullException.ThrowIfNull(contact);
        lock (_gate)
        {
            _contacts[(organizationId, contact.Id)] = contact;
        }
    }

    /// <summary>Marks <paramref name="staleId"/> as merged into <paramref name="survivorId"/>.</summary>
    public void SeedMerge(OrganizationId organizationId, Guid staleId, Guid survivorId)
    {
        lock (_gate)
        {
            _merged[(organizationId, staleId)] = survivorId;
        }
    }

    /// <summary>Gets the stored contact (for assertions), or <see langword="null"/>.</summary>
    public OmniContactProfile? Peek(OrganizationId organizationId, Guid contactId)
    {
        lock (_gate)
        {
            return _contacts.TryGetValue((organizationId, contactId), out OmniContactProfile? found) ? found : null;
        }
    }

    /// <inheritdoc />
    public async Task<OmniInboxPage> QueryAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        OmniInboxQuery query,
        long cursorSortKeyUnixMs,
        Guid cursorConversationId,
        int limit,
        CancellationToken ct = default)
    {
        this.LastQuery = query;
        this.LastApplyVisibility = applyVisibility;
        IReadOnlyList<OmniConversationSummary> summaries = await _conversations
            .ListConversationsForMemberAsync(organizationId, memberId, limit + 1, applyVisibility, ct)
            .ConfigureAwait(false);
        List<OmniConversationSummary> rows = [.. summaries];
        bool hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return new OmniInboxPage(rows, hasMore);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OmniConversationSummary>> GetRowsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        List<OmniConversationSummary> rows = [];
        for (int i = 0; i < conversationIds.Count; i++)
        {
            OmniConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, memberId, conversationIds[i], ct)
                .ConfigureAwait(false);
            if (summary is not null)
            {
                rows.Add(summary);
            }
        }

        return rows;
    }

    /// <inheritdoc />
    public async Task<OmniContactProfile?> GetContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        OmniContactProfile? profile;
        lock (_gate)
        {
            Guid id = contactId;
            while (_merged.TryGetValue((organizationId, id), out Guid next))
            {
                id = next;
            }

            profile = _contacts.TryGetValue((organizationId, id), out OmniContactProfile? found) ? found : null;
        }

        IReadOnlyList<OmniConversationRecord> all = await _conversations.ListConversationsAsync(organizationId, int.MaxValue, ct).ConfigureAwait(false);
        if (profile is null)
        {
            // Contacts created by inbound processing are not seeded: derive a minimal profile from the conversation store.
            OmniConversationRecord? owner = all.FirstOrDefault(c => c.ContactId == contactId);
            if (owner is null)
            {
                return null;
            }

            OmniConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, owner.Id, ct)
                .ConfigureAwait(false);
            profile = new OmniContactProfile
            {
                Id = contactId,
                DisplayName = summary?.ContactDisplayName ?? string.Empty,
                ProviderDisplayName = summary?.ContactDisplayName ?? string.Empty,
            };
        }

        return profile with { ConversationIds = [.. all.Where(c => c.ContactId == profile.Id).Select(static c => c.Id).Order()] };
    }

    /// <inheritdoc />
    public async Task<OmniContactProfile?> UpdateContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        string? displayNameOverride,
        string? phone,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        OmniContactProfile? current = await this.GetContactAsync(organizationId, contactId, ct).ConfigureAwait(false);
        if (current is null)
        {
            return null;
        }

        OmniContactProfile updated = current with
        {
            DisplayName = displayNameOverride ?? (current.ProviderDisplayName.Length > 0 ? current.ProviderDisplayName : current.DisplayName),
            Phone = phone ?? string.Empty,
            PhoneSource = (short)(phone is null ? 0 : 2),
            UpdatedAt = now,
        };
        lock (_gate)
        {
            _contacts[(organizationId, current.Id)] = updated;
        }

        return updated;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> BulkMarkReadAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        List<Guid> changed = [];
        for (int i = 0; i < conversationIds.Count; i++)
        {
            OmniConversationSummary? before = await _conversations
                .GetConversationSummaryAsync(organizationId, memberId, conversationIds[i], ct)
                .ConfigureAwait(false);
            if (before is null || before.LastReadSeq >= before.Conversation.LastSeq)
            {
                continue;
            }

            _ = await _conversations
                .MarkConversationReadAsync(organizationId, conversationIds[i], memberId, before.Conversation.LastSeq, ct)
                .ConfigureAwait(false);
            changed.Add(conversationIds[i]);
        }

        return changed;
    }
}
