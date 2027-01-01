// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Messages only this device holds.</content>
public sealed partial class DiskLocalWorkspaceStore
{
    /// <inheritdoc />
    public Task<IReadOnlyList<KeptMessage>> LoadKeptMessagesAsync(CancellationToken ct = default)
        => _queue.RunAsync(workerCt => Task.FromResult<IReadOnlyList<KeptMessage>>(this.Read(s =>
        {
            List<KeptMessage> result = [];
            foreach (KeptRow row in s.Scan<KeptRow>())
            {
                if (JsonSerializer.Deserialize(row.Payload, LocalStoreJsonContext.Default.KeptMessage) is { } kept)
                {
                    result.Add(kept);
                }
            }

            result.Sort(static (a, b) => a.Order.CompareTo(b.Order));
            return result;
        })), ct);

    /// <inheritdoc />
    public Task SaveKeptMessageAsync(KeptMessage kept, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(kept);
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w => w.Put(new KeptRow
            {
                Id = RowKeys.Kept(kept.Message.RoomId, kept.Message.ClientMessageId),
                RoomId = kept.Message.RoomId,
                Payload = JsonSerializer.SerializeToUtf8Bytes(kept, LocalStoreJsonContext.Default.KeptMessage),
            }));
            return Task.CompletedTask;
        }, ct);
    }

    /// <inheritdoc />
    public Task RemoveKeptMessageAsync(Guid roomId, Guid clientMessageId, CancellationToken ct = default)
    {
        return _queue.RunAsync(workerCt =>
        {
            this.Write(w => _ = w.Delete<KeptRow>(RowKeys.Kept(roomId, clientMessageId)));
            return Task.CompletedTask;
        }, ct);
    }
}
