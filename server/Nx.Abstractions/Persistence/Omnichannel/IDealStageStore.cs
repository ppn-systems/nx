// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel.Deals;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>Result of creating or updating a step.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="StageId">The step id, or <see cref="Guid.Empty"/> on failure.</param>
public readonly record struct DealStageUpsertResult(DealStageWriteStatus Status, Guid StageId);

/// <summary>
/// Persistence for the steps of the deals. Every operation is scoped by <see cref="OrganizationId"/>, and the first one of an
/// organization without any step stores <see cref="DealRules.DefaultStages"/>.
/// </summary>
public interface IDealStageStore
{
    /// <summary>Lists the steps in display order, archived ones last.</summary>
    Task<IReadOnlyList<DealStageRecord>> ListAsync(OrganizationId organizationId, bool includeArchived, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Creates (<paramref name="stageId"/> empty) or renames/recolors a step. <paramref name="audit"/> is written in the same
    /// transaction unless an existing step already had these values.
    /// </summary>
    Task<DealStageUpsertResult> UpsertAsync(
        OrganizationId organizationId,
        Guid stageId,
        string name,
        uint colorArgb,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>
    /// Archives or restores a step. Open deals on an archived step move to <paramref name="moveToStageId"/> in the same
    /// transaction, one step row each, by the actor of <paramref name="audit"/>.
    /// </summary>
    Task<DealStageWriteStatus> SetArchivedAsync(
        OrganizationId organizationId,
        Guid stageId,
        bool archived,
        Guid moveToStageId,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);

    /// <summary>Orders the active steps; <paramref name="stageIds"/> names each of them exactly once.</summary>
    Task<DealStageWriteStatus> ReorderAsync(
        OrganizationId organizationId,
        IReadOnlyList<Guid> stageIds,
        DateTimeOffset now,
        AuditLogEntry audit,
        CancellationToken ct = default);
}
