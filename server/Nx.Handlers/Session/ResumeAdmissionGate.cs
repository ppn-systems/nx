// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Handlers.Internal;

namespace Nx.Handlers.Session;

/// <summary>
/// Per-node bounded-concurrency admission gate for <c>AuthenticateSession</c> resumes. A caller that cannot get
/// a slot within the queue wait is told "busy" so the handler can answer with an explicit rate-limited reply.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The gate lives for the process lifetime and never touches SemaphoreSlim.AvailableWaitHandle, so there is nothing to release.")]
internal sealed class ResumeAdmissionGate
{
    /// <summary>
    /// Fallback of 16 slots, used when the node is not sized (tests, or no <c>Startup</c>); production derives the slot
    /// count from the node (see <c>ResumeAdmissionSizing</c> in <c>Nx.Host</c>).
    /// </summary>
    public const int DefaultMaxConcurrent = 16;

    /// <summary>2 s wait: well under the 5 s packet timeout, so the client always gets an explicit reply before its own timeout.</summary>
    public static readonly TimeSpan DefaultQueueWait = TimeSpan.FromSeconds(2);

    private readonly SemaphoreSlim _slots;
    private readonly TimeSpan _queueWait;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger? _logger;
    private readonly int _maxConcurrent;
    private readonly Lock _logGate = new();

    private long _admitted;
    private long _denied;
    private int _inFlight;
    private int _peakInFlight;
    private long _lastLoggedTimestamp;
    private bool _everLogged;
    private int _suppressed;

    public ResumeAdmissionGate(int maxConcurrent, TimeSpan queueWait, TimeProvider timeProvider, ILogger? logger = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrent, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(queueWait, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this._slots = new SemaphoreSlim(maxConcurrent, maxConcurrent);
        this._queueWait = queueWait;
        this._timeProvider = timeProvider;
        this._logger = logger;
        this._maxConcurrent = maxConcurrent;
    }

    /// <summary>Minimum interval between two denial log lines.</summary>
    internal static readonly TimeSpan DenialLogWindow = TimeSpan.FromSeconds(10);

    /// <summary>Total slots of this gate.</summary>
    public int Capacity => this._maxConcurrent;

    /// <summary>Queue wait of this gate.</summary>
    public TimeSpan QueueWait => this._queueWait;

    /// <summary>Total resumes admitted since process start.</summary>
    public long Admitted => Interlocked.Read(ref this._admitted);

    /// <summary>Total resumes denied since process start.</summary>
    public long Denied => Interlocked.Read(ref this._denied);

    /// <summary>Highest number of concurrently held slots since process start.</summary>
    public int PeakInFlight => Volatile.Read(ref this._peakInFlight);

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
            this.OnEntered();
            return true;
        }

        if (this._queueWait == TimeSpan.Zero)
        {
            this.OnDenied();
            return false;
        }

        using CancellationTokenSource timeout = new(this._queueWait, this._timeProvider);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        try
        {
            await this._slots.WaitAsync(linked.Token).ConfigureAwait(false);
            this.OnEntered();
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            this.OnDenied();
            return false;
        }
    }

    /// <summary>Releases a slot taken by a successful <see cref="TryEnterAsync"/>.</summary>
    public void Release()
    {
        _ = Interlocked.Decrement(ref this._inFlight);
        _ = this._slots.Release();
    }

    private void OnEntered()
    {
        _ = Interlocked.Increment(ref this._admitted);
        int now = Interlocked.Increment(ref this._inFlight);
        int seen;
        do
        {
            seen = Volatile.Read(ref this._peakInFlight);
        }
        while (now > seen && Interlocked.CompareExchange(ref this._peakInFlight, now, seen) != seen);
    }

    // Denials are logged at most once per DenialLogWindow with the number suppressed since the last line.
    // Only counts are logged: never a connection id, token, device id, member/organization id or address.
    private void OnDenied()
    {
        long total = Interlocked.Increment(ref this._denied);
        if (this._logger is null)
        {
            return;
        }

        long now = this._timeProvider.GetTimestamp();
        int suppressed;
        lock (this._logGate)
        {
            if (this._everLogged && this._timeProvider.GetElapsedTime(this._lastLoggedTimestamp, now) < DenialLogWindow)
            {
                this._suppressed++;
                return;
            }

            suppressed = this._suppressed;
            this._suppressed = 0;
            this._everLogged = true;
            this._lastLoggedTimestamp = now;
        }

        this._logger.ResumeGateDenied(this._maxConcurrent, this._slots.CurrentCount, total, suppressed);
    }
}
