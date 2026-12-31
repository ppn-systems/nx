// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Connector.Messenger.Tests.Graph;

/// <summary>One request seen by <see cref="FakeGraphHandler"/>; the body is captured before the request is disposed.</summary>
internal sealed record RecordedRequest(HttpMethod Method, Uri? RequestUri, string? Authorization, string Body);

/// <summary>Fake Graph endpoint: no network. Returns queued responses, throws queued exceptions or runs a custom callback.</summary>
internal sealed class FakeGraphHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>> _queue = new();
    private readonly Lock _gate = new();
    private readonly List<RecordedRequest> _requests = [];

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    public void Enqueue(HttpStatusCode status, string json)
        => _queue.Enqueue((_, _) => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") }));

    public void EnqueueSuccess(string messageId = "m_1")
        => this.Enqueue(HttpStatusCode.OK, "{\"recipient_id\":\"" + TestData.Psid + "\",\"message_id\":\"" + messageId + "\"}");

    public void EnqueueError(HttpStatusCode status, int code, int subcode = 0)
        => this.Enqueue(status, "{\"error\":{\"message\":\"x\",\"type\":\"OAuthException\",\"code\":" + code + ",\"error_subcode\":" + subcode + ",\"fbtrace_id\":\"t\"}}");

    public void EnqueueThrow(Exception exception)
        => _queue.Enqueue((_, _) => throw exception);

    public void Enqueue(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> callback)
        => _queue.Enqueue(callback);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        lock (_gate)
        {
            _requests.Add(new RecordedRequest(request.Method, request.RequestUri, request.Headers.Authorization?.ToString(), body));
        }

        if (!_queue.TryDequeue(out Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? next))
        {
            throw new InvalidOperationException("No queued fake Graph response.");
        }

        return await next(request, cancellationToken).ConfigureAwait(false);
    }
}
