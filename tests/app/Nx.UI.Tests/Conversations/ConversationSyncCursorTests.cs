// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Shell.Services.Conversations;
using Xunit;

namespace Nx.UI.Tests.Conversations;

/// <summary>Pure tests of <see cref="ConversationSyncCursor"/>.</summary>
public sealed class ConversationSyncCursorTests
{
    [Theory]
    [InlineData(500L, 300L)]
    [InlineData(50L, 0L)]
    [InlineData(0L, 0L)]
    public void Start_NoCachedRow_UsesTheTailWindow(long roomLastSeq, long expected)
        => Assert.Equal(expected, ConversationSyncCursor.Start(null, roomLastSeq, 200));

    [Fact]
    public void Start_CachedMax_ReturnsItIgnoringTheRoomTail()
        => Assert.Equal(7, ConversationSyncCursor.Start(7L, 900, 200));

    [Fact]
    public void Start_ZeroCached_UsesTheTailWindow()
        => Assert.Equal(300, ConversationSyncCursor.Start(0L, 500, 200));

    [Fact]
    public void Start_OnlyPrependedRowsCached_UsesTheTailWindow()
        => Assert.Equal(300, ConversationSyncCursor.Start(-3L, 500, 200));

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
