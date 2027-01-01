// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>
/// When a checkpoint is due. Until one, removed text is still in the log and in the old image. Used on the store's
/// queue only.
/// </summary>
internal sealed class CheckpointSchedule
{
    // The log grows by what is written; folding it in is worth its time after this many rows, once writing rests.
    private const long RowsWhileOpen = 5000;

    // Leaving the front comes with every lost focus of a desktop window: a few rows are not worth a checkpoint then.
    private const long RowsOnLeave = 1000;

    private static readonly TimeSpan s_removalLimit = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_quiet = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_afterFailure = TimeSpan.FromMinutes(1);

    private long _rows;
    private DateTimeOffset _lastWrite;
    private DateTimeOffset? _removalSince;
    private DateTimeOffset? _retryAt;
    private bool _erasure;

    public void NoteWrite(int rows, bool removed, bool erased, DateTimeOffset now)
    {
        _rows += rows;
        _lastWrite = now;
        if (removed || erased)
        {
            _removalSince ??= now;
        }

        _erasure |= erased;
    }

    /// <summary>A removal of an earlier run may still be in the log this run started from.</summary>
    public void NoteReplayedLog(DateTimeOffset now) => _removalSince ??= now;

    public void NoteFailure(DateTimeOffset now) => _retryAt = now + s_afterFailure;

    public void NoteDone()
    {
        _rows = 0;
        _removalSince = null;
        _retryAt = null;
        _erasure = false;
    }

    /// <summary>Whether leaving the front, or closing, makes a checkpoint.</summary>
    public bool IsWantedOnLeave => _removalSince is not null || _rows >= RowsOnLeave;

    /// <summary>When the next one is due; <see langword="null"/> when none is.</summary>
    public DateTimeOffset? DueAt
    {
        get
        {
            if (_retryAt is not null)
            {
                return _retryAt;
            }

            if (_erasure)
            {
                return _lastWrite;
            }

            DateTimeOffset? due = _removalSince + s_removalLimit;
            return _rows >= RowsWhileOpen && !(due < _lastWrite + s_quiet) ? _lastWrite + s_quiet : due;
        }
    }
}
