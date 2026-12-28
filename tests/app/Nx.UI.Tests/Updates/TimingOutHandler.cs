// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Tests.Updates;

/// <summary>A server that never answers in time, the way <see cref="HttpClient.Timeout"/> reports it.</summary>
internal sealed class TimingOutHandler : HttpMessageHandler
{
    public int Requests { get; private set; }

    public System.Action<int>? OnRequest { get; init; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        this.Requests++;
        this.OnRequest?.Invoke(this.Requests);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromException<HttpResponseMessage>(new TaskCanceledException("The request timed out."));
    }
}
