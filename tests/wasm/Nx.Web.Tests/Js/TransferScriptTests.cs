// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Nx.Web.Tests.Js;

/// <summary><c>js/transfer.js</c>, run by Node against a stand-in browser. smoke.mjs proves it in a real one.</summary>
public sealed class TransferScriptTests
{
    private const string Origin = "https://store.example.com";
    private const string Link = "https://store.example.com/bucket/key?X-Amz-Signature=secret";

    private readonly record struct Sent(string Method, string Url, Dictionary<string, string> Headers, string? Body, bool? WithCredentials, string? Redirect, string? Cache, string? Credentials, bool Aborted);

    private readonly record struct Saved(string Href, string Download, long Size, string Type);

    private sealed record Run(string[] Results, Sent[] Requests, string[] Console, int Timers, Saved[] Downloads, string[] Revoked, int[] Percents);

    private static object Upload(string url = Link, string origin = Origin)
        => new { type = "upload", url, origin, headers = new Dictionary<string, string> { ["If-None-Match"] = "*", ["Content-Length"] = "1024" } };

    private static object Image(string url = Link, string origin = Origin) => new { type = "image", url, origin };

    private static object Step(string type) => new { type };

    private static object Picture(string url = Link, string origin = Origin) => new { type = "fetchPicture", url, origin };

    private static object Respond(string contentType) => new { type = "respond", status = 200, contentType };

    private static object Chunk(int bytes) => new { type = "chunk", bytes };

    private static object Answer(int status, string? responseURL = null) => new { type = "answer", status, responseURL };

    private static object Advance(long ms) => new { type = "advance", ms };

    private static Run Node(params object[] steps) => NodeWith(1024, steps);

    private static Run NodeWith(long size, params object[] steps) => Start(new { size, steps });

    private static Run Start(object scenario)
    {
        string output = NodeScript.Run("transfer-harness.js", "js/transfer.js", JsonSerializer.Serialize(scenario));
        using JsonDocument state = JsonDocument.Parse(output);
        JsonElement root = state.RootElement;
        JsonSerializerOptions options = new() { PropertyNameCaseInsensitive = true };
        Run run = new(
            [.. root.GetProperty("results").EnumerateArray().Select(static r => r.ValueKind == JsonValueKind.String ? r.GetString()! : r.GetRawText())],
            root.GetProperty("requests").Deserialize<Sent[]>(options)!,
            root.GetProperty("console").Deserialize<string[]>(options)!,
            root.GetProperty("timers").GetInt32(),
            root.GetProperty("downloads").Deserialize<Saved[]>(options)!,
            root.GetProperty("revoked").Deserialize<string[]>(options)!,
            root.GetProperty("percents").Deserialize<int[]>(options)!);

        // A link is a credential: whatever happened, nothing of it was written out.
        Assert.Empty(run.Console);
        return run;
    }

    [Fact]
    public void Upload_SendsTheFileWithTheTypeAndHeadersOfTheReply_AndNoCookies()
    {
        Run run = Node(Upload(), Step("progress"), Step("sent"), Answer(200));

        Assert.Equal(["ok"], run.Results);
        Sent sent = Assert.Single(run.Requests);
        Assert.Equal(("PUT", Link, "logo.png", false), (sent.Method, sent.Url, sent.Body, sent.WithCredentials));
        Assert.Equal(new Dictionary<string, string> { ["Content-Type"] = "image/png", ["If-None-Match"] = "*" }, sent.Headers);
        Assert.Equal(0, run.Timers);
    }

    [Theory]
    [InlineData("https://other.example.com/key", Origin)]
    [InlineData("https://store.example.com:8443/key", Origin)]
    [InlineData("http://store.example.com/key", "http://store.example.com")]
    [InlineData(Link, "")]
    [InlineData("not a link", Origin)]
    public void AnotherOriginOrNone_SendsNothing(string url, string origin)
    {
        Run run = Node(Upload(url, origin), Image(url, origin));

        Assert.Equal(["foreign", "foreign"], run.Results);
        Assert.Empty(run.Requests);
    }

    [Fact]
    public void PlainHttp_IsAcceptedForLocalhost()
        => Assert.Single(Node(Upload("http://localhost:9000/key", "http://localhost:9000")).Requests);

