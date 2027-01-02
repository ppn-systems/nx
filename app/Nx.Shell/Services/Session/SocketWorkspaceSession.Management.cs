// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public Task<OpStatus> SetRoomPreferenceAsync(
        Guid roomId,
        bool isPinned,
        long mutedUntilUnixMs,
        bool isHidden,
        CancellationToken ct = default)
        => _channelRoomStore.Contains(roomId) || _inbox.TryGetListed(roomId, out _)
            ? _markers.ApplyPreferenceAsync(roomId, isPinned, mutedUntilUnixMs, ct)
            : _roomManagement.SetRoomPreferenceAsync(roomId, isPinned, mutedUntilUnixMs, isHidden, ct);

    /// <inheritdoc />
    public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _objectTransfer.DownloadBytesAsync(objectId, ct);

    /// <inheritdoc />
    public bool IsObjectCachedLocally(Guid objectId) => _objectTransfer.IsCached(objectId);

    /// <inheritdoc />
    public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _objectTransfer.TryReadCachedAsync(objectId, ct);
}
