// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json.Nodes;
using Nx.Connector.Zalo.Inbound;
using Nx.Contracts.Omnichannel.Messages;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloContentClassifierTests
{
    private const string Sentinel = "SENTINEL-TITLE-777";

    public static TheoryData<string, string, string, string?, int, string?> Rows()
    {
        string longTitle = new('x', 400);
        return new TheoryData<string, string, string, string?, int, string?>
        {
            { "webchat", "xin chào", "Text", "xin chào", 0, null },
            { "webchat", "json:" + "\"xin chào\"", "Text", "xin chào", 0, null },
            { "webchat", "json:" + "{\"a\":1}", "Unsupported", MessagePlaceholders.Unsupported, 0, null },
            { "chat.sticker", "json:" + "{\"thumb\":\"https://cdn.example.invalid/s.png\"}", "Sticker", null, 1, "chat.sticker" },
            { "chat.sticker", "json:" + "{\"href\":\"https://cdn.example.invalid/s.png\"}", "Sticker", null, 1, "chat.sticker" },
            { "chat.sticker", "json:" + "{\"thumb\":\"http://cdn.example.invalid/s.png\"}", "Sticker", MessagePlaceholders.Sticker, 0, null },
            { "chat.sticker", "json:" + "{\"x\":1}", "Sticker", MessagePlaceholders.Sticker, 0, null },
            { "chat.recommended", "json:" + "{\"title\":\"Sample title\",\"href\":\"https://example.invalid/a\"}", "LinkCard", "Sample title\nhttps://example.invalid/a", 0, null },
            { "chat.recommended", "json:" + "{\"href\":\"https://example.invalid/a\"}", "LinkCard", "https://example.invalid/a", 0, null },
            { "chat.recommended", "json:" + "{\"title\":\"Sample title\"}", "LinkCard", "Sample title", 0, null },
            { "chat.recommended", "json:" + "{\"title\":\"Sample title\",\"href\":\"javascript:alert(1)\"}", "LinkCard", "Sample title", 0, null },
            { "chat.recommended", "json:" + "{\"x\":1}", "LinkCard", MessagePlaceholders.Link, 0, null },
            { "chat.recommended", "json:" + "{\"title\":\"" + longTitle + "\"}", "LinkCard", new string('x', 300), 0, null },
            { "chat.recommended", "json:" + "{\"action\":\"recommened.misscall\",\"title\":\"" + Sentinel + "\"}", "Call", MessagePlaceholders.MissedCall, 0, null },
            { "chat.recommended", "json:" + "{\"action\":\"recommened.calltime\",\"title\":\"" + Sentinel + "\"}", "Call", MessagePlaceholders.AnsweredCall, 0, null },
            { "chat.recommended", "json:" + "{\"action\":\"recommended.misscall\"}", "Call", MessagePlaceholders.MissedCall, 0, null },
            { "chat.recommended", "json:" + "{\"action\":\"recommened.other\",\"title\":\"" + Sentinel + "\"}", "Unsupported", MessagePlaceholders.Unsupported, 0, null },
            { "chat.location", "{\"sentinel\":1}", "Unsupported", MessagePlaceholders.Unsupported, 0, null },
            { "chat.location", "json:" + "{\"sentinel\":1}", "Unsupported", MessagePlaceholders.Unsupported, 0, null },
        };
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void Classify_Rows(string msgType, string content, string kind, string? text, int attachments, string? attachmentType)
    {
        ArgumentNullException.ThrowIfNull(content);
        ZaloClassifiedContent result = ZaloContentClassifier.Classify(Event(msgType, content.StartsWith("json:", StringComparison.Ordinal) ? JsonNode.Parse(content[5..]) : content));

        Assert.Equal(kind, result.Kind.ToString());
        Assert.Equal(text, result.Text);
        Assert.Equal(attachments, result.Attachments.Count);
        if (attachmentType is not null)
        {
            Assert.Equal(attachmentType, result.Attachments[0].Type);
            Assert.StartsWith("https://cdn.example.invalid/", result.Attachments[0].Url, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Photo_KeepsTheListenerAttachment_AndNoText()
    {
        ZaloMessageEvent message = Event("chat.photo", JsonNode.Parse("{\"href\":\"https://cdn.example.invalid/p.jpg\"}")) with { Attachments = [new ZaloAttachment("https://cdn.example.invalid/p.jpg", "p.jpg", "chat.photo")] };

        ZaloClassifiedContent result = ZaloContentClassifier.Classify(message);

        Assert.Equal(ZaloContentKind.Attachment, result.Kind);
        Assert.Null(result.Text);
        _ = Assert.Single(result.Attachments);
    }

    [Fact]
    public void CallText_NeverContainsProviderValues()
    {
        ZaloClassifiedContent result = ZaloContentClassifier.Classify(Event("chat.recommended", JsonNode.Parse("{\"action\":\"recommened.misscall\",\"title\":\"" + Sentinel + "\"}")));

        Assert.Equal(MessagePlaceholders.MissedCall, result.Text);
        Assert.DoesNotContain(Sentinel, result.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"sentinel\":1}")]
    public void UnknownType_NeverCopiesProviderContent(string content)
    {
        foreach (object? value in new object?[] { content, JsonNode.Parse(content) })
        {
            ZaloClassifiedContent result = ZaloContentClassifier.Classify(Event("chat.unknown", value));

            Assert.Equal(MessagePlaceholders.Unsupported, result.Text);
            Assert.DoesNotContain("sentinel", result.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void History_KeepsText_AndSkipsEverythingElse()
    {
        ZaloClassifiedContent text = ZaloContentClassifier.Classify(Event("webchat", new ZaloHistoryContent("xin chào")));
        Assert.Equal(ZaloContentKind.Text, text.Kind);
        Assert.Equal("xin chào", text.Text);

        foreach (string type in new[] { "chat.photo", "chat.sticker", "chat.recommended", "chat.unknown" })
        {
            ZaloClassifiedContent skipped = ZaloContentClassifier.Classify(Event(type, new ZaloHistoryContent("{\"sentinel\":1}")));

            Assert.Equal(ZaloContentKind.SkippedHistory, skipped.Kind);
            Assert.Null(skipped.Text);
            Assert.Empty(skipped.Attachments);
        }
    }

    [Fact]
    public void SafeToken_AcceptsOnlyShortPlainTokens()
    {
        Assert.Equal("chat.photo", ZaloContentClassifier.SafeToken("chat.photo"));
        Assert.Equal("unknown", ZaloContentClassifier.SafeToken("has space"));
        Assert.Equal("unknown", ZaloContentClassifier.SafeToken(new string('a', 49)));
        Assert.Equal(new string('a', 48), ZaloContentClassifier.SafeToken(new string('a', 48)));
        Assert.Equal("unknown", ZaloContentClassifier.SafeToken(string.Empty));
        Assert.Equal("unknown", ZaloContentClassifier.SafeToken("a{b"));
        Assert.Equal("unknown", ZaloContentClassifier.SafeToken(null));
    }

    internal static ZaloMessageEvent Event(string msgType, object? content)
        => TestData.Message() with { MsgType = msgType, Content = content, Attachments = [] };
}
