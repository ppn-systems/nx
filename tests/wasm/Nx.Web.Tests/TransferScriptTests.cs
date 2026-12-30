// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Nx.Web.Tests;

/// <summary><c>js/transfer.js</c>, run by Node against a stand-in browser. smoke.mjs proves it in a real one.</summary>
public sealed class TransferScriptTests
{
    private const string Origin = "https://store.example.com";
    private const string Link = "https://store.example.com/bucket/key?X-Amz-Signature=secret";

    [SuppressMessage("Performance", "CA1812", Justification = "Made by the JSON serializer.")]
    private sealed record Sent(string Method, string Url, Dictionary<string, string> Headers, string? Body, bool? WithCredentials, string? Redirect, string? Cache, string? Credentials, bool Aborted);

    private sealed record Run(string[] Results, Sent[] Requests, string[] Console, int Timers);

    private static object Upload(string url = Link, string origin = Origin)
        => new { type = "upload", url, origin, headers = new Dictionary<string, string> { ["If-None-Match"] = "*", ["Content-Length"] = "1024" } };

    private static object Image(string url = Link, string origin = Origin) => new { type = "image", url, origin };

    private static object Step(string type) => new { type };

    private static object Answer(int status, string? responseURL = null) => new { type = "answer", status, responseURL };

    private static object Advance(long ms) => new { type = "advance", ms };

    private static Run Node(params object[] steps) => NodeWith(1024, steps);

    private static Run NodeWith(long size, params object[] steps)
    {
        string harness = Path.GetFullPath(Path.Combine(
            PortalAssets.WwwrootPath(string.Empty), "..", "..", "..", "tests", "wasm", "Nx.Web.Tests", "Js", "transfer-harness.js"));
        ProcessStartInfo start = new("node") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(harness);
        start.ArgumentList.Add(PortalAssets.WwwrootPath("js/transfer.js"));
        start.ArgumentList.Add(JsonSerializer.Serialize(new { size, steps }));

        using Process node = Process.Start(start)!;
        string output = node.StandardOutput.ReadToEnd();
        string error = node.StandardError.ReadToEnd();
        node.WaitForExit();
        Assert.True(node.ExitCode == 0, error);
        using JsonDocument state = JsonDocument.Parse(output);
        JsonElement root = state.RootElement;
        JsonSerializerOptions options = new() { PropertyNameCaseInsensitive = true };
        Run run = new(
            [.. root.GetProperty("results").EnumerateArray().Select(static r => r.ValueKind == JsonValueKind.String ? r.GetString()! : r.GetRawText())],
            root.GetProperty("requests").Deserialize<Sent[]>(options)!,
            root.GetProperty("console").Deserialize<string[]>(options)!,
            root.GetProperty("timers").GetInt32());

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
}
