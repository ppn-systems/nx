// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Deals of customers and the steps an organization works them through.</summary>
public interface IDealSocketClient
{
    /// <summary>Lists the steps of the default pipeline.</summary>
    Task<ListDealStagesOutcome> ListDealStagesAsync(bool includeArchived, CancellationToken ct = default);

    /// <summary>
    /// Creates (empty id) or renames/recolors a step. A new one joins <paramref name="pipelineId"/>, or the default pipeline
    /// when that is empty.
    /// </summary>
    Task<UpsertDealStageOutcome> UpsertDealStageAsync(Guid stageId, string name, uint colorArgb, Guid pipelineId = default, CancellationToken ct = default);

    /// <summary>Lists the pipelines the caller may see, with their steps.</summary>
    Task<ListDealPipelinesOutcome> ListDealPipelinesAsync(bool includeArchived, CancellationToken ct = default);

    /// <summary>Creates a pipeline, or renames it and changes who uses it.</summary>
    Task<UpsertDealPipelineOutcome> UpsertDealPipelineAsync(DealPipelineDraft draft, CancellationToken ct = default);

    /// <summary>
    /// Archives or restores a pipeline. Archiving one that open deals stand in needs <paramref name="moveToStageId"/>, a step
    /// of another pipeline; without it the answer is <see cref="OpStatus.Conflict"/>.
    /// </summary>
    Task<OpStatus> ArchiveDealPipelineAsync(Guid pipelineId, bool archived, Guid moveToStageId, CancellationToken ct = default);

    /// <summary>Puts every active shared pipeline, or every active one of the caller, in the given order.</summary>
    Task<OpStatus> ReorderDealPipelinesAsync(IReadOnlyList<Guid> pipelineIds, CancellationToken ct = default);

    /// <summary>Makes a shared pipeline for everybody the one deals start in.</summary>
    Task<OpStatus> SetDefaultDealPipelineAsync(Guid pipelineId, CancellationToken ct = default);

    /// <summary>
    /// Archives or restores a step. Archiving a step that open deals stand on needs <paramref name="moveToStageId"/>;
    /// without it the answer is <see cref="OpStatus.Conflict"/>.
    /// </summary>
    Task<OpStatus> ArchiveDealStageAsync(Guid stageId, bool archived, Guid moveToStageId, CancellationToken ct = default);

    /// <summary>Sets the order of the active steps of one pipeline; names every one of them.</summary>
    Task<OpStatus> ReorderDealStagesAsync(IReadOnlyList<Guid> stageIds, CancellationToken ct = default);

    /// <summary>Reads the open deal and the latest closed deals of a contact.</summary>
    Task<ContactDealsOutcome> GetContactDealsAsync(Guid contactId, CancellationToken ct = default);

    /// <summary>
    /// Opens a deal for the contact, on the channel account of <paramref name="conversationId"/>, in
    /// <paramref name="pipelineId"/> or, when that is empty, the default pipeline.
    /// </summary>
    Task<DealWriteOutcome> OpenDealAsync(Guid contactId, Guid conversationId, Guid pipelineId = default, CancellationToken ct = default);

    /// <summary>Changes the need and the amount of an open deal; a null amount clears it.</summary>
    Task<DealWriteOutcome> UpdateDealAsync(Guid dealId, long version, string need, long? amount, CancellationToken ct = default);

    /// <summary>Moves an open deal to another step.</summary>
    Task<DealWriteOutcome> MoveDealStageAsync(Guid dealId, long version, Guid stageId, CancellationToken ct = default);

    /// <summary>Closes a deal as won; the amount is required and may be 0.</summary>
    Task<DealWriteOutcome> CloseDealAsWonAsync(Guid dealId, long version, long amount, CancellationToken ct = default);

    /// <summary>Closes a deal as lost; the entered amount stays.</summary>
    Task<DealWriteOutcome> CloseDealAsLostAsync(Guid dealId, long version, DealLostReason reason, CancellationToken ct = default);

    /// <summary>Reopens a closed deal while the contact has no open one.</summary>
    Task<DealWriteOutcome> ReopenDealAsync(Guid dealId, long version, CancellationToken ct = default);

    /// <summary>Subscribes to changed deals.</summary>
    IDisposable SubscribeDealChanged(Action<DealSnapshot> callback);

    /// <summary>Subscribes to changes of steps and pipelines; the callback gets the steps of the default pipeline.</summary>
    IDisposable SubscribeDealStagesChanged(Action<IReadOnlyList<DealStageSnapshot>> callback);
}
