// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.C2S;
using Nx.Contracts.Common.Wire;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>Pins the opcodes, enum value and emoji allowlist added for internal chat reactions.</summary>
public sealed class ChatReactionContractTests
{
    [Fact]
    public void SetReaction_OpCode_Is0x2074()
    {
        Assert.Equal((ushort)0x2074, SetReaction.StaticOpCode);
        Assert.Equal((ushort)0x2074, ChatOpCode.SetReaction);
    }

    [Fact]
    public void RemoveReaction_OpCode_Is0x2076()
    {
        Assert.Equal((ushort)0x2076, RemoveReaction.StaticOpCode);
        Assert.Equal((ushort)0x2076, ChatOpCode.RemoveReaction);
    }

    [Fact]
    public void RoomTimelineEventKind_MessageReactionsChanged_IsFour()
        => Assert.Equal((byte)4, (byte)RoomTimelineEventKind.MessageReactionsChanged);

    [Fact]
    public void ReactionEmoji_Allowed_IsExactlySixDistinctGlyphsInZaloOrder()
    {
        string[] expected = ["\U0001F44D", "\u2764\uFE0F", "\U0001F606", "\U0001F62E", "\U0001F62D", "\U0001F621"];
        Assert.Equal(expected, ReactionEmoji.Allowed);
        Assert.Equal(6, new System.Collections.Generic.HashSet<string>(ReactionEmoji.Allowed, StringComparer.Ordinal).Count);
    }

    [Fact]
    public void ReactionEmoji_TryNormalize_AcceptsBareHeartAndRejectsEverythingElse()
    {
        Assert.True(ReactionEmoji.TryNormalize("\u2764", out string heart));
        Assert.Equal("\u2764\uFE0F", heart);

        foreach (string allowed in ReactionEmoji.Allowed)
        {
            Assert.True(ReactionEmoji.TryNormalize(allowed, out string canonical));
            Assert.Equal(allowed, canonical);
        }

        Assert.False(ReactionEmoji.TryNormalize(null, out _));
        Assert.False(ReactionEmoji.TryNormalize(string.Empty, out _));
        Assert.False(ReactionEmoji.TryNormalize("x", out _));
        Assert.False(ReactionEmoji.TryNormalize("\U0001F44D\U0001F3FD", out _));
        Assert.False(ReactionEmoji.TryNormalize("\U0001F600", out _));
        Assert.False(ReactionEmoji.TryNormalize(new string('a', 40), out string rejected));
        Assert.Equal(string.Empty, rejected);
    }

    [Fact]
    public void WireProtocolVersion_StaysOne()
        => Assert.Equal((ushort)1, WireProtocol.Version);
}
