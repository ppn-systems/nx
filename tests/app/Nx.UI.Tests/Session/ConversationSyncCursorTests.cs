// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Shell.Services;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Pure tests of <see cref="ConversationSyncCursor"/>.</summary>
public sealed class ConversationSyncCursorTests
{
    private static ChatMessageItem Item(long seq) => new()
    {
        MessageId = Guid.NewGuid(),
        RoomId = Guid.Empty,
        RoomSeq = seq,
        SenderId = Guid.Empty,
        SenderName = "x",
    };

    private static IReadOnlyList<ChatMessageItem> Items(params long[] seqs) => [.. seqs.Select(Item)];

    [Theory]
    [InlineData(500L, 300L)]
    [InlineData(50L, 0L)]
    [InlineData(0L, 0L)]
    public void Start_EmptyCache_UsesTheTailWindow(long roomLastSeq, long expected)
        => Assert.Equal(expected, ConversationSyncCursor.Start([], roomLastSeq, 200));

    [Fact]
    public void Start_CachedMessages_UsesTheMaximumRegardlessOfOrder()
        => Assert.Equal(7, ConversationSyncCursor.Start(Items(3, 1, 7), 900, 200));

    [Fact]
    public void Start_AllZeroCachedSequences_StartsAtZeroWithoutFallback()
        => Assert.Equal(0, ConversationSyncCursor.Start(Items(0, 0), 900, 200));

    [Theory]
    [InlineData(5L, 3L, 5L)]
    [InlineData(5L, 9L, 9L)]
    [InlineData(5L, 5L, 5L)]
    public void Advance_NeverMovesBackwards(long cursor, long seq, long expected)
        => Assert.Equal(expected, ConversationSyncCursor.Advance(cursor, seq));

    [Theory]
    [InlineData(true, 3, true)]
    [InlineData(true, 0, false)]
    [InlineData(false, 3, false)]
    [InlineData(false, 0, false)]
    public void HasNextPage_RequiresMoreAndANonEmptyPage(bool hasMore, int received, bool expected)
        => Assert.Equal(expected, ConversationSyncCursor.HasNextPage(hasMore, received));
}
