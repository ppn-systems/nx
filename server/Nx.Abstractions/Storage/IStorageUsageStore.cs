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

/// <summary>Stored bytes of one member or room, without its name.</summary>
/// <param name="Id">Member or room id.</param>
/// <param name="SizeBytes">Stored bytes.</param>
public readonly record struct StorageHolderSum(Guid Id, long SizeBytes);

/// <summary>Names one caller may see for the ids of the figures.</summary>
/// <param name="Members">Display name by member id.</param>
/// <param name="Rooms">Name by id of the rooms the caller may know.</param>
public sealed record StorageHolderNames(IReadOnlyDictionary<Guid, string> Members, IReadOnlyDictionary<Guid, string> Rooms);

/// <summary>An upload that has a ticket and no stored file yet.</summary>
/// <param name="UploaderId">Member who asked for the ticket.</param>
/// <param name="SizeBytes">Declared size.</param>
/// <param name="CreatedAt">When the ticket was issued.</param>
public readonly record struct StoragePendingUpload(MemberId UploaderId, long SizeBytes, DateTimeOffset CreatedAt);

/// <summary>What decides an upload.</summary>
/// <param name="StoredBytes">Stored files, those waiting for deletion included; unfinished uploads are not in it.</param>
/// <param name="Pending">Unfinished uploads issued after the instant asked for.</param>
public sealed record StorageAdmissionSum(long StoredBytes, IReadOnlyList<StoragePendingUpload> Pending);

/// <summary>
/// Storage use of one organization, the same for every caller. Every figure counts a blob that several rows share once. A file
/// waiting for deletion is in <paramref name="TotalBytes"/> and <paramref name="WaitingBytes"/> only.
/// </summary>
/// <param name="TotalBytes">Every stored byte, unfinished uploads included.</param>
/// <param name="PendingBytes">Part of the total in unfinished uploads.</param>
/// <param name="WaitingBytes">Part of the total waiting for deletion.</param>
/// <param name="DirectMessageBytes">Bytes of direct messages.</param>
/// <param name="Purposes">Use by purpose.</param>
/// <param name="Months">Use by month of upload.</param>
/// <param name="Members">Members with the most, largest first.</param>
/// <param name="Rooms">Every room that is not a direct message, largest first.</param>
public sealed record StorageUsageSums(
    long TotalBytes,
    long PendingBytes,
    long WaitingBytes,
    long DirectMessageBytes,
    IReadOnlyList<StoragePurposeUsage> Purposes,
    IReadOnlyList<StorageMonthUsage> Months,
    IReadOnlyList<StorageHolderSum> Members,
    IReadOnlyList<StorageHolderSum> Rooms);

/// <summary>Stored bytes of one member or room.</summary>
/// <param name="Id">Member or room id.</param>
/// <param name="Name">Member display name or room name (never logged).</param>
/// <param name="SizeBytes">Stored bytes.</param>
public sealed record StorageHolderUsage(Guid Id, string Name, long SizeBytes);

/// <summary>The figures as one caller sees them.</summary>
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
    /// <summary>
    /// Reads what decides an upload of <paramref name="organizationId"/>: the stored bytes, and the unfinished uploads issued
    /// after <paramref name="pendingSinceUtc"/>.
    /// </summary>
    Task<StorageAdmissionSum> GetAdmissionSumAsync(
        OrganizationId organizationId,
        DateTimeOffset pendingSinceUtc,
        CancellationToken ct = default);

    /// <summary>Reads the sums of <paramref name="organizationId"/>; months older than <paramref name="firstMonthUtc"/> are left out.</summary>
    Task<StorageUsageSums> GetUsageAsync(
        OrganizationId organizationId,
        DateTimeOffset firstMonthUtc,
        CancellationToken ct = default);

    /// <summary>
    /// Reads the names of the members, and of the rooms <paramref name="callerId"/> may know: a public channel or a room the
    /// caller is in.
    /// </summary>
    Task<StorageHolderNames> GetHolderNamesAsync(
        OrganizationId organizationId,
        MemberId callerId,
        IReadOnlyList<Guid> memberIds,
        IReadOnlyList<Guid> roomIds,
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
