// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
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

/// <summary>The pipelines a caller sees.</summary>
/// <param name="Status">Outcome of the request.</param>
/// <param name="Pipelines">The pipelines in their order, the archived ones last; empty unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public sealed record DealPipelineListResult(OpStatus Status, IReadOnlyList<DealPipelineRecord> Pipelines);

/// <summary>A created or changed pipeline.</summary>
/// <param name="Status">Outcome of the request.</param>
/// <param name="PipelineId">The pipeline; empty unless <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public sealed record DealPipelineUpsertOutcome(OpStatus Status, Guid PipelineId);

/// <summary>Pipelines and their steps. Every call checks the permission.</summary>
public interface IDealPipelineService
{
    /// <summary>Lists the steps.</summary>
    Task<DealStageListResult> ListStagesAsync(RequestContext context, bool includeArchived, CancellationToken ct = default);

    /// <summary>
    /// Creates (empty id) or renames and recolours a step. A new step joins <paramref name="pipelineId"/>, or the default
    /// pipeline when that is empty.
    /// </summary>
    Task<DealStageUpsertOutcome> UpsertStageAsync(
        RequestContext context,
        Guid stageId,
        Guid pipelineId,
        string name,
        uint colorArgb,
        CancellationToken ct = default);

    /// <summary>Archives or restores a step.</summary>
    Task<OpStatus> SetStageArchivedAsync(RequestContext context, Guid stageId, bool archived, Guid moveToStageId, CancellationToken ct = default);

    /// <summary>Puts the active steps in a new order.</summary>
    Task<OpStatus> ReorderStagesAsync(RequestContext context, IReadOnlyList<Guid> stageIds, CancellationToken ct = default);

    /// <summary>Lists the pipelines the caller may use or change, and those that stand on a customer.</summary>
    Task<DealPipelineListResult> ListPipelinesAsync(RequestContext context, bool includeArchived, CancellationToken ct = default);

    /// <summary>Creates (empty id) or changes a pipeline.</summary>
    Task<DealPipelineUpsertOutcome> UpsertPipelineAsync(RequestContext context, DealPipelineDraft draft, CancellationToken ct = default);

    /// <summary>Archives or restores a pipeline; the open deals of an archived one move to <paramref name="moveToStageId"/>.</summary>
    Task<OpStatus> SetPipelineArchivedAsync(
        RequestContext context,
        Guid pipelineId,
        bool archived,
        Guid moveToStageId,
        CancellationToken ct = default);

    /// <summary>Puts the shared pipelines, or the caller's own, in a new order.</summary>
    Task<OpStatus> ReorderPipelinesAsync(RequestContext context, IReadOnlyList<Guid> pipelineIds, CancellationToken ct = default);

    /// <summary>Makes a shared pipeline for everybody the default one.</summary>
    Task<OpStatus> SetDefaultPipelineAsync(RequestContext context, Guid pipelineId, CancellationToken ct = default);
}
