// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Socket.Omnichannel.Customers;

namespace Nx.Socket.Omnichannel.Abstractions;

/// <summary>Customer-care figures.</summary>
public interface ICareReportSocketClient
{
    /// <summary>
    /// Reads the figures of whole days at <paramref name="utcOffsetMinutes"/>; <see cref="Guid.Empty"/> covers every channel account.
    /// </summary>
    Task<CareReportOutcome> GetCareReportAsync(
        long fromUnixMs,
        long toUnixMs,
        int utcOffsetMinutes,
        Guid channelAccountId,
        CancellationToken ct = default);
}
