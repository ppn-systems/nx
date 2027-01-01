// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Connection;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;

namespace Nx.Web.ViewModels.Screens.FileLibrary;

/// <summary>Why a run of deletion ended.</summary>
public enum LibraryRunEnd
{
    /// <summary>Every file was asked for.</summary>
    Finished,

    /// <summary>The member pressed stop.</summary>
    Stopped,

    /// <summary>The server's limit of the hour is reached.</summary>
    HourLimit,

    /// <summary>The connection was lost, or a request got no answer.</summary>
    ConnectionLost,

    /// <summary>The right to delete is gone.</summary>
    NoRight,

    /// <summary>The session is no longer signed in.</summary>
    Session,

    /// <summary>The server could not take the request.</summary>
    Failed,
}

/// <summary>
/// Deletes files in packets, one after the other and no faster than the server takes them. Nothing is sent again by
/// itself, except that a file the server answered as unavailable is asked for once more at the end.
/// </summary>
public sealed class LibraryDeletionRun
{
    /// <summary>The most files of one packet.</summary>
    public const int PacketSize = 20;

    /// <summary>The least time between two packets: the server takes one a second.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private readonly Func<IFileLibrarySocketClient?> _client;
    private readonly Func<bool> _canDelete;
    private readonly Func<bool> _isOffline;
    private readonly TimeProvider _time;
    private CancellationTokenSource? _wait;
    private LibraryRunEnd? _abort;
    private long? _sentAt;
    private int _generation;

    /// <summary>Initializes a run.</summary>
    /// <param name="client">The library client of the current session.</param>
    /// <param name="canDelete">Whether the member still holds the rights.</param>
    /// <param name="isOffline">Whether the session is reconnecting.</param>
    /// <param name="time">Clock.</param>
    public LibraryDeletionRun(Func<IFileLibrarySocketClient?> client, Func<bool> canDelete, Func<bool> isOffline, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(canDelete);
        ArgumentNullException.ThrowIfNull(isOffline);
        ArgumentNullException.ThrowIfNull(time);
        _client = client;
        _canDelete = canDelete;
        _isOffline = isOffline;
        _time = time;
    }

    /// <summary>Raised after every step.</summary>
    public event Action? Changed;

    /// <summary>
    /// Raised after an answer with the files that are no longer there (deleted now, or gone before) and those the member's
    /// role forbids.
    /// </summary>
    public event Action<IReadOnlyList<Guid>, IReadOnlyList<Guid>>? Settled;

    /// <summary>Gets a value indicating whether the run is going on.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>Gets a value indicating whether the member asked the run to stop.</summary>
    public bool StopRequested { get; private set; }

    /// <summary>Gets why the run ended, or null while it has not.</summary>
    public LibraryRunEnd? End { get; private set; }

    /// <summary>Gets the number of files of the run.</summary>
    public int Total { get; private set; }

    /// <summary>Gets the number of files the server has answered for.</summary>
    public int Answered { get; private set; }

    /// <summary>Gets the number of files deleted.</summary>
    public int Deleted { get; private set; }

    /// <summary>Gets the number of files that were gone before.</summary>
    public int AlreadyGone { get; private set; }

    /// <summary>Gets the number of files the member's role does not allow.</summary>
    public int Refused { get; private set; }

    /// <summary>Gets the number of files under a legal hold.</summary>
    public int Held { get; private set; }

    /// <summary>Gets the number of files that were not reached, or whose answer never came.</summary>
    public int Unreached => this.Total - this.Deleted - this.AlreadyGone - this.Refused - this.Held;

    /// <summary>Gets the number of forwarded copies deleted.</summary>
    public int CopiesDeleted { get; private set; }

    /// <summary>Gets the bytes the purge will free.</summary>
    public long FreedBytes { get; private set; }

    /// <summary>Gets a value indicating whether some of the files are still kept elsewhere.</summary>
    public bool KeptElsewhere { get; private set; }

    /// <summary>Lets the packet on its way finish and sends no more.</summary>
    public void Stop()
    {
        if (this.IsRunning)
        {
            this.StopRequested = true;
            _wait?.Cancel();
            this.Changed?.Invoke();
        }
    }

    /// <summary>Ends the run for a reason of its own: no more is sent, and what was done stays said.</summary>
    public void Abort(LibraryRunEnd why)
    {
        if (this.IsRunning)
        {
            _abort ??= why;
            _wait?.Cancel();
        }
    }

    /// <summary>Drops the run and its figures: no more is sent, and a late answer is not looked at.</summary>
    public void Reset()
    {
        _generation++;
        _wait?.Cancel();
        _abort = null;
        this.IsRunning = false;
        this.StopRequested = false;
        this.End = null;
        this.Total = 0;
        this.Answered = 0;
        this.Deleted = 0;
        this.AlreadyGone = 0;
        this.Refused = 0;
        this.Held = 0;
        this.CopiesDeleted = 0;
        this.FreedBytes = 0;
        this.KeptElsewhere = false;
    }

    /// <summary>Deletes <paramref name="files"/>. A second call while one runs does nothing.</summary>
    public async Task RunAsync(IReadOnlyList<Guid> files, bool withCopies)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (this.IsRunning)
        {
            return;
        }

