// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Database.Abstractions.Exceptions;
using Nalix.Database.Abstractions.Primitives;
using Nx.UI.Storage.LocalStore.Database;

namespace Nx.UI.Storage.LocalStore;

/// <content>Checkpoints: until one, removed text is still in the store's files.</content>
public sealed partial class DiskLocalWorkspaceStore
{
    private readonly CheckpointSchedule _checkpoints = new();
    private readonly ITimer? _checkpointTimer;
    private int _checkpointCount;

    /// <summary>Tests only: how many checkpoints this store has made.</summary>
    internal int CheckpointCount => Volatile.Read(ref _checkpointCount);

    /// <summary>
    /// The app leaves the front or ends: folds the log in when a removal waits or much was written, once nothing else is
    /// queued. A failure is tried again later by itself.
    /// </summary>
    public Task CheckpointWhenLeftAsync() => this.WhenIdleAsync(this.CheckpointIfWantedOnLeave);

    private void QueueCheckpoint() => _ = this.WhenIdleAsync(this.CheckpointIfDue);

    // Runs the step once no other work waits: a checkpoint never delays a read or a write that is already asked for.
    private async Task WhenIdleAsync(Action step)
    {
        try
        {
            while (!await _queue.RunAsync(workerCt =>
            {
                if (_queue.HasWaiting)
                {
                    return Task.FromResult(false);
                }

                step();
                return Task.FromResult(true);
            }, CancellationToken.None).ConfigureAwait(false))
            {
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DatabaseException or InvalidOperationException)
        {
            // Closed meanwhile, or the failure is already noted and handled by the queue.
        }
    }

    private void CheckpointIfDue()
    {
        if (_checkpoints.DueAt is { } due && due <= _time.GetUtcNow())
        {
            this.Checkpoint();
        }
        else
        {
            this.ArmCheckpoint();
        }
    }

    private void CheckpointIfWantedOnLeave()
    {
        if (_checkpoints.IsWantedOnLeave)
        {
            this.Checkpoint();
        }
    }

    private void Checkpoint()
    {
        if (_damaged)
        {
            return;
        }

        // Both purges: no retained log segment and no earlier image keeps what was removed.
        _ = this.Source.Data.CreateSnapshot(pruneWalSegments: true, purgeRetainedSnapshots: true);
        _checkpoints.NoteDone();
        _ = Interlocked.Increment(ref _checkpointCount);
    }

    private void ArmCheckpoint()
    {
        TimeSpan wait = Timeout.InfiniteTimeSpan;
        if (!_damaged && _checkpoints.DueAt is { } due)
        {
            TimeSpan left = due - _time.GetUtcNow();
            wait = left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }

        _ = _checkpointTimer?.Change(wait, Timeout.InfiniteTimeSpan);
    }

    // Whether the log held commits that no image had: one of them may have removed something.
    private bool HasReplayedLog()
    {
        try
        {
            return this.Source.Data.ReplayCommitsFrom(LogSequenceNumber.Zero, static (_, _, _) => { }) > 0;
        }
        catch (InvalidOperationException)
        {
            return true;
        }
    }
}
