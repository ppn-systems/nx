// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common.Discovery;
using Nx.Socket.Discovery;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Services;

/// <summary>
/// Production <see cref="IServerDiscoveryGateway"/> backed by <see cref="ServerDiscoveryClient"/>.
/// </summary>
public sealed class HttpServerDiscoveryGateway : IServerDiscoveryGateway
{
    private readonly ServerDiscoveryClient _client;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="HttpServerDiscoveryGateway"/>.</summary>
    public HttpServerDiscoveryGateway(HttpClient httpClient, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _time = time ?? TimeProvider.System;
        _client = new ServerDiscoveryClient(httpClient, trustedActivationKeysByKeyId: null, timeProvider: _time);
    }

    /// <inheritdoc />
    public async Task<ServerVerificationOutcome> VerifyServerAsync(string userInput, CancellationToken ct = default)
    {
        string? normalized = NormalizeOrigin(userInput, out bool isLocalhost);
        if (normalized is null)
        {
            return new ServerVerificationOutcome(false, ServerVerificationFailure.InvalidUrl, null);
        }

        ServerDiscoveryResult result = await _client
            .FetchAsync(normalized, allowInsecureForDevelopment: isLocalhost, ct: ct)
            .ConfigureAwait(false);

        if (!result.IsSuccess || result.Document is null)
        {
            ServerVerificationFailure failure = result.Error switch
            {
                DiscoveryError.None => ServerVerificationFailure.None,
                DiscoveryError.InvalidServerUrl => ServerVerificationFailure.InvalidUrl,
                DiscoveryError.InsecureSchemeRejected => ServerVerificationFailure.HttpsRequired,
                DiscoveryError.HttpFailure or DiscoveryError.MalformedDocument => ServerVerificationFailure.NetworkError,
                DiscoveryError.MissingActivationProof or DiscoveryError.UntrustedActivationProof => ServerVerificationFailure.UnactivatedOrInvalidSignature,
                DiscoveryError.InvalidPublicKey => ServerVerificationFailure.InvalidPublicKey,
                DiscoveryError.ProtocolVersionMismatch => ServerVerificationFailure.ClientUpgradeRequired,
                _ => ServerVerificationFailure.NetworkError,
            };

            return new ServerVerificationOutcome(false, failure, null, result.Detail ?? string.Empty);
        }

        ServerDiscoveryDocument doc = result.Document;
        VerifiedServerProfile profile = new()
        {
            ServerId = doc.ServerId.ToString("D"),
            DisplayName = string.IsNullOrWhiteSpace(doc.ServerName) ? new Uri(normalized).Host : doc.ServerName,
            OriginUrl = normalized,
            WebSocketUrl = doc.WebSocketUrl,
            ServerPublicKeyHex = doc.ServerPublicKeyHex,
            Deployment = "saas",
            VerifiedAtUtc = _time.GetUtcNow(),
        };

        return new ServerVerificationOutcome(true, ServerVerificationFailure.None, profile);
    }

    /// <summary>Normalizes bare hostnames or URLs to an origin string and reports whether it targets localhost.</summary>
    public static string? NormalizeOrigin(string? rawInput, out bool isLocalhost)
    {
        isLocalhost = false;
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return null;
        }

        string trimmed = rawInput.Trim();
        if (trimmed.StartsWith("nx://add-server?u=", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = Uri.UnescapeDataString(trimmed["nx://add-server?u=".Length..]);
        }

        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            bool looksLocal = trimmed.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("127.0.0.1", StringComparison.Ordinal);
            trimmed = (looksLocal ? "http://" : "https://") + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return null;
        }

        if (uri.Scheme is not ("https" or "http"))
        {
            return null;
        }

        isLocalhost = uri.IsLoopback;
        return uri.GetLeftPart(UriPartial.Authority);
    }
}
