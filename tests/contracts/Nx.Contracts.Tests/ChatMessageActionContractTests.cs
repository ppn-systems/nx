// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Identity.Audit;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Pins the timeline event kinds of chat message edit and recall, and the audit values of a moderator removal.</summary>
public sealed class ChatMessageActionContractTests
{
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
