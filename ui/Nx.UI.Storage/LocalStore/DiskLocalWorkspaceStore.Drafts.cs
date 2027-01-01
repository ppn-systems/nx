// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Rooms;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Drafts and the local paths of saved attachments.</content>
public sealed partial class DiskLocalWorkspaceStore
{
    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default)
        => _queue.RunAsync(workerCt => Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(this.Read(s =>
        {
            Dictionary<Guid, RoomDraftState> result = [];
            foreach (DraftRow row in s.Scan<DraftRow>())
            {
                if (JsonSerializer.Deserialize(row.Payload, LocalStoreJsonContext.Default.RoomDraftState) is { } draft)
                {
                    result[row.Id] = draft;
                }
            }

            return result;
        })), ct);

    /// <inheritdoc />
    public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default)
    {
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w =>
            {
                if (draft is null || (string.IsNullOrWhiteSpace(draft.Text) && draft.QuoteReply is null))
                {
                    _ = w.Delete<DraftRow>(roomId);
                    return;
                }

                w.Put(new DraftRow { Id = roomId, Payload = JsonSerializer.SerializeToUtf8Bytes(draft, LocalStoreJsonContext.Default.RoomDraftState) });
            });
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default)
        => _queue.RunAsync(workerCt => Task.FromResult<IReadOnlyDictionary<Guid, string>>(this.Read(s =>
        {
            Dictionary<Guid, string> result = [];
            foreach (SavedPathRow row in s.Scan<SavedPathRow>())
            {
                result[row.Id] = row.Path;
            }

            return result;
        })), ct);

    /// <inheritdoc />
    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w =>
            {
                // The room a path was stamped with stays.
                Guid roomId = w.Table<SavedPathRow>().TryFindByKey(messageId, out SavedPathRow held) ? held.RoomId : messageId;
                w.Put(new SavedPathRow { Id = messageId, RoomId = roomId, Path = localPath });
            });
            return Task.CompletedTask;
        }, ct);
    }

    // The message rows that say which room a saved file came from are about to go; the file and its path stay.
    private static void StampSavedPathRoom(StoreWrite w, Guid roomId)
    {
        foreach (Guid messageId in Keys(RoomMessages(w.Table<MessageRow>(), roomId), static r => r.Id))
        {
            StampSavedPath(w, roomId, messageId);
        }
    }

    private static void StampSavedPath(StoreWrite w, Guid roomId, Guid messageId)
    {
        if (w.Table<SavedPathRow>().TryFindByKey(messageId, out SavedPathRow path) && path.RoomId != roomId)
        {
            path.RoomId = roomId;
            w.Put(in path);
        }
    }
}
