// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Common.Wire;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class WireBoundsTests
{
    [Fact]
    public void TextSlack_Is64() => Assert.Equal(64, WireBounds.TextSlack);

    [Fact]
    public void Within_String_AcceptsExactMax_RejectsMaxPlusOne_RejectsNull()
    {
        Assert.True(WireBounds.Within(new string('a', 10), 10));
        Assert.True(WireBounds.Within(string.Empty, 10));
        Assert.False(WireBounds.Within(new string('a', 11), 10));
        Assert.False(WireBounds.Within(null, 10));
    }

    [Fact]
    public void Within_Array_AcceptsExactMax_RejectsMaxPlusOne_RejectsNull()
    {
        Assert.True(WireBounds.Within(new Guid[10], 10));
        Assert.True(WireBounds.Within(Array.Empty<Guid>(), 10));
        Assert.False(WireBounds.Within(new Guid[11], 10));
        Assert.False(WireBounds.Within((Guid[]?)null, 10));
    }

    [Fact]
    public void WithinUtf8Bytes_CountsBytesNotChars()
    {
        string threeByte = new('\u20AC', 2731);
        Assert.Equal(2731, threeByte.Length);
        Assert.False(WireBounds.WithinUtf8Bytes(threeByte, 8192));
        Assert.True(WireBounds.WithinUtf8Bytes(new string('a', 8192), 8192));
        Assert.False(WireBounds.WithinUtf8Bytes(new string('a', 8193), 8192));
        Assert.False(WireBounds.WithinUtf8Bytes(null, 8192));
        Assert.True(WireBounds.WithinUtf8Bytes(new string('\u20AC', 2730), 8192));
    }

    [Fact]
    public void WithinItems_RejectsNullElementAndOverlongElement()
    {
        Assert.True(WireBounds.WithinItems(["a", "bb"], 2, 2));
        Assert.False(WireBounds.WithinItems(["a", "bb", "c"], 2, 2));
        Assert.False(WireBounds.WithinItems(["a", "bbb"], 2, 2));
        Assert.False(WireBounds.WithinItems(["a", null!], 2, 2));
        Assert.False(WireBounds.WithinItems(null, 2, 2));
    }

    [Fact]
    public void Validate_DoesNotAllocate_ForWithinBoundPacket()
    {
        using SendMessage packet = new() { Body = "hello", MentionIds = new Guid[3] };
        Assert.True(packet.Validate(out _));

        // The runtime can allocate once on this thread at any point. An allocation of the code under test
        // shows up in every measurement, so the smallest one is what the calls themselves allocate.
        long smallest = long.MaxValue;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 1000; i++)
            {
                _ = packet.Validate(out _);
            }

            smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0L, smallest);
    }
}
