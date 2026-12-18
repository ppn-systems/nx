// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Media;

#pragma warning disable CA2000 // The downloader owns the scripted handler.
using Xunit;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloMediaDownloaderTests
{
    private static readonly string[] s_suffixes = ["zadn.vn", "zalo.me"];

    private static Task<IPAddress[]> PublicResolver(string host, CancellationToken ct) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") });

    private static ZaloMediaDownloader Create(ScriptedHandler handler, long max = 1024, Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
        => new(s_suffixes, max, TimeSpan.FromSeconds(5), handler, resolver ?? PublicResolver);

    [Fact]
    public async Task AllowedHttps_DownloadsAndSniffsPng()
    {
        ScriptedHandler handler = new ScriptedHandler().Route("https://photo.zadn.vn/a", () => MediaBytes.Ok(MediaBytes.Png));
        using ZaloMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync("https://photo.zadn.vn/a", default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(MediaBytes.Png, result.Bytes);
    }

    [Fact]
    public async Task UnknownBytes_AreOctetStream()
    {
        ScriptedHandler handler = new ScriptedHandler().Route("https://a.zalo.me/f", () => MediaBytes.Ok([1, 2, 3, 4]));
        using ZaloMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync("https://a.zalo.me/f", default).ConfigureAwait(true);

        Assert.Equal("application/octet-stream", result.ContentType);
    }

    [Theory]
    [InlineData("http://photo.zadn.vn/a", "SchemeNotAllowed")]
    [InlineData("https://evil.example/a", "HostNotAllowed")]
    [InlineData("https://zadn.vn.evil.example/a", "HostNotAllowed")]
    [InlineData("https://evilzadn.vn/a", "HostNotAllowed")]
    [InlineData("https://127.0.0.1/a", "HostNotAllowed")]
    [InlineData("https://user@photo.zadn.vn/a", "HostNotAllowed")]
    [InlineData("not a url", "InvalidUrl")]
    public async Task Refused_WithoutAnyRequest(string url, string expected)
    {
        ScriptedHandler handler = new();
        using ZaloMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(url, default).ConfigureAwait(true);

        Assert.Equal(expected, result.Failure.ToString());
        Assert.Empty(handler.Requested);
    }

    [Theory]
    [InlineData("https://127.0.0.1/a")]
    [InlineData("https://10.0.0.5/a")]
    [InlineData("http://photo.zadn.vn/a")]
    [InlineData("https://evil.example/a")]
    public async Task RedirectToForbiddenTarget_IsRefused(string target)
    {
        ScriptedHandler handler = new ScriptedHandler().Route("https://photo.zadn.vn/a", () => MediaBytes.Redirect(target));
        using ZaloMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync("https://photo.zadn.vn/a", default).ConfigureAwait(true);

        Assert.False(result.IsSuccess);
        _ = Assert.Single(handler.Requested);
    }

    [Theory]
    [InlineData("10.1.2.3")]
    [InlineData("127.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("::ffff:10.0.0.1")]
    public async Task AllowlistedHostResolvingToPrivateAddress_IsRefused(string address)
    {
        ScriptedHandler handler = new ScriptedHandler().Route("https://photo.zadn.vn/a", () => MediaBytes.Ok(MediaBytes.Png));
        using ZaloMediaDownloader downloader = Create(handler, resolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse(address) }));

        MediaDownloadResult result = await downloader.DownloadAsync("https://photo.zadn.vn/a", default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.PrivateAddress, result.Failure);
        Assert.Empty(handler.Requested);
    }

    [Fact]
    public async Task RedirectHopResolvingToPrivateAddress_IsRefused()
    {
        ScriptedHandler handler = new ScriptedHandler()
            .Route("https://photo.zadn.vn/a", () => MediaBytes.Redirect("https://internal.zalo.me/b"))
            .Route("https://internal.zalo.me/b", () => MediaBytes.Ok(MediaBytes.Png));
        using ZaloMediaDownloader downloader = Create(
            handler,
            resolver: (host, _) => Task.FromResult(new[] { IPAddress.Parse(host == "internal.zalo.me" ? "10.0.0.9" : "8.8.8.8") }));

        MediaDownloadResult result = await downloader.DownloadAsync("https://photo.zadn.vn/a", default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.PrivateAddress, result.Failure);
        _ = Assert.Single(handler.Requested);
    }

    [Fact]
    public async Task RedirectLoop_StopsAfterThreeHops()
    {
        ScriptedHandler handler = new ScriptedHandler().Route("https://photo.zadn.vn/a", () => MediaBytes.Redirect("https://photo.zadn.vn/a"));
        using ZaloMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync("https://photo.zadn.vn/a", default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TooManyRedirects, result.Failure);
    }

    [Fact]
    public async Task DeclaredOversize_IsRefusedBeforeReading()
    {
        ScriptedHandler handler = new ScriptedHandler().Route("https://photo.zadn.vn/a", () => MediaBytes.Ok(new byte[2048]));
        using ZaloMediaDownloader downloader = Create(handler, max: 1024);

        MediaDownloadResult result = await downloader.DownloadAsync("https://photo.zadn.vn/a", default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TooLarge, result.Failure);
    }

    [Fact]
    public async Task StreamedOversize_WithoutContentLength_IsRefused()
    {
        ScriptedHandler handler = new ScriptedHandler().Route("https://photo.zadn.vn/a", () =>
        {
            HttpResponseMessage response = new(HttpStatusCode.OK) { Content = new StreamContent(new UnknownLengthStream(4096)) };
            return response;
        });
        using ZaloMediaDownloader downloader = Create(handler, max: 1024);

        MediaDownloadResult result = await downloader.DownloadAsync("https://photo.zadn.vn/a", default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TooLarge, result.Failure);
    }

    [Fact]
    public async Task NonSuccessStatus_IsReportedWithoutBody()
    {
        ScriptedHandler handler = new();
        using ZaloMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync("https://photo.zadn.vn/missing", default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HttpStatus, result.Failure);
    }

    [Fact]
    public void HostSuffixMatching_RequiresLabelBoundary()
    {
        Assert.True(ZaloMediaDownloader.IsAllowedHost("zadn.vn", s_suffixes));
        Assert.True(ZaloMediaDownloader.IsAllowedHost("s120-ava-talk.ZADN.vn", s_suffixes));
        Assert.False(ZaloMediaDownloader.IsAllowedHost("xzadn.vn", s_suffixes));
        Assert.False(ZaloMediaDownloader.IsAllowedHost("zadn.vn.example", s_suffixes));
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image/jpeg")]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, "image/gif")]
    [InlineData(new byte[] { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50 }, "image/webp")]
    [InlineData(new byte[] { 1, 2, 3 }, "application/octet-stream")]
    public void Sniffer_DetectsImageKinds(byte[] bytes, string expected)
        => Assert.Equal(expected, MediaSniffer.SniffContentType(bytes));

    [Fact]
    public void Sniffer_ReadsPngDimensions()
        => Assert.Equal((3, 2), MediaSniffer.TryGetDimensions(MediaBytes.Png, "image/png"));

    private sealed class UnknownLengthStream : System.IO.Stream
    {
        private long _remaining;

        public UnknownLengthStream(long length) => this._remaining = length;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, this._remaining);
            this._remaining -= n;
            return n;
        }

        public override long Seek(long offset, System.IO.SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
