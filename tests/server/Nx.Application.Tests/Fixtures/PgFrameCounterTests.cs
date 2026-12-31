// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Xunit;

namespace Nx.Application.Tests.Fixtures;

/// <summary>Pure byte-stream tests for <see cref="PgFrameCounter"/>; no Docker.</summary>
public sealed class PgFrameCounterTests
{
    [Fact]
    public void StartupQueryAndExtendedBatch_CountTwoExchanges()
    {
        PgFrameCounter counter = new();
        counter.Feed(BuildStream());

        Assert.Equal(2, counter.Exchanges);
        Assert.Equal("^QPBDES", counter.Trace);
    }

    [Fact]
    public void SameStream_FedByteByByte_CountsTheSame()
    {
        byte[] stream = BuildStream();
        PgFrameCounter counter = new();
        for (int i = 0; i < stream.Length; i++)
        {
            counter.Feed(stream.AsSpan(i, 1));
        }

        Assert.Equal(2, counter.Exchanges);
        Assert.Equal("^QPBDES", counter.Trace);
    }

    [Fact]
    public void SameStream_SplitInsideHeader_CountsTheSame()
    {
        byte[] stream = BuildStream();
        // Startup frame is 8 bytes, so index 10 falls inside the length field of the following 'Q'.
        PgFrameCounter counter = new();
        counter.Feed(stream.AsSpan(0, 10));
        counter.Feed(stream.AsSpan(10));

        Assert.Equal(2, counter.Exchanges);
    }

    [Fact]
    public void SameStream_SevenUnevenSlices_CountsTheSame()
    {
        byte[] stream = BuildStream();
        int[] cuts = [3, 5, 13, 21, 40, 41, stream.Length];
        PgFrameCounter counter = new();
        int start = 0;
        foreach (int cut in cuts)
        {
            counter.Feed(stream.AsSpan(start, cut - start));
            start = cut;
        }

        Assert.Equal(2, counter.Exchanges);
        Assert.Equal("^QPBDES", counter.Trace);
    }

    [Fact]
    public void LargeBindPayload_FedInSlices_CountsOneSync()
    {
        List<byte> stream = [];
        stream.AddRange(Startup());
        stream.AddRange(Message('B', new byte[20_000]));
        stream.AddRange(Message('S', []));
        byte[] bytes = [.. stream];

        PgFrameCounter counter = new();
        for (int i = 0; i < bytes.Length; i += 1_500)
        {
            counter.Feed(bytes.AsSpan(i, Math.Min(1_500, bytes.Length - i)));
        }

        Assert.Equal(1, counter.Exchanges);
        Assert.Equal("^BS", counter.Trace);
    }

    [Fact]
    public void Terminate_IsNotCounted()
    {
        List<byte> stream = [];
        stream.AddRange(Startup());
        stream.AddRange(Message('X', []));

        PgFrameCounter counter = new();
        counter.Feed([.. stream]);

        Assert.Equal(0, counter.Exchanges);
    }

    private static byte[] BuildStream()
    {
        List<byte> stream = [];
        stream.AddRange(Startup());
        stream.AddRange(Message('Q', [1, 2, 3, 4, 0]));
        stream.AddRange(Message('P', [9, 9, 9]));
        stream.AddRange(Message('B', [8, 8, 8, 8, 8, 8, 8]));
        stream.AddRange(Message('D', [7, 7]));
        stream.AddRange(Message('E', [6, 6, 6, 6]));
        stream.AddRange(Message('S', []));
        return [.. stream];
    }

    // int32 length (includes itself) + int32 protocol version.
    private static byte[] Startup() => [0, 0, 0, 8, 0, 3, 0, 0];

    private static byte[] Message(char tag, byte[] payload)
    {
        int length = payload.Length + 4;
        byte[] message = new byte[1 + length];
        message[0] = (byte)tag;
        message[1] = (byte)(length >> 24);
        message[2] = (byte)(length >> 16);
        message[3] = (byte)(length >> 8);
        message[4] = (byte)length;
        payload.CopyTo(message, 5);
        return message;
    }
}
