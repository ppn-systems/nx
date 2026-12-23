// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Storage;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Domain.Identity;

namespace Nx.Application.Storage;

/// <summary>Storage use and limit administration behind <see cref="Permissions.OrganizationSettingsManage"/>.</summary>
public sealed class StorageUsageService : IStorageUsageService
{
    /// <summary>Months of upload the figures cover, the current one included.</summary>
    public const int Months = 12;

    private readonly IStorageUsageStore _store;
    private readonly StorageQuota _quota;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="StorageUsageService"/>.</summary>
    public StorageUsageService(IStorageUsageStore store, StorageQuota quota, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(quota);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _quota = quota;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<StorageUsageOutcome> GetUsageAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return new StorageUsageOutcome(guard, null, 0, 0);
        }

        DateTimeOffset now = _time.GetUtcNow().ToUniversalTime();
        DateTimeOffset firstMonth = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1 - Months);
        StorageUsageFigures figures = await _store
            .GetUsageAsync(context.OrganizationId, context.MemberId, firstMonth, ct)
            .ConfigureAwait(false);
        long? limit = await _store.GetLimitAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return new StorageUsageOutcome(OpStatus.Ok, figures, limit ?? 0, _quota.CeilingBytes ?? 0);
    }

    /// <inheritdoc />
    public async Task<OpStatus> SetLimitAsync(RequestContext context, long limitBytes, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return guard;
        }

        if (limitBytes < 0 || limitBytes > (_quota.CeilingBytes ?? long.MaxValue))
        {
            return OpStatus.Invalid;
        }

        OpStatus status = await _store
            .SetLimitAsync(
                context.OrganizationId,
                context.MemberId,
                limitBytes == 0 ? null : limitBytes,
                old => AuditDetail.StorageLimit(old ?? 0, limitBytes),
                _time.GetUtcNow(),
                ct)
            .ConfigureAwait(false);
        _quota.Forget(context.OrganizationId);
        return status;
    }

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.OrganizationSettingsManage) ? OpStatus.Ok : OpStatus.Forbidden;
    }
}
