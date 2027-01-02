// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Storage;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles.Storage;

/// <summary>Sums and limits held in memory; the figures are whatever the test sets.</summary>
public sealed class InMemoryStorageUsageStore : IStorageUsageStore
{
    /// <summary>Stored bytes per organization.</summary>
    public Dictionary<OrganizationId, long> Used { get; } = [];

    /// <summary>Unfinished uploads per organization.</summary>
    public Dictionary<OrganizationId, List<StoragePendingUpload>> Pending { get; } = [];

    /// <summary>Limit per organization.</summary>
    public Dictionary<OrganizationId, long> Limits { get; } = [];

    /// <summary>Number of admission sums read.</summary>
    public int SumReads { get; private set; }

    /// <summary>Number of figures queries started.</summary>
    public int FigureReads { get; private set; }

    /// <summary>Runs inside each admission sum read, before it answers.</summary>
    public Func<Task>? OnSumRead { get; set; }

    /// <summary>Answers a figures query; the default reports the stored bytes alone.</summary>
    public Func<OrganizationId, CancellationToken, Task<StorageUsageSums>>? OnFiguresRead { get; set; }

    /// <summary>Rooms each caller may know, by name.</summary>
    public Dictionary<(MemberId Caller, Guid Room), string> RoomNames { get; } = [];

    /// <summary>Audit details written by limit changes.</summary>
    public List<string> Audits { get; } = [];

    /// <inheritdoc />
    public async Task<StorageAdmissionSum> GetAdmissionSumAsync(OrganizationId organizationId, DateTimeOffset pendingSinceUtc, CancellationToken ct = default)
    {
        this.SumReads++;
        if (this.OnSumRead is { } hook)
        {
            await hook().ConfigureAwait(false);
        }

        return new StorageAdmissionSum(
            this.Used.GetValueOrDefault(organizationId),
            [.. this.Pending.GetValueOrDefault(organizationId, []).Where(p => p.CreatedAt > pendingSinceUtc)]);
    }

    /// <inheritdoc />
    public Task<StorageUsageSums> GetUsageAsync(OrganizationId organizationId, DateTimeOffset firstMonthUtc, CancellationToken ct = default)
    {
        this.FigureReads++;
        return this.OnFiguresRead is { } read
            ? read(organizationId, ct)
            : Task.FromResult(new StorageUsageSums(this.Used.GetValueOrDefault(organizationId), 0, 0, 0, [], [], [], []));
    }

    /// <inheritdoc />
    public Task<StorageHolderNames> GetHolderNamesAsync(OrganizationId organizationId, MemberId callerId, IReadOnlyList<Guid> memberIds, IReadOnlyList<Guid> roomIds, CancellationToken ct = default)
        => Task.FromResult(new StorageHolderNames(
            new Dictionary<Guid, string>(),
            this.RoomNames.Where(n => n.Key.Caller == callerId && roomIds.Contains(n.Key.Room)).ToDictionary(n => n.Key.Room, n => n.Value)));

    /// <inheritdoc />
    public Task<long?> GetLimitAsync(OrganizationId organizationId, CancellationToken ct = default)
        => Task.FromResult(this.Limits.TryGetValue(organizationId, out long limit) ? limit : (long?)null);

    /// <inheritdoc />
    public Task<OpStatus> SetLimitAsync(OrganizationId organizationId, MemberId actorId, long? limitBytes, Func<long?, string> auditDetail, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(auditDetail);
        long? old = this.Limits.TryGetValue(organizationId, out long held) ? held : null;
        if (old != limitBytes)
        {
            if (limitBytes is { } limit)
            {
                this.Limits[organizationId] = limit;
            }
            else
            {
                _ = this.Limits.Remove(organizationId);
            }

            this.Audits.Add(auditDetail(old));
        }

        return Task.FromResult(OpStatus.Ok);
    }
}
