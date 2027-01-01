// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>
/// The store folders this process holds. The engine locks a folder, and an account's earlier session can still be
/// closing when a new one signs in: the new opening waits for it instead of finding the folder busy.
/// </summary>
internal static class StoreRegistry
{
    private static readonly Lock s_lock = new();
    private static readonly Dictionary<string, Task> s_held =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    /// <summary>Waits until nobody holds <paramref name="folder"/>, then holds it until the result is disposed.</summary>
    public static async Task<IDisposable> HoldAsync(string folder, CancellationToken ct)
    {
        string path = Path.GetFullPath(folder);
        while (true)
        {
            Task? earlier;
            lock (s_lock)
            {
                if (!s_held.TryGetValue(path, out earlier))
                {
                    TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    s_held[path] = released.Task;
                    return new Hold(path, released);
                }
            }

            await earlier.WaitAsync(ct).ConfigureAwait(false);
        }
    }

    private sealed class Hold(string path, TaskCompletionSource released) : IDisposable
    {
        public void Dispose()
        {
            lock (s_lock)
            {
                if (released.Task.IsCompleted)
                {
                    return;
                }

                _ = s_held.Remove(path);
                _ = released.TrySetResult();
            }
        }
    }
}
