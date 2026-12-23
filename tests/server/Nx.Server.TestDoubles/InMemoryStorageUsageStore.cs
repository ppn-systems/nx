// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Server.TestDoubles;

/// <summary>Sums and limits held in memory; the figures are whatever the test sets.</summary>
public sealed class InMemoryStorageUsageStore : IStorageUsageStore
{
    /// <summary>Stored bytes per organization.</summary>
    public Dictionary<OrganizationId, long> Used { get; } = [];

    /// <summary>Limit per organization.</summary>
    public Dictionary<OrganizationId, long> Limits { get; } = [];

    /// <summary>Number of sums read.</summary>
    public int SumReads { get; private set; }

    /// <summary>Audit details written by limit changes.</summary>
    public List<string> Audits { get; } = [];

    /// <inheritdoc />
    public Task<long> GetUsedBytesAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        this.SumReads++;
        return Task.FromResult(this.Used.GetValueOrDefault(organizationId));
    }

    /// <inheritdoc />
    public Task<StorageUsageFigures> GetUsageAsync(OrganizationId organizationId, MemberId callerId, DateTimeOffset firstMonthUtc, CancellationToken ct = default)
        => Task.FromResult(new StorageUsageFigures(this.Used.GetValueOrDefault(organizationId), 0, 0, 0, 0, [], [], [], []));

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
