// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages.C2S;
using Xunit;

namespace Nx.Contracts.Tests.Chat;

public sealed class ChatSearchContractTests
{
    [Fact]
    public void SearchRoomMessages_CursorFields_DefaultToNone()
    {
        using SearchRoomMessages packet = new();

        Assert.Equal(0L, packet.BeforeUnixMs);
        Assert.Equal(Guid.Empty, packet.BeforeMessageId);
    }
}
