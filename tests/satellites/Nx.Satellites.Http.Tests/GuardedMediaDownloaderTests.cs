// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Satellites.TestDoubles;
using Xunit;

#pragma warning disable CA2000 // The downloader owns the scripted handler.

namespace Nx.Satellites.Http.Tests;

public sealed class GuardedMediaDownloaderTests
{
    private const string Url = "https://scontent.xx.fbcdn.net/v/t1/a.jpg?sig=SECRET";

    private static readonly string[] s_suffixes = ["fbcdn.net", "fbsbx.com"];

    private static string Sniff(ReadOnlySpan<byte> bytes) => bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? "image/jpeg" : "application/octet-stream";

    private static Task<IPAddress[]> PublicResolver(string host, CancellationToken ct) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") });

    private static GuardedMediaDownloader Create(HttpMessageHandler handler, long max = 1024, TimeSpan? timeout = null, Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
        => new(s_suffixes, max, timeout ?? TimeSpan.FromSeconds(5), Sniff, handler, resolver ?? PublicResolver);

    [Fact]
    public async Task Download_AllowedHttps_DownloadsAndSniffsJpeg()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));
        using GuardedMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.True(result.IsSuccess);
        Assert.Equal("image/jpeg", result.ContentType);
    }

    [Fact]
    public async Task Download_RejectsHttp()
    {
        ScriptedHandler handler = new();
        using GuardedMediaDownloader downloader = Create(handler);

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
        using GuardedMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HostNotAllowed, result.Failure);
        Assert.Empty(handler.Requested);
    }

    [Fact]
    public async Task Download_RejectsUserInfoInUrl()
    {
        ScriptedHandler handler = new();
        using GuardedMediaDownloader downloader = Create(handler);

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
        using GuardedMediaDownloader downloader = Create(handler);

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
        using GuardedMediaDownloader downloader = Create(handler, resolver: (_, _) => Task.FromResult(new[] { IPAddress.Parse(address) }));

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
        using GuardedMediaDownloader downloader = Create(handler);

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
        using (GuardedMediaDownloader downloader = Create(followed))
        {
            MediaDownloadResult ok = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);
            Assert.True(ok.IsSuccess);
        }

        ScriptedHandler loop = new ScriptedHandler().Route(Url, () => MediaBytes.Redirect(Url));
        using GuardedMediaDownloader looping = Create(loop);

        MediaDownloadResult result = await looping.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TooManyRedirects, result.Failure);
        Assert.Equal(4, loop.Requested.Count);
    }

    [Fact]
    public async Task Download_RejectsHttpsToHttpRedirect()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Redirect("http://scontent.xx.fbcdn.net/b"));
        using GuardedMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.SchemeNotAllowed, result.Failure);
        _ = Assert.Single(handler.Requested);
    }

    [Fact]
    public async Task Download_FailsTooLarge_ByContentLength_AndByStreamedBody()
    {
        ScriptedHandler declared = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(new byte[2048]));
        using (GuardedMediaDownloader downloader = Create(declared, max: 1024))
        {
            Assert.Equal(MediaDownloadFailure.TooLarge, (await downloader.DownloadAsync(Url, default).ConfigureAwait(true)).Failure);
        }

        // The declared length lies (none sent); the cap is enforced while streaming.
        ScriptedHandler streamed = new ScriptedHandler().Route(Url, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new UnknownLengthStream(4096)) });
        using GuardedMediaDownloader streaming = Create(streamed, max: 1024);

        MediaDownloadResult result = await streaming.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.TooLarge, result.Failure);
    }

    // A handler that is not the real one does not hold the body to the declared length, so the reader has to.
    [Theory]
    [InlineData(100, 4096, MediaDownloadFailure.TooLarge)]
    [InlineData(100, 101, MediaDownloadFailure.TooLarge)]
    [InlineData(500, 100, MediaDownloadFailure.Transport)]
    [InlineData(100, 100, MediaDownloadFailure.None)]
    public async Task Download_RefusesABodyThatBeliesItsDeclaredLength(int declared, int sent, MediaDownloadFailure expected)
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () =>
        {
            StreamContent content = new(new UnknownLengthStream(sent));
            content.Headers.ContentLength = declared;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        });
        using GuardedMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(expected, result.Failure);
        Assert.Equal(expected == MediaDownloadFailure.None ? declared : 0, result.Bytes.Length);
    }

    [Fact]
    public async Task BoundedBody_ReadsADeclaredLengthIntoOneBufferOfThatSize()
    {
        using RecordingStream body = new(new byte[100_000]);

        byte[]? bytes = await BoundedBody.ReadAsync(body, 100_000, 200_000, default).ConfigureAwait(true);

        Assert.NotNull(bytes);
        Assert.Equal(100_000, bytes.Length);
        Assert.Equal(100_000, body.FirstReadSize);
    }

    [Fact]
    public async Task BoundedBody_RefusesADeclaredLengthOverTheCap_WithoutReading()
    {
        using RecordingStream body = new(new byte[10]);

        Assert.Null(await BoundedBody.ReadAsync(body, 11, 10, default).ConfigureAwait(true));
        Assert.Equal(0, body.FirstReadSize);
    }

    private sealed class RecordingStream(byte[] bytes) : System.IO.MemoryStream(bytes)
    {
        public int FirstReadSize { get; private set; }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (this.FirstReadSize == 0)
            {
                this.FirstReadSize = buffer.Length;
            }

            return base.ReadAsync(buffer, cancellationToken);
        }
    }

    [Fact]
    public async Task Download_TimesOut_WithTimeoutFailure()
    {
        using GuardedMediaDownloader downloader = Create(new HangingHandler(), timeout: TimeSpan.FromMilliseconds(100));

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
        using GuardedMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.HttpStatus, result.Failure);
        Assert.Equal((int)status, result.HttpStatusCode);
        Assert.Equal(transient, result.IsTransient);
    }

    [Fact]
    public async Task Download_EmptyBody_IsPermanent()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok([]));
        using GuardedMediaDownloader downloader = Create(handler);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.EmptyBody, result.Failure);
        Assert.False(result.IsTransient);
    }

    [Fact]
    public async Task Download_SendsNoAuthorizationOrCookieHeader()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));
        using GuardedMediaDownloader downloader = Create(handler);

        _ = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        HttpRequestMessage request = Assert.Single(handler.Requests);
        Assert.Null(request.Headers.Authorization);
        Assert.False(request.Headers.Contains("Cookie"));
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("0.1.2.3")]
    [InlineData("10.255.255.255")]
    [InlineData("100.64.0.1")]
    [InlineData("100.127.255.255")]
    [InlineData("127.0.0.1")]
    [InlineData("127.255.255.254")]
    [InlineData("169.254.169.254")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.0.0.1")]
    [InlineData("192.0.2.7")]
    [InlineData("192.168.0.1")]
    [InlineData("198.18.0.1")]
    [InlineData("198.19.255.255")]
    [InlineData("198.51.100.9")]
    [InlineData("203.0.113.9")]
    [InlineData("224.0.0.1")]
    [InlineData("239.255.255.255")]
    [InlineData("240.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("::")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::ffff:169.254.169.254")]
    [InlineData("::10.0.0.1")]
    [InlineData("64:ff9b::7f00:1")]
    [InlineData("fc00::1")]
    [InlineData("fdff::1")]
    [InlineData("fe80::1")]
    [InlineData("febf::1")]
    [InlineData("ff02::1")]
    [InlineData("2001:db8::1")]
    public void IsForbiddenAddress_CoversEverySpecialRange(string address)
        => Assert.True(GuardedMediaDownloader.IsForbiddenAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("100.63.255.255")]
    [InlineData("100.128.0.1")]
    [InlineData("172.15.255.255")]
    [InlineData("172.32.0.1")]
    [InlineData("192.0.1.1")]
    [InlineData("192.169.0.1")]
    [InlineData("198.17.255.255")]
    [InlineData("198.20.0.1")]
    [InlineData("203.0.114.1")]
    [InlineData("223.255.255.255")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    [InlineData("2001:db9::1")]
    public void IsForbiddenAddress_AllowsPublicAddresses(string address)
        => Assert.False(GuardedMediaDownloader.IsForbiddenAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    public async Task ConnectGuard_RejectsHostResolvingToPrivateAddress_BeforeAnySocket(string address)
    {
        _ = await Assert.ThrowsAsync<BlockedAddressException>(async () =>
            await GuardedMediaDownloader.ConnectGuardedAsync(new DnsEndPoint("scontent.xx.fbcdn.net", 443), (_, _) => Task.FromResult(new[] { IPAddress.Parse(address) }), default).ConfigureAwait(true)).ConfigureAwait(true);
    }

    [Fact]
    public async Task ConnectGuard_RejectsWhenAnyResolvedAddressIsPrivate()
    {
        _ = await Assert.ThrowsAsync<BlockedAddressException>(async () =>
            await GuardedMediaDownloader.ConnectGuardedAsync(
                new DnsEndPoint("scontent.xx.fbcdn.net", 443),
                (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8"), IPAddress.Parse("10.0.0.1") }),
                default).ConfigureAwait(true)).ConfigureAwait(true);
    }

    [Fact]
    public async Task GuardedHandler_BlocksConnectTimeRebinding_AsPermanentPrivateAddress()
    {
        // The pre-flight resolver says "public"; the connect-time resolution (the real handler's) is what the callback sees.
        using SocketsHttpHandler handler = new()
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectCallback = static async (context, ct) => await GuardedMediaDownloader.ConnectGuardedAsync(
                context.DnsEndPoint,
                (_, _) => Task.FromResult(new[] { IPAddress.Parse("169.254.169.254") }),
                ct).ConfigureAwait(false),
        };
        using GuardedMediaDownloader downloader = new(s_suffixes, 1024, TimeSpan.FromSeconds(5), Sniff, handler, PublicResolver);

        MediaDownloadResult result = await downloader.DownloadAsync(Url, default).ConfigureAwait(true);

        Assert.Equal(MediaDownloadFailure.PrivateAddress, result.Failure);
        Assert.False(result.IsTransient);
    }

    [Fact]
    public void CreateGuardedHandler_DisablesRedirectsAndProxy_AndInstallsTheConnectGuard()
    {
        using SocketsHttpHandler handler = GuardedMediaDownloader.CreateGuardedHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
        Assert.NotNull(handler.ConnectCallback);
    }

    [Fact]
    public void HostSuffixMatching_RequiresLabelBoundary()
    {
        Assert.True(GuardedMediaDownloader.IsAllowedHost("fbcdn.net", s_suffixes));
        Assert.True(GuardedMediaDownloader.IsAllowedHost("scontent.xx.FBCDN.net", s_suffixes));
        Assert.False(GuardedMediaDownloader.IsAllowedHost("xfbcdn.net", s_suffixes));
        Assert.False(GuardedMediaDownloader.IsAllowedHost("fbcdn.net.example", s_suffixes));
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
