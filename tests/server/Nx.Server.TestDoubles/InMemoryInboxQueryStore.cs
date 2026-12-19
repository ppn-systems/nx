// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Server.TestDoubles;

/// <summary>
/// In-memory <see cref="IInboxQueryStore"/> over an <see cref="InMemoryOmnichannelStore"/> for service tests. It implements the
/// contact and bulk-read behaviour faithfully; SQL semantics are covered by the PostgreSQL integration tests.
/// </summary>
public sealed class InMemoryInboxQueryStore : IInboxQueryStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), ContactProfile> _contacts = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), Guid> _merged = [];

    /// <summary>Initializes a new <see cref="InMemoryInboxQueryStore"/>.</summary>
    public InMemoryInboxQueryStore(InMemoryOmnichannelStore conversations)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        _conversations = conversations;
    }

    /// <summary>Gets how many visibility queries reached evaluation.</summary>
    public int VisibleConversationQueries { get; private set; }

    /// <summary>Gets the ids of the last visibility query.</summary>
    public IReadOnlyList<Guid>? LastVisibleProbeIds { get; private set; }

    /// <summary>Gets how many batch row reads (<see cref="GetRowsAsync"/>) were issued.</summary>
    public int RowQueries { get; private set; }

    /// <summary>Gets the ids of the last batch row read.</summary>
    public IReadOnlyList<Guid>? LastRowIds { get; private set; }

    /// <summary>Gets how many merge calls reached the store.</summary>
    public int MergeCalls { get; private set; }

    /// <summary>Seeds a contact.</summary>
    public void SeedContact(OrganizationId organizationId, ContactProfile contact)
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
    public ContactProfile? Peek(OrganizationId organizationId, Guid contactId)
    {
        lock (_gate)
        {
            return _contacts.TryGetValue((organizationId, contactId), out ContactProfile? found) ? found : null;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationSummary>> GetRowsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        this.RowQueries++;
        this.LastRowIds = [.. conversationIds];
        List<ConversationSummary> rows = [];
        for (int i = 0; i < conversationIds.Count; i++)
        {
            ConversationSummary? summary = await _conversations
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
    public async Task<IReadOnlyList<Guid>> ListVisibleConversationIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(conversationIds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(conversationIds.Count, 100);
        if (conversationIds.Count == 0)
        {
            return [];
        }

        this.VisibleConversationQueries++;
        this.LastVisibleProbeIds = [.. conversationIds];
        List<Guid> visible = [];
        for (int i = 0; i < conversationIds.Count; i++)
        {
            ConversationRecord? conversation = await _conversations
                .GetConversationAsync(organizationId, conversationIds[i], ct)
                .ConfigureAwait(false);
            if (conversation is null)
            {
                continue;
            }

            VisibilityMode mode = _conversations.Routing?.VisibilityOf(organizationId, conversation.ChannelAccountId) ?? VisibilityMode.All;
            if (!applyVisibility || VisibilityPolicy.CanSee(mode, false, conversation.AssigneeMemberIds, memberId.Value))
            {
                visible.Add(conversationIds[i]);
            }
        }

        return visible;
    }

    /// <inheritdoc />
    public async Task<ContactProfile?> GetContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default)
    {
        ContactProfile? profile;
        lock (_gate)
        {
            Guid id = contactId;
            while (_merged.TryGetValue((organizationId, id), out Guid next))
            {
                id = next;
            }

            profile = _contacts.TryGetValue((organizationId, id), out ContactProfile? found) ? found : null;
        }

        IReadOnlyList<ConversationRecord> all = await _conversations.ListConversationsAsync(organizationId, int.MaxValue, ct).ConfigureAwait(false);
        if (profile is null)
        {
            // Contacts created by inbound processing are not seeded: derive a minimal profile from the conversation store.
            ConversationRecord? owner = all.FirstOrDefault(c => c.ContactId == contactId);
            if (owner is null)
            {
                return null;
            }

            ConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, owner.Id, ct)
                .ConfigureAwait(false);
            profile = new ContactProfile
            {
                Id = contactId,
                DisplayName = summary?.ContactDisplayName ?? string.Empty,
                ProviderDisplayName = summary?.ContactDisplayName ?? string.Empty,
            };
        }

        return profile with { ConversationIds = [.. all.Where(c => c.ContactId == profile.Id).Select(static c => c.Id).Order()] };
    }

    /// <inheritdoc />
    public async Task<ContactProfile?> UpdateContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        string? displayNameOverride,
        string? phone,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ContactProfile? current = await this.GetContactAsync(organizationId, contactId, ct).ConfigureAwait(false);
        if (current is null)
        {
            return null;
        }

        ContactProfile updated = current with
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
    public async Task<MergeContactsOutcome> MergeContactsAsync(
        OrganizationId organizationId,
        MemberId actorMemberId,
        Guid targetContactId,
        IReadOnlyList<Guid> sourceContactIds,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sourceContactIds);
        this.MergeCalls++;
        ContactProfile? target = await this.GetContactAsync(organizationId, targetContactId, ct).ConfigureAwait(false);
        if (target is null)
        {
            return new MergeContactsOutcome(OpStatus.NotFound, null, [], []);
        }

        HashSet<Guid> roots = [];
        foreach (Guid source in sourceContactIds)
        {
            ContactProfile? resolved = await this.GetContactAsync(organizationId, source, ct).ConfigureAwait(false);
            if (resolved is null)
            {
                return new MergeContactsOutcome(OpStatus.NotFound, null, [], []);
            }

            if (resolved.Id != target.Id)
            {
                _ = roots.Add(resolved.Id);
            }
        }

        if (roots.Count == 0)
        {
            return new MergeContactsOutcome(OpStatus.Invalid, null, [], []);
        }

        List<Guid> moved = [];
        foreach (Guid root in roots)
        {
            ContactProfile? profile = await this.GetContactAsync(organizationId, root, ct).ConfigureAwait(false);
            moved.AddRange(profile?.ConversationIds ?? []);
            this.SeedMerge(organizationId, root, target.Id);
        }

        return new MergeContactsOutcome(OpStatus.Ok, target, moved, [.. roots]);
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
            ConversationSummary? before = await _conversations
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
