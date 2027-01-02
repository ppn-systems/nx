// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;

namespace Nx.Application.Storage;

/// <summary>Storage use and limit administration behind <see cref="Permissions.OrganizationSettingsManage"/>.</summary>
public sealed class StorageUsageService : IStorageUsageService
{
    /// <summary>Months of upload the figures cover, the current one included.</summary>
    public const int Months = 12;

    /// <summary>Members and rooms listed by name, each.</summary>
    public const int ListSize = 20;

    private readonly IStorageUsageStore _store;
    private readonly StorageFiguresCache<StorageUsageSums> _figures;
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
        _figures = new StorageFiguresCache<StorageUsageSums>(time);
    }

    /// <inheritdoc />
    public async Task<StorageUsageOutcome> GetUsageAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return new StorageUsageOutcome(guard, null, 0, 0);
        }

        OrganizationId organizationId = context.OrganizationId;
        DateTimeOffset now = _time.GetUtcNow().ToUniversalTime();
        DateTimeOffset firstMonth = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1 - Months);
        FiguresSnapshot<StorageUsageSums> snapshot = await _figures
            .GetAsync(organizationId, token => _store.GetUsageAsync(organizationId, firstMonth, token), ct)
            .ConfigureAwait(false);
        StorageUsageSums sums = snapshot.Sums;

        // Names depend on who asks, so they are never held with the sums.
        StorageHolderNames names = await _store
            .GetHolderNamesAsync(
                organizationId,
                context.MemberId,
                [.. sums.Members.Select(static m => m.Id)],
                [.. sums.Rooms.Select(static r => r.Id)],
                ct)
            .ConfigureAwait(false);
        StorageHolderUsage[] members = [.. Named(sums.Members, names.Members)];
        StorageHolderUsage[] rooms = [.. Named(sums.Rooms, names.Rooms).Take(ListSize)];
        StorageUsageFigures figures = new(
            sums.TotalBytes,
            sums.PendingBytes,
            sums.WaitingBytes,
            sums.DirectMessageBytes,
            sums.Rooms.Sum(static r => r.SizeBytes) - rooms.Sum(static r => r.SizeBytes),
            sums.Purposes,
            sums.Months,
            members,
            rooms);
        long? limit = await _store.GetLimitAsync(organizationId, ct).ConfigureAwait(false);
        return new StorageUsageOutcome(OpStatus.Ok, figures, limit ?? 0, _quota.CeilingBytes ?? 0, snapshot.ReadAt);
    }

    /// <inheritdoc />
    public async Task<StorageLevelOutcome> GetLevelAsync(RequestContext context, CancellationToken ct = default)
    {
        OpStatus guard = Guard(context);
        if (guard != OpStatus.Ok)
        {
            return new StorageLevelOutcome(guard, 0, 0);
        }

        (long limit, long used) = await _quota.ReadLevelAsync(context.OrganizationId, ct).ConfigureAwait(false);
        return new StorageLevelOutcome(OpStatus.Ok, limit, used);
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
        this.Forget(context.OrganizationId);
        return status;
    }

    /// <summary>Drops the held figures and quota of an organization, after its stored files changed.</summary>
    public void Forget(OrganizationId organizationId)
    {
        _quota.Forget(organizationId);
        _figures.Forget(organizationId);
    }

    private static IEnumerable<StorageHolderUsage> Named(IReadOnlyList<StorageHolderSum> sums, IReadOnlyDictionary<Guid, string> names)
        => sums.Where(s => names.ContainsKey(s.Id)).Select(s => new StorageHolderUsage(names[s.Id], s.SizeBytes));

    private static OpStatus Guard(RequestContext context)
    {
        if (context.OrganizationId.IsEmpty || context.MemberId.IsEmpty)
        {
            return OpStatus.Unauthorized;
        }

        return context.Permissions.HasPermission(Permissions.OrganizationSettingsManage) ? OpStatus.Ok : OpStatus.Forbidden;
    }
}
