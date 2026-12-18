// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.LocalStore;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

/// <summary>
/// Disk-only reads and local writes of <see cref="SocketWorkspaceSession"/> backed by the per-scope local store.
/// </summary>
public sealed partial class SocketWorkspaceSession : ILocalCacheWorkspaceSession
{
    private readonly Lock _persistLock = new();
    private Task _persistTail = Task.CompletedTask;

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationRoomItem>> LoadCachedRoomsAsync(CancellationToken ct = default)
        => _store.LoadRoomsAsync(ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ChatMessageItem>> LoadCachedMessagesAsync(Guid roomId, CancellationToken ct = default)
        => _store.LoadMessagesAsync(roomId, CachedMessageLimit, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationMemberItem>> LoadCachedMembersAsync(Guid roomId, CancellationToken ct = default)
        => _store.LoadMembersAsync(roomId, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<ConversationLabelItem>> LoadCachedLabelsAsync(CancellationToken ct = default)
        => _store.LoadLabelsAsync(ct);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default)
        => _store.LoadDraftsAsync(ct);

    /// <inheritdoc />
    public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default)
        => _store.SaveDraftAsync(roomId, draft, ct);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default)
        => _store.LoadSavedAttachmentPathsAsync(ct);

    /// <inheritdoc />
    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default)
        => _store.SetSavedAttachmentPathAsync(messageId, localPath, ct);

    /// <summary>Queues the write-through of a pushed message; pushes persist strictly in arrival order.</summary>
    private Task PersistPushAsync(StoredMessage stored)
    {
        lock (_persistLock)
        {
            Task result = this.PersistPushCoreAsync(_persistTail, stored);
            _persistTail = result;
            return result;
        }
    }

    private async Task PersistPushCoreAsync(Task previous, StoredMessage stored)
    {
        await previous.ConfigureAwait(false);
        try
        {
            Guid roomId = stored.Message.RoomId;
            await _store.UpsertMessagesAsync(roomId, [stored], CancellationToken.None).ConfigureAwait(false);

            // The room event stream is gapless: only a contiguous mod_seq may advance the cursor,
            // otherwise the next delta sync catches up from the old cursor.
            long current = await _store.GetHighestModSeqAsync(roomId, CancellationToken.None).ConfigureAwait(false);
            if (stored.ModSeq == current + 1)
            {
                await _store.SetHighestModSeqAsync(roomId, stored.ModSeq, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write: never surface or log message content.
        }
    }
}
