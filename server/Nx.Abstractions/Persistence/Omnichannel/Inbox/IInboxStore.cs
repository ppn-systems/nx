// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Deals;
using Nx.Domain.Omnichannel.FollowUps;

namespace Nx.Abstractions.Persistence.Omnichannel.Inbox;

/// <summary>Result of folding contacts into a survivor.</summary>
/// <param name="Status"><see cref="OpStatus.Ok"/>, <see cref="OpStatus.NotFound"/> (unknown or other-organization id) or <see cref="OpStatus.Invalid"/> (nothing to merge, or a contact with a group conversation).</param>
/// <param name="Survivor">The surviving profile after the merge; <see langword="null"/> unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
/// <param name="MovedConversationIds">Conversations whose <c>contact_id</c> moved to the survivor.</param>
/// <param name="MergedContactIds">Roots that were folded into the survivor.</param>
/// <param name="ChangedDeals">The deals the merge moved or closed, as they stand; publish them after commit.</param>
/// <param name="FollowUpsChanged">Whether a follow-up moved to the survivor or was cancelled by the merge.</param>
/// <param name="OpenFollowUp">The survivor's open follow-up after the merge, when <paramref name="FollowUpsChanged"/>.</param>
public sealed record MergeContactsOutcome(
    OpStatus Status,
    ContactProfile? Survivor,
    IReadOnlyList<Guid> MovedConversationIds,
    IReadOnlyList<Guid> MergedContactIds,
    IReadOnlyList<DealRecord>? ChangedDeals = null,
    bool FollowUpsChanged = false,
    FollowUpRecord? OpenFollowUp = null);

/// <summary>Result of writing the agent-edited name and phone of a contact.</summary>
/// <param name="Status"><see cref="OpStatus.Ok"/>, <see cref="OpStatus.NotFound"/> (unknown or other-organization id) or <see cref="OpStatus.Conflict"/> (the named contact was merged into another one).</param>
/// <param name="Contact">The written profile; <see langword="null"/> unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public sealed record UpdateContactOutcome(OpStatus Status, ContactProfile? Contact);

/// <summary>
/// Read and write port for inbox rows, and the contact profile.
/// Every operation is scoped by <see cref="OrganizationId"/> (fail-closed) and never logs phones.
/// </summary>
public interface IInboxStore
{
    /// <summary>Gets inbox rows  for specific conversations; unknown ids are omitted.</summary>
    Task<IReadOnlyList<ConversationSummary>> ListConversationSummariesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default);

    /// <summary>
    /// Returns the ids among <paramref name="conversationIds"/> that exist in the organization and, when
    /// <paramref name="applyVisibility"/> is set, that the inbox visibility mode of their channel account lets
    /// <paramref name="memberId"/> see. Unknown ids and ids of other organizations are omitted without error; the order
    /// of the result is not significant. At most 100 ids per call.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListVisibleConversationIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default);

    /// <summary>Gets a contact profile, following <c>merged_into_id</c> to the surviving contact; <see langword="null"/> when unknown.</summary>
    Task<ContactProfile?> GetContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// The other contacts with the phone number of <paramref name="contactId"/>, at most <paramref name="limit"/>, the latest
    /// conversation first. Contacts merged away, erased or with a group conversation are left out, as is every contact when
    /// the named one has a group conversation or no full phone number. With <paramref name="applyVisibility"/> only contacts
    /// with a conversation the inbox visibility mode lets <paramref name="memberId"/> see are returned.
    /// </summary>
    Task<IReadOnlyList<PhoneDuplicate>> ListPhoneDuplicatesAsync(
        OrganizationId organizationId,
        MemberId memberId,
        bool applyVisibility,
        Guid contactId,
        int limit,
        CancellationToken ct = default);

    /// <summary>
    /// Sets the agent-edited name and phone. A <see langword="null"/> <paramref name="displayNameOverride"/> clears the override
    /// (the name reverts to the provider name); a <see langword="null"/> <paramref name="phone"/> clears the phone
    /// (<c>phone_source = 0</c>), a value sets it with <c>phone_source = 2</c>. Only the named contact is written, never the one it
    /// was merged into: a merged contact is <see cref="OpStatus.Conflict"/>, decided on the locked row, so also when the merge
    /// commits while this call waits for it. Nothing is written unless the status is <see cref="OpStatus.Ok"/>.
    /// </summary>
    Task<UpdateContactOutcome> UpdateContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        string? displayNameOverride,
        string? phone,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Folds the sources into the target in one organization-scoped transaction: both are resolved to their roots, identities and
    /// conversations move to the survivor, every contact that pointed at a source is re-pointed at the survivor (chains stay depth 1),
    /// and one merge-log row per merged root plus one audit row (ids only) are written. Follow-ups move with them; of the open ones the earliest due stays open and the others are cancelled. Nothing is written unless the status is
    /// <see cref="OpStatus.Ok"/>. A contact with a group conversation is neither survivor nor source.
    /// </summary>
    Task<MergeContactsOutcome> MergeContactsAsync(
        OrganizationId organizationId,
        MemberId actorMemberId,
        Guid targetContactId,
        IReadOnlyList<Guid> sourceContactIds,
        DateTimeOffset now,
        CancellationToken ct = default);
}
