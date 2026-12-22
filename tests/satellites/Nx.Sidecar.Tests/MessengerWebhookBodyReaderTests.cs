// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Sidecar.Messenger;
using Xunit;

namespace Nx.Sidecar.Tests;

public sealed class MessengerWebhookBodyReaderTests
{
    private const int Cap = 1_048_576;

    private sealed class NoLengthStream(byte[] data) : Stream
    {
        private int _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => this.Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = Math.Min(Math.Min(buffer.Length, 4096), data.Length - this._pos);
            data.AsSpan(this._pos, n).CopyTo(buffer);
            this._pos += n;
            return n;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => new(this.Read(buffer.Span));

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] Bytes(int n) => [.. Enumerable.Range(0, n).Select(static i => (byte)((i % 251) + 1))];

    [Fact]
    public async Task ReadAsync_SmallBody_RentsFarLessThanTheCap()
    {
        byte[] data = Bytes(2000);
        using MessengerWebhookBody? lease = await MessengerWebhookBodyReader.ReadAsync(new MemoryStream(data), 2000, Cap, CancellationToken.None);
        Assert.NotNull(lease);
        Assert.Equal(data, lease.Memory.ToArray());
        Assert.True(lease.Capacity <= 4096);
    }

    [Fact]
    public async Task ReadAsync_BodyLargerThanDeclaredAndInitialBuffer_GrowsAndKeepsAllBytes()
    {
        byte[] data = Bytes(100_000);
        using MessengerWebhookBody? lease = await MessengerWebhookBodyReader.ReadAsync(new MemoryStream(data), null, Cap, CancellationToken.None);
        Assert.NotNull(lease);
        Assert.Equal(data, lease.Memory.ToArray());
        Assert.True(lease.Capacity <= Cap);
    }

    [Fact]
    public async Task ReadAsync_NeverRentsMoreThanThePoolCeiling()
    {
        byte[] data = Bytes(Cap);
        using MessengerWebhookBody? lease = await MessengerWebhookBodyReader.ReadAsync(new MemoryStream(data), Cap, Cap, CancellationToken.None);
        Assert.NotNull(lease);
        Assert.Equal(Cap, lease.Memory.Length);
        Assert.True(lease.Capacity <= Cap);
    }

    [Fact]
    public async Task ReadAsync_OneByteOverTheCap_ReturnsNull()
    {
        using MessengerWebhookBody? lease = await MessengerWebhookBodyReader.ReadAsync(new MemoryStream(Bytes(Cap + 1)), null, Cap, CancellationToken.None);
        Assert.Null(lease);
    }

    [Fact]
    public async Task ReadAsync_ChunkedOverTheCap_ReturnsNull()
    {
        using NoLengthStream stream = new(Bytes(Cap + 1024));
        using MessengerWebhookBody? lease = await MessengerWebhookBodyReader.ReadAsync(stream, null, Cap, CancellationToken.None);
        Assert.Null(lease);
    }

    [Fact]
    public async Task Dispose_ClearsTheRentedBuffer()
    {
        byte[] data = Encoding.ASCII.GetBytes("MESSAGE-TEXT-MARKER");
        MessengerWebhookBody? lease = await MessengerWebhookBodyReader.ReadAsync(new MemoryStream(data), data.Length, Cap, CancellationToken.None);
        Assert.NotNull(lease);
        Assert.True(MemoryMarshal.TryGetArray(lease.Memory, out ArraySegment<byte> segment));
        byte[] array = segment.Array!;
        Assert.Contains(array, static b => b != 0);

        lease.Dispose();

        Assert.All(array, static b => Assert.Equal(0, b));
        lease.Dispose();
    }

    [Fact]
    public async Task ReadAsync_RepeatedSmallBodies_AllocateWellBelowOneRequestWorthOfCap()
    {
        byte[] data = Bytes(2000);
        for (int i = 0; i < 3; i++)
        {
            using MessengerWebhookBody? warm = await MessengerWebhookBodyReader.ReadAsync(new MemoryStream(data), 2000, Cap, CancellationToken.None);
        }

        MemoryStream[] streams = new MemoryStream[20];
        for (int i = 0; i < streams.Length; i++)
        {
            streams[i] = new MemoryStream(data);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (MemoryStream s in streams)
        {
            using MessengerWebhookBody? lease = await MessengerWebhookBodyReader.ReadAsync(s, 2000, Cap, CancellationToken.None);
        }

        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < Cap);
    }
}
