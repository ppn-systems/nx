// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Identifiers;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests.Chat;

/// <summary>A message on the wire says which kind of file it lost, unless it was recalled since.</summary>
public sealed class ChatRemovedFileWireMapperTests
{
    [Theory]
    [InlineData(RemovedFileKind.None)]
    [InlineData(RemovedFileKind.Picture)]
    [InlineData(RemovedFileKind.File)]
    public void ToWireMessage_CarriesTheRemovedFile(RemovedFileKind kind)
    {
        MessageWire wire = ChatWireMapper.ToWireMessage(Record(kind, recalledAt: null));

        Assert.Equal(kind, wire.RemovedFile);
    }

    [Fact]
    public void ToWireMessage_OfARecalledMessage_SaysNothingOfTheFile()
    {
        MessageWire wire = ChatWireMapper.ToWireMessage(Record(RemovedFileKind.Picture, DateTimeOffset.UnixEpoch.AddDays(1)));

        Assert.Equal((true, RemovedFileKind.None), (wire.IsRecalled, wire.RemovedFile));
    }

    private static MessageRecord Record(RemovedFileKind kind, DateTimeOffset? recalledAt) => new()
    {
        OrganizationId = OrganizationId.NewVersion7(),
        Id = MessageId.NewVersion7(),
        RoomId = RoomId.NewVersion7(),
        SenderId = MemberId.NewVersion7(),
        CreatedAt = DateTimeOffset.UnixEpoch,
        RecalledAt = recalledAt,
        RemovedFile = kind,
    };
}
