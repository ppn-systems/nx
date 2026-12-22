// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Socket.Omnichannel;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionConversationSnapshotTests
{
    [Fact]
    public void CopyConversation_CarriesMarkers()
    {
        ConversationSnapshot snapshot = SocketSession.CopyConversation(new ConversationWire
        {
            ConversationId = Guid.CreateVersion7(),
            Pinned = true,
            MutedUntilUnixMs = -1,
            ManualUnread = true,
        });

        Assert.True(snapshot.Pinned);
        Assert.Equal(-1L, snapshot.MutedUntilUnixMs);
        Assert.True(snapshot.ManualUnread);
    }

    [Fact]
    public void CopyConversation_DefaultWire_HasNoMarkers()
    {
        ConversationSnapshot snapshot = SocketSession.CopyConversation(new ConversationWire { ConversationId = Guid.CreateVersion7() });

        Assert.False(snapshot.Pinned);
        Assert.Equal(0L, snapshot.MutedUntilUnixMs);
        Assert.False(snapshot.ManualUnread);
    }
}
