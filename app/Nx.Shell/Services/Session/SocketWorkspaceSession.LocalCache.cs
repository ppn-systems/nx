// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Services.Rooms;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Session;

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
    {
        _omnichannelRooms.NoteOpened(roomId);
        return this.LoadNamedCachedMessagesAsync(roomId, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ConversationMemberItem>> LoadCachedMembersAsync(Guid roomId, CancellationToken ct = default)
    {
        IReadOnlyList<ConversationMemberItem> members = await _store.LoadMembersAsync(roomId, ct).ConfigureAwait(false);
        _memberDirectory.Learn(members, onlyMissing: true);
        return members;
    }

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
    public Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default)
        => _store.LoadKeptMessagesAsync(ct);

    /// <inheritdoc />
    public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default)
        => _store.SaveKeptMessageAsync(kept, ct);

    /// <inheritdoc />
    public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default)
        => _store.RemoveKeptMessageAsync(roomId, clientMessageId, ct);

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default)
        => _store.LoadSavedAttachmentPathsAsync(ct);

    /// <inheritdoc />
    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default)
        => _store.SetSavedAttachmentPathAsync(messageId, localPath, ct);

    private async Task<IReadOnlyList<ChatMessageItem>> LoadNamedCachedMessagesAsync(Guid roomId, CancellationToken ct)
    {
        IReadOnlyList<ChatMessageItem> messages = await _store.LoadMessagesAsync(roomId, RoomSyncSessionService.CachedMessageLimit, ct).ConfigureAwait(false);
        return await this.WithMemberNamesAsync(messages, waitBriefly: false, ct).ConfigureAwait(false);
    }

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
            _ = await _store.UpsertPushedMessageAsync(roomId, stored, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Best-effort cache write: never surface or log message content.
        }
    }
}
