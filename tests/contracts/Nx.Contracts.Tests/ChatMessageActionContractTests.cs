// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Identity.Audit;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Pins the opcodes and enum values added for chat message edit and recall.</summary>
public sealed class ChatMessageActionContractTests
{
    [Fact]
    public void EditMessage_OpCode_Is0x2014()
    {
        Assert.Equal((ushort)0x2014, EditMessage.StaticOpCode);
        Assert.Equal((ushort)0x2014, ChatOpCode.EditMessage);
    }

    [Fact]
    public void RecallMessage_OpCode_Is0x2016()
    {
        Assert.Equal((ushort)0x2016, RecallMessage.StaticOpCode);
        Assert.Equal((ushort)0x2016, ChatOpCode.RecallMessage);
    }

    [Fact]
    public void RoomTimelineEventKind_EditedAndRecalled_AreTwoAndThree()
    {
        Assert.Equal((byte)2, (byte)RoomTimelineEventKind.MessageEdited);
        Assert.Equal((byte)3, (byte)RoomTimelineEventKind.MessageRecalled);
    }

    [Fact]
    public void AuditAction_ChatMessageRemovedByModerator_IsTwentyNine()
    {
        Assert.Equal((byte)29, (byte)AuditAction.ChatMessageRemovedByModerator);
        Assert.Equal((byte)5, (byte)AuditTargetKind.Message);
    }
}
