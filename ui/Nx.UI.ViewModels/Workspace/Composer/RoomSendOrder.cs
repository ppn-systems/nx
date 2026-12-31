// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;

namespace Nx.UI.ViewModels.Workspace.Composer;

/// <summary>
/// Sends of one room go out one after the other, in the order they were started; rooms do not wait for each other.
/// Used from the UI thread only.
/// </summary>
internal sealed class RoomSendOrder
{
    private readonly Dictionary<Guid, Task<MessageFailureReason?>> _last = [];

    /// <summary>
    /// Runs <paramref name="send"/> after the sends of the room that are not done. It gets why the one it waited for
    /// ended held on this device, or <see langword="null"/>, and returns the same for the one after it.
    /// </summary>
    public async Task RunAsync(Guid roomId, Func<MessageFailureReason?, Task<MessageFailureReason?>> send)
    {
        Task<MessageFailureReason?>? before = _last.GetValueOrDefault(roomId);
        TaskCompletionSource<MessageFailureReason?> done = new();
        _last[roomId] = done.Task;
        MessageFailureReason? held = null;
        try
        {
            if (before is not null)
            {
                held = await before.ConfigureAwait(true);
            }

            held = await send(held).ConfigureAwait(true);
        }
        finally
        {
            if (_last[roomId] == done.Task)
            {
                _ = _last.Remove(roomId);
            }

            done.SetResult(held);
        }
    }
}
