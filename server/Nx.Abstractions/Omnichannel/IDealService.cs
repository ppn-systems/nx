// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Abstractions.Omnichannel;

/// <summary>The steps of an organization.</summary>
/// <param name="Status">Outcome of the request.</param>
/// <param name="Stages">The steps in their order; empty unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public sealed record DealStageListResult(OpStatus Status, IReadOnlyList<DealStageRecord> Stages);

/// <summary>A created or changed step.</summary>
/// <param name="Status">Outcome of the request.</param>
/// <param name="StageId">The step; empty unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public sealed record DealStageUpsertOutcome(OpStatus Status, Guid StageId);

/// <summary>The deals of one contact.</summary>
/// <param name="Status">Outcome of the request.</param>
/// <param name="Deals">The open deal first, then the latest closed ones.</param>
public sealed record DealListResult(OpStatus Status, IReadOnlyList<DealRecord> Deals);

/// <summary>The answer to a write of a deal.</summary>
/// <param name="Status">
/// <see cref="OpStatus.Stale"/> when the deal changed since it was read, <see cref="OpStatus.Conflict"/> when the contact
/// already has an open deal.
/// </param>
/// <param name="Deal">The deal written, or the one that stands in the way.</param>
public sealed record DealMutationResult(OpStatus Status, DealRecord? Deal);

/// <summary>Deals of customers and the steps they go through. Every call checks the permission and, for a deal, that the caller sees its contact.</summary>
public interface IDealService
{
    /// <summary>Lists the steps.</summary>
    Task<DealStageListResult> ListStagesAsync(RequestContext context, bool includeArchived, CancellationToken ct = default);

    /// <summary>Creates (empty id) or renames and recolours a step.</summary>
    Task<DealStageUpsertOutcome> UpsertStageAsync(RequestContext context, Guid stageId, string name, uint colorArgb, CancellationToken ct = default);

    /// <summary>Archives or restores a step.</summary>
    Task<OpStatus> SetStageArchivedAsync(RequestContext context, Guid stageId, bool archived, Guid moveToStageId, CancellationToken ct = default);

    /// <summary>Puts the active steps in a new order.</summary>
    Task<OpStatus> ReorderStagesAsync(RequestContext context, IReadOnlyList<Guid> stageIds, CancellationToken ct = default);

    /// <summary>Lists the deals of one contact.</summary>
    Task<DealListResult> GetContactDealsAsync(RequestContext context, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Opens a deal that began on a direct conversation of the contact; with an empty <paramref name="conversationId"/>, for
    /// the contact alone.
    /// </summary>
    Task<DealMutationResult> OpenAsync(RequestContext context, Guid contactId, Guid conversationId, CancellationToken ct = default);

    /// <summary>Writes the need and the amount of an open deal.</summary>
    Task<DealMutationResult> UpdateAsync(RequestContext context, Guid dealId, long version, string need, long? amount, CancellationToken ct = default);

    /// <summary>Moves an open deal to another step.</summary>
    Task<DealMutationResult> MoveAsync(RequestContext context, Guid dealId, long version, Guid stageId, CancellationToken ct = default);

    /// <summary>Closes an open deal as won or lost.</summary>
    Task<DealMutationResult> CloseAsync(
        RequestContext context,
        Guid dealId,
        long version,
        DealOutcome outcome,
        long? amount,
        DealLostReason lostReason,
        CancellationToken ct = default);

    /// <summary>Opens a closed deal again.</summary>
    Task<DealMutationResult> ReopenAsync(RequestContext context, Guid dealId, long version, CancellationToken ct = default);
}
