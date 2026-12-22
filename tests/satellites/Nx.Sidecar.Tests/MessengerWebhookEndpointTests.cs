// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Runtime.CompilerServices;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Infrastructure.Persistence;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Endpoints;
using Nx.Sidecar.Messenger;
using Xunit;

namespace Nx.Sidecar.Tests;

public sealed class MessengerWebhookEndpointTests
{
    private const string Json = "{\"object\":\"page\",\"entry\":[]}";

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    private static async Task<HttpStatusCode> GetStatusAsync(MessengerWebhookTestHost host, string query)
    {
        using HttpResponseMessage response = await host.Client.GetAsync("/webhooks/facebook" + query).ConfigureAwait(false);
        return response.StatusCode;
    }

    [Fact]
    public async Task Get_ValidHandshake_Returns200WithChallengeAsTextPlain()
    {
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(new RecordingProcessor()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        using HttpResponseMessage response = await host.Client
            .GetAsync("/webhooks/facebook?hub.mode=subscribe&hub.verify_token=verify-token-1&hub.challenge=1158201444").ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("1158201444", await response.Content.ReadAsStringAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task Get_WrongToken_Returns403()
    {
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(new RecordingProcessor()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(host, "?hub.mode=subscribe&hub.verify_token=nope&hub.challenge=1").ConfigureAwait(true));
    }

    [Fact]
    public async Task Get_WrongMode_Returns403()
    {
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(new RecordingProcessor()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(host, "?hub.mode=unsubscribe&hub.verify_token=verify-token-1&hub.challenge=1").ConfigureAwait(true));
    }

    [Fact]
    public async Task Get_MissingChallenge_Returns403()
    {
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(new RecordingProcessor()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(host, "?hub.mode=subscribe&hub.verify_token=verify-token-1").ConfigureAwait(true));
    }

    [Fact]
    public async Task Post_ValidSignature_Returns200AndInvokesProcessorOnce()
    {
        RecordingProcessor processor = new();
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        using HttpResponseMessage response = await host.PostSignedAsync(Utf8(Json)).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, processor.Calls);
    }

    [Fact]
    public async Task Post_InvalidSignature_Returns401AndProcessorNeverInvoked()
    {
        RecordingProcessor processor = new();
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        using HttpResponseMessage response = await host.PostSignedAsync(Utf8(Json), MessengerWebhookTestHost.Sign(Utf8(Json), "wrong")).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, processor.Calls);
    }

    [Fact]
    public async Task Post_MissingSignature_Returns401()
    {
        RecordingProcessor processor = new();
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        using StringContent content = new(Json, Encoding.UTF8, "application/json");
        using HttpResponseMessage response = await host.Client.PostAsync("/webhooks/facebook", content).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, processor.Calls);
    }

