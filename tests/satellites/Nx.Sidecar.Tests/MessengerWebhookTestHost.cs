// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Endpoints;
using Nx.Sidecar.Messenger;

namespace Nx.Sidecar.Tests;

/// <summary>Starts a slim Kestrel host mapping the Messenger webhook; the processor is injected by the test.</summary>
internal sealed class MessengerWebhookTestHost : IAsyncDisposable
{
    public const string AppSecret = "app-secret-1";
    public const string VerifyToken = "verify-token-1";

    private readonly WebApplication _app;

    private MessengerWebhookTestHost(WebApplication app, HttpClient client, CapturingLoggerProvider logs)
    {
        _app = app;
        this.Client = client;
        this.Logs = logs;
    }

    public HttpClient Client { get; }

    public CapturingLoggerProvider Logs { get; }

    public static async Task<MessengerWebhookTestHost> StartAsync(IMessengerWebhookProcessor processor, bool mapWebhook = true, SidecarOptions? options = null, IMessengerRoleGate? gate = null, bool mapPresign = false)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        _ = builder.WebHost.UseUrls("http://127.0.0.1:0");
        CapturingLoggerProvider logs = new();
        _ = builder.Logging.ClearProviders();
        _ = builder.Logging.AddProvider(logs);
        Program.ApplyPrivacyLogFilters(builder.Logging);
        _ = builder.Services.AddSingleton(options ?? new SidecarOptions
        {
            FacebookAppSecret = AppSecret,
            FacebookAppSecretPrevious = null,
            FacebookVerifyToken = VerifyToken,
        });
        _ = builder.Services.AddSingleton(processor);
        _ = builder.Services.AddSingleton(gate ?? new AllowedGate());
        if (mapPresign)
        {
            _ = builder.Services.AddSingleton(TimeProvider.System);
            _ = builder.Services.AddSingleton<Nx.Abstractions.Storage.IStorageTicketSigner>(new Nx.Infrastructure.Storage.HmacKeccakStorageTicketSigner("t"));
        }

        WebApplication app = builder.Build();
        if (mapWebhook)
        {
            app.MapMessengerWebhookEndpoints();
        }

        if (mapPresign)
        {
            app.MapPresignEndpoints();
        }

        _ = app.MapGet("/healthz", static () => Results.Ok("ok"));
        await app.StartAsync().ConfigureAwait(false);
        return new MessengerWebhookTestHost(app, new HttpClient { BaseAddress = new Uri(app.Urls.First()) }, logs);
    }

    public static string Sign(byte[] body, string secret)
        => "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)).ToLowerInvariant();

    public async Task<HttpResponseMessage> PostSignedAsync(byte[] body, string? signature = null)
    {
        using ByteArrayContent content = new(body);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        using HttpRequestMessage request = new(HttpMethod.Post, "/webhooks/facebook") { Content = content };
        _ = request.Headers.TryAddWithoutValidation("X-Hub-Signature-256", signature ?? Sign(body, AppSecret));
        return await this.Client.SendAsync(request).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        this.Client.Dispose();
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}

internal sealed class AllowedGate : IMessengerRoleGate
{
    public Task<MessengerRoleCheck> CheckAsync(CancellationToken ct) => Task.FromResult(MessengerRoleCheck.Allowed);
}

internal sealed class RecordingProcessor : IMessengerWebhookProcessor
{
    private int _calls;

    public int Calls => Volatile.Read(ref _calls);

    public Func<MessengerWebhookResult> Result { get; set; } = static () => new MessengerWebhookResult(1, 0, 0, 0, false);

    public Task<MessengerWebhookResult> ProcessAsync(ReadOnlyMemory<byte> verifiedBody, CancellationToken ct)
    {
        _ = Interlocked.Increment(ref _calls);
        return Task.FromResult(this.Result());
    }
}

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _lines = [];

    public string[] Lines
    {
        get
        {
            lock (_lines)
            {
                return [.. _lines];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Capture(this);

    public void Dispose()
    {
    }

    private sealed class Capture(CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            string line = formatter(state, exception) + (exception is null ? string.Empty : " " + exception);
            lock (owner._lines)
            {
                owner._lines.Add(line);
            }
        }
    }
}
