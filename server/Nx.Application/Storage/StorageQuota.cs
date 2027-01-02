// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Application.Storage;

/// <summary>One upload counted against a limit, for as long as its ticket is valid.</summary>
public sealed class StorageAdmission
{
    internal StorageAdmission(MemberId memberId, long sizeBytes, DateTimeOffset expiresAt, bool recorded)
    {
        this.MemberId = memberId;
        this.SizeBytes = sizeBytes;
        this.ExpiresAt = expiresAt;
        this.IsRecorded = recorded;
    }

    internal MemberId MemberId { get; }

    internal long SizeBytes { get; }

    internal DateTimeOffset ExpiresAt { get; }

    internal bool IsRecorded { get; private set; }

    internal bool IsReleased { get; private set; }

    /// <summary>The upload's row is stored: the next read finds it there.</summary>
    public void Record() => this.IsRecorded = true;

    /// <summary>No ticket was issued: the room is free again.</summary>
    public void Release() => this.IsReleased = true;
}

/// <summary>
/// Decides whether an organization has room for one more upload. An organization lives on one node (D8), so the sum is held
/// here and new uploads are added to it instead of summing the table for each one.
/// </summary>
/// <remarks>
/// An upload is checked against the stored files (those waiting for deletion included) and the caller's own unfinished
/// uploads whose ticket is still valid. Unfinished uploads of other members do not count, so that tickets alone cannot fill the
/// limit for everybody. The organization can therefore pass its limit by what other members have in flight. A finished
/// upload counts for everybody, and a purge frees its room, when the sum is read again, at most <see cref="Lifetime"/> later.
/// </remarks>
public sealed class StorageQuota
{
    /// <summary>How long a sum and a limit are held.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private static readonly StorageAdmission s_unlimited = new(default, 0, default, recorded: true);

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
    /// Counts an upload of <paramref name="sizeBytes"/> by <paramref name="memberId"/> against the organization's limit.
    /// Returns <see langword="null"/> when it does not fit.
    /// </summary>
    public async Task<StorageAdmission?> TryAdmitAsync(
        OrganizationId organizationId,
        MemberId memberId,
        long sizeBytes,
        CancellationToken ct = default)
    {
        Held held = _held.GetOrAdd(organizationId, static _ => new Held());
        await held.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            DateTimeOffset now = await this.RefreshAsync(organizationId, held, ct).ConfigureAwait(false);
            if (held.Limit is not { } limit)
            {
                return s_unlimited;
            }

            _ = held.Uploads.RemoveAll(u => u.IsReleased || u.ExpiresAt <= now);
            long own = held.Uploads.Where(u => u.MemberId == memberId).Sum(static u => u.SizeBytes);
            if (sizeBytes > limit - held.Stored - own)
            {
                return null;
            }

            StorageAdmission admission = new(memberId, sizeBytes, now + StorageDomainPolicy.TicketLifetime, recorded: false);
            held.Uploads.Add(admission);
            return admission;
        }
        finally
        {
            _ = held.Gate.Release();
        }
    }

    /// <summary>The limit that applies and the stored bytes held for admission; both <c>0</c> without a limit.</summary>
    public async Task<(long LimitBytes, long UsedBytes)> ReadLevelAsync(OrganizationId organizationId, CancellationToken ct = default)
    {
        Held held = _held.GetOrAdd(organizationId, static _ => new Held());
        await held.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _ = await this.RefreshAsync(organizationId, held, ct).ConfigureAwait(false);
            return held.Limit is { } limit ? (limit, held.Stored) : (0, 0);
        }
        finally
        {
            _ = held.Gate.Release();
        }
    }

    /// <summary>Makes the next read of the organization take the limit and the sum from the store again.</summary>
    public void Forget(OrganizationId organizationId)
    {
        if (_held.TryGetValue(organizationId, out Held? held))
        {
            _ = Interlocked.Increment(ref held.Version);
        }
    }

    private static long? Lower(long? first, long? second)
        => first is null ? second : second is null ? first : Math.Min(first.Value, second.Value);

    // Called under the gate. Nothing held changes until every read has succeeded, and a Forget during the reads leaves the
    // held version behind, so the next call reads again.
    private async Task<DateTimeOffset> RefreshAsync(OrganizationId organizationId, Held held, CancellationToken ct)
    {
        DateTimeOffset now = _time.GetUtcNow();
        long version = Interlocked.Read(ref held.Version);
        if (held.ReadAt is { } readAt && now - readAt < Lifetime && held.ReadVersion == version)
        {
            return now;
        }

        // Taken before the reads: an upload whose row is not stored yet would otherwise be forgotten.
        List<StorageAdmission> unrecorded = [.. held.Uploads.Where(u => !u.IsRecorded && !u.IsReleased && u.ExpiresAt > now)];
        long? limit = Lower(await _store.GetLimitAsync(organizationId, ct).ConfigureAwait(false), this.CeilingBytes);
        StorageAdmissionSum? sum = limit is null
            ? null
            : await _store.GetAdmissionSumAsync(organizationId, now - StorageDomainPolicy.TicketLifetime, ct).ConfigureAwait(false);

        held.Limit = limit;
        held.Stored = sum?.StoredBytes ?? 0;
        held.Uploads =
        [
            .. unrecorded,
            .. (sum?.Pending ?? []).Select(static p => new StorageAdmission(p.UploaderId, p.SizeBytes, p.CreatedAt + StorageDomainPolicy.TicketLifetime, recorded: true)),
        ];
        held.ReadAt = now;
        held.ReadVersion = version;
        return now;
    }

    private sealed class Held
    {
        public long Version;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public long ReadVersion { get; set; }

        public DateTimeOffset? ReadAt { get; set; }

        public long? Limit { get; set; }

        public long Stored { get; set; }

        public List<StorageAdmission> Uploads { get; set; } = [];
    }
}
