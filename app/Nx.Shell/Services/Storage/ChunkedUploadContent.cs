// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Shell.Services.Storage;

/// <summary>
/// A request body over an array, written in chunks so that each chunk the connection takes counts as progress. The array
/// is not copied, and the body can be written again if the request is sent again.
/// </summary>
internal sealed class ChunkedUploadContent : HttpContent
{
    /// <summary>The largest single write.</summary>
    internal const int ChunkBytes = 64 * 1024;

    private readonly byte[] _data;
    private readonly Action _chunkSent;
    private readonly Action _allSent;

    public ChunkedUploadContent(byte[] data, Action chunkSent, Action allSent)
    {
        _data = data;
        _chunkSent = chunkSent;
        _allSent = allSent;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        => this.SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        for (int offset = 0; offset < _data.Length; offset += ChunkBytes)
        {
            ReadOnlyMemory<byte> chunk = _data.AsMemory(offset, Math.Min(ChunkBytes, _data.Length - offset));
            await stream.WriteAsync(chunk, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            _chunkSent();
        }

        _allSent();
    }

    // The length is part of the presigned signature, so the body is never sent chunked-encoded.
    protected override bool TryComputeLength(out long length)
    {
        length = _data.Length;
        return true;
    }
}
