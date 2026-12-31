// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Abstractions.Persistence.Omnichannel.Deals;

/// <summary>Result of creating or updating a step.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="StageId">The step id, or <see cref="Guid.Empty"/> on failure.</param>
public readonly record struct DealStageUpsertResult(DealStageWriteStatus Status, Guid StageId);

/// <summary>
/// Persistence for the steps of the pipelines. Every operation is scoped by <see cref="OrganizationId"/>, and the first one of
/// an organization stores its first pipeline, and <see cref="DealRules.DefaultStages"/> when it has no step.
/// </summary>
public interface IDealStageStore
{
    /// <summary>Lists the steps of the default pipeline in display order, archived ones last.</summary>
    Task<IReadOnlyList<DealStageRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Lists every step of every pipeline, and names the default one.</summary>
    Task<DealStageSet> ListEveryAsync(OrganizationId organizationId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Creates (<paramref name="stageId"/> empty) a step in <paramref name="pipelineId"/>, the default one when empty, or
    /// renames and recolors one, which keeps its pipeline. <paramref name="audit"/> is written in the same transaction unless an
    /// existing step already had these values.
    /// </summary>
    Task<DealStageUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid stageId,
        Guid pipelineId,
        string name,
        uint colorArgb,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>
    /// Archives or restores a step. Open deals on an archived step move to <paramref name="moveToStageId"/>, a step of the same
    /// pipeline, in the same transaction, one step row each, by the actor of <paramref name="audit"/>.
    /// </summary>
    Task<DealStageWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid stageId,
        bool archived,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>Orders the active steps of one pipeline; <paramref name="stageIds"/> names each of them exactly once.</summary>
    Task<DealStageWriteStatus> ReorderAsync(
        OrganizationId organizationId,
        DealActor actor,
        IReadOnlyList<Guid> stageIds,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);
}
