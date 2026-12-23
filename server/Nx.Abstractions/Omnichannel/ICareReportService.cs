// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Contracts.Common;
using Nx.Domain.Omnichannel.Reports;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Result of reading the customer-care figures.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="Report">The figures, when the status is <see cref="OpStatus.Ok"/>.</param>
public sealed record CareReportResult(OpStatus Status, CareReport? Report);

/// <summary>Customer-care figures for members who may read them.</summary>
public interface ICareReportService
{
    /// <summary>Reads the figures of whole days; <see cref="Guid.Empty"/> covers every channel account.</summary>
    Task<CareReportResult> GetAsync(
        RequestContext context,
        long fromUnixMs,
        long toUnixMs,
        int utcOffsetMinutes,
        Guid channelAccountId,
        CancellationToken ct = default);
}
