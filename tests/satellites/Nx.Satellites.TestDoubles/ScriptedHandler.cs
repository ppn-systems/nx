// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

#pragma warning disable CA2000 // Test doubles hand ownership of responses and handlers to the code under test.

namespace Nx.Satellites.TestDoubles;

/// <summary>Handler answering from a script keyed by absolute URL; records every request.</summary>
public sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    private int _inFlight;
    private int _maxInFlight;

    public List<string> Requested { get; } = [];

    public List<HttpRequestMessage> Requests { get; } = [];

    /// <summary>The highest number of requests that were being answered at the same time.</summary>
    public int MaxInFlight => Volatile.Read(ref _maxInFlight);

    /// <summary>Optional pause inside every request so concurrent callers overlap when nothing serialises them.</summary>
    public TimeSpan Delay { get; set; }

    public ScriptedHandler Route(string url, Func<HttpResponseMessage> response)
    {
        this._routes[url] = response;
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string url = request.RequestUri!.AbsoluteUri;
        lock (this.Requested)
        {
            this.Requested.Add(url);
            this.Requests.Add(request);
        }

        int now = Interlocked.Increment(ref _inFlight);
        int seen;
        while (now > (seen = Volatile.Read(ref _maxInFlight)) && Interlocked.CompareExchange(ref _maxInFlight, now, seen) != seen)
        {
        }

        try
        {
            if (this.Delay > TimeSpan.Zero)
            {
                await Task.Delay(this.Delay, cancellationToken).ConfigureAwait(false);
            }

            return this._routes.TryGetValue(url, out Func<HttpResponseMessage>? make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound);
        }
        finally
        {
            _ = Interlocked.Decrement(ref _inFlight);
        }
    }
}
