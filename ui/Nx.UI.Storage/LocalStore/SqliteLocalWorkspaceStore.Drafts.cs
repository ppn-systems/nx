// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Models;

namespace Nx.UI.Storage.LocalStore;

/// <content>Drafts and the local paths of saved attachments.</content>
public sealed partial class SqliteLocalWorkspaceStore
{
    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, RoomDraftState>> LoadDraftsAsync(CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyDictionary<Guid, RoomDraftState>>(async workerCt =>
        {
            Dictionary<Guid, RoomDraftState> result = [];
            using SqliteCommand cmd = this.Command("SELECT room_id, payload FROM drafts");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                RoomDraftState? draft = JsonSerializer.Deserialize(reader.GetString(1), LocalStoreJsonContext.Default.RoomDraftState);
                if (draft is not null && Guid.TryParse(reader.GetString(0), out Guid roomId))
                {
                    result[roomId] = draft;
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task SaveDraftAsync(Guid roomId, RoomDraftState? draft, CancellationToken ct = default)
    {
        return _queue.RunAsync(async workerCt =>
        {
            if (draft is null || (string.IsNullOrWhiteSpace(draft.Text) && draft.QuoteReply is null))
            {
                using SqliteCommand delete = this.Command("DELETE FROM drafts WHERE room_id = $room");
                _ = delete.Parameters.AddWithValue("$room", Id(roomId));
                _ = await delete.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
                return;
            }

            using SqliteCommand upsert = this.Command(
                "INSERT OR REPLACE INTO drafts(room_id, payload) VALUES($room, $payload)");
            _ = upsert.Parameters.AddWithValue("$room", Id(roomId));
            _ = upsert.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(draft, LocalStoreJsonContext.Default.RoomDraftState));
            _ = await upsert.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, string>> LoadSavedAttachmentPathsAsync(CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyDictionary<Guid, string>>(async workerCt =>
        {
            Dictionary<Guid, string> result = [];
            using SqliteCommand cmd = this.Command("SELECT message_id, local_path FROM saved_attachments");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                if (Guid.TryParse(reader.GetString(0), out Guid messageId))
                {
                    result[messageId] = reader.GetString(1);
                }
            }

            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task SetSavedAttachmentPathAsync(Guid messageId, string localPath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(localPath);
        return _queue.RunAsync(async workerCt =>
        {
            using SqliteCommand cmd = this.Command(
                "INSERT INTO saved_attachments(message_id, local_path) VALUES($message, $path) " +
                "ON CONFLICT(message_id) DO UPDATE SET local_path = excluded.local_path");
            _ = cmd.Parameters.AddWithValue("$message", Id(messageId));
            _ = cmd.Parameters.AddWithValue("$path", localPath);
            _ = await cmd.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }
}
