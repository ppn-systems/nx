// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Storage;

/// <summary>What an administrator sees about storage.</summary>
/// <param name="Status">Outcome; the other members are meaningful only for <see cref="OpStatus.Ok"/>.</param>
/// <param name="Figures">The sums, or <see langword="null"/> on a refusal.</param>
/// <param name="LimitBytes">The organization's own limit, or <c>0</c>.</param>
/// <param name="CeilingBytes">The operator's ceiling, or <c>0</c>.</param>
/// <param name="AsOf">When the figures were read.</param>
public sealed record StorageUsageOutcome(OpStatus Status, StorageUsageFigures? Figures, long LimitBytes, long CeilingBytes, DateTimeOffset AsOf = default);

/// <summary>Use against the limit that applies; both are <c>0</c> without a limit and on a refusal.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="LimitBytes">The lower of the organization's limit and the operator's ceiling.</param>
/// <param name="UsedBytes">Stored bytes, unfinished uploads not included.</param>
public sealed record StorageLevelOutcome(OpStatus Status, long LimitBytes, long UsedBytes);

/// <summary>
/// Storage use and limit administration. Every operation requires <c>organization.settings.manage</c> and acts only on the
/// context's organization.
/// </summary>
public interface IStorageUsageService
{
    /// <summary>Reads the use, limit and ceiling.</summary>
    Task<StorageUsageOutcome> GetUsageAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Reads the use against the limit from the sum held for admission; it sums nothing without a limit.</summary>
    Task<StorageLevelOutcome> GetLevelAsync(RequestContext context, CancellationToken ct = default);

    /// <summary>Sets the limit in bytes; <c>0</c> removes it. A limit above the operator's ceiling is invalid.</summary>
    Task<OpStatus> SetLimitAsync(RequestContext context, long limitBytes, CancellationToken ct = default);
}
