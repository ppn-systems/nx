// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Connector.Zalo.Inbound;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests.Inbound;

/// <summary>The message that a received message quotes: only its id leaves the frame, and nothing in a quote can cost the message.</summary>
public sealed class ZaloQuoteTests
{
    private const string QuotedText = "QUOTED-TEXT-SENTINEL";
    private const string QuotedName = "QUOTED-NAME-SENTINEL";

    // The shape of the message object of the public Zalo web clients, which is what the library keeps in RawJson.
    private static string Frame(string globalMsgId)
        => "{\"msgId\":\"6500000000002\",\"cliMsgId\":\"1700000000001\",\"msgType\":\"webchat\",\"uidFrom\":\"peer-1\",\"idTo\":\"uid-1\","
            + "\"content\":\"xin chào\",\"quote\":{\"ownerId\":\"uid-1\",\"cliMsgId\":1700000000000,\"globalMsgId\":" + globalMsgId
            + ",\"cliMsgType\":1,\"ts\":1700000000000,\"msg\":\"" + QuotedText + "\",\"attach\":\"\",\"fromD\":\"" + QuotedName + "\",\"ttl\":0}}";

    [Theory]
    [InlineData("6500000000001", "6500000000001")]
    [InlineData("\"6500000000001\"", "6500000000001")]
    [InlineData("18446744073709551615", "18446744073709551615")]
    public async Task AQuotedId_IsTaken_FromANumberOrAString(string globalMsgId, string expected)
        => await AssertStoredAsync(TestData.Message(rawJson: Frame(globalMsgId)), expected).ConfigureAwait(true);

    [Theory]
    [InlineData(ZaloThreadType.User, false)]
    [InlineData(ZaloThreadType.Group, false)]
    [InlineData(ZaloThreadType.User, true)]
    [InlineData(ZaloThreadType.Group, true)]
    public async Task AQuote_IsTaken_InBothKindsOfThread_AndFromTheOwnEcho(ZaloThreadType type, bool isSelf)
        => await AssertStoredAsync(TestData.Message(type: type, rawJson: Frame("6500000000001")) with { IsSelf = isSelf }, "6500000000001").ConfigureAwait(true);

    [Fact]
    public async Task AMessageWithAPicture_KeepsItsPicture_AndItsQuote()
    {
        ZaloMessageEvent message = TestData.Message(content: JsonNode.Parse("{\"href\":\"https://example.invalid/a.jpg\"}"), rawJson: Frame("\"6500000000001\"")) with { MsgType = "chat.photo" };

        InboundEventPayload payload = await AssertStoredAsync(message, "6500000000001").ConfigureAwait(true);

        Assert.Equal("chat.photo", Assert.Single(payload.Attachments!).Type);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{\"msgId\":\"2\",\"content\":\"xin chào\"}")]
    [InlineData("{\"content\":\"\\\"quote\\\"\"}")]
    [InlineData("{\"quote\":null}")]
    [InlineData("{\"quote\":\"6500000000001\"}")]
    [InlineData("{\"quote\":[{\"globalMsgId\":1}]}")]
    [InlineData("{\"quote\":{}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":null}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":true}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":{\"id\":1}}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":[1]}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":0}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":\"0\"}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":-5}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":1.5}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":\"\"}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":\"QUOTED-TEXT-SENTINEL\"}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":\" 12\"}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":\"\\ud800\"}}")]
    [InlineData("{\"quote\":{\"globalMsgId\":1,\"msg\":\"QUOTED-TEXT-SENTINEL\"")]
    [InlineData("[\"quote\"]")]
    [InlineData("\"quote\"")]
    public async Task WithoutAUsableQuote_TheMessageIsStored_WithoutOne(string? rawJson)
        => await AssertStoredAsync(TestData.Message(rawJson: rawJson), string.Empty).ConfigureAwait(true);

    // Built in code: a test runner does not carry half of a surrogate pair through an attribute.
    [Fact]
    public async Task AFrameThatIsNotText_IsStored_WithoutAQuote()
        => await AssertStoredAsync(TestData.Message(rawJson: "{\"quote\":{\"globalMsgId\":1},\"x\":\"" + '\ud800' + "\"}"), string.Empty).ConfigureAwait(true);

    [Fact]
    public async Task AHistoryEntry_HasNoQuote()
    {
        ZaloHistoryMessage history = new(
            MsgId: "h-1",
            CliMsgId: "c-1",
            MsgType: "webchat",
            IsGroup: false,
            ThreadId: "thread-1",
            SenderId: "peer-1",
            SenderName: "Peer",
            Content: "xin chào",
            Timestamp: 1700000000000L,
            IsSelf: false);

        _ = await AssertStoredAsync(ZaloInboundMapper.FromHistory(history), string.Empty).ConfigureAwait(true);
    }

    // Delivers the message as the listener does, and compares what is stored with what the same message without a frame stores.
    private static async Task<InboundEventPayload> AssertStoredAsync(ZaloMessageEvent message, string quotedMessageId)
    {
        IInboundEventStore store = Substitute.For<IInboundEventStore>();
        string? captured = null;
        _ = store.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => captured = j), Arg.Any<CancellationToken>())
            .Returns(true);
        CapturingLogger log = new();
        ZaloInboundMapper mapper = new(store, log, TestData.Recalls());

        InboundOutcome outcome = await mapper.HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.NotNull(captured);
        Assert.DoesNotContain(QuotedText, captured, StringComparison.Ordinal);
        Assert.DoesNotContain(QuotedName, captured, StringComparison.Ordinal);
        Assert.DoesNotContain(log.Lines, static line => line.Contains("SENTINEL", StringComparison.Ordinal));

        InboundEventPayload payload = JsonSerializer.Deserialize(captured, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        Assert.Equal(quotedMessageId, payload.QuotedMessageId);
        Assert.Equal(
            JsonSerializer.Serialize(ZaloInboundMapper.ToPayload(message with { RawJson = null })!, OmnichannelPayloadJsonContext.Default.InboundEventPayload),
            JsonSerializer.Serialize(payload with { QuotedMessageId = string.Empty }, OmnichannelPayloadJsonContext.Default.InboundEventPayload));
        return payload;
    }
}
