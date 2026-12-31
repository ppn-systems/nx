// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Conversations;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Xunit;

namespace Nx.Architecture.Tests.Omnichannel;

/// <summary>The client offers conversation markers exactly where the server accepts them.</summary>
public sealed class ThreadMarkerClientStructureTests
{
    [Fact]
    public void ClientPolicy_EqualsServerGate_ForEveryKindAndConversationKind()
    {
        foreach (bool isGroup in new[] { false, true })
        {
            foreach (ChannelKind channel in new[] { ChannelKind.ZaloPersonal, ChannelKind.FacebookPage, (ChannelKind)99 })
            {
                ConversationRoomItem room = new()
                {
                    RoomId = Guid.NewGuid(),
                    Section = WorkspaceSection.Omnichannel,
                    Kind = ConversationKind.ExternalCustomer,
                    Title = "t",
                    ExternalChannel = channel,
                    IsGroup = isGroup,
                };
                bool server = ConversationMarkerPolicy.AcceptsConversation(
                    isGroup ? ChannelConversationKind.Group : ChannelConversationKind.Direct,
                    ChannelCapabilitiesTable.For(channel));
                Assert.Equal(server, ThreadMarkerPolicy.Offers(room));
            }
        }
    }
}
