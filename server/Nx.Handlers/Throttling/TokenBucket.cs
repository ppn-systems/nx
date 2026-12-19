// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;

namespace Nx.Handlers.Throttling;

/// <summary>Thread-safe token bucket with an optional soft-violation hard lockout. Time comes only from the supplied <see cref="TimeProvider"/>.</summary>
internal sealed class TokenBucket
{
    private readonly Lock _lock = new();
    private readonly double _capacity;
    private readonly double _refillPerSecond;
    private double _tokens;
    private long _lastTimestamp;
    private int _softViolations;
    private long _lastViolationTimestamp;
    private long _lockedUntilTimestamp;
    private long _lastTouchTimestamp;

    public TokenBucket(TimeProvider time, double capacity, double refillPerSecond)
    {
        ArgumentNullException.ThrowIfNull(time);
        this._capacity = capacity;
        this._refillPerSecond = refillPerSecond;
        this._tokens = capacity;
        long now = time.GetTimestamp();
        this._lastTimestamp = now;
        this._lastTouchTimestamp = now;
    }

    public long LastTouchTimestamp
    {
        get
        {
            lock (this._lock)
            {
                return this._lastTouchTimestamp;
            }
        }
    }

    public bool TryTake(TimeProvider time, bool allowLockout, RateLimitSettings settings, out int retryAfterMs)
    {
        lock (this._lock)
        {
            long now = time.GetTimestamp();
            this._lastTouchTimestamp = now;

            if (this._lockedUntilTimestamp > now)
            {
                retryAfterMs = CeilMilliseconds(time.GetElapsedTime(now, this._lockedUntilTimestamp));
                return false;
            }

            double elapsed = time.GetElapsedTime(this._lastTimestamp, now).TotalSeconds;
            this._lastTimestamp = now;
            this._tokens = Math.Min(this._capacity, this._tokens + (elapsed * this._refillPerSecond));

            if (this._tokens >= 1.0)
            {
                this._tokens -= 1.0;
                this._softViolations = 0;
                retryAfterMs = 0;
                return true;
            }

            retryAfterMs = Math.Max(1, (int)Math.Ceiling((1.0 - this._tokens) / this._refillPerSecond * 1000.0));
            if (allowLockout)
            {
                if (this._softViolations > 0 && time.GetElapsedTime(this._lastViolationTimestamp, now) > settings.ViolationWindow)
                {
                    this._softViolations = 0;
                }

                this._softViolations++;
                this._lastViolationTimestamp = now;
                if (this._softViolations >= settings.MaxSoftViolations)
                {
                    this._lockedUntilTimestamp = now + (long)(settings.ConnectionLockout.TotalSeconds * time.TimestampFrequency);
                    this._softViolations = 0;
                }
            }

            return false;
        }
    }

    private static int CeilMilliseconds(TimeSpan span)
        => Math.Max(1, (int)Math.Ceiling(span.TotalMilliseconds));
}
