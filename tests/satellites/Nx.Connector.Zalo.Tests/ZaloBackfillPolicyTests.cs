// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using Nx.Connector.Zalo.Runtime;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloBackfillPolicyTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    internal static ZaloHistoryMessage Entry(string id, long timestampMs, string thread = "thread-1", bool group = false)
        => new(id, "cli-" + id, thread, group, "peer-1", "Peer", "xin chào", "webchat", timestampMs, false);

    private static long Ms(TimeSpan ago) => (s_now - ago).ToUnixTimeMilliseconds();

    private static long NoWatermark(string thread) => 0;

    [Fact]
    public void Select_DropsGroupEntries()
    {
        IReadOnlyList<ZaloHistoryMessage> kept = ZaloBackfillPolicy.Select(
            [Entry("a", Ms(TimeSpan.FromHours(1))), Entry("g", Ms(TimeSpan.FromHours(1)), group: true)],
            s_now,
            NoWatermark);

        Assert.Equal(["a"], kept.Select(static e => e.MsgId));
    }

    [Fact]
    public void Select_DropsEntriesOlderThan72Hours_KeepsExactly72HourBoundary()
    {
        IReadOnlyList<ZaloHistoryMessage> kept = ZaloBackfillPolicy.Select(
            [Entry("old", Ms(TimeSpan.FromHours(72)) - 1), Entry("edge", Ms(TimeSpan.FromHours(72)))],
            s_now,
            NoWatermark);

        Assert.Equal(["edge"], kept.Select(static e => e.MsgId));
    }

    [Fact]
    public void Select_DropsEntriesAtOrBeforeThreadWatermark_KeepsOtherThreads()
    {
        long mark = Ms(TimeSpan.FromHours(2));
        IReadOnlyList<ZaloHistoryMessage> kept = ZaloBackfillPolicy.Select(
            [
                Entry("at", mark),
                Entry("before", mark - 1),
                Entry("after", mark + 1),
                Entry("other", mark - 1, "thread-2"),
            ],
            s_now,
            thread => thread == "thread-1" ? mark : 0);

        Assert.Equal(["other", "after"], kept.Select(static e => e.MsgId));
    }

    [Fact]
    public void Select_CapsAt200_KeepingNewest_InAscendingOrder()
    {
        long start = Ms(TimeSpan.FromHours(10));
        List<ZaloHistoryMessage> history = [];
        for (int i = 499; i >= 0; i--)
        {
            history.Add(Entry("m" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture), start + i));
        }

        IReadOnlyList<ZaloHistoryMessage> kept = ZaloBackfillPolicy.Select(history, s_now, NoWatermark);

        Assert.Equal(200, kept.Count);
        Assert.Equal("m300", kept[0].MsgId);
        Assert.Equal("m499", kept[^1].MsgId);
        Assert.Equal(kept.OrderBy(static e => e.Timestamp), kept);
    }

    [Fact]
    public void Select_EmptyOrNull_ReturnsEmpty()
    {
        Assert.Empty(ZaloBackfillPolicy.Select(null, s_now, NoWatermark));
        Assert.Empty(ZaloBackfillPolicy.Select([], s_now, NoWatermark));
    }

    [Fact]
    public void NextBlockBackoff_Sequence_Is2_4_8_16_30_30Minutes()
    {
        List<double> minutes = [];
        TimeSpan? previous = null;
        for (int i = 0; i < 6; i++)
        {
            previous = ZaloBackfillPolicy.NextBlockBackoff(previous);
            minutes.Add(previous.Value.TotalMinutes);
        }

        Assert.Equal([2d, 4d, 8d, 16d, 30d, 30d], minutes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(114)]
    [InlineData(500)]
    public void Classify_ZaloApiExceptionAnyCode_IsBlocked(int? code)
        => Assert.Equal(ZaloBackfillFailure.Blocked, ZaloBackfillPolicy.Classify(new ZaloApiException("x", code)));

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Forbidden)]
    public void Classify_Http429And403_AreBlocked(HttpStatusCode status)
        => Assert.Equal(ZaloBackfillFailure.Blocked, ZaloBackfillPolicy.Classify(new HttpRequestException("x", null, status)));

    [Fact]
    public void Classify_Http500AndTimeout_AreTransient()
    {
        Assert.Equal(ZaloBackfillFailure.Transient, ZaloBackfillPolicy.Classify(new HttpRequestException("x", null, HttpStatusCode.InternalServerError)));
        Assert.Equal(ZaloBackfillFailure.Transient, ZaloBackfillPolicy.Classify(new HttpRequestException("x")));
        Assert.Equal(ZaloBackfillFailure.Transient, ZaloBackfillPolicy.Classify(new TimeoutException()));
    }

    [Fact]
    public void Select_StillDropsGroupEntries()
    {
        IReadOnlyList<ZaloHistoryMessage> kept = ZaloBackfillPolicy.Select(
            [Entry("g1", Ms(TimeSpan.FromHours(1)), "grp", group: true), Entry("d1", Ms(TimeSpan.FromHours(1)))],
            s_now,
            NoWatermark);

        Assert.Equal(["d1"], kept.Select(static e => e.MsgId));
    }

    [Fact]
    public void SelectGroup_DropsEntriesOfOtherThreads_AndDirectEntries()
    {
        long t = Ms(TimeSpan.FromHours(1));
        IReadOnlyList<ZaloHistoryMessage> kept = ZaloBackfillPolicy.SelectGroup(
            [Entry("a", t, "grp", group: true), Entry("b", t, "other", group: true), Entry("c", t, "grp", group: false)],
            "grp",
            s_now,
            NoWatermark);

        Assert.Equal(["a"], kept.Select(static e => e.MsgId));
    }

    [Fact]
    public void SelectGroup_DropsOlderThan72Hours_AndAtOrBelowWatermark()
    {
        long edge = Ms(TimeSpan.FromHours(72));
        long mark = Ms(TimeSpan.FromHours(10));
        List<ZaloHistoryMessage> history =
        [
            Entry("old", edge - 1, "grp", true),
            Entry("edge", edge, "grp", true),
            Entry("atMark", mark, "grp", true),
            Entry("after", mark + 1, "grp", true),
        ];

        Assert.Equal(["edge", "atMark", "after"], ZaloBackfillPolicy.SelectGroup(history, "grp", s_now, NoWatermark).Select(static e => e.MsgId));
        Assert.Equal(["after"], ZaloBackfillPolicy.SelectGroup(history, "grp", s_now, _ => mark).Select(static e => e.MsgId));
    }

    [Fact]
    public void SelectGroup_CapsAt50_KeepingNewest_Ascending()
    {
        long start = Ms(TimeSpan.FromHours(10));
        List<ZaloHistoryMessage> history = [];
        for (int i = 119; i >= 0; i--)
        {
            history.Add(Entry("m" + i.ToString("D3", System.Globalization.CultureInfo.InvariantCulture), start + i, "grp", true));
        }

        IReadOnlyList<ZaloHistoryMessage> kept = ZaloBackfillPolicy.SelectGroup(history, "grp", s_now, NoWatermark);

        Assert.Equal(50, kept.Count);
        Assert.Equal("m070", kept[0].MsgId);
        Assert.Equal("m119", kept[^1].MsgId);
        Assert.Equal(kept.OrderBy(static e => e.Timestamp), kept);
    }

    [Fact]
    public void SelectGroup_NullOrEmpty_ReturnsEmpty()
    {
        Assert.Empty(ZaloBackfillPolicy.SelectGroup(null, "grp", s_now, NoWatermark));
        Assert.Empty(ZaloBackfillPolicy.SelectGroup([], "grp", s_now, NoWatermark));
    }
}
