// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Server.TestDoubles.Omnichannel;

/// <summary>
/// In-memory <see cref="IInboxStore"/> over an <see cref="InMemoryOmnichannelStore"/> for service tests. It implements the
/// contact and bulk-read behaviour faithfully; SQL semantics are covered by the PostgreSQL integration tests.
/// </summary>
public sealed class InMemoryInboxStore : IInboxStore
{
    private readonly System.Threading.Lock _gate = new();
    private readonly InMemoryOmnichannelStore _conversations;
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), ContactProfile> _contacts = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), string> _providerNames = [];
    private readonly Dictionary<(OrganizationId OrganizationId, Guid Id), Guid> _merged = [];

    private readonly InMemoryFollowUpStore? _followUps;

    /// <summary>Initializes a new <see cref="InMemoryInboxStore"/>; a merge moves the follow-ups of <paramref name="followUps"/>.</summary>
    public InMemoryInboxStore(InMemoryOmnichannelStore conversations, InMemoryFollowUpStore? followUps = null)
    {
        _followUps = followUps;
        ArgumentNullException.ThrowIfNull(conversations);
        _conversations = conversations;
    }

    /// <summary>Gets how many visibility queries reached evaluation.</summary>
    public int VisibleConversationQueries { get; private set; }

    /// <summary>Gets the ids of the last visibility query.</summary>
    public IReadOnlyList<Guid>? LastVisibleProbeIds { get; private set; }

    /// <summary>Gets how many batch row reads (<see cref="ListConversationSummariesAsync"/>) were issued.</summary>
    public int RowQueries { get; private set; }

    /// <summary>Gets the ids of the last batch row read.</summary>
    public IReadOnlyList<Guid>? LastRowIds { get; private set; }

    /// <summary>Gets how many merge calls reached the store.</summary>
    public int MergeCalls { get; private set; }

    /// <summary>What <see cref="ListPhoneDuplicatesAsync"/> answers; the statement itself is tested on PostgreSQL.</summary>
    public IReadOnlyList<PhoneDuplicate> PhoneDuplicates { get; set; } = [];

    /// <summary>Gets the arguments of every duplicate query.</summary>
    public List<(OrganizationId OrganizationId, MemberId MemberId, bool ApplyVisibility, Guid ContactId, int Limit)> PhoneDuplicateQueries { get; } = [];

    /// <inheritdoc />
    public Task<IReadOnlyList<PhoneDuplicate>> ListPhoneDuplicatesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        Guid contactId,
        int limit,
        CancellationToken ct = default)
    {
        this.PhoneDuplicateQueries.Add((organizationId, memberId, applyVisibility, contactId, limit));
        return Task.FromResult(this.PhoneDuplicates);
    }

    /// <summary>Seeds a contact whose provider reports the name it is seeded with.</summary>
    public void SeedContact(OrganizationId organizationId, ContactProfile contact)
    {
        ArgumentNullException.ThrowIfNull(contact);
        lock (_gate)
        {
            _contacts[(organizationId, contact.Id)] = contact;
            _providerNames[(organizationId, contact.Id)] = contact.DisplayName;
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
    public async Task<IReadOnlyList<ConversationSummary>> ListConversationSummariesAsync(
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
        Guid rootId;
        lock (_gate)
        {
            // Same hop cap as the SQL walk: a chain longer than eight hops resolves to no root.
            Guid? root = contactId;
            for (int hops = 0; root is { } current && _merged.TryGetValue((organizationId, current), out Guid target); hops++)
            {
                root = hops < 8 ? target : null;
            }

            if (root is not { } resolved)
            {
                return null;
            }

            rootId = resolved;
            profile = _contacts.TryGetValue((organizationId, resolved), out ContactProfile? found) ? found : null;
        }

        IReadOnlyList<ConversationRecord> all = await _conversations.ListConversationsAsync(organizationId, int.MaxValue, ct).ConfigureAwait(false);
        if (profile is null)
        {
            // Contacts created by inbound processing are not seeded: derive a minimal profile from the conversation store.
            ConversationRecord? owner = all.FirstOrDefault(c => c.ContactId == rootId);
            if (owner is null)
            {
                return null;
            }

            ConversationSummary? summary = await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, owner.Id, ct)
                .ConfigureAwait(false);
            profile = new ContactProfile
            {
                Id = rootId,
                DisplayName = summary?.ContactDisplayName ?? string.Empty,
            };
        }

        return profile with { ConversationIds = [.. all.Where(c => c.ContactId == profile.Id).Select(static c => c.Id).Order()] };
    }

    /// <inheritdoc />
    public async Task<UpdateContactOutcome> UpdateContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        string? displayNameOverride,
        string? phone,
        DateTimeOffset now,
        CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_merged.ContainsKey((organizationId, contactId)))
            {
                return new UpdateContactOutcome(OpStatus.Conflict, null);
            }
        }

        ContactProfile? current = await this.GetContactAsync(organizationId, contactId, ct).ConfigureAwait(false);
        if (current is null)
        {
            return new UpdateContactOutcome(OpStatus.NotFound, null);
        }

        string providerName;
        lock (_gate)
        {
            providerName = _providerNames.GetValueOrDefault((organizationId, current.Id), string.Empty);
        }

        ContactProfile updated = current with
        {
            DisplayName = displayNameOverride ?? (providerName.Length > 0 ? providerName : current.DisplayName),
            Phone = phone ?? string.Empty,
        };
        lock (_gate)
        {
            _contacts[(organizationId, current.Id)] = updated;
        }

        _conversations.SetContactNameOverride(organizationId, current.Id, displayNameOverride);
        return new UpdateContactOutcome(OpStatus.Ok, updated);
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

        if (roots.Count == 0 || await this.HasGroupConversationAsync(organizationId, [target.Id, .. roots], ct).ConfigureAwait(false))
        {
            return new MergeContactsOutcome(OpStatus.Invalid, null, [], []);
        }

        List<Guid> moved = [];
        foreach (Guid root in roots)
        {
            ContactProfile? profile = await this.GetContactAsync(organizationId, root, ct).ConfigureAwait(false);
            moved.AddRange(profile?.ConversationIds ?? []);
            this.SeedMerge(organizationId, root, target.Id);
            _conversations.MoveContact(organizationId, root, target.Id);
        }

        (bool changed, Nx.Domain.Omnichannel.FollowUps.FollowUpRecord? open) = _followUps?.Merge(organizationId, target.Id, [.. roots]) ?? (false, null);
        // As the real store: the survivor is read after the move.
        ContactProfile? survivor = await this.GetContactAsync(organizationId, target.Id, ct).ConfigureAwait(false);
        return new MergeContactsOutcome(OpStatus.Ok, survivor, moved, [.. roots], FollowUpsChanged: changed, OpenFollowUp: open);
    }

    private async Task<bool> HasGroupConversationAsync(OrganizationId organizationId, Guid[] contactIds, CancellationToken ct)
    {
        IReadOnlyList<ConversationRecord> all = await _conversations.ListConversationsAsync(organizationId, int.MaxValue, ct).ConfigureAwait(false);
        return all.Any(c => c.Kind == ChannelConversationKind.Group && contactIds.Contains(c.ContactId));
    }
}
