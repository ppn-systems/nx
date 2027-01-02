// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Storage;
using Nx.Socket.Storage;
using Nx.Socket.Storage.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Storage;

/// <summary>An upload link writes its object once: what the client sends, and what it makes of a lost answer.</summary>
public sealed class SidecarStorageHttpClientWriteOnceTests
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Put_SendsTheHeadersOfTheSidecarsAnswer()
    {
        using Harness h = new(Answer(HttpStatusCode.OK));

        Assert.True(await h.UploadAsync().ConfigureAwait(true));

        Attempt put = Assert.Single(h.Handler.Puts);
        Assert.Equal("*", put.IfNoneMatch);
        Assert.False(put.AsksFirst);
        Assert.Equal(h.Data, put.Body);
    }

    [Theory]
    [InlineData(false, HttpStatusCode.PreconditionFailed)]
    [InlineData(false, HttpStatusCode.OK)]
    [InlineData(true, HttpStatusCode.PreconditionFailed)]
    public async Task ALostAnswer_IsAskedForAgain_AndTheUploadGoesOn(bool pulls, HttpStatusCode second)
    {
        using Harness h = new(LoseTheAnswer(), Answer(second)) { Handler = { Pulls = pulls } };

        Assert.True(await h.UploadAsync().ConfigureAwait(true));

        Assert.Equal(2, h.Handler.Puts.Count);
        Attempt again = h.Handler.Puts[1];
        Assert.Equal("*", again.IfNoneMatch);
        Assert.True(again.AsksFirst);
        Assert.Equal(h.Data, again.Body);
        Assert.True(h.IsCached);
    }

    // Not every handler wraps a broken connection.
    [Fact]
    public async Task AnAnswerLostAsAnIOException_IsAskedForAgain()
    {
        using Harness h = new(
            (_, _) => Task.FromException<HttpResponseMessage>(new IOException("The connection was reset.")),
            Answer(HttpStatusCode.PreconditionFailed));

        Assert.True(await h.UploadAsync().ConfigureAwait(true));

        Assert.Equal(2, h.Handler.Puts.Count);
    }

    // A handler may send a request again by itself, and then the first answer the client sees is already "exists".
    [Fact]
    public async Task ObjectExists_IsNeverARefusal()
    {
        using Harness h = new(Answer(HttpStatusCode.PreconditionFailed));

        Assert.True(await h.UploadAsync().ConfigureAwait(true));

        _ = Assert.Single(h.Handler.Puts);
    }

    [Fact]
    public async Task ARefusal_IsReportedAtOnce()
    {
        using Harness h = new(Answer(HttpStatusCode.Forbidden));

        Assert.False(await h.UploadAsync().ConfigureAwait(true));

        _ = Assert.Single(h.Handler.Puts);
        Assert.False(h.IsCached);
    }

    [Fact]
    public async Task ARefusalAfterALostAnswer_IsStillARefusal()
    {
        using Harness h = new(LoseTheAnswer(), Answer(HttpStatusCode.Forbidden));

        Assert.False(await h.UploadAsync().ConfigureAwait(true));

        Assert.False(h.IsCached);
    }

    [Fact]
    public async Task AnAnswerLostTwice_FailsTheUpload()
    {
        using Harness h = new(LoseTheAnswer(), LoseTheAnswer(), Answer(HttpStatusCode.OK));

        _ = await Assert.ThrowsAsync<HttpRequestException>(() => h.UploadAsync().WaitAsync(s_wait)).ConfigureAwait(true);

        Assert.Equal(2, h.Handler.Puts.Count);
    }

    [Fact]
    public async Task ABodyThatNeverLeftWhole_IsNotSentAgain()
    {
        using Harness h = new(Answer(HttpStatusCode.OK)) { Handler = { FailsBeforeTheBody = true } };

        _ = await Assert.ThrowsAsync<HttpRequestException>(() => h.UploadAsync().WaitAsync(s_wait)).ConfigureAwait(true);

        _ = Assert.Single(h.Handler.Puts);
    }

    [Fact]
    public async Task ACancelledUpload_IsNotSentAgain()
    {
        using CancellationTokenSource cancel = new();
        using Harness h = new(
            async (_, _) =>
            {
                await cancel.CancelAsync().ConfigureAwait(false);
                throw new HttpRequestException("The connection was closed.");
            },
            Answer(HttpStatusCode.OK));

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => h.UploadAsync(cancel.Token).WaitAsync(s_wait)).ConfigureAwait(true);

        _ = Assert.Single(h.Handler.Puts);
    }

    // The first attempt stopped the idle limit once its body was out; the second is under it again.
    [Fact]
    public async Task TheSecondAttempt_IsCutWhenNothingMoves()
    {
        TaskCompletionSource hanging = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using Harness h = new(LoseTheAnswer()) { Handler = { HangsFromTheSecondPut = hanging } };

        Task<bool> upload = h.UploadAsync();
        await hanging.Task.WaitAsync(s_wait).ConfigureAwait(true);
        h.Time.Advance(SidecarStorageHttpClient.StallLimit);

        TaskCanceledException cut = await Assert.ThrowsAsync<TaskCanceledException>(() => upload.WaitAsync(s_wait)).ConfigureAwait(true);
        _ = Assert.IsType<TimeoutException>(cut.InnerException);
    }

    // Through the real handler and a real connection: the server takes the whole body and hangs up.
    [Fact]
    public async Task AnUploadWhoseFirstAnswerWasLost_IsCompleted()
    {
        LosingServer server = new(secondStatus: "412 Precondition Failed");
        await using ConfiguredAsyncDisposable stop = server.ConfigureAwait(true);
        (OpStatus status, Guid objectId, IStorageSocketClient socket) = await UploadAndCommitAsync(server).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await socket.Received(1).CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(2, server.Puts);
    }

    [Fact]
    public async Task ARefusedSecondAttempt_IsNotCompleted()
    {
        LosingServer server = new(secondStatus: "403 Forbidden");
        await using ConfiguredAsyncDisposable stop = server.ConfigureAwait(true);
        (OpStatus status, _, IStorageSocketClient socket) = await UploadAndCommitAsync(server).ConfigureAwait(true);

        Assert.Equal(OpStatus.Fault, status);
        _ = await socket.DidNotReceiveWithAnyArgs().CompleteObjectUploadAsync(default, default).ConfigureAwait(true);
    }

    private static async Task<(OpStatus Status, Guid ObjectId, IStorageSocketClient Socket)> UploadAndCommitAsync(LosingServer server)
    {
        Guid objectId = Guid.CreateVersion7();
        IStorageSocketClient socket = Substitute.For<IStorageSocketClient>();
        _ = socket.RequestObjectUploadTicketAsync(default, default, default!, default!, default, default, default, default)
            .ReturnsForAnyArgs(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, server.Url, "ticket"));
        _ = socket.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        using HttpClient http = new();
        using SidecarStorageHttpClient storage = new(SessionHarness.RandomScope(), http);
        using WorkspaceObjectTransferService transfer = new(socket, storage);
        try
        {
            (OpStatus status, _) = await transfer
                .UploadAndCommitAsync(
                    StorageObjectPurpose.ChatAttachment,
                    Guid.CreateVersion7(),
                    new PickedMediaFile { FileName = "a.bin", ContentType = "application/octet-stream", Data = new byte[256 * 1024] })
                .WaitAsync(s_wait)
                .ConfigureAwait(false);
            return (status, objectId, socket);
        }
        finally
        {
            Delete(storage.Cache.GetPath(objectId));
        }
    }

    private static void Delete(string cached)
    {
        string directory = Path.GetDirectoryName(cached)!;
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Answer(HttpStatusCode status)
        => (_, _) => Task.FromResult(new HttpResponseMessage(status));

    private static Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> LoseTheAnswer()
        => (_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException("The connection was closed."));

    private sealed record Attempt(string IfNoneMatch, bool AsksFirst, byte[] Body);

    private sealed class Harness : IDisposable
    {
        private readonly HttpClient _http;
        private readonly SidecarStorageHttpClient _client;
        private readonly Guid _id = Guid.CreateVersion7();

        public Harness(params Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] answers)
        {
            this.Handler = new ScriptedHandler(answers);
            _http = new HttpClient(this.Handler);
            _client = new SidecarStorageHttpClient(SessionHarness.RandomScope(), _http, this.Time);
        }

        public FakeTimeProvider Time { get; } = new();

        public ScriptedHandler Handler { get; }

        // More than one chunk, so that "sent whole" is not the same as "sent something".
        public byte[] Data { get; } = [.. Enumerable.Range(0, (3 * ChunkedUploadContent.ChunkBytes) + 7).Select(i => (byte)(i % 251))];

        public bool IsCached => File.Exists(_client.Cache.GetPath(_id));

        public Task<bool> UploadAsync(CancellationToken ct = default)
            => _client.UploadAsync("https://sidecar.invalid", "ticket", _id, "text/plain", this.Data, ct);

        public void Dispose()
        {
            _client.Dispose();
            _http.Dispose();
            this.Handler.Dispose();
            Delete(_client.Cache.GetPath(_id));
        }
    }

    private sealed class ScriptedHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[] answers) : HttpMessageHandler
    {
        // As the mobile handlers do: take a read stream and copy it to the connection.
        public bool Pulls { get; set; }

        public bool FailsBeforeTheBody { get; set; }

        public TaskCompletionSource? HangsFromTheSecondPut { get; set; }

        public List<Attempt> Puts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Post)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"url\":\"https://files.invalid/obj\",\"method\":\"PUT\",\"expiresAtUnixMs\":1,\"headers\":{\"If-None-Match\":\"*\"}}",
                        Encoding.UTF8,
                        "application/json"),
                };
            }

            string condition = string.Join(',', request.Headers.IfNoneMatch.Select(t => t.Tag));
            bool asksFirst = request.Headers.ExpectContinue == true;
            if (this.FailsBeforeTheBody)
            {
                this.Puts.Add(new Attempt(condition, asksFirst, []));
                throw new HttpRequestException("No connection.");
            }

            if (this.Puts.Count == 1 && this.HangsFromTheSecondPut is { } hanging)
            {
                _ = hanging.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            }

            using MemoryStream body = new();
            if (this.Pulls)
            {
                Stream pulled = await request.Content!.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await pulled.CopyToAsync(body, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await request.Content!.CopyToAsync(body, cancellationToken).ConfigureAwait(false);
            }

            this.Puts.Add(new Attempt(condition, asksFirst, body.ToArray()));
            return await answers[this.Puts.Count - 1](request, cancellationToken).ConfigureAwait(false);
        }
    }

    // A sidecar and a store on one port: the first PUT is read to its end and gets no answer.
    private sealed class LosingServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly string _secondStatus;
        private readonly Task _serving;
        private int _puts;

        public LosingServer(string secondStatus)
        {
            _secondStatus = secondStatus;
            _listener.Start();
            this.Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
            _serving = this.ServeAsync();
        }

        public string Url { get; }

        public int Puts => _puts;

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            _listener.Stop();
            _listener.Dispose();
            await _serving.ConfigureAwait(false);
            _stop.Dispose();
        }

        // One request per connection.
        private async Task ServeAsync()
        {
            try
            {
                while (true)
                {
                    using TcpClient connection = await _listener.AcceptTcpClientAsync(_stop.Token).ConfigureAwait(false);
                    await this.ServeAsync(connection.GetStream()).ConfigureAwait(false);
                }
            }
            // A stop can also come between two accepts: the next one then finds the listener not listening.
            catch (Exception ex) when (_stop.IsCancellationRequested
                && (ex is OperationCanceledException or SocketException or ObjectDisposedException or InvalidOperationException))
            {
            }
        }

        private async Task ServeAsync(NetworkStream stream)
        {
            StringBuilder head = new();
            byte[] one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                await stream.ReadExactlyAsync(one, _stop.Token).ConfigureAwait(false);
                _ = head.Append((char)one[0]);
            }

            string[] lines = head.ToString().Split("\r\n");
            string? length = lines.FirstOrDefault(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            byte[] body = new byte[length is null ? 0 : int.Parse(length["Content-Length:".Length..], System.Globalization.CultureInfo.InvariantCulture)];

            if (lines[0].StartsWith("POST", StringComparison.Ordinal))
            {
                // The presign request may come chunked; its end is enough.
                if (length is null)
                {
                    StringBuilder chunks = new();
                    while (!chunks.ToString().EndsWith("\r\n0\r\n\r\n", StringComparison.Ordinal))
                    {
                        await stream.ReadExactlyAsync(one, _stop.Token).ConfigureAwait(false);
                        _ = chunks.Append((char)one[0]);
                    }
                }
                else
                {
                    await stream.ReadExactlyAsync(body, _stop.Token).ConfigureAwait(false);
                }

                string json = $"{{\"url\":\"{this.Url}/obj\",\"method\":\"PUT\",\"expiresAtUnixMs\":1,\"headers\":{{\"If-None-Match\":\"*\"}}}}";
                await this.ReplyAsync(stream, "200 OK", json).ConfigureAwait(false);
                return;
            }

            if (Interlocked.Increment(ref _puts) == 1)
            {
                await stream.ReadExactlyAsync(body, _stop.Token).ConfigureAwait(false);
                return;
            }

            // The second attempt asks first and is answered without its body.
            await this.ReplyAsync(stream, _secondStatus, string.Empty).ConfigureAwait(false);
        }

        private async Task ReplyAsync(NetworkStream stream, string status, string json)
        {
            byte[] reply = Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {json.Length}\r\nConnection: close\r\n\r\n{json}");
            await stream.WriteAsync(reply, _stop.Token).ConfigureAwait(false);
        }
    }
}
