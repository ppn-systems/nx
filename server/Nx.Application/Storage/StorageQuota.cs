// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Application.Storage;

/// <summary>
/// Decides whether an organization has room for one more upload. An organization lives on one node (D8), so the sum is held
/// here and new uploads are added to it instead of summing the table for each one.
/// </summary>
/// <remarks>
/// Rows stored by anything else (customer media, exports, avatars, a purge) are seen when the held sum is read again, at most
/// <see cref="Lifetime"/> later. An upload admitted just before that read may not have its row yet, so two uploads at once can
/// pass the limit by one file.
/// </remarks>
public sealed class StorageQuota
{
    /// <summary>How long a sum and a limit are held.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<OrganizationId, Held> _held = new();
    private readonly IStorageUsageStore _store;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="StorageQuota"/>.</summary>
    /// <param name="store">Source of sums and limits.</param>
    /// <param name="time">Clock for the lifetime.</param>
    /// <param name="ceilingBytes">The operator's ceiling for every organization, or <see langword="null"/>.</param>
    public StorageQuota(IStorageUsageStore store, TimeProvider time, long? ceilingBytes)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(time);

        _store = store;
        _time = time;
        this.CeilingBytes = ceilingBytes is > 0 ? ceilingBytes : null;
    }

    /// <summary>The operator's ceiling, or <see langword="null"/>.</summary>
    public long? CeilingBytes { get; }

    /// <summary>
    /// Counts <paramref name="sizeBytes"/> against the organization's limit and returns <see langword="true"/> when the use
    /// stays at or below it, or when no limit applies.
    /// </summary>
    public async Task<bool> TryAdmitAsync(OrganizationId organizationId, long sizeBytes, CancellationToken ct = default)
    {
        Held held = _held.GetOrAdd(organizationId, static _ => new Held());
        await held.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = _time.GetUtcNow();
            if (held.ReadAt is not { } readAt || now - readAt >= Lifetime || held.Stale)
            {
                held.Stale = false;
                long? own = await _store.GetLimitAsync(organizationId, ct).ConfigureAwait(false);
                held.Limit = Lower(own, this.CeilingBytes);
                held.Used = held.Limit is null ? 0 : await _store.GetUsedBytesAsync(organizationId, ct).ConfigureAwait(false);
                held.ReadAt = now;
            }

            if (held.Limit is not { } limit)
            {
                return true;
            }

            if (sizeBytes > limit - held.Used)
            {
                return false;
            }

            held.Used += sizeBytes;
            return true;
        }
        finally
        {
            _ = held.Gate.Release();
        }
    }

    /// <summary>Makes the next upload of the organization read the limit and the sum again.</summary>
    public void Forget(OrganizationId organizationId)
    {
        if (_held.TryGetValue(organizationId, out Held? held))
        {
            held.Stale = true;
        }
    }

    private static long? Lower(long? first, long? second)
        => first is null ? second : second is null ? first : Math.Min(first.Value, second.Value);

    private sealed class Held
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public volatile bool Stale;

        public DateTimeOffset? ReadAt { get; set; }

        public long? Limit { get; set; }

        public long Used { get; set; }
    }
}
