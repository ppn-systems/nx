// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Satellites.Media;

namespace Nx.Satellites.TestDoubles;

/// <summary>In-memory bucket recording every put; can be told to fail.</summary>
public sealed class FakeBlobStore : IMediaBlobStore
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