    [Theory]
    [InlineData(412, "ok")]
    [InlineData(403, "failed")]
    [InlineData(500, "failed")]
    public void Upload_Status(int status, string expected)
        => Assert.Equal([expected], Node(Upload(), Step("sent"), Answer(status)).Results);

    [Fact]
    public void Upload_AnswerOfAnotherOrigin_IsAFailure()
        => Assert.Equal(["failed"], Node(Upload(), Step("sent"), Answer(200, "https://third.example.com/key")).Results);

    [Fact]
    public void Upload_NoAnswerAfterTheWholeBody_IsSentOnceMore()
    {
        Run landed = Node(Upload(), Step("sent"), Step("error"), Step("sent"), Answer(412));
        Run lost = Node(Upload(), Step("sent"), Step("error"), Step("sent"), Step("error"));

        Assert.Equal(["ok"], landed.Results);
        Assert.Equal(2, landed.Requests.Length);
        Assert.Equal(["failed"], lost.Results);
        Assert.Equal(2, lost.Requests.Length);
    }

    [Fact]
    public void Upload_HalfSentBody_IsNotSentAgain()
    {
        Run run = Node(Upload(), Step("progress"), Step("error"));

        Assert.Equal(["failed"], run.Results);
        _ = Assert.Single(run.Requests);
    }

    [Fact]
    public void Upload_NoBytesForAMinute_Fails()
    {
        Run moving = Node(Upload(), Advance(59_000), Step("progress"), Advance(59_000));
        Run stalled = Node(Upload(), Advance(59_000), Step("progress"), Advance(60_000));

        Assert.Empty(moving.Results);
        Assert.Equal(["failed"], stalled.Results);
        Assert.True(Assert.Single(stalled.Requests).Aborted);
    }

    [Fact]
    public void Upload_AfterTheLastByte_OnlyTheLimitOfTheWholeIsLeft()
    {
        // 5 minutes and, for 2 MiB at 20 KB/s, 103 seconds.
        const long Size = 2 * 1024 * 1024;
        Run waiting = NodeWith(Size, Upload(), Step("sent"), Advance(402_000));
        Run ended = NodeWith(Size, Upload(), Step("sent"), Advance(403_000));

        Assert.Empty(waiting.Results);
        Assert.Equal(["failed"], ended.Results);
    }

    [Fact]
    public void Stop_AbortsWhatRuns()
    {
        Run run = Node(Upload(), Image(), Step("stop"));

        Assert.Equal(["stopped", "stopped"], run.Results);
        Assert.All(run.Requests, static r => Assert.True(r.Aborted));
        Assert.Equal(0, run.Timers);
    }

    private const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private static object[] Save(string name, string contentType, string fallback = "x", long maxBytes = 1024) =>
    [
        new { type = "save", url = Link, origin = Origin, name, contentType, fallback, maxBytes },
        new { type = "respond", status = 200, contentType },
        new { type = "chunk", bytes = 3 },
        Step("end"),
    ];

    [Fact]
    public void Upload_TellsWholePercents_OnceEach()
    {
        Run run = Node(
            new { type = "upload", url = Link, origin = Origin, watch = true },
            new { type = "progress", loaded = 100, total = 400 },
            new { type = "progress", loaded = 101, total = 400 },
            new { type = "progress", loaded = 400, total = 400 });

        Assert.Equal([25, 100], run.Percents);
    }

    [Fact]
    public void TakenFiles_OutliveTheInput_AndTheSecondIsSentByItsKey()
    {
        object scenario = new
        {
            files = new[] { new { name = "mot.pdf" }, new { name = "hai.pdf" } },
            steps = new object[]
            {
                Step("take"), Step("input"), new { type = "upload", url = Link, origin = Origin, source = "picked-2" }, Step("sent"), Answer(200),
                new { type = "drop", keys = new[] { "picked-2" } }, new { type = "upload", url = Link, origin = Origin, source = "picked-2" },
            },
        };

        Run run = Start(scenario);

        Assert.Equal(["[[\"picked-1\",\"mot.pdf\",\"\",\"1024\"],[\"picked-2\",\"hai.pdf\",\"\",\"1024\"]]", "", "ok", "failed"], run.Results);
        Assert.Equal("hai.pdf", Assert.Single(run.Requests).Body);
    }

