// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Activation;
using Nx.Contracts.Common.Discovery;

namespace Nx.Socket.Discovery;

/// <summary>
/// Fetches and validates <c>/.well-known/nx-chat</c> for the "choose server" screen before sign-in.
/// </summary>
public sealed class ServerDiscoveryClient
{
    private const string DiscoveryPath = "/.well-known/nx-chat";

    private readonly HttpClient _httpClient;
    private readonly IReadOnlyDictionary<string, byte[]>? _trustedActivationKeysByKeyId;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="ServerDiscoveryClient"/>.</summary>
    /// <param name="httpClient">Caller-managed <see cref="HttpClient"/>.</param>
    /// <param name="trustedActivationKeysByKeyId">
    /// Optional tenant registry ECDSA P-256 SubjectPublicKeyInfo DER public keys indexed by <c>keyId</c>.
    /// When provided and non-empty, <see cref="ServerDiscoveryDocument.ActivationToken"/> is cryptographically verified.
    /// </param>
    /// <param name="timeProvider">Optional UTC time provider for activation proof expiration checks.</param>
    public ServerDiscoveryClient(
        HttpClient httpClient,
        IReadOnlyDictionary<string, byte[]>? trustedActivationKeysByKeyId = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
        _trustedActivationKeysByKeyId = trustedActivationKeysByKeyId;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>
    /// Fetches and validates the discovery document from <paramref name="serverBaseUrl"/>.
    /// </summary>
    /// <param name="serverBaseUrl">Base server URL entered by the user (e.g. <c>https://chat.example.com</c>).</param>
    /// <param name="allowInsecureForDevelopment">When <see langword="true"/>, allows <c>http://</c> and <c>ws://</c> for local development.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Validation outcome and parsed document on success.</returns>
    public async Task<ServerDiscoveryResult> FetchAsync(
        string serverBaseUrl,
        bool allowInsecureForDevelopment = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(serverBaseUrl)
            || !Uri.TryCreate(serverBaseUrl.Trim(), UriKind.Absolute, out Uri? baseUri))
        {
            return ServerDiscoveryResult.Failure(DiscoveryError.InvalidServerUrl);
        }

        if (baseUri.Scheme == Uri.UriSchemeHttp)
        {
            if (!allowInsecureForDevelopment)
            {
                return ServerDiscoveryResult.Failure(DiscoveryError.InsecureSchemeRejected, "HTTPS is required.");
            }
        }
        else if (baseUri.Scheme != Uri.UriSchemeHttps)
        {
            return ServerDiscoveryResult.Failure(DiscoveryError.InvalidServerUrl);
        }

        Uri discoveryUri = new(baseUri, DiscoveryPath);
        string json;
        try
        {
            using HttpResponseMessage response = await _httpClient
                .GetAsync(discoveryUri, HttpCompletionOption.ResponseContentRead, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return ServerDiscoveryResult.Failure(
                    DiscoveryError.HttpFailure,
                    $"HTTP {(int)response.StatusCode}");
            }

            json = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return ServerDiscoveryResult.Failure(DiscoveryError.HttpFailure, ex.Message);
        }

        ServerDiscoveryDocument? doc;
        try
        {
            doc = JsonSerializer.Deserialize(json, ServerDiscoveryJsonContext.Default.ServerDiscoveryDocument);
        }
        catch (JsonException ex)
        {
            return ServerDiscoveryResult.Failure(DiscoveryError.MalformedDocument, ex.Message);
        }

        if (doc is null
            || doc.ServerId == Guid.Empty
            || string.IsNullOrWhiteSpace(doc.ServerName)
            || !Uri.TryCreate(doc.WebSocketUrl, UriKind.Absolute, out Uri? wsUri))
        {
            return ServerDiscoveryResult.Failure(DiscoveryError.MalformedDocument);
        }

        if (wsUri.Scheme == "ws")
        {
            if (!allowInsecureForDevelopment)
            {
                return ServerDiscoveryResult.Failure(DiscoveryError.InsecureSchemeRejected, "WSS is required.");
            }
        }
        else if (wsUri.Scheme != "wss")
        {
            return ServerDiscoveryResult.Failure(DiscoveryError.MalformedDocument, "Invalid WebSocket URL scheme.");
        }

        if (string.IsNullOrWhiteSpace(doc.ActivationToken))
        {
            return ServerDiscoveryResult.Failure(DiscoveryError.MissingActivationProof);
        }

        if (!IsValidHexKey32(doc.ServerPublicKeyHex))
        {
            return ServerDiscoveryResult.Failure(DiscoveryError.InvalidPublicKey);
        }

        if (doc.WireProtocolVersion != WireProtocol.Version)
        {
            return ServerDiscoveryResult.Mismatch(doc.WireProtocolVersion);
        }

        if (_trustedActivationKeysByKeyId is { Count: > 0 }
            && !ServerActivationProofVerifier.TryVerify(
                doc.ActivationToken,
                doc,
                _trustedActivationKeysByKeyId,
                _timeProvider.GetUtcNow(),
                out _))
        {
            return ServerDiscoveryResult.Failure(
                DiscoveryError.UntrustedActivationProof,
                "Server activation proof failed tenant registry signature verification.");
        }

        return ServerDiscoveryResult.Success(doc);
    }

    internal static bool IsValidHexKey32(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        ReadOnlySpan<char> span = hex.AsSpan().Trim();
        if (span.Length != 64)
        {
            return false;
        }

        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            bool isHex = (c >= '0' && c <= '9')
                || (c >= 'a' && c <= 'f')
                || (c >= 'A' && c <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}