    [Fact]
    public async Task Post_BodyOverCap_Returns413()
    {
        RecordingProcessor processor = new();
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        byte[] body = new byte[MessengerWebhookEndpoints.MessengerMaxBodyBytes + 1];
        using HttpResponseMessage response = await host.PostSignedAsync(body).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, processor.Calls);
    }

    [Fact]
    public async Task Post_ChunkedBodyOverCap_Returns413()
    {
        RecordingProcessor processor = new();
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        using StreamContent content = new(new NoLengthStream(MessengerWebhookEndpoints.MessengerMaxBodyBytes + 1024));
        using HttpRequestMessage request = new(HttpMethod.Post, "/webhooks/facebook") { Content = content };
        request.Headers.TransferEncodingChunked = true;
        _ = request.Headers.TryAddWithoutValidation("X-Hub-Signature-256", "sha256=" + new string('0', 64));
        using HttpResponseMessage response = await host.Client.SendAsync(request).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal(0, processor.Calls);
    }

    [Fact]
    public async Task Post_BodyExactlyAtCap_WithValidSignature_Returns200()
    {
        RecordingProcessor processor = new();
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        byte[] body = new byte[MessengerWebhookEndpoints.MessengerMaxBodyBytes];
        Array.Fill(body, (byte)' ');
        using HttpResponseMessage response = await host.PostSignedAsync(body).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, processor.Calls);
    }

    [Fact]
    public async Task Post_SignatureComputedOverDifferentBytesThanSent_Returns401()
    {
        RecordingProcessor processor = new();
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        string signedOverCompact = MessengerWebhookTestHost.Sign(Utf8("{\"a\":1}"), MessengerWebhookTestHost.AppSecret);
        using HttpResponseMessage response = await host.PostSignedAsync(Utf8("{\n  \"a\": 1\n}"), signedOverCompact).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, processor.Calls);
    }

    [Fact]
    public async Task Post_ValidSignatureMalformedJson_Returns200AndNothingStaged()
    {
        RecordingProcessor processor = new() { Result = static () => new MessengerWebhookResult(0, 0, 0, 0, true) };
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        using HttpResponseMessage response = await host.PostSignedAsync(Utf8("{not json")).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, processor.Calls);
    }

    [Fact]
    public async Task Post_ProcessorThrowsDatabaseError_Returns503()
    {
        RecordingProcessor processor = new() { Result = static () => throw new InvalidOperationException("db down") };
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        using HttpResponseMessage response = await host.PostSignedAsync(Utf8(Json)).ConfigureAwait(true);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Logs_NeverContainBodyTextTokensOrSecrets()
    {
        RecordingProcessor processor = new();
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        byte[] body = Utf8("{\"object\":\"page\",\"entry\":[{\"id\":\"P\",\"messaging\":[{\"sender\":{\"id\":\"SENTINEL-PSID\"},\"message\":{\"mid\":\"m\",\"text\":\"SENTINEL-BODY-TEXT\"}}]}]}");

        using (await host.PostSignedAsync(body).ConfigureAwait(true))
        {
        }

        using (await host.PostSignedAsync(body, "sha256=" + new string('a', 64)).ConfigureAwait(true))
        {
        }

        _ = await GetStatusAsync(host, "?hub.mode=subscribe&hub.verify_token=SENTINEL-TOKEN&hub.challenge=1").ConfigureAwait(true);
        processor.Result = static () => throw new InvalidOperationException("boom SENTINEL-BODY-TEXT");
        using (await host.PostSignedAsync(body).ConfigureAwait(true))
        {
        }

        string[] lines = host.Logs.Lines;
        Assert.NotEmpty(lines);
        foreach (string sentinel in new[] { "SENTINEL-BODY-TEXT", "SENTINEL-PSID", "SENTINEL-TOKEN", MessengerWebhookTestHost.AppSecret, MessengerWebhookTestHost.VerifyToken })
        {
            Assert.DoesNotContain(lines, l => l.Contains(sentinel, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task WebhookNotConfigured_RoutesAreAbsent()
    {
        SidecarOptions options = new() { FacebookAppSecret = null, FacebookVerifyToken = "t", PostgresConnectionString = "Host=x" };
        ServiceCollection services = new();
        bool map = Program.ConfigureMessengerWebhook(services, options, NullLogger.Instance);
        Assert.False(map);

        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(new RecordingProcessor(), mapWebhook: map, options: options).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync(host, "?hub.mode=subscribe&hub.verify_token=t&hub.challenge=1").ConfigureAwait(true));
        using HttpResponseMessage health = await host.Client.GetAsync("/healthz").ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task ConfiguredButDatabaseUnreachable_StaysUpReturns503_ThenStagesOnceDatabaseRecovers()
    {
        RecordingProcessor processor = new();
        bool reachable = false;
        MessengerRoleGate gate = new(
            _ => reachable
                ? Task.FromResult(new PostgresRuntimeRoleGuard.RuntimeRoleStatus("nx_runtime", false, false))
                : throw new InvalidOperationException("connection refused SENTINEL-CONN"),
            isDevelopment: false,
            NullLogger.Instance);
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor, gate: gate, mapPresign: true).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);

        using (HttpResponseMessage health = await host.Client.GetAsync("/healthz").ConfigureAwait(true))
        {
            Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        }

        using (StringContent ticket = new("{\"ticket\":\"bogus\"}", Encoding.UTF8, "application/json"))
        using (HttpResponseMessage presign = await host.Client.PostAsync("/storage/presign", ticket).ConfigureAwait(true))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, presign.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(host, "?hub.mode=subscribe&hub.verify_token=verify-token-1&hub.challenge=1").ConfigureAwait(true));

        using (HttpResponseMessage down = await host.PostSignedAsync(Utf8(Json)).ConfigureAwait(true))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, down.StatusCode);
        }

        Assert.Equal(0, processor.Calls);
        Assert.DoesNotContain(host.Logs.Lines, l => l.Contains("SENTINEL-CONN", StringComparison.Ordinal));

        reachable = true;
        using (HttpResponseMessage up = await host.PostSignedAsync(Utf8(Json)).ConfigureAwait(true))
        {
            Assert.Equal(HttpStatusCode.OK, up.StatusCode);
        }

        Assert.Equal(1, processor.Calls);
    }

    [Fact]
    public async Task PrivilegedRole_Returns503Permanently_ButHandshakeAndHealthzWork()
    {
        RecordingProcessor processor = new();
        MessengerRoleGate gate = new(
            _ => Task.FromResult(new PostgresRuntimeRoleGuard.RuntimeRoleStatus("postgres", true, true)),
            isDevelopment: false,
            NullLogger.Instance);
        MessengerWebhookTestHost host = await MessengerWebhookTestHost.StartAsync(processor, gate: gate).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable disposeHost = host.ConfigureAwait(true);

        for (int i = 0; i < 2; i++)
        {
            using HttpResponseMessage response = await host.PostSignedAsync(Utf8(Json)).ConfigureAwait(true);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }

        Assert.Equal(0, processor.Calls);
        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(host, "?hub.mode=subscribe&hub.verify_token=verify-token-1&hub.challenge=1").ConfigureAwait(true));
        using HttpResponseMessage health = await host.Client.GetAsync("/healthz").ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
    }

    [Fact]
    public async Task RoleGate_ConcurrentCallersShareOneInspection_AndSuccessIsCached()
    {
        int calls = 0;
        TaskCompletionSource<PostgresRuntimeRoleGuard.RuntimeRoleStatus> release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MessengerRoleGate gate = new(
            ct =>
            {
                _ = System.Threading.Interlocked.Increment(ref calls);
                return release.Task;
            },
            isDevelopment: false,
            NullLogger.Instance);

        Task<MessengerRoleCheck> a = gate.CheckAsync(default);
        Task<MessengerRoleCheck> b = gate.CheckAsync(default);
        release.SetResult(new PostgresRuntimeRoleGuard.RuntimeRoleStatus("nx_runtime", false, false));

        Assert.Equal(MessengerRoleCheck.Allowed, await a.ConfigureAwait(true));
        Assert.Equal(MessengerRoleCheck.Allowed, await b.ConfigureAwait(true));
        Assert.Equal(MessengerRoleCheck.Allowed, await gate.CheckAsync(default).ConfigureAwait(true));
        Assert.Equal(1, calls);
    }

    private sealed class NoLengthStream(long length) : Stream
    {
        private long _remaining = length;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int n = (int)Math.Min(count, _remaining);
            Array.Fill(buffer, (byte)' ', offset, n);
            _remaining -= n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
