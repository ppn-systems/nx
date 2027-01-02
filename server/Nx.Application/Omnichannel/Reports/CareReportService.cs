// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Access;
using Nx.Contracts.Common;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Reports;

namespace Nx.Application.Omnichannel.Reports;

/// <summary>Customer-care figures: requires <see cref="Permissions.OmnichannelReportRead"/> and reads only the caller's organization.</summary>
public sealed class CareReportService : ICareReportService
{
    /// <summary>Most members one report lists.</summary>
    public const int MaxMembers = 200;

    private readonly IMemberDirectoryReader _members;
    private readonly ICareReportStore _store;

    /// <summary>Initializes a new <see cref="CareReportService"/>.</summary>
    public CareReportService(IMemberDirectoryReader members, ICareReportStore store)
    {
        ArgumentNullException.ThrowIfNull(members);
        ArgumentNullException.ThrowIfNull(store);
        _members = members;
        _store = store;
    }

    /// <inheritdoc />
    public async Task<CareReportResult> GetAsync(
        RequestContext context,
        long fromUnixMs,
        long toUnixMs,
        int utcOffsetMinutes,
        Guid channelAccountId,
        CancellationToken ct = default)
    {
        OpStatus gate = await CallerAccess.RequireActivePermissionAsync(_members, context, Permissions.OmnichannelReportRead, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return new CareReportResult(gate, null);
        }

        if (!CareReportPeriod.TryCreate(fromUnixMs, toUnixMs, utcOffsetMinutes, out CareReportPeriod period))
        {
            return new CareReportResult(OpStatus.Invalid, null);
        }

        CareReport? report = await _store
            .ReadAsync(context.OrganizationId, period, channelAccountId == Guid.Empty ? null : channelAccountId, MaxMembers, ct)
            .ConfigureAwait(false);
        return report is null ? new CareReportResult(OpStatus.NotFound, null) : new CareReportResult(OpStatus.Ok, report);
    }
}
