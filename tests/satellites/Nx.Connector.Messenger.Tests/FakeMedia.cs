// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Messenger.Media;

#pragma warning disable CA2000 // Test doubles hand ownership of responses and handlers to the code under test.

namespace Nx.Connector.Messenger.Tests;

/// <summary>In-memory bucket recording every put; can be told to fail.</summary>
internal sealed class FakeBlobStore : IMediaBlobStore
{
    public ConcurrentDictionary<string, (byte[] Bytes, string ContentType)> Objects { get; } = new();

    public int Puts { get; private set; }

    public bool Fail { get; set; }

    public Task PutAsync(string key, byte[] bytes, string contentType, CancellationToken ct)
    {
        if (this.Fail)
        {
            throw new MediaStorageException("bucket down");
        }

        this.Puts++;
        this.Objects[key] = (bytes, contentType);
        return Task.CompletedTask;
    }

    public Task<byte[]> GetAsync(string key, long maxBytes, CancellationToken ct)
        => this.Objects.TryGetValue(key, out (byte[] Bytes, string ContentType) value)
            ? Task.FromResult(value.Bytes)
            : throw new MediaStorageException("missing");
}

/// <summary>Handler answering from a script keyed by absolute URL; records every request.</summary>
internal sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    public List<string> Requested { get; } = [];

    public List<HttpRequestMessage> Requests { get; } = [];

    public ScriptedHandler Route(string url, Func<HttpResponseMessage> response)
    {
        this._routes[url] = response;
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string url = request.RequestUri!.AbsoluteUri;
        this.Requested.Add(url);
        this.Requests.Add(request);
        return Task.FromResult(this._routes.TryGetValue(url, out Func<HttpResponseMessage>? make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

/// <summary>Handler that never answers until cancelled.</summary>
internal sealed class HangingHandler : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
        return new HttpResponseMessage(HttpStatusCode.OK);
    }
}

internal static class MediaBytes
{
    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0];

    public static readonly byte[] Html = "<html><script>alert(1)</script></html>"u8.ToArray();

    public static readonly byte[] Mp4 = [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 0, 0, 0, 0, 0, 0, 0, 0];

    public static HttpResponseMessage Ok(byte[] body)
        => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    public static HttpResponseMessage Status(HttpStatusCode code) => new(code);

    public static HttpResponseMessage Redirect(string to)
    {
        HttpResponseMessage response = new(HttpStatusCode.Found);
        response.Headers.Location = new Uri(to);
        return response;
    }
}
