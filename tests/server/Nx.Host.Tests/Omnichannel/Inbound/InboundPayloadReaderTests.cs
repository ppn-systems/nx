// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using Nx.Domain.Omnichannel.Friends;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>Parsing and validation of the neutral inbound payload (no database).</summary>
public sealed class InboundPayloadReaderTests
{
    [Fact]
    public void TryRead_CurrentVersion_IsAccepted()
    {
        InboundEventPayload? payload = InboundPayloadReader.TryRead(Json(new InboundEventPayload(InboundEventPayload.CurrentVersion, "t-1", "m-1")), out string error);

        Assert.NotNull(payload);
        Assert.Equal(string.Empty, error);
        Assert.Equal("t-1", payload.ThreadId);
        Assert.Equal("m-1", payload.MessageId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(99)]
    public void TryRead_AnyOtherVersion_IsUnsupported(int version)
    {
        Assert.Null(InboundPayloadReader.TryRead(Json(new InboundEventPayload(version, "t-1", "m-1")), out string error));
        Assert.Equal("unsupported_payload_version", error);
    }

    [Theory]
    [InlineData("", "m-1")]
    [InlineData("t-1", "")]
    public void TryRead_MissingRequiredId_IsInvalid(string threadId, string messageId)
    {
        Assert.Null(InboundPayloadReader.TryRead(Json(new InboundEventPayload(InboundEventPayload.CurrentVersion, threadId, messageId)), out string error));
        Assert.Equal("invalid_payload", error);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("null")]
    public void TryRead_Unparseable_IsInvalid(string json)
    {
        Assert.Null(InboundPayloadReader.TryRead(json, out string error));
        Assert.Equal("invalid_payload", error);
    }

    [Theory]
    [InlineData(1, 1, "t-1", true)]
    [InlineData(5, 2, "t-1", true)]
    [InlineData(0, 1, "t-1", false)]
    [InlineData(6, 1, "t-1", false)]
    [InlineData(1, 3, "t-1", false)]
    [InlineData(1, 1, "", false)]
    public void TryRead_AFriendEvent_NeedsAThreadAndAKnownKindAndSide_ButNoMessageId(int kind, int actor, string thread, bool accepted)
    {
        InboundEventPayload friend = new(InboundEventPayload.CurrentVersion, thread, string.Empty, Friend: new InboundEventFriend(kind, actor, string.Empty));

        Assert.Equal(accepted, InboundPayloadReader.TryRead(Json(friend), out _) is not null);
    }

    [Fact]
    public void MapFriend_CutsTheGreetingWithoutSplittingAPair_AndLeavesAChangeEmpty()
    {
        string greeting = new string('a', 499) + "\U0001F600tail";
        InboundEventPayload request = new(InboundEventPayload.CurrentVersion, "t-1", string.Empty, TimestampMs: 0, Text: greeting, Friend: new InboundEventFriend(1, 1, string.Empty));

        InboundFriendEventInput mapped = InboundMessageMapper.MapFriend(Guid.CreateVersion7(), request);
        InboundFriendEventInput change = InboundMessageMapper.MapFriend(Guid.CreateVersion7(), request with { Friend = new InboundEventFriend(4, 2, "ctl") });

        Assert.Equal(new string('a', 499), mapped.Body);
        Assert.Null(mapped.ControlId);
        Assert.Null(mapped.ProviderAt);
        Assert.Equal(string.Empty, change.Body);
        Assert.Equal("ctl", change.ControlId);
    }

    private static string Json(InboundEventPayload payload)
        => JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
}
