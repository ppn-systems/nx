// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Satellites.Media;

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

    private int _inFlight;
    private int _maxInFlight;

    public List<string> Requested { get; } = [];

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
        string url = request.RequestUri!.AbsoluteUri;
        lock (this.Requested)
        {
            this.Requested.Add(url);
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

internal static class MediaBytes
{
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 3, 0, 0, 0, 2, 8, 6, 0, 0, 0];

    public static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0];

    public static readonly byte[] Mp4 = [0, 0, 0, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 0, 0, 0, 0, 0, 0, 0, 0];

    public static readonly byte[] Pdf = [(byte)'%', (byte)'P', (byte)'D', (byte)'F', (byte)'-', (byte)'1', (byte)'.', (byte)'7', 10, (byte)'%', 0xE2, 0xE3, 0xCF, 0xD3, 10, 10];

    public static readonly byte[] Aac = [0xFF, 0xF1, 0x50, 0x80, 0x00, 0x1F, 0xFC, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static readonly byte[] Ogg = [(byte)'O', (byte)'g', (byte)'g', (byte)'S', 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static readonly byte[] Html = "<html><script>alert(1)</script></html>"u8.ToArray();

    /// <summary>A body of <paramref name="length"/> bytes that starts with <paramref name="magic"/>.</summary>
    public static byte[] Oversize(int length, byte[] magic)
    {
        byte[] bytes = new byte[length];
        magic.CopyTo(bytes, 0);
        return bytes;
    }

    public static HttpResponseMessage Ok(byte[] body)
        => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    public static HttpResponseMessage Redirect(string to)
    {
        HttpResponseMessage response = new(HttpStatusCode.Found);
        response.Headers.Location = new Uri(to);
        return response;
    }
}
