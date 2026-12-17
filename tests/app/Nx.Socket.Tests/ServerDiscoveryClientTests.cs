// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Activation;
using Nx.Contracts.Common.Discovery;
using Nx.Socket.Discovery;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class ServerDiscoveryClientTests
{
    private static readonly string s_validKeyHex = new('b', 64);

    [Fact]
    public async Task FetchAsync_ValidHttpsAndWssDocument_ReturnsSuccess()
    {
        ServerDiscoveryDocument doc = CreateValidDocument();
        using HttpClient httpClient = CreateStubClient(HttpStatusCode.OK, Serialize(doc));
        ServerDiscoveryClient client = new(httpClient);

        ServerDiscoveryResult result = await client.FetchAsync("https://chat.example.com");

        Assert.True(result.IsSuccess);
        Assert.Equal(DiscoveryError.None, result.Error);
        Assert.NotNull(result.Document);
        Assert.Equal(doc.ServerId, result.Document.ServerId);
        Assert.Equal(s_validKeyHex, result.Document.ServerPublicKeyHex);
    }

    [Fact]
    public async Task FetchAsync_InsecureHttpWithoutDevFlag_RejectsInsecureScheme()
    {
        ServerDiscoveryDocument doc = CreateValidDocument("ws://localhost:57300/ws/");
        using HttpClient httpClient = CreateStubClient(HttpStatusCode.OK, Serialize(doc));
        ServerDiscoveryClient client = new(httpClient);

        ServerDiscoveryResult result = await client.FetchAsync("http://localhost:5000");

        Assert.False(result.IsSuccess);
        Assert.Equal(DiscoveryError.InsecureSchemeRejected, result.Error);
    }

    [Fact]
    public async Task FetchAsync_InsecureHttpWithDevFlag_ReturnsSuccess()
    {
        ServerDiscoveryDocument doc = CreateValidDocument("ws://127.0.0.1:57300/ws/");
        using HttpClient httpClient = CreateStubClient(HttpStatusCode.OK, Serialize(doc));
        ServerDiscoveryClient client = new(httpClient);

        ServerDiscoveryResult result = await client.FetchAsync("http://127.0.0.1:5000", allowInsecureForDevelopment: true);

        Assert.True(result.IsSuccess);
        Assert.Equal(DiscoveryError.None, result.Error);
    }

    [Fact]
    public async Task FetchAsync_WireProtocolVersionMismatch_ReturnsProtocolVersionMismatch()
    {
        ServerDiscoveryDocument doc = CreateValidDocument();
        doc.WireProtocolVersion = WireProtocol.Version + 1;
        using HttpClient httpClient = CreateStubClient(HttpStatusCode.OK, Serialize(doc));
        ServerDiscoveryClient client = new(httpClient);

        ServerDiscoveryResult result = await client.FetchAsync("https://chat.example.com");

        Assert.False(result.IsSuccess);
        Assert.Equal(DiscoveryError.ProtocolVersionMismatch, result.Error);
        Assert.Equal((ushort)(WireProtocol.Version + 1), result.RequiredWireVersion);
    }

    [Fact]
    public async Task FetchAsync_InvalidPublicKey_ReturnsInvalidPublicKey()
    {
        ServerDiscoveryDocument doc = CreateValidDocument();
        doc.ServerPublicKeyHex = "not-a-64-char-hex-key";
        using HttpClient httpClient = CreateStubClient(HttpStatusCode.OK, Serialize(doc));
        ServerDiscoveryClient client = new(httpClient);

        ServerDiscoveryResult result = await client.FetchAsync("https://chat.example.com");

        Assert.False(result.IsSuccess);
        Assert.Equal(DiscoveryError.InvalidPublicKey, result.Error);
    }

    [Fact]
    public async Task FetchAsync_MissingEycActivationToken_ReturnsMissingActivationProof()
    {
        ServerDiscoveryDocument doc = CreateValidDocument();
        doc.EycActivationToken = string.Empty;
        using HttpClient httpClient = CreateStubClient(HttpStatusCode.OK, Serialize(doc));
        ServerDiscoveryClient client = new(httpClient);

        ServerDiscoveryResult result = await client.FetchAsync("https://chat.example.com");

        Assert.False(result.IsSuccess);
        Assert.Equal(DiscoveryError.MissingActivationProof, result.Error);
    }

    [Fact]
    public async Task FetchAsync_Http503_ReturnsHttpFailure()
    {
        using HttpClient httpClient = CreateStubClient(HttpStatusCode.ServiceUnavailable, string.Empty);
        ServerDiscoveryClient client = new(httpClient);

        ServerDiscoveryResult result = await client.FetchAsync("https://chat.example.com");

        Assert.False(result.IsSuccess);
        Assert.Equal(DiscoveryError.HttpFailure, result.Error);
    }

    [Fact]
    public async Task FetchAsync_ValidSignedActivationProof_ReturnsDocument()
    {
        using ECDsa signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateValidDocument();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        doc.EycActivationToken = EycActivationProofVerifier.CreateSignedProofBase64(
            new EycActivationProofPayload
            {
                Version = 1,
                ServerId = doc.ServerId,
                PublicHostname = "chat.example.com",
                ServerPublicKeyHex = doc.ServerPublicKeyHex,
                WebSocketUrl = doc.WebSocketUrl,
                WireProtocolVersion = doc.WireProtocolVersion,
                NotBeforeUnixSeconds = now.AddMinutes(-5).ToUnixTimeSeconds(),
                NotAfterUnixSeconds = now.AddDays(30).ToUnixTimeSeconds(),
                KeyId = "eyc-root-1",
            },
            signingKey);

        Dictionary<string, byte[]> trustedKeys = new(StringComparer.Ordinal)
        {
            ["eyc-root-1"] = signingKey.ExportSubjectPublicKeyInfo(),
        };

        using HttpClient httpClient = CreateStubClient(HttpStatusCode.OK, Serialize(doc));
        ServerDiscoveryClient client = new(httpClient, trustedKeys);

        ServerDiscoveryResult result = await client.FetchAsync("https://chat.example.com");

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Document);
    }

    [Fact]
    public async Task FetchAsync_TamperedOrUnknownKeyActivationProof_ReturnsUntrustedActivationProof()
    {
        using ECDsa signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using ECDsa wrongKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        ServerDiscoveryDocument doc = CreateValidDocument();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        doc.EycActivationToken = EycActivationProofVerifier.CreateSignedProofBase64(
            new EycActivationProofPayload
            {
                Version = 1,
                ServerId = doc.ServerId,
                PublicHostname = "chat.example.com",
                ServerPublicKeyHex = doc.ServerPublicKeyHex,
                WebSocketUrl = doc.WebSocketUrl,
                WireProtocolVersion = doc.WireProtocolVersion,
                NotBeforeUnixSeconds = now.AddMinutes(-5).ToUnixTimeSeconds(),
                NotAfterUnixSeconds = now.AddDays(30).ToUnixTimeSeconds(),
                KeyId = "eyc-root-1",
            },
            signingKey);

        Dictionary<string, byte[]> wrongTrustedKeys = new(StringComparer.Ordinal)
        {
            ["eyc-root-1"] = wrongKey.ExportSubjectPublicKeyInfo(),
        };

        using HttpClient httpClient = CreateStubClient(HttpStatusCode.OK, Serialize(doc));
        ServerDiscoveryClient client = new(httpClient, wrongTrustedKeys);

        ServerDiscoveryResult result = await client.FetchAsync("https://chat.example.com");

        Assert.False(result.IsSuccess);
        Assert.Equal(DiscoveryError.UntrustedActivationProof, result.Error);
    }

    private static ServerDiscoveryDocument CreateValidDocument(string wsUrl = "wss://chat.example.com/ws/")
        => new()
        {
            ServerId = Guid.NewGuid(),
            ServerName = "Nx School",
            WireProtocolVersion = WireProtocol.Version,
            WebSocketUrl = wsUrl,
            ServerPublicKeyHex = s_validKeyHex,
            AuthProviders = ["google", "entra"],
            EycActivationToken = "eyc-token",
        };

    private static string Serialize(ServerDiscoveryDocument doc)
        => JsonSerializer.Serialize(doc, ServerDiscoveryJsonContext.Default.ServerDiscoveryDocument);

    private static HttpClient CreateStubClient(HttpStatusCode statusCode, string body)
    {
        StubHttpHandler? handler = new(statusCode, body);
        try
        {
            HttpClient client = new(handler, disposeHandler: true);
            handler = null;
            return client;
        }
        finally
        {
            handler?.Dispose();
        }
    }

    private sealed class StubHttpHandler(HttpStatusCode statusCode, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = new(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            return Task.FromResult(response);
        }
    }
}
