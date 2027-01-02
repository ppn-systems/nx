// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;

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
    public async Task<MessageSearchPage> SearchRoomMessagesAsync(Guid roomId, string query, Guid? senderMemberId = null, DateTimeOffset? fromUtc = null, DateTimeOffset? toUtc = null, int limit = 30, MessageSearchCursor? before = null, CancellationToken ct = default)
    {
        MessageSearchPage page = await _search.SearchRoomMessagesAsync(roomId, query, senderMemberId, fromUtc, toUtc, limit, before, ct).ConfigureAwait(false);
        return page with { Messages = await this.NamedAsync(Task.FromResult(page.Messages), ct, waitBriefly: true).ConfigureAwait(false) };
    }

    /// <inheritdoc />
    public async Task<RoomHistoryPage> LoadRoomHistoryAsync(Guid roomId, long beforeRoomSeq, int limit, CancellationToken ct = default)
        => await this.TakeHistoryAsync(roomId, await _search.LoadRoomHistoryAsync(roomId, beforeRoomSeq, limit, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    /// <inheritdoc />
    public async Task<RoomHistoryPage> LoadRoomHistoryAroundAsync(Guid roomId, Guid messageId, int limit, CancellationToken ct = default)
        => await this.TakeHistoryAsync(roomId, await _search.LoadRoomHistoryAroundAsync(roomId, messageId, limit, ct).ConfigureAwait(false), ct).ConfigureAwait(false);

    private async Task<RoomHistoryPage> TakeHistoryAsync(Guid roomId, RoomHistoryPage page, CancellationToken ct)
    {
        _roomSync.NoteHistory(roomId, page.Messages);
        return page with { Messages = await this.NamedAsync(Task.FromResult(page.Messages), ct).ConfigureAwait(false) };
    }

    /// <inheritdoc />
    public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _objectTransfer.DownloadBytesAsync(objectId, ct);

    /// <inheritdoc />
    public bool IsObjectCachedLocally(Guid objectId) => _objectTransfer.IsCached(objectId);

    /// <inheritdoc />
    public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        => _objectTransfer.TryReadCachedAsync(objectId, ct);
}