    [Theory]
    [InlineData("Hợp đồng thử việc.pdf", "application/pdf", "x", "Hợp đồng thử việc.pdf")]
    [InlineData("hop-dong.exe", "application/pdf", "x", "hop-dong.exe.pdf")]
    [InlineData("anh\u202Egpj.exe", "image/jpeg", "x", "anhgpj.exe.jpg")]
    [InlineData("../a\u0007/b?.docx", Docx, "x", "-a-b-.docx")]
    [InlineData("", "image/png", "CCCD mặt trước", "CCCD mặt trước.png")]
    [InlineData("anh.JPEG", "image/jpeg", "x", "anh.JPEG")]
    public void Save_GivesASafeName_ThatEndsInTheExtensionOfTheStoredType(string name, string type, string fallback, string expected)
    {
        Run run = Node(Save(name, type, fallback));

        Assert.Equal(["ok"], run.Results);
        Saved saved = Assert.Single(run.Downloads);
        Assert.Equal((expected, 3L, type), (saved.Download, saved.Size, saved.Type));
        Assert.StartsWith("blob:", saved.Href, StringComparison.Ordinal);
    }

    [Fact]
    public void Save_KeepsTheBytesLongEnoughForAPhoneToAsk_OrUntilThePageIsLeft()
    {
        Run waiting = Node([.. Save("a.pdf", "application/pdf"), Advance(59_000)]);
        Run ended = Node([.. Save("a.pdf", "application/pdf"), Advance(60_000)]);
        Run left = Node([.. Save("a.pdf", "application/pdf"), Step("release")]);

        Assert.Empty(waiting.Revoked);
        Assert.Equal(["blob:1"], ended.Revoked);
        Assert.Equal(["blob:1"], left.Revoked);
        Assert.Equal(0, left.Timers);
    }

    [Fact]
    public void Save_TakesAFileOverTheLogosLimit_WithinTheCallers()
    {
        const int Size = (10 * 1024 * 1024) + 1;
        object[] steps =
        [
            new { type = "save", url = Link, origin = Origin, name = "a.pdf", contentType = "application/pdf", fallback = "x", maxBytes = 20 * 1024 * 1024 },
            new { type = "respond", status = 200, contentType = "application/pdf" }, new { type = "chunk", bytes = Size }, Step("end"),
        ];

        Assert.Equal(Size, Assert.Single(Node(steps).Downloads).Size);
    }

    [Fact]
    public void Stop_OfOneGroup_LeavesTheOthers_AndAStoppedDownloadSavesNothing()
    {
        Run run = Node(
            new { type = "save", url = Link, origin = Origin, name = "a.pdf", contentType = "application/pdf", fallback = "x", maxBytes = 1024 },
            Upload(),
            new { type = "stop", group = "save" });

        Assert.Equal(["stopped"], run.Results);
        Assert.Empty(run.Downloads);
        Assert.False(run.Requests.Single(static r => r.Method == "PUT").Aborted);
        Assert.True(run.Requests.Single(static r => r.Method == "GET").Aborted);
    }

    [Fact]
    public void Show_PutsThePictureIntoTheElement_AndClearEmptiesIt()
    {
        Run run = Node(
            new { type = "show", url = Link, origin = Origin, maxBytes = 1024 },
            new { type = "respond", status = 200, contentType = "image/png" },
            new { type = "chunk", bytes = 3 },
            Step("end"),
            Step("picture"),
            Step("clear"),
            Step("picture"));

        Assert.Equal(["ok", "data:image/png;base64,", "empty"], run.Results);
    }

    [Fact]
    public void Image_IsReadWithoutCookiesCacheOrRedirect()
    {
        Run run = Node(Image(), new { type = "respond", status = 200, contentType = "image/png" }, new { type = "chunk", bytes = 3 }, Step("end"));

        Assert.Equal(["data:image/png;base64,QUFB"], run.Results);
        Sent sent = Assert.Single(run.Requests);
        Assert.Equal(("GET", "error", "no-store", "omit"), (sent.Method, sent.Redirect, sent.Cache, sent.Credentials));
        Assert.Equal(0, run.Timers);
    }

