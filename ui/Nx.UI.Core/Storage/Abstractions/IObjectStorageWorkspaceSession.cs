// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Storage.Abstractions;

/// <summary>
/// Segregated workspace session port for downloading private S3 object bytes.
/// </summary>
public interface IObjectStorageWorkspaceSession
{
    /// <summary>Downloads raw object bytes by <paramref name="objectId"/> using short-lived presigned URLs and local cache.</summary>
    Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default);

    /// <summary>True when the object bytes are already on this device. Synchronous file check, no network.</summary>
    bool IsObjectCachedLocally(Guid objectId);

    /// <summary>Reads object bytes from the local disk cache only; never touches the network.</summary>
    Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default);
}
