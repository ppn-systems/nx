// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class ConversationMarkerContractTests
{
    [Fact]
    public void ConversationWire_Markers_RoundTripAndDefaultToNone()
    {
        ConversationWire none = new();
        Assert.False(none.Pinned);
        Assert.Equal(0L, none.MutedUntilUnixMs);
        Assert.False(none.ManualUnread);

        using SyncConversationsReply packet = new()
        {
            Conversations = [new ConversationWire { Pinned = true, MutedUntilUnixMs = -1, ManualUnread = true }, new ConversationWire()],
        };

        using SyncConversationsReply copy = SyncConversationsReply.Deserialize(packet.Serialize());

        Assert.Equal(2, copy.Conversations.Length);
        Assert.True(copy.Conversations[0].Pinned);
        Assert.Equal(-1L, copy.Conversations[0].MutedUntilUnixMs);
        Assert.True(copy.Conversations[0].ManualUnread);
        Assert.False(copy.Conversations[1].Pinned);
        Assert.Equal(0L, copy.Conversations[1].MutedUntilUnixMs);
        Assert.False(copy.Conversations[1].ManualUnread);
    }

    [Fact]
    public void MarkerKind_ValuesAreThePersistedNumbers()
    {
        Assert.Equal(1, (int)ConversationMarkerKind.Pin);
        Assert.Equal(2, (int)ConversationMarkerKind.Mute);
        Assert.Equal(3, (int)ConversationMarkerKind.ManualUnread);
    }
}
