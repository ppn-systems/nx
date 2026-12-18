// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Inbound;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloInboundMapperTests
{
    [Fact]
    public void GroupThread_IsDropped()
        => Assert.Null(ZaloInboundMapper.ToPayload(TestData.Message(type: ZaloThreadType.Group)));

    [Fact]
    public void TextContent_IsKept_AndKeyIsMsgPrefixed()
    {
        ZaloMessageEvent message = TestData.Message("m-42", content: "chào bạn");

        ZaloInboundPayload? payload = ZaloInboundMapper.ToPayload(message);

        Assert.NotNull(payload);
        Assert.Equal("chào bạn", payload.Text);
        Assert.Equal(2, payload.V);
        Assert.Equal("m-42", payload.MsgId);
        Assert.Equal(1700000000000L, payload.TimestampMs);
        Assert.Equal("msg:m-42", ZaloInboundMapper.ProviderEventKey(message));
        Assert.Equal("chat.photo", Assert.Single(payload.Attachments).Type);
    }

    [Fact]
    public void NonStringContent_GivesNullText_ButKeepsMsgType()
    {
        using JsonDocument node = JsonDocument.Parse("{\"href\":\"x\"}");

        ZaloInboundPayload? payload = ZaloInboundMapper.ToPayload(TestData.Message(content: node.RootElement.Clone()));

        Assert.NotNull(payload);
        Assert.Null(payload.Text);
        Assert.Equal("webchat", payload.MsgType);
    }

    [Fact]
    public async Task RawJson_IsNeverSerialized()
    {
        IInboundEventStore store = Substitute.For<IInboundEventStore>();
        string? captured = null;
        _ = store.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => captured = j), Arg.Any<System.Threading.CancellationToken>())
            .Returns(true);
        ZaloInboundMapper mapper = new(store, NullLogger.Instance);

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), TestData.Message(rawJson: "RAW-JSON-SENTINEL"), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.NotNull(captured);
        Assert.DoesNotContain("RAW-JSON-SENTINEL", captured, StringComparison.Ordinal);
        Assert.DoesNotContain("rawJson", captured, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GroupEvent_IsCounted_AndNeverEnqueued()
    {
        IInboundEventStore store = Substitute.For<IInboundEventStore>();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance);

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), TestData.Message(type: ZaloThreadType.Group), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.DroppedGroup, outcome);
        Assert.Equal(1, mapper.DroppedGroups);
        _ = store.DidNotReceiveWithAnyArgs()
            .TryEnqueueInboundEventAsync(default, default, default!, default!, default);
    }
}
