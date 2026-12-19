// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Handlers.Session;

/// <summary>
/// Per-node bounded-concurrency admission gate for <c>AuthenticateSession</c> resumes. A caller that cannot get
/// a slot within the queue wait is told "busy" so the handler can answer with an explicit rate-limited reply.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The gate lives for the process lifetime and never touches SemaphoreSlim.AvailableWaitHandle, so there is nothing to release.")]
internal sealed class ResumeAdmissionGate
{
    /// <summary>16 slots: a bounded share of the roughly 97 usable database connections (one resume is about 5 sequential checkouts).</summary>
    public const int DefaultMaxConcurrent = 16;

    /// <summary>2 s wait: well under the 5 s packet timeout, so the client always gets an explicit reply before its own timeout.</summary>
    public static readonly TimeSpan DefaultQueueWait = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _queueWait;
    private readonly TimeProvider _timeProvider;

    public ResumeAdmissionGate(int maxConcurrent, TimeSpan queueWait, TimeProvider timeProvider)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrent, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(queueWait, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._slots = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        this._queueWait = queueWait;
        this._timeProvider = timeProvider;
    }

    /// <summary>Number of currently free slots.</summary>
    public int Available => this._slots.CurrentCount;

    /// <summary>
    /// Tries to take a slot. Returns <see langword="false"/> when none frees within the queue wait;
    /// caller cancellation propagates as <see cref="OperationCanceledException"/>.
    /// </summary>
    public async ValueTask<bool> TryEnterAsync(CancellationToken ct)
    {
        if (this._slots.Wait(0, CancellationToken.None))
        {
            return true;
        }

        if (this._queueWait == TimeSpan.Zero)
        {
            return false;
        }

        using CancellationTokenSource timeout = new(this._queueWait, this._timeProvider);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            await this._slots.WaitAsync(linked.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Releases a slot taken by a successful <see cref="TryEnterAsync"/>.</summary>
    public void Release() => _ = this._slots.Release();
}
