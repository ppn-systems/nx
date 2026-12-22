// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// The loads of the room list of one workspace, run one at a time and in the order asked for, so that an older list is
/// never applied or stored over a newer one. Used from the UI thread only.
/// </summary>
internal sealed class RoomListLoads : IDisposable
{
    private Task _last = Task.CompletedTask;
    private CancellationTokenSource? _network;

    /// <summary>Cancels the load that is asking the server: its connection is gone, and the next one must not wait.</summary>
    public void Abandon() => _network?.Cancel();

    /// <summary>
    /// Runs <paramref name="load"/> after those before it. <see cref="Abandon"/> reaches it only when it
    /// <paramref name="asksServer"/>; an abandoned load returns without an error.
    /// </summary>
    public async Task RunAsync(Func<CancellationToken, Task> load, bool asksServer, CancellationToken ct)
    {
        Task before = _last;
        TaskCompletionSource turn = new();
        _last = turn.Task;
        try
        {
            await before.WaitAsync(ct).ConfigureAwait(true);
            using CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (asksServer)
            {
                _network = source;
            }

            try
            {
                await load(source.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // Abandoned.
            }
            finally
            {
                _network = null;
            }
        }
        finally
        {
            // A caller that gave up while waiting still keeps its place until the one before it is done.
            if (before.IsCompleted)
            {
                turn.SetResult();
            }
            else
            {
                _ = before.ContinueWith(
                    static (_, state) => ((TaskCompletionSource)state!).SetResult(),
                    turn,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }

    public void Dispose()
    {
        this.Abandon();
        _network?.Dispose();
    }
}
