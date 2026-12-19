// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>Result of folding contacts into a survivor.</summary>
/// <param name="Status"><see cref="OpStatus.Ok"/>, <see cref="OpStatus.NotFound"/> (unknown or other-organization id) or <see cref="OpStatus.Invalid"/> (nothing to merge).</param>
/// <param name="Survivor">The surviving profile after the merge; <see langword="null"/> unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
/// <param name="MovedConversationIds">Conversations whose <c>contact_id</c> moved to the survivor.</param>
/// <param name="MergedContactIds">Roots that were folded into the survivor.</param>
public sealed record MergeContactsOutcome(
    OpStatus Status,
    ContactProfile? Survivor,
    IReadOnlyList<Guid> MovedConversationIds,
    IReadOnlyList<Guid> MergedContactIds);

/// <summary>
/// Read and write port for inbox rows, the contact profile, and bulk read marking.
/// Every operation is scoped by <see cref="OrganizationId"/> (fail-closed) and never logs phones.
/// </summary>
public interface IInboxQueryStore
{
    /// <summary>Gets inbox rows  for specific conversations; unknown ids are omitted.</summary>
    Task<IReadOnlyList<ConversationSummary>> GetRowsAsync(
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
    /// Sets the agent-edited name and phone. A <see langword="null"/> <paramref name="displayNameOverride"/> clears the override
    /// (the name reverts to the provider name); a <see langword="null"/> <paramref name="phone"/> clears the phone
    /// (<c>phone_source = 0</c>), a value sets it with <c>phone_source = 2</c>. Returns the updated surviving profile, or <see langword="null"/>.
    /// </summary>
    Task<ContactProfile?> UpdateContactAsync(
        OrganizationId organizationId,
        Guid contactId,
        string? displayNameOverride,
        string? phone,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Folds the sources into the target in one organization-scoped transaction: both are resolved to their roots, identities and
    /// conversations move to the survivor, every contact that pointed at a source is re-pointed at the survivor (chains stay depth 1),
    /// and one merge-log row per merged root plus one audit row (ids only) are written. Nothing is written unless the status is
    /// <see cref="OpStatus.Ok"/>.
    /// </summary>
    Task<MergeContactsOutcome> MergeContactsAsync(
        OrganizationId organizationId,
        MemberId actorMemberId,
        Guid targetContactId,
        IReadOnlyList<Guid> sourceContactIds,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Advances the member's read position to the head of each conversation and returns the ids whose position actually moved.
    /// </summary>
    Task<IReadOnlyList<Guid>> BulkMarkReadAsync(
        OrganizationId organizationId,
        MemberId memberId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct = default);
}
