// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Abstractions.Persistence.Omnichannel.Deals;

/// <summary>Result of a write of one deal.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Deal">
/// The stored deal when <see cref="DealWriteStatus.Ok"/>; the current one when <see cref="DealWriteStatus.Stale"/>; the open
/// one when <see cref="DealWriteStatus.OpenDealExists"/>; otherwise <see langword="null"/>.
/// </param>
public readonly record struct DealWriteResult(DealWriteStatus Status, DealRecord? Deal);

/// <summary>
/// Persistence for the deals of customers. Every operation is scoped by <see cref="OrganizationId"/>. A write locks the
/// contact before the deal, the lock order of a contact merge and of erasure.
/// </summary>
public interface IDealStore
{
    /// <summary>Reads one deal.</summary>
    Task<DealRecord?> GetAsync(OrganizationId organizationId, Guid dealId, CancellationToken ct = default);

    /// <summary>The open deal of the contact, if any, then at most <see cref="DealRules.MaxClosedListed"/> closed ones, newest first.</summary>
    Task<IReadOnlyList<DealRecord>> ListForContactAsync(OrganizationId organizationId, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Opens a deal at the first step of <paramref name="pipelineId"/>, the default one when empty, for a contact that is
    /// neither merged nor erased, on the channel account of
    /// <paramref name="conversationId"/>, which must be a direct conversation of that contact. An empty one names the contact
    /// alone: the account is that of its newest direct conversation, none for a contact without a conversation, and a group
    /// is <see cref="DealWriteStatus.NotFound"/>.
    /// </summary>
    Task<DealWriteResult> OpenAsync(OrganizationId organizationId, Guid contactId, Guid conversationId, Guid pipelineId, DealActor actor, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Changes need and amount of an open deal of a contact that is not erased.</summary>
    Task<DealWriteResult> UpdateAsync(OrganizationId organizationId, Guid dealId, long version, string need, long? amount, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Moves an open deal to another active step, with a step row. A step of another pipeline needs one the actor may use.
    /// </summary>
    Task<DealWriteResult> MoveAsync(OrganizationId organizationId, Guid dealId, long version, Guid stageId, DealActor actor, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Closes an open deal. Won needs an amount; a <see langword="null"/> amount of a lost deal keeps the entered one.</summary>
    Task<DealWriteResult> CloseAsync(
        OrganizationId organizationId,
        Guid dealId,
        long version,
        DealOutcome outcome,
        long? amount,
        DealLostReason lostReason,
        MemberId by,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>
    /// Reopens a closed deal while the contact has no open one, on the first step of the pipeline it was closed in, or of the
    /// default pipeline when that one is archived.
    /// </summary>
    Task<DealWriteResult> ReopenAsync(OrganizationId organizationId, Guid dealId, long version, MemberId by, DateTimeOffset now, CancellationToken ct = default);
}
