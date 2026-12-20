// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Nx.Connector.Zalo.Media;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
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
    public void ObjectContent_OfTextType_GivesUnsupportedPlaceholder_ButKeepsMsgType()
    {
        using JsonDocument node = JsonDocument.Parse("{\"href\":\"x\"}");

        ZaloInboundPayload? payload = ZaloInboundMapper.ToPayload(TestData.Message(content: node.RootElement.Clone()));

        Assert.NotNull(payload);
        Assert.Equal(ZaloContentClassifier.Unsupported, payload.Text);
        Assert.Equal("webchat", payload.MsgType);
    }

    [Fact]
    public void LiveJsonValueText_IsKept()
    {
        ZaloInboundPayload? payload = ZaloInboundMapper.ToPayload(TestData.Message(content: JsonNode.Parse("\"xin chào\"")));

        Assert.NotNull(payload);
        Assert.Equal("xin chào", payload.Text);
    }

    private static ZaloHistoryMessage History(string msgType, string content)
        => new(
            MsgId: "h-1",
            CliMsgId: "c-1",
            MsgType: msgType,
            IsGroup: false,
            ThreadId: "thread-1",
            SenderId: "peer-1",
            SenderName: "Peer",
            Content: content,
            Timestamp: 1700000000000L,
            IsSelf: false);

    private static (IInboundEventStore Store, Func<string?> Captured) CapturingStore()
    {
        IInboundEventStore store = Substitute.For<IInboundEventStore>();
        string? captured = null;
        _ = store.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => captured = j), Arg.Any<System.Threading.CancellationToken>())
            .Returns(true);
        return (store, () => captured);
    }

    [Fact]
    public async Task FromHistory_NonTextMessage_IsSkipped_AndNeverEnqueued()
    {
        IInboundEventStore store = Substitute.For<IInboundEventStore>();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance);

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), ZaloInboundMapper.FromHistory(History("chat.sticker", "{\"sentinel\":1}")), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.SkippedHistory, outcome);
        _ = store.DidNotReceiveWithAnyArgs()
            .TryEnqueueInboundEventAsync(default, default, default!, default!, default);
    }

    [Fact]
    public async Task FromHistory_TextMessage_StoresTheText()
    {
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance);

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), ZaloInboundMapper.FromHistory(History("webchat", "xin chào")), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        ZaloInboundPayload payload = JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.ZaloInboundPayload)!;
        Assert.Equal("xin chào", payload.Text);
    }

    [Fact]
    public async Task Sticker_IsRehostedAsAnImageAttachment()
    {
        const string StickerUrl = "https://cdn.zadn.vn/sticker/s.png";
        IMediaObjectStore media = Substitute.For<IMediaObjectStore>();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        ScriptedHandler handler = new ScriptedHandler().Route(StickerUrl, () => MediaBytes.Ok(MediaBytes.Png));
        GuardedMediaDownloader downloader = new(["zadn.vn"], 1024 * 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));
        ZaloMediaRehoster rehoster = new(downloader, new FakeBlobStore(), media, time, NullLogger.Instance);
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, rehoster);
        ZaloMessageEvent message = ZaloContentClassifierTests.Event("chat.sticker", JsonNode.Parse("{\"thumb\":\"" + StickerUrl + "\"}"));

        InboundOutcome outcome = await mapper.HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.DoesNotContain("zadn.vn", captured(), StringComparison.Ordinal);
        ZaloInboundPayload payload = JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.ZaloInboundPayload)!;
        ZaloInboundAttachment attachment = Assert.Single(payload.Attachments);
        Assert.Equal("chat.sticker", attachment.Type);
        Assert.NotEqual(Guid.Empty, attachment.ObjectId);
        Assert.Equal(string.Empty, attachment.Url);
        Assert.Null(payload.Text);
    }

    [Fact]
    public void Sticker_WithoutMediaRehoster_KeepsTypeAndNoUrl()
    {
        ZaloMessageEvent message = ZaloContentClassifierTests.Event("chat.sticker", JsonNode.Parse("{\"thumb\":\"https://cdn.example.invalid/s.png\"}"));

        ZaloInboundPayload? payload = ZaloInboundMapper.ToPayload(message);

        Assert.NotNull(payload);
        ZaloInboundAttachment attachment = Assert.Single(payload.Attachments);
        Assert.Equal("chat.sticker", attachment.Type);
        Assert.Equal(string.Empty, attachment.Url);
        Assert.Equal(Guid.Empty, attachment.ObjectId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownMsgType_NeverStoresProviderContent(bool objectContent)
    {
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance);
        const string Json = "{\"sentinel\":\"SENTINEL-CONTENT\"}";
        ZaloMessageEvent message = ZaloContentClassifierTests.Event("chat.mystery", objectContent ? JsonNode.Parse(Json) : Json) with { RawJson = "RAW-JSON-SENTINEL" };

        InboundOutcome outcome = await mapper.HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.DoesNotContain("SENTINEL-CONTENT", captured(), StringComparison.Ordinal);
        Assert.DoesNotContain("RAW-JSON-SENTINEL", captured(), StringComparison.Ordinal);
        Assert.Equal(ZaloContentClassifier.Unsupported, JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.ZaloInboundPayload)!.Text);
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
