// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionConversationSnapshotTests
{
    [Fact]
    public void CopyConversation_CarriesMarkers()
    {
        ConversationSnapshot snapshot = ConversationSocketClient.CopyConversation(new ConversationWire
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
        ConversationSnapshot snapshot = ConversationSocketClient.CopyConversation(new ConversationWire { ConversationId = Guid.CreateVersion7() });

        Assert.False(snapshot.Pinned);
        Assert.Equal(0L, snapshot.MutedUntilUnixMs);
        Assert.False(snapshot.ManualUnread);
    }
}
