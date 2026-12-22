// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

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

    private static string Json(InboundEventPayload payload)
        => JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
}
