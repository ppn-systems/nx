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

/// <summary>Result of creating or changing a pipeline.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="PipelineId">The pipeline, or <see cref="Guid.Empty"/> on failure.</param>
public readonly record struct DealPipelineUpsertResult(DealPipelineWriteStatus Status, Guid PipelineId);

/// <summary>
/// Persistence for the pipelines of deals. Every operation is scoped by <see cref="OrganizationId"/>, and writes hold the lock
/// of the steps.
/// </summary>
public interface IDealPipelineStore
{
    /// <summary>
    /// The active pipelines in display order, then the latest archived ones, each with its steps: those the actor may use or
    /// change and those that stand on a customer.
    /// </summary>
    Task<IReadOnlyList<DealPipelineRecord>> ListAsync(
        OrganizationId organizationId,
        DealActor actor,
        bool includeArchived,
        DateTimeOffset now,
        CancellationToken ct = default);

    /// <summary>Creates a pipeline with the default steps, or renames it and changes who uses it.</summary>
    Task<DealPipelineUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        DealActor actor,
        DealPipelineDraft draft,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>
    /// Archives or restores a pipeline. Open deals in an archived one move to <paramref name="moveToStageId"/>, a step of
    /// another pipeline the actor may use, in the same transaction, one step row each.
    /// </summary>
    Task<DealPipelineWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        DealActor actor,
        Guid pipelineId,
        bool archived,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>
    /// Puts one owner's active pipelines in order: every shared one, or every one of the actor, once each. The first id
    /// says which of the two.
    /// </summary>
    Task<DealPipelineWriteStatus> ReorderAsync(
        OrganizationId organizationId,
        DealActor actor,
        IReadOnlyList<Guid> pipelineIds,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>Makes a shared pipeline for everybody the default one.</summary>
    Task<DealPipelineWriteStatus> SetDefaultAsync(
        OrganizationId organizationId,
        Guid pipelineId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);
}
