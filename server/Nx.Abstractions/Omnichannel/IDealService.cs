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

/// <summary>Deals of customers. Every call checks the permission and that the caller sees the contact.</summary>
public interface IDealService
{
    /// <summary>Lists the deals of one contact.</summary>
    Task<DealListResult> GetContactDealsAsync(RequestContext context, Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Opens a deal that began on a direct conversation of the contact; with an empty <paramref name="conversationId"/>, for
    /// the contact alone. An empty <paramref name="pipelineId"/> is the default pipeline.
    /// </summary>
    Task<DealMutationResult> OpenAsync(
        RequestContext context,
        Guid contactId,
        Guid conversationId,
        Guid pipelineId,
        CancellationToken ct = default);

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
