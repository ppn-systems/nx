// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Text.Json.Nodes;
using Nx.Connector.Zalo.Inbound;
using Xunit;
using Zalo.Net.Contracts;
using Nx.Satellites.TestDoubles;

namespace Nx.Connector.Zalo.Tests.Inbound;

public sealed class ZaloContentShapeLogTests
{
    private static readonly string[] s_sentinels = ["SENTINEL-ID-123", "SENTINEL-PHONE-0900000000", "SENTINEL-TEXT"];

    private static ZaloMessageEvent Unknown(JsonNode content)
        => ZaloContentClassifierTests.Event("chat.mystery", content);

    private static void Run(CapturingLogger logger, bool enabled, ZaloMessageEvent message)
        => new ZaloContentShapeLog(logger, enabled).Record(message, ZaloContentClassifier.Classify(message));

    [Fact]
    public void Disabled_LogsNothing()
    {
        CapturingLogger logger = new();

        Run(logger, false, Unknown(JsonNode.Parse("{\"a_key\":1}")!));

        Assert.Empty(logger.Lines);
    }

    [Fact]
    public void Enabled_LogsShapeOnly_NeverValues()
    {
        CapturingLogger logger = new();
        JsonNode content = JsonNode.Parse("{\"b_key\":\"SENTINEL-ID-123\",\"a_key\":\"SENTINEL-PHONE-0900000000\",\"bad key\":\"SENTINEL-TEXT\"}")!;

        Run(logger, true, Unknown(content));

        string line = Assert.Single(logger.Lines);
        Assert.Contains("chat.mystery", line, StringComparison.Ordinal);
        Assert.Contains("[a_key,b_key]", line, StringComparison.Ordinal);
        Assert.DoesNotContain("bad", line, StringComparison.Ordinal);
        foreach (string sentinel in s_sentinels)
        {
            Assert.DoesNotContain(sentinel, line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Enabled_Poll_LogsTheNamesOfContentAndParams_NeverValues()
    {
        CapturingLogger logger = new();
        JsonNode content = JsonNode.Parse("""{"action":"vote","params":{"pollId":5550001,"question":"SENTINEL-TEXT","dName":"SENTINEL-ID-123"}}""")!;

        Run(logger, true, TestData.Message(type: ZaloThreadType.Group, content: content) with { MsgType = "group.poll" });

        string line = Assert.Single(logger.Lines);
        Assert.Contains("params.dName", line, StringComparison.Ordinal);
        Assert.Contains("params.question", line, StringComparison.Ordinal);
        Assert.DoesNotContain("5550001", line, StringComparison.Ordinal);
        foreach (string sentinel in s_sentinels)
        {
            Assert.DoesNotContain(sentinel, line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Enabled_CapsPropertyNamesAt32()
    {
        CapturingLogger logger = new();
        JsonObject content = [];
        for (int i = 0; i < 40; i++)
        {
            content["k" + i.ToString("D2", CultureInfo.InvariantCulture)] = 1;
        }

        Run(logger, true, Unknown(content));

        string line = Assert.Single(logger.Lines);
        int start = line.IndexOf('[', StringComparison.Ordinal);
        string names = line[(start + 1)..line.IndexOf(']', StringComparison.Ordinal)];
        Assert.Equal(32, names.Split(',').Length);
    }

    [Fact]
    public void Enabled_UnderstoodContent_LogsNothing()
    {
        CapturingLogger logger = new();

        Run(logger, true, ZaloContentClassifierTests.Event("webchat", "hello"));

        Assert.Empty(logger.Lines);
    }

    [Fact]
    public void Enabled_SkippedHistory_LogsTypeButNoNames()
    {
        CapturingLogger logger = new();

        Run(logger, true, ZaloContentClassifierTests.Event("chat.sticker", new ZaloHistoryContent("{\"a_key\":\"SENTINEL-TEXT\"}")));

        string line = Assert.Single(logger.Lines);
        Assert.Contains("chat.sticker", line, StringComparison.Ordinal);
        Assert.Contains("history", line, StringComparison.Ordinal);
        Assert.Contains("[]", line, StringComparison.Ordinal);
        Assert.DoesNotContain("a_key", line, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", line, StringComparison.Ordinal);
    }
}
