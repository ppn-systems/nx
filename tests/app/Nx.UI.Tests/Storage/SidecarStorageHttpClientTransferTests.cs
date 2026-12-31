// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Shell.Services.Storage;
using Nx.UI.Core.Messages;
using Xunit;

namespace Nx.UI.Tests.Storage;

public sealed class SidecarStorageHttpClientTransferTests
{
    private const int Chunk = 64 * 1024;
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Upload_SlowButMoving_Succeeds()
    {
        using Harness h = new();
        h.Handler.Upload = new SlowSink(h.Time, TimeSpan.FromSeconds(40));
        byte[] data = Pattern(4 * Chunk);

        bool ok = await h.UploadAsync(data).WaitAsync(s_wait).ConfigureAwait(true);

        Assert.True(ok);
        Assert.Equal(data, h.Handler.Upload.Received.ToArray());
        Assert.Equal(data.Length, h.Handler.DeclaredUploadLength);
        Assert.Equal(TimeSpan.FromSeconds(160), h.Elapsed);
        Assert.True(h.IsCached);
    }

    [Fact]
    public async Task Upload_Stalled_EndsAfterTheStallLimit_AndCachesNothing()
    {
        using Harness h = new();
        h.Handler.Upload = new SlowSink(h.Time, TimeSpan.FromSeconds(40)) { StallAfterWrites = 2 };
        Task<bool> upload = h.UploadAsync(Pattern(4 * Chunk));
        await h.Handler.Upload.Stalled.Task.WaitAsync(s_wait).ConfigureAwait(true);

        await AssertCutAfterAsync(h, upload, h.Handler.Upload.StalledToken, TimeSpan.FromSeconds(60)).ConfigureAwait(true);

        Assert.False(h.IsCached);
    }

    [Fact]
    public async Task Upload_PulledSlowlyByTheHandler_Succeeds()
    {
        using Harness h = new();
        h.Handler.PullsUpload = true;
        h.Handler.Upload = new SlowSink(h.Time, TimeSpan.FromSeconds(40));
        byte[] data = Pattern(4 * Chunk);

        bool ok = await h.UploadAsync(data).WaitAsync(s_wait).ConfigureAwait(true);

        Assert.True(ok);
        Assert.Equal(data, h.Handler.Upload.Received.ToArray());
        Assert.Equal(TimeSpan.FromSeconds(160), h.Elapsed);
    }

