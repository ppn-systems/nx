// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Messages;

namespace Nx.UI.Storage.LocalStore;

/// <content>
/// Messages only this device holds, in the <c>kv</c> table under <c>kept:{room}:{client message id}</c>. In a range
/// scan <c>;</c> is the character after <c>:</c>.
/// </content>
public sealed partial class SqliteLocalWorkspaceStore
{
    private const string DeleteRoomKeptSql = "DELETE FROM kv WHERE key >= 'kept:' || $room || ':' AND key < 'kept:' || $room || ';'";

    /// <inheritdoc />
    public Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default)
    {
        return _queue.RunAsync<IReadOnlyList<KeptMessage>>(async workerCt =>
        {
            List<KeptMessage> result = [];
            using SqliteCommand cmd = this.Command("SELECT value FROM kv WHERE key >= 'kept:' AND key < 'kept;'");
            using SqliteDataReader reader = await cmd.ExecuteReaderAsync(workerCt).ConfigureAwait(false);
            while (await reader.ReadAsync(workerCt).ConfigureAwait(false))
            {
                KeptMessage? kept = JsonSerializer.Deserialize(reader.GetString(0), LocalStoreJsonContext.Default.KeptMessage);
                if (kept is not null)
                {
                    result.Add(kept);
                }
            }

            result.Sort(static (a, b) => a.Order.CompareTo(b.Order));
            return result;
        }, ct);
    }

    /// <inheritdoc />
    public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kept);
        return _queue.RunAsync(async workerCt =>
        {
            using SqliteCommand cmd = this.Command("INSERT OR REPLACE INTO kv(key, value) VALUES($key, $value)");
            _ = cmd.Parameters.AddWithValue("$key", KeptKey(kept.Message.RoomId, kept.Message.ClientMessageId));
            _ = cmd.Parameters.AddWithValue("$value", JsonSerializer.Serialize(kept, LocalStoreJsonContext.Default.KeptMessage));
            _ = await cmd.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    /// <inheritdoc />
    public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default)
    {
        return _queue.RunAsync(async workerCt =>
        {
            using SqliteCommand cmd = this.Command("DELETE FROM kv WHERE key = $key");
            _ = cmd.Parameters.AddWithValue("$key", KeptKey(roomId, clientMessageId));
            _ = await cmd.ExecuteNonQueryAsync(workerCt).ConfigureAwait(false);
        }, ct);
    }

    private static string KeptKey(Guid roomId, Guid clientMessageId) => "kept:" + Id(roomId) + ":" + Id(clientMessageId);
}
