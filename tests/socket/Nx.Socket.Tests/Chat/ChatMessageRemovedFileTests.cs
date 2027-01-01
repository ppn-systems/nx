// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Messages;
using Nx.Socket.Chat.Messages;
using Xunit;

namespace Nx.Socket.Tests.Chat;

/// <summary>The copy of a message keeps that its file was removed.</summary>
public sealed class ChatMessageRemovedFileTests
{
    [Theory]
    [InlineData(RemovedFileKind.None)]
    [InlineData(RemovedFileKind.Picture)]
    [InlineData(RemovedFileKind.File)]
    public void CopyMessage_CarriesTheRemovedFile(RemovedFileKind kind)
        => Assert.Equal(kind, ChatMessageMapper.CopyMessage(new MessageWire { RemovedFile = kind }).RemovedFile);
}
