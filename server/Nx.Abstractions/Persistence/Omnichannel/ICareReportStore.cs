// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Reports;

namespace Nx.Abstractions.Persistence.Omnichannel;

/// <summary>Reads the customer-care figures of one organization.</summary>
public interface ICareReportStore
{
    /// <summary>
    /// Returns the figures of <paramref name="period"/>, for one channel account or all of them, with at most
    /// <paramref name="memberLimit"/> members; <see langword="null"/> when the account is not of the organization.
    /// </summary>
    Task<CareReport?> ReadAsync(
        OrganizationId organizationId,
        CareReportPeriod period,
        Guid? channelAccountId,
        int memberLimit,
        CancellationToken ct = default);
}
