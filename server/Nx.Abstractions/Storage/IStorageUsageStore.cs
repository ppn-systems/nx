// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Storage;

/// <summary>Stored bytes of one purpose.</summary>
/// <param name="Purpose">Purpose of the files.</param>
/// <param name="SizeBytes">Stored bytes.</param>
public readonly record struct StoragePurposeUsage(StorageObjectPurpose Purpose, long SizeBytes);

/// <summary>Stored bytes uploaded in one calendar month (UTC).</summary>
/// <param name="MonthStartUtc">First instant of the month.</param>
/// <param name="SizeBytes">Stored bytes.</param>
public readonly record struct StorageMonthUsage(DateTimeOffset MonthStartUtc, long SizeBytes);

/// <summary>Stored bytes of one member or room.</summary>
/// <param name="Id">Member or room id.</param>
/// <param name="Name">Member display name or room name (never logged).</param>
/// <param name="SizeBytes">Stored bytes.</param>
public sealed record StorageHolderUsage(Guid Id, string Name, long SizeBytes);

/// <summary>
/// Storage use of one organization. Every figure counts a blob that several rows share once. A file waiting for deletion is
/// in <paramref name="TotalBytes"/> and <paramref name="WaitingBytes"/> only.
/// </summary>
public sealed record StorageUsageFigures(
    long TotalBytes,
    long PendingBytes,
    long WaitingBytes,
    long DirectMessageBytes,
    long OtherRoomBytes,
    IReadOnlyList<StoragePurposeUsage> Purposes,
    IReadOnlyList<StorageMonthUsage> Months,
    IReadOnlyList<StorageHolderUsage> Members,
    IReadOnlyList<StorageHolderUsage> Rooms);

/// <summary>
/// Organization-isolated persistence port for storage sums and the organization's storage limit.
/// </summary>
public interface IStorageUsageStore
{
    /// <summary>Sums every stored byte of <paramref name="organizationId"/>, a blob that several rows share counted once.</summary>
    Task<long> GetUsedBytesAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>
    /// Reads the figures of <paramref name="organizationId"/>. A room is named only when it is a public channel or
    /// <paramref name="callerId"/> is in it; months older than <paramref name="firstMonthUtc"/> are left out.
    /// </summary>
    Task<StorageUsageFigures> GetUsageAsync(
        OrganizationId organizationId,
        MemberId callerId,
        DateTimeOffset firstMonthUtc,
        CancellationToken ct = default);

    /// <summary>Reads the organization's own limit, or <see langword="null"/> when it has none.</summary>
    Task<long?> GetLimitAsync(OrganizationId organizationId, CancellationToken ct = default);

    /// <summary>
    /// Stores the limit (<see langword="null"/> for none). Writes one audit row with the old and new number, in the same
    /// transaction, only when the value changed; <paramref name="auditDetail"/> builds its detail from the old number. <see cref="OpStatus.NotFound"/> when the organization row does not exist.
    /// </summary>
    Task<OpStatus> SetLimitAsync(
        OrganizationId organizationId,
        MemberId actorId,
        long? limitBytes,
        Func<long?, string> auditDetail,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
