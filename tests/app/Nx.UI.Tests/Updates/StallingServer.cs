// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Tests.Updates;

/// <summary>A clock that moves only when told to.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];
    private TimeSpan _now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ManualTimer timer = new(this, callback, state);
        _timers.Add(timer);
        _ = timer.Change(dueTime, period);
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        _now += by;
        foreach (ManualTimer timer in _timers.ToArray())
        {
            timer.FireWhenDue(_now);
        }
    }

    private sealed class ManualTimer(ManualTimeProvider clock, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan? _due;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _due = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime;
            return true;
        }

        public void FireWhenDue(TimeSpan now)
        {
            if (_due <= now)
            {
                _due = null;
                callback(state);
            }
        }

        public void Dispose() => _due = null;

        public ValueTask DisposeAsync()
        {
            this.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// Serves a payload, honouring <c>Range</c>. While <see cref="StallsLeft"/> lasts, a body sends 1000 bytes and then
/// nothing while <see cref="Silence"/> passes on the clock; otherwise every piece comes after <see cref="Gap"/>.
/// </summary>
internal sealed class StallingServer(byte[] payload, ManualTimeProvider clock) : HttpMessageHandler
{
    public List<long?> RangeStarts { get; } = [];

    public int StallsLeft { get; set; }

    public TimeSpan Silence { get; init; } = TimeSpan.FromSeconds(30);

    public TimeSpan Gap { get; init; }

    public Action? OnSilence { get; init; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        long? from = request.Headers.Range?.Ranges.First().From;
        this.RangeStarts.Add(from);
        bool stall = this.StallsLeft > 0;
        if (stall)
        {
            this.StallsLeft--;
        }

        return Task.FromResult(new HttpResponseMessage(from is null ? HttpStatusCode.OK : HttpStatusCode.PartialContent)
        {
            Content = new StreamContent(new Body(payload[(int)(from ?? 0)..], this, clock, stall ? 1000 : int.MaxValue)),
        });
    }

    private sealed class Body(byte[] bytes, StallingServer server, ManualTimeProvider clock, int silentAfter)
        : MemoryStream(bytes, writable: false)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (this.Position >= silentAfter)
            {
                server.OnSilence?.Invoke();
                clock.Advance(server.Silence);

                // A read the client did not give up on by now would wait for ever; fail the test instead.
                return cancellationToken.IsCancellationRequested
                    ? ValueTask.FromCanceled<int>(cancellationToken)
                    : ValueTask.FromException<int>(new InvalidOperationException("The silent read was never given up."));
            }

            clock.Advance(server.Gap);
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(this.Read(buffer.Span[..Math.Min(500, buffer.Length)]));
        }
    }
}
