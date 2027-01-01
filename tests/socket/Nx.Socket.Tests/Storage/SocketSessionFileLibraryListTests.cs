// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Storage.C2S;
using Nx.Socket.Storage;
using Xunit;

namespace Nx.Socket.Tests.Storage;

/// <summary>The request for a page of the file library.</summary>
public sealed class SocketSessionFileLibraryListTests
{
    [Fact]
    public void List_SendsTheConversationAndTheContact()
    {
        Guid conversation = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        using ListLibraryFiles packet = new();

        FileLibrarySocketClient.PopulateList(packet, new LibraryQuery { ConversationId = conversation, SenderContactId = contact });

        Assert.Equal((conversation, contact), (packet.ConversationId, packet.SenderContactId));
    }
}
