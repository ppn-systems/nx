// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Media;

#pragma warning disable CA2000 // Test doubles hand ownership of responses and handlers to the code under test.

namespace Nx.Connector.Zalo.Tests;

/// <summary>In-memory bucket recording every put.</summary>
internal sealed class FakeBlobStore : IMediaBlobStore
{
    public ConcurrentDictionary<string, (byte[] Bytes, string ContentType)> Objects { get; } = new();

    public int Puts { get; private set; }

    public Task PutAsync(string key, byte[] bytes, string contentType, CancellationToken ct)
    {
        this.Puts++;
        this.Objects[key] = (bytes, contentType);
        return Task.CompletedTask;
    }

    public Task<byte[]> GetAsync(string key, long maxBytes, CancellationToken ct)
        => this.Objects.TryGetValue(key, out (byte[] Bytes, string ContentType) value)
            ? Task.FromResult(value.Bytes)
            : throw new MediaStorageException("missing");
}

/// <summary>Handler answering from a script keyed by absolute URL.</summary>
internal sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Dictionary<string, Func<HttpResponseMessage>> _routes = new(StringComparer.Ordinal);

    public List<string> Requested { get; } = [];

    public ScriptedHandler Route(string url, Func<HttpResponseMessage> response)
    {
        this._routes[url] = response;
        return this;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string url = request.RequestUri!.AbsoluteUri;
        this.Requested.Add(url);
        return Task.FromResult(this._routes.TryGetValue(url, out Func<HttpResponseMessage>? make) ? make() : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

internal static class MediaBytes
{
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 3, 0, 0, 0, 2, 8, 6, 0, 0, 0];

    public static HttpResponseMessage Ok(byte[] body)
        => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    public static HttpResponseMessage Redirect(string to)
    {
        HttpResponseMessage response = new(HttpStatusCode.Found);
        response.Headers.Location = new Uri(to);
        return response;
    }
}