    [Fact]
    public async Task Upload_HandlerStopsPulling_EndsAfterTheStallLimit()
    {
        using Harness h = new();
        h.Handler.PullsUpload = true;
        h.Handler.Upload = new SlowSink(h.Time, TimeSpan.FromSeconds(40)) { StallAfterWrites = 2 };
        Task<bool> upload = h.UploadAsync(Pattern(8 * Chunk));
        await h.Handler.Upload.Stalled.Task.WaitAsync(s_wait).ConfigureAwait(true);

        await AssertCutAfterAsync(h, upload, h.Handler.Upload.StalledToken, TimeSpan.FromSeconds(60)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Upload_PulledBody_CanBeRewoundAndReadAgain()
    {
        using Harness h = new();
        h.Handler.PullsUpload = true;
        h.Handler.PullsTwice = true;
        byte[] data = Pattern(2 * Chunk);

        bool ok = await h.UploadAsync(data).WaitAsync(s_wait).ConfigureAwait(true);

        Assert.True(ok);
        Assert.Equal([.. data, .. data], h.Handler.Upload.Received.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Upload_AnswerMinutesAfterTheBodyIsTaken_Succeeds(bool pulls)
    {
        using Harness h = new();
        h.Handler.PullsUpload = pulls;
        h.Handler.HangAfterUpload = true;
        Task<bool> upload = h.UploadAsync(Pattern(4 * Chunk));
        await h.Handler.Hanging.Task.WaitAsync(s_wait).ConfigureAwait(true);

        h.Time.Advance(TimeSpan.FromMinutes(4));
        Assert.False(h.Handler.HangingToken.IsCancellationRequested);
        h.Handler.Answer.SetResult();

        Assert.True(await upload.WaitAsync(s_wait).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Upload_NoAnswer_EndsAtTheTotalLimit_AndCachesNothing(bool pulls)
    {
        using Harness h = new();
        h.Handler.PullsUpload = pulls;
        h.Handler.HangAfterUpload = true;
        Task<bool> upload = h.UploadAsync(Pattern(4 * Chunk));
        await h.Handler.Hanging.Task.WaitAsync(s_wait).ConfigureAwait(true);

        // 5 minutes plus 256 KiB at 20 KiB/s is 312.8 s.
        await AssertCutAfterAsync(h, upload, h.Handler.HangingToken, TimeSpan.FromSeconds(312.8)).ConfigureAwait(true);

        Assert.False(h.IsCached);
    }

    [Fact]
    public async Task Upload_TricklingPastTheTotalLimit_Ends()
    {
        using Harness h = new();
        h.Handler.Upload = new SlowSink(h.Time, TimeSpan.FromSeconds(59));

        TaskCanceledException cut = await Assert.ThrowsAsync<TaskCanceledException>(
            () => h.UploadAsync(Pattern(8 * Chunk)).WaitAsync(s_wait)).ConfigureAwait(true);

        _ = Assert.IsType<TimeoutException>(cut.InnerException);

        // 5 minutes plus 512 KiB at 20 KiB/s is 325.6 s: the sixth write of 59 s passes it.
        Assert.Equal(TimeSpan.FromSeconds(354), h.Elapsed);
        Assert.False(h.IsCached);
    }

    [Fact]
    public async Task Presign_NoAnswer_EndsAfterTheFixedLimit()
    {
        using Harness h = new();
        h.Handler.HangOnPresign = true;
        Task<bool> upload = h.UploadAsync(Pattern(3));
        await h.Handler.Hanging.Task.WaitAsync(s_wait).ConfigureAwait(true);

        await AssertCutAfterAsync(h, upload, h.Handler.HangingToken, TimeSpan.FromSeconds(60)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Download_SlowButMoving_Succeeds(bool declaresLength)
    {
        using Harness h = new();
        byte[] data = Pattern(4 * Chunk);
        h.Handler.Download = new SlowSource(h.Time, TimeSpan.FromSeconds(40), data);
        h.Handler.DownloadLength = declaresLength ? data.Length : null;

        byte[]? downloaded = await h.DownloadAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Equal(data, downloaded);
        Assert.True(h.Elapsed >= TimeSpan.FromSeconds(160));
        Assert.True(h.IsCached);
    }

    [Fact]
    public async Task Download_Stalled_EndsAfterTheStallLimit_AndCachesNothing()
    {
        using Harness h = new();
        h.Handler.Download = new SlowSource(h.Time, TimeSpan.FromSeconds(40), Pattern(4 * Chunk)) { StallAfterReads = 2 };
        h.Handler.DownloadLength = 4 * Chunk;
        Task<byte[]?> download = h.DownloadAsync();
        await h.Handler.Download.Stalled.Task.WaitAsync(s_wait).ConfigureAwait(true);

        await AssertCutAfterAsync(h, download, h.Handler.Download.StalledToken, TimeSpan.FromSeconds(60)).ConfigureAwait(true);

        Assert.False(h.IsCached);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_EndsAStalledTransferAtOnce(bool upload)
    {
        using Harness h = new();
        using CancellationTokenSource cancel = new();
        h.Handler.Upload = new SlowSink(h.Time, TimeSpan.Zero) { StallAfterWrites = 1 };
        h.Handler.Download = new SlowSource(h.Time, TimeSpan.Zero, Pattern(2 * Chunk)) { StallAfterReads = 1 };
        Task transfer = upload ? h.UploadAsync(Pattern(2 * Chunk), cancel.Token) : h.DownloadAsync(cancel.Token);
        await (upload ? h.Handler.Upload.Stalled : h.Handler.Download.Stalled).Task.WaitAsync(s_wait).ConfigureAwait(true);

        await cancel.CancelAsync().ConfigureAwait(true);

        OperationCanceledException ended = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transfer.WaitAsync(s_wait)).ConfigureAwait(true);
        Assert.IsNotType<TimeoutException>(ended.InnerException);
        Assert.True(cancel.IsCancellationRequested);
        Assert.False(h.IsCached);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Download_LargerThanTheLimit_IsRefused(bool declaresLength)
    {
        using Harness h = new();
        int tooLarge = checked((int)ChatAttachmentPreview.MaxChatAttachmentBytes + 1);
        h.Handler.Download = new SlowSource(h.Time, TimeSpan.Zero, new byte[tooLarge]);
        h.Handler.DownloadLength = declaresLength ? tooLarge : null;

        byte[]? downloaded = await h.DownloadAsync().WaitAsync(s_wait).ConfigureAwait(true);

        Assert.Null(downloaded);
        Assert.False(h.IsCached);
        if (declaresLength)
        {
            Assert.Equal(0, h.Handler.Download.Position);
        }
    }

    [Fact]
    public async Task Download_ShorterThanDeclared_FailsAndCachesNothing()
    {
        using Harness h = new();
        h.Handler.Download = new SlowSource(h.Time, TimeSpan.Zero, Pattern(3));
        h.Handler.DownloadLength = 10;

        _ = await Assert.ThrowsAsync<HttpRequestException>(() => h.DownloadAsync().WaitAsync(s_wait)).ConfigureAwait(true);

        Assert.False(h.IsCached);
    }

    [Fact]
    public async Task Download_ConnectionLostInTheBody_FailsAsARequestFailure()
    {
        using Harness h = new();
        h.Handler.Download = new SlowSource(h.Time, TimeSpan.Zero, Pattern(3)) { FailsAtEnd = true };
        h.Handler.DownloadLength = 10;

        HttpRequestException failure = await Assert.ThrowsAsync<HttpRequestException>(() => h.DownloadAsync().WaitAsync(s_wait)).ConfigureAwait(true);

        _ = Assert.IsType<IOException>(failure.InnerException);
        Assert.False(h.IsCached);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_EndsARunningTransfer(bool upload)
    {
        using Harness h = new();
        h.Handler.Upload = new SlowSink(h.Time, TimeSpan.Zero) { StallAfterWrites = 1 };
        h.Handler.Download = new SlowSource(h.Time, TimeSpan.Zero, Pattern(2 * Chunk)) { StallAfterReads = 1 };
        h.Handler.DownloadLength = 2 * Chunk;
        Task transfer = upload ? h.UploadAsync(Pattern(2 * Chunk)) : h.DownloadAsync();
        await (upload ? h.Handler.Upload.Stalled : h.Handler.Download.Stalled).Task.WaitAsync(s_wait).ConfigureAwait(true);

        h.DisposeClient();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transfer.WaitAsync(s_wait)).ConfigureAwait(true);
        Assert.False(h.IsCached);
    }

    [Fact]
    public async Task Dispose_AsTheLastBytesArrive_WritesNothingToTheCache()
    {
        using Harness h = new();
        h.Handler.Download = new SlowSource(h.Time, TimeSpan.Zero, Pattern(3)) { Reading = h.DisposeClient };
        h.Handler.DownloadLength = 3;

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.DownloadAsync().WaitAsync(s_wait)).ConfigureAwait(true);

        Assert.False(h.IsCached);
    }

    // The token is read right after the clock moves: a limit cancels it inside Advance, so an early cut cannot hide.
    private static async Task AssertCutAfterAsync(Harness h, Task transfer, CancellationToken stalled, TimeSpan limit)
    {
        h.Time.Advance(limit - TimeSpan.FromSeconds(1));
        Assert.False(stalled.IsCancellationRequested);

        h.Time.Advance(TimeSpan.FromSeconds(1));

        TaskCanceledException cut = await Assert.ThrowsAsync<TaskCanceledException>(() => transfer.WaitAsync(s_wait)).ConfigureAwait(true);
        _ = Assert.IsType<TimeoutException>(cut.InnerException);
    }

    private static byte[] Pattern(int length)
    {
        byte[] data = new byte[length];
        for (int i = 0; i < length; i++)
        {
            data[i] = (byte)(i % 251);
        }

        return data;
    }

    private sealed class Harness : IDisposable
    {
        private readonly DateTimeOffset _start;
        private readonly HttpClient _http;
        private readonly SidecarStorageHttpClient _client;
        private readonly Guid _id = Guid.CreateVersion7();

        public Harness()
        {
            _start = this.Time.GetUtcNow();
            this.Handler = new TransferHandler(this.Time);
            _http = new HttpClient(this.Handler);
            _client = new SidecarStorageHttpClient(Guid.NewGuid().ToString("N")[..16], _http, this.Time);
        }

        public FakeTimeProvider Time { get; } = new();

        public TransferHandler Handler { get; }

        public TimeSpan Elapsed => this.Time.GetUtcNow() - _start;

        public bool IsCached => File.Exists(_client.Cache.GetPath(_id));

        public Task<bool> UploadAsync(byte[] data, CancellationToken ct = default)
            => _client.UploadAsync("https://sidecar.invalid", "ticket", _id, "text/plain", data, ct);

        public Task<byte[]?> DownloadAsync(CancellationToken ct = default)
            => _client.DownloadAsync(_id, _ => Task.FromResult<(string, string)?>(("https://sidecar.invalid", "ticket")), ct);

        public void DisposeClient() => _client.Dispose();

        public void Dispose()
        {
            _client.Dispose();
            _http.Dispose();
            this.Handler.Dispose();
            string directory = Path.GetDirectoryName(_client.Cache.GetPath(_id))!;
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private sealed class TransferHandler(FakeTimeProvider time) : HttpMessageHandler
    {
        public bool HangOnPresign { get; set; }

        public bool HangAfterUpload { get; set; }

        // As the mobile handlers do: take a read stream and copy it to the connection.
        public bool PullsUpload { get; set; }

        public bool PullsTwice { get; set; }

        public CancellationToken HangingToken { get; private set; }

        public TaskCompletionSource Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SlowSink Upload { get; set; } = new(time, TimeSpan.Zero);

        public SlowSource Download { get; set; } = new(time, TimeSpan.Zero, []);

        public long? DownloadLength { get; set; }

        public long? DeclaredUploadLength { get; private set; }

        public TaskCompletionSource Hanging { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                await this.HangIfAsync(this.HangOnPresign, cancellationToken).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"url\":\"https://files.invalid/obj\"}", Encoding.UTF8, "application/json"),
                };
            }

            if (request.Method == HttpMethod.Put)
            {
                this.DeclaredUploadLength = request.Content!.Headers.ContentLength;
                if (this.PullsUpload)
                {
                    Stream pulled = await request.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                    await pulled.CopyToAsync(this.Upload, Chunk, cancellationToken).ConfigureAwait(false);
                    if (this.PullsTwice)
                    {
                        _ = pulled.Seek(0, SeekOrigin.Begin);
                        await pulled.CopyToAsync(this.Upload, Chunk, cancellationToken).ConfigureAwait(false);
                    }
                }
                else
                {
                    await request.Content.CopyToAsync(this.Upload, cancellationToken).ConfigureAwait(false);
                }

                await this.HangIfAsync(this.HangAfterUpload, cancellationToken).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }

            StreamContent content = new(this.Download);
            content.Headers.ContentLength = this.DownloadLength;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }

        private async Task HangIfAsync(bool hang, CancellationToken ct)
        {
            if (hang)
            {
                this.HangingToken = ct;
                _ = this.Hanging.TrySetResult();
                await this.Answer.Task.WaitAsync(ct).ConfigureAwait(false);
            }
        }
    }

    // Each write moves the fake clock forward, as a slow line would.
    private sealed class SlowSink(FakeTimeProvider time, TimeSpan perWrite) : Stream
    {
        private int _writes;

        public int StallAfterWrites { get; init; } = int.MaxValue;

        public MemoryStream Received { get; } = new();

        public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken StalledToken { get; private set; }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_writes++ == this.StallAfterWrites)
            {
                this.StalledToken = cancellationToken;
                _ = this.Stalled.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }

            time.Advance(perWrite);
            cancellationToken.ThrowIfCancellationRequested();
            this.Received.Write(buffer.Span);
        }

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }

    // Each read moves the fake clock forward and hands out at most one chunk. Not seekable, so no length is implied.
    private sealed class SlowSource(FakeTimeProvider time, TimeSpan perRead, byte[] data) : Stream
    {
        private int _reads;
        private int _position;

        public int StallAfterReads { get; init; } = int.MaxValue;

        public bool FailsAtEnd { get; init; }

        public Action? Reading { get; init; }

        public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public CancellationToken StalledToken { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_reads++ == this.StallAfterReads)
            {
                this.StalledToken = cancellationToken;
                _ = this.Stalled.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }

            time.Advance(perRead);
            cancellationToken.ThrowIfCancellationRequested();
            this.Reading?.Invoke();
            int count = Math.Min(Math.Min(buffer.Length, Chunk), data.Length - _position);
            if (count == 0 && this.FailsAtEnd)
            {
                throw new IOException("connection lost");
            }
            data.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