        this.Reset();
        int run = _generation;
        this.IsRunning = true;
        this.Total = files.Count;
        this.Changed?.Invoke();
        List<Guid> again = [];
        bool complete = await this.SendAllAsync(files, withCopies, run, again).ConfigureAwait(false);
        if (complete && again.Count > 0)
        {
            complete = await this.SendAllAsync(again, withCopies, run, null).ConfigureAwait(false);
        }

        if (run != _generation)
        {
            return;
        }

        this.End = _abort ?? (complete ? LibraryRunEnd.Finished : LibraryRunEnd.Stopped);
        this.IsRunning = false;
        this.Changed?.Invoke();
    }

    // True when every packet was sent. The first pass collects what was not reached; the second passes null.
    private async Task<bool> SendAllAsync(IReadOnlyList<Guid> files, bool withCopies, int run, List<Guid>? again)
    {
        for (int from = 0; from < files.Count; from += PacketSize)
        {
            if (!await this.PaceAsync(run).ConfigureAwait(false))
            {
                return false;
            }

            Guid[] packet = [.. files.Skip(from).Take(PacketSize)];
            LibraryDeletionSnapshot? reply = null;
            OpStatus status;
            try
            {
                if (_client() is not { } client)
                {
                    _abort ??= LibraryRunEnd.ConnectionLost;
                    return false;
                }

                _sentAt = _time.GetTimestamp();
                reply = await client.DeleteAsync(packet, withCopies).ConfigureAwait(false);
                status = reply.Status;
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
            {
                if (!RequestRejectionMapper.TryMap(ex, out status))
                {
                    if (run == _generation)
                    {
                        _abort ??= LibraryRunEnd.ConnectionLost;
                    }

                    return false;
                }
            }

            if (run != _generation)
            {
                return false;
            }

            this.Take(packet, reply, again);
            LibraryRunEnd? end = status switch
            {
                OpStatus.Ok or OpStatus.Unavailable => null,
                // The reply itself says that the hour is used up. A packet the server turned away did nothing.
                OpStatus.RateLimited => reply is null ? null : LibraryRunEnd.HourLimit,
                OpStatus.Forbidden => LibraryRunEnd.NoRight,
                OpStatus.Unauthorized => LibraryRunEnd.Session,
                OpStatus.NotFound or OpStatus.Invalid or OpStatus.Conflict or OpStatus.Fault or OpStatus.Stale or _ => LibraryRunEnd.Failed,
            };
            this.Changed?.Invoke();
            if (end is { } why)
            {
                _abort ??= why;
                return false;
            }
        }

        return true;
    }

    // Waits for the packet's turn, then says whether it may still be sent.
    private async Task<bool> PaceAsync(int run)
    {
        if (_sentAt is { } sent && Interval - _time.GetElapsedTime(sent) is { } wait && wait > TimeSpan.Zero)
        {
            using CancellationTokenSource waiting = new();
            _wait = waiting;
            try
            {
                if (!this.StopRequested && _abort is null)
                {
                    await Task.Delay(wait, _time, waiting.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (waiting.IsCancellationRequested)
            {
                return false;
            }
            finally
            {
                if (ReferenceEquals(_wait, waiting))
                {
                    _wait = null;
                }
            }
        }

        if (run != _generation || this.StopRequested || _abort is not null)
        {
            return false;
        }

        if (!_canDelete())
        {
            _abort = LibraryRunEnd.NoRight;
            return false;
        }

        if (_isOffline())
        {
            _abort = LibraryRunEnd.ConnectionLost;
            return false;
        }

        return true;
    }

    private void Take(Guid[] packet, LibraryDeletionSnapshot? reply, List<Guid>? again)
    {
        Dictionary<Guid, OpStatus> answers = [];
        foreach (LibraryDeletionItemSnapshot item in reply?.Items ?? [])
        {
            answers[item.ObjectId] = item.Status;
        }

        // A packet the server did not handle names no file: all of it is still to be asked for. A file missing from a reply
        // that was handled is not.
        OpStatus unnamed = reply is null || reply.Status == OpStatus.Unavailable ? OpStatus.Unavailable : OpStatus.Fault;
        List<Guid> gone = [];
        List<Guid> refused = [];
        foreach (Guid file in packet)
        {
            OpStatus answer = answers.GetValueOrDefault(file, unnamed);
            switch (answer)
            {
                case OpStatus.Ok:
                    this.Deleted++;
                    gone.Add(file);
                    break;
                case OpStatus.NotFound:
                    this.AlreadyGone++;
                    gone.Add(file);
                    break;
                case OpStatus.Forbidden:
                    this.Refused++;
                    refused.Add(file);
                    break;
                case OpStatus.Conflict:
                    this.Held++;
                    break;
                case OpStatus.Unavailable:
                    again?.Add(file);
                    break;
                case OpStatus.Unauthorized:
                case OpStatus.Invalid:
                case OpStatus.RateLimited:
                case OpStatus.Fault:
                case OpStatus.Stale:
                default:
                    // Not sent again: it counts as not reached and stays chosen.
                    break;
            }
        }

        if (again is not null)
        {
            this.Answered += packet.Length;
        }

        if (reply is not null)
        {
            this.CopiesDeleted += reply.CopiesDeleted;
            this.FreedBytes += reply.FreedBytes;
            this.KeptElsewhere |= reply.KeptElsewhere;
        }

        if (gone.Count > 0 || refused.Count > 0)
        {
            this.Settled?.Invoke(gone, refused);
        }
    }
}
