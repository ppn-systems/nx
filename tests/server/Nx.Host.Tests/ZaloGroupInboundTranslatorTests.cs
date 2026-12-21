// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Group payloads become group conversation inputs; direct payloads build exactly what they always built.</summary>
public sealed class ZaloGroupInboundTranslatorTests
{
    private static readonly TimeProvider s_time = TimeProvider.System;

    [Fact]
    public void GroupPayload_BuildsGroupInput()
    {
        InboundMessageInput input = Build(Payload(isGroup: true, groupName: "Nhóm bán hàng", memberCount: 42, uidFrom: "u-7", displayName: "Lan"));

        Assert.Equal(ChannelConversationKind.Group, input.Kind);
        Assert.Equal("g-1", input.ProviderThreadId);
        Assert.Equal(ZaloInboundTranslator.GroupIdentityPrefix + "g-1", input.ProviderUserId);
        Assert.Equal("Nhóm bán hàng", input.DisplayName);
        Assert.Equal("u-7", input.SenderProviderUserId);
        Assert.Equal("Lan", input.SenderDisplayName);
        Assert.Equal(42, input.GroupMemberCount);
    }

    [Fact]
    public void GroupPayload_WithoutName_FallsBackToTheThreadId()
    {
        InboundMessageInput input = Build(Payload(isGroup: true, groupName: "  ", memberCount: 0, uidFrom: "u-7", displayName: "Lan"));

        Assert.Equal(string.Empty, input.DisplayName);
    }

    [Fact]
    public void GroupPayload_NegativeMemberCount_IsClampedToZero()
    {
        InboundMessageInput input = Build(Payload(isGroup: true, groupName: "N", memberCount: -5, uidFrom: "u-7", displayName: "Lan"));

        Assert.Equal(0, input.GroupMemberCount);
    }

    [Fact]
    public void GroupPayload_FromSelf_HasNoSenderName()
    {
        InboundMessageInput input = Build(Payload(isGroup: true, groupName: "N", memberCount: 3, uidFrom: "me", displayName: "Tôi", isSelf: true));

        Assert.Equal(string.Empty, input.SenderDisplayName);
    }

    [Fact]
    public void DirectPayload_BuildsTheSameInputAsBefore()
    {
        InboundMessageInput input = Build(Payload(isGroup: false, groupName: "", memberCount: 0, uidFrom: "g-1", displayName: "Khách"));

        Assert.Equal(ChannelConversationKind.Direct, input.Kind);
        Assert.Equal("g-1", input.ProviderThreadId);
        Assert.Equal("g-1", input.ProviderUserId);
        Assert.Equal("Khách", input.DisplayName);
        Assert.Equal(0, input.GroupMemberCount);
        Assert.Equal(string.Empty, input.SenderProviderUserId);
        Assert.Equal(string.Empty, input.SenderDisplayName);
    }

    [Fact]
    public void OldPayloadJson_WithoutGroupFields_Deserializes()
    {
        const string Json = """{"v":2,"threadId":"t-1","uidFrom":"t-1","displayName":"Khách","msgId":"m1","cliMsgId":"c1","msgType":"chat.text","timestampMs":1800000000000,"isSelf":false,"text":"xin chào","attachments":[]}""";
        InboundEventRecord inbound = Inbound(Json);

        ZaloInboundPayload? payload = ZaloInboundTranslator.TryParse(inbound, out string error);

        Assert.NotNull(payload);
        Assert.Equal(string.Empty, error);
        Assert.False(payload.IsGroup);
        Assert.True(string.IsNullOrEmpty(payload.GroupName));
        Assert.Equal(0, payload.GroupMemberCount);
    }

    private static InboundMessageInput Build(ZaloInboundPayload payload)
        => ZaloInboundTranslator.Build(Inbound("{}"), payload, s_time, media: null);

    private static InboundEventRecord Inbound(string json)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ProviderEventKey = "msg:m1",
            PayloadJson = json,
        };

    private static ZaloInboundPayload Payload(bool isGroup, string groupName, int memberCount, string uidFrom, string displayName, bool isSelf = false)
        => new(2, "g-1", uidFrom, displayName, "m1", "c1", "chat.text", 1_800_000_000_000, isSelf, "xin chào", [], IsGroup: isGroup, GroupName: groupName, GroupMemberCount: memberCount);
}
