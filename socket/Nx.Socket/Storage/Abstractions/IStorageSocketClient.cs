// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Socket.Storage;

namespace Nx.Socket.Abstractions;

/// <summary>
/// Private S3 object upload/download ticket negotiation.
/// </summary>
public interface IStorageSocketClient
{
    /// <summary>Requests a short-lived upload ticket for private S3 storage.</summary>
    Task<ObjectUploadTicketOutcome> RequestObjectUploadAsync(
        StorageObjectPurpose purpose,
        Guid roomId,
        string originalFileName,
        string contentType,
        long sizeBytes,
        int imageWidth = 0,
        int imageHeight = 0,
        CancellationToken ct = default);

    /// <summary>Marks a pending upload object as committed.</summary>
    Task<OpStatus> CompleteObjectUploadAsync(Guid objectId, CancellationToken ct = default);

    /// <summary>Requests a short-lived download ticket for an authorized storage object.</summary>
    Task<ObjectDownloadTicketOutcome> RequestObjectDownloadAsync(Guid objectId, CancellationToken ct = default);

    /// <summary>Requests a finished upload link, for a client that cannot reach the sidecar.</summary>
    Task<ObjectUploadLinkOutcome> RequestObjectUploadLinkAsync(
        StorageObjectPurpose purpose,
        string originalFileName,
        string contentType,
        long sizeBytes,
        CancellationToken ct = default);

    /// <summary>Requests a finished download link, for a client that cannot reach the sidecar.</summary>
    Task<ObjectDownloadLinkOutcome> RequestObjectDownloadLinkAsync(Guid objectId, CancellationToken ct = default);

    /// <summary>Reads the storage use and limit of the organization.</summary>
    Task<StorageUsageSnapshot> GetStorageUsageAsync(CancellationToken ct = default);

    /// <summary>Reads the use against the limit that applies, without the figures.</summary>
    Task<StorageLevelSnapshot> GetStorageLevelAsync(CancellationToken ct = default);

    /// <summary>Sets the organization's storage limit in bytes; 0 removes it.</summary>
    Task<OpStatus> SetStorageLimitAsync(long limitBytes, CancellationToken ct = default);
}
