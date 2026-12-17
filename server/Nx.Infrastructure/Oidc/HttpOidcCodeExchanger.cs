// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Oidc;
using Nx.Domain.Identity;

namespace Nx.Infrastructure.Oidc;

/// <summary>
/// AOT-safe OAuth 2.0 authorization code + PKCE S256 token exchanger.
/// </summary>
public sealed class HttpOidcCodeExchanger : IOidcCodeExchanger
{
    private readonly HttpClient _httpClient;
    private readonly OidcVerifierOptions _options;

    /// <summary>Initializes a new <see cref="HttpOidcCodeExchanger"/>.</summary>
    public HttpOidcCodeExchanger(HttpClient httpClient, OidcVerifierOptions options)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(options);
        _httpClient = httpClient;
        _options = options;
    }

    /// <inheritdoc />
    public async Task<string?> ExchangeCodeForIdTokenAsync(
        IdentityProviderKind provider,
        string authorizationCode,
        string codeVerifier,
        string redirectUri,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(authorizationCode)
            || string.IsNullOrWhiteSpace(codeVerifier)
            || string.IsNullOrWhiteSpace(redirectUri))
        {
            return null;
        }

        IReadOnlyList<string> clientIds = provider == IdentityProviderKind.Google
            ? _options.GoogleClientIds
            : _options.EntraClientIds;

        if (clientIds.Count == 0)
        {
            return null;
        }

        List<KeyValuePair<string, string>> form =
        [
            new("grant_type", "authorization_code"),
            new("code", authorizationCode),
            new("code_verifier", codeVerifier),
            new("redirect_uri", redirectUri),
            new("client_id", clientIds[0]),
        ];

        if (provider == IdentityProviderKind.Google && !string.IsNullOrWhiteSpace(_options.GoogleClientSecret))
        {
            form.Add(new("client_secret", _options.GoogleClientSecret));
        }

        Uri tokenEndpoint = provider == IdentityProviderKind.Google
            ? _options.GoogleTokenEndpoint
            : _options.EntraTokenEndpoint;

        using FormUrlEncodedContent content = new(form);
        using HttpResponseMessage response = await _httpClient.PostAsync(tokenEndpoint, content, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        byte[] body = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        OidcTokenEndpointResponse? tokenResponse = JsonSerializer.Deserialize(
            body,
            OidcJsonContext.Default.OidcTokenEndpointResponse);

        return tokenResponse?.IdToken;
    }
}