    [Theory]
    [InlineData(200, "image/svg+xml", "wrong-type")]
    [InlineData(200, "text/html", "wrong-type")]
    [InlineData(403, "image/png", "failed")]
    public void Image_OfAnotherTypeOrRefused_GivesNoPicture(int status, string contentType, string expected)
        => Assert.Equal([expected], Node(Image(), new { type = "respond", status, contentType }).Results);

    [Fact]
    public void Image_StopsReadingAboveTenMegabytes()
    {
        Run run = Node(Image(), new { type = "respond", status = 200, contentType = "image/png" }, new { type = "chunk", bytes = (10 * 1024 * 1024) + 1 });

        Assert.Equal(["too-large"], run.Results);
        Assert.True(Assert.Single(run.Requests).Aborted);
    }

    [Fact]
    public void Image_RefusedOrStalled_Fails()
    {
        Assert.Equal(["failed"], Node(Image(), Step("refuse")).Results);
        Assert.Equal(["failed"], Node(Image(), new { type = "respond", status = 200, contentType = "image/png" }, Advance(60_000)).Results);
    }

    [Fact]
    public void Picture_GivesTheBytes_WhateverTypeTheStoreSays_AndReadsNoCache()
    {
        Run run = Node(Picture(), Respond("text/html"), Chunk(10), Chunk(5), Step("end"));

        Assert.Equal(["15"], run.Results);
        Sent sent = Assert.Single(run.Requests);
        Assert.Equal(("no-store", "omit", "error"), (sent.Cache, sent.Credentials, sent.Redirect));
    }

    [Fact]
    public void Picture_AboveTenMegabytes_IsStopped()
    {
        Run run = Node(Picture(), Respond("image/png"), Chunk(10 * 1024 * 1024), Chunk(1));

        Assert.Equal(["too-large"], run.Results);
        Assert.True(Assert.Single(run.Requests).Aborted);
    }

    [Fact]
    public void Picture_ThatOnlyTrickles_IsGivenUpAfterTwoMinutes()
    {
        Run run = Node(Picture(), Respond("image/png"), Advance(50_000), Chunk(1), Advance(50_000), Chunk(1), Advance(20_000));

        Assert.Equal(["failed"], run.Results);
        Assert.True(Assert.Single(run.Requests).Aborted);
        Assert.Equal(0, run.Timers);
    }

    [Fact]
    public void Picture_FromAnotherOrigin_SendsNothing()
    {
        Run run = Node(Picture("https://elsewhere.example.com/key"), Picture(origin: string.Empty));

        Assert.Equal(["foreign", "foreign"], run.Results);
        Assert.Empty(run.Requests);
    }

    private static object LibraryPicture(long maxBytes = 1024) => new { type = "fetchPicture", url = Link, origin = Origin, maxBytes, group = "library" };

    [Fact]
    public void StoppingTheLibrary_LeavesThePortraitsRunning_AndTheOtherWayRound()
    {
        Run library = Node(Picture(), LibraryPicture(), new { type = "stop", group = "library" });
        Run portraits = Node(Picture(), LibraryPicture(), new { type = "stop", group = "picture" });

        Assert.Equal([false, true], library.Requests.Select(static r => r.Aborted));
        Assert.Equal([true, false], portraits.Requests.Select(static r => r.Aborted));
    }

    [Fact]
    public void APictureOfTheLibrary_StopsAtTheCallersLimit()
    {
        Run run = Node(LibraryPicture(maxBytes: 20), Respond("image/png"), Chunk(20), Chunk(1));

        Assert.Equal(["too-large"], run.Results);
        Assert.True(Assert.Single(run.Requests).Aborted);
    }

    [Fact]
    public void APictureOverTheUsualLimit_HasLongerToArrive()
    {
        object[] slow = [LibraryPicture(maxBytes: 50 * 1024 * 1024), Respond("image/png"), Advance(50_000), Chunk(1), Advance(50_000), Chunk(1), Advance(50_000), Chunk(1), Step("end")];

        Assert.Equal(["3"], Node(slow).Results);
    }

    [Fact]
    public void StoppingThePictures_LeavesAnotherTransferRunning()
    {
        Run run = Node(Picture(), Upload(), new { type = "stop", group = "picture" }, Step("sent"), Answer(200));

        Assert.Equal(["stopped", "ok"], run.Results);
        Assert.True(run.Requests[0].Aborted);
    }
}
