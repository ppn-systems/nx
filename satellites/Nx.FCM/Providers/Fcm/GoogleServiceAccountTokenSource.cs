// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.FCM.Providers.Fcm;

/// <summary>Exchanges a self-signed RS256 service-account JWT for a Google OAuth2 access token.</summary>
internal sealed class GoogleServiceAccountTokenSource : CachedAccessTokenSource
{
    private const string Scope = "https://www.googleapis.com/auth/firebase.messaging";

    private readonly HttpClient _http;
    private readonly GoogleServiceAccountKey _key;
    private readonly TimeProvider _timeProvider;

    public GoogleServiceAccountTokenSource(HttpClient http, GoogleServiceAccountKey key, TimeProvider? timeProvider = null)
        : base(timeProvider ?? TimeProvider.System)
    {
        _http = http;
        _key = key;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    protected override async Task<(string Token, TimeSpan Lifetime)> FetchAsync(CancellationToken ct)
    {
        long iat = _timeProvider.GetUtcNow().ToUnixTimeSeconds();
        string payload = string.Create(
            CultureInfo.InvariantCulture,
            $"{{\"iss\":{JsonSerializer.Serialize(_key.ClientEmail, FcmJsonContext.Default.String)},\"scope\":\"{Scope}\",\"aud\":{JsonSerializer.Serialize(_key.TokenUri, FcmJsonContext.Default.String)},\"iat\":{iat},\"exp\":{iat + 3600}}}");

        string assertion;
        using (RSA rsa = RSA.Create())
        {
            rsa.ImportFromPem(_key.PrivateKey);
            assertion = Jwt.SignRs256("{\"alg\":\"RS256\",\"typ\":\"JWT\"}", payload, rsa);
        }

        using HttpRequestMessage request = new(HttpMethod.Post, _key.TokenUri)
        {
            Content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("grant_type", "urn:ietf:params:oauth:grant-type:jwt-bearer"),
                new KeyValuePair<string, string>("assertion", assertion),
            ]),
        };

        using HttpResponseMessage response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        OAuthTokenResponse? token = JsonSerializer.Deserialize(body, FcmJsonContext.Default.OAuthTokenResponse);
        if (token?.AccessToken is not { Length: > 0 } accessToken)
        {
            throw new InvalidOperationException("Google token endpoint returned no access_token.");
        }

        return (accessToken, TimeSpan.FromSeconds(token.ExpiresIn > 0 ? token.ExpiresIn : 3600));
    }
}
