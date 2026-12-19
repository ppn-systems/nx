// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Messenger.Media;
using Xunit;

#pragma warning disable CA2000 // The downloader owns the scripted handler.

namespace Nx.Connector.Messenger.Tests;

public sealed class MessengerMediaDownloaderTests
{
    private const string Url = "https://scontent.xx.fbcdn.net/v/t1/a.jpg?sig=SECRET";

    private static readonly string[] s_suffixes = ["fbcdn.net", "fbsbx.com"];

    private static Task<IPAddress[]> PublicResolver(string host, CancellationToken ct) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") });

    private static MessengerMediaDownloader Create(HttpMessageHandler handler, long max = 1024, TimeSpan? timeout = null, Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
        => new(s_suffixes, max, timeout ?? TimeSpan.FromSeconds(5), handler, resolver ?? PublicResolver);

    [Fact]
    public async Task Download_AllowedHttps_DownloadsAndSniffsJpeg()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Equal("image/jpeg", result.ContentType);
    }

    [Fact]
    public async Task Download_RejectsHttp()
    {
        ScriptedHandler handler = new();
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync("http://scontent.xx.fbcdn.net/a.jpg", default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.SchemeNotAllowed, result.Failure);
        Assert.Empty(handler.Requested);
    }

    [Theory]
    [InlineData("https://evil.example/a.jpg")]
    [InlineData("https://127.0.0.1/a.jpg")]
    public async Task Download_RejectsHostOutsideAllowlist(string url)
    {
        ScriptedHandler handler = new();
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HostNotAllowed, result.Failure);
        Assert.Empty(handler.Requested);
    }

    [Fact]
    public async Task Download_RejectsUserInfoInUrl()
    {
        ScriptedHandler handler = new();
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync("https://user:pw@scontent.xx.fbcdn.net/a.jpg", default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HostNotAllowed, result.Failure);
        Assert.Empty(handler.Requested);
    }

    [Theory]
    [InlineData("https://fbcdn.net.evil.example.com/a.jpg")]
    [InlineData("https://evilfbcdn.net/a.jpg")]
    [InlineData("https://fbsbx.com.evil.example/a.jpg")]
    public async Task Download_RejectsLookalikeHost_EvilFbcdnNetDotExampleCom(string url)
    {
        ScriptedHandler handler = new();
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HostNotAllowed, result.Failure);
        Assert.Empty(handler.Requested);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    [InlineData("192.168.1.1")]
    public async Task Download_RejectsPrivateAndLoopbackAndLinkLocalAddresses(string address)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));
        using MessengerMediaDownloader downloader = Create(handler, resolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse(address) }));

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.PrivateAddress, result.Failure);
        Assert.False(result.IsTransient);
        Assert.Empty(handler.Requested);
    }

    [Theory]
    [InlineData("https://evil.example/b")]
    [InlineData("https://fbcdn.net.evil.example/b")]
    public async Task Download_RejectsRedirectOffTheAllowlist(string target)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Redirect(target));
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HostNotAllowed, result.Failure);
        _ = Assert.Single(handler.Requested);
    }

    [Fact]
    public async Task Download_FollowsAllowlistedRedirect_ThenFailsAfterThreeHops()
    {
        ScriptedHandler followed = new ScriptedHandler()
            .Route(Url, () => MediaBytes.Redirect("https://cdn.fbsbx.com/b"))
            .Route("https://cdn.fbsbx.com/b", () => MediaBytes.Ok(MediaBytes.Jpeg));
        using (MessengerMediaDownloader downloader = Create(followed))
        {
            MediaDownloadResult ok = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);
            Assert.True(ok.IsSuccess);
        }

        ScriptedHandler loop = new ScriptedHandler().Route(Url, () => MediaBytes.Redirect(Url));
        using MessengerMediaDownloader looping = Create(loop);

        MediaDownloadResult result = await looping.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TooManyRedirects, result.Failure);
        Assert.Equal(4, loop.Requested.Count);
    }

    [Fact]
    public async Task Download_RejectsHttpsToHttpRedirect()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Redirect("http://scontent.xx.fbcdn.net/b"));
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.SchemeNotAllowed, result.Failure);
        _ = Assert.Single(handler.Requested);
    }

    [Fact]
    public async Task Download_FailsTooLarge_ByContentLength_AndByStreamedBody()
    {
        ScriptedHandler declared = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(new byte[2048]));
        using (MessengerMediaDownloader downloader = Create(declared, max: 1024))
        {
            Assert.Equal(MediaDownloadFailure.TooLarge, (await downloader.DownloadAsync(Url, default).ConfigureAwait(true)).Failure);
        }

        // The declared length lies (none sent); the cap is enforced while streaming.
        ScriptedHandler streamed = new ScriptedHandler().Route(Url, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new UnknownLengthStream(4096)) });
        using MessengerMediaDownloader streaming = Create(streamed, max: 1024);

        MediaDownloadResult result = await streaming.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TooLarge, result.Failure);
    }

    [Fact]
    public async Task Download_TimesOut_WithTimeoutFailure()
    {
        using MessengerMediaDownloader downloader = Create(new HangingHandler(), timeout: TimeSpan.FromMilliseconds(100));

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.Timeout, result.Failure);
        Assert.True(result.IsTransient);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, true)]
    [InlineData(HttpStatusCode.BadGateway, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.RequestTimeout, true)]
    [InlineData(HttpStatusCode.Forbidden, false)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task Download_MapsStatusCodes_To_TransientAndPermanent(HttpStatusCode status, bool transient)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Status(status));
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HttpStatus, result.Failure);
        Assert.Equal((int)status, result.HttpStatusCode);
        Assert.Equal(transient, result.IsTransient);
    }

    [Fact]
    public async Task Download_EmptyBody_IsPermanent()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok([]));
        using MessengerMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.EmptyBody, result.Failure);
        Assert.False(result.IsTransient);
    }

    [Fact]
    public async Task Download_SendsNoAuthorizationOrCookieHeader()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));
        using MessengerMediaDownloader downloader = Create(handler);

        _ = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Null(request.Headers.Authorization);
        Assert.False(request.Headers.Contains("Cookie"));
    }

    [Fact]
    public void HostSuffixMatching_RequiresLabelBoundary()
    {
        Assert.True(MessengerMediaDownloader.IsAllowedHost("fbcdn.net", s_suffixes));
        Assert.True(MessengerMediaDownloader.IsAllowedHost("scontent.xx.FBCDN.net", s_suffixes));
        Assert.False(MessengerMediaDownloader.IsAllowedHost("xfbcdn.net", s_suffixes));
        Assert.False(MessengerMediaDownloader.IsAllowedHost("fbcdn.net.example", s_suffixes));
    }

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
