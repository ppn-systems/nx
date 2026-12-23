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
/// A request body over an array that reports each chunk as it is taken. A handler either has the body written to the
/// connection or pulls it through a read stream (the Android and iOS handlers do); both report progress, and neither
/// copies the array here. The body can be sent again if the request is sent again.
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

    // Without these, HttpContent serves a pulling handler by writing the whole body into memory first, which would
    // report every chunk as sent before the handler had taken a byte.
    protected override Task<Stream> CreateContentReadStreamAsync()
        => Task.FromResult<Stream>(new PulledStream(this));

    protected override Stream CreateContentReadStream(CancellationToken cancellationToken)
        => new PulledStream(this);

    // The length is part of the presigned signature, so the body is never sent chunked-encoded.
    protected override bool TryComputeLength(out long length)
    {
        length = _data.Length;
        return true;
    }

    // Read-only and seekable: a handler rewinds the stream to send the body again.
    private sealed class PulledStream(ChunkedUploadContent owner) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => owner._data.Length;

        public override long Position
        {
            get => _position;
            set => _position = checked((int)Math.Clamp(value, 0, owner._data.Length));
        }

        public override int Read(Span<byte> buffer)
        {
            int count = Math.Min(Math.Min(buffer.Length, ChunkBytes), owner._data.Length - _position);
            if (count == 0)
            {
                return 0;
            }

            owner._data.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            owner._chunkSent();
            if (_position == owner._data.Length)
            {
                owner._allSent();
            }

            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => this.Read(buffer.AsSpan(offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => cancellationToken.IsCancellationRequested
                ? ValueTask.FromCanceled<int>(cancellationToken)
                : new ValueTask<int>(this.Read(buffer.Span));

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => this.ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override long Seek(long offset, SeekOrigin origin)
        {
            long start = origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.Current ? _position : this.Length;
            this.Position = start + offset;
            return _position;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
