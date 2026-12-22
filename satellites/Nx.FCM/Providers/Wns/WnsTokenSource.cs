// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.FCM.Providers.Fcm;

namespace Nx.FCM.Providers.Wns;

/// <summary>
/// WNS client-credentials token (legacy <c>login.live.com</c> flow: package SID + secret, scope <c>notify.windows.com</c>),
/// cached until five minutes before expiry.
/// </summary>
internal sealed class WnsTokenSource : CachedAccessTokenSource
{
    internal const string TokenEndpoint = "https://login.live.com/accesstoken.srf";

    private readonly HttpClient _http;
    private readonly string _clientId;
    private readonly string _clientSecret;

    public WnsTokenSource(HttpClient http, string clientId, string clientSecret, TimeProvider? timeProvider = null)
        : base(timeProvider ?? TimeProvider.System)
    {
        _http = http;
        _clientId = clientId;
        _clientSecret = clientSecret;
    }

    protected override async Task<(string Token, TimeSpan Lifetime)> FetchAsync(CancellationToken ct)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(
            [
                new KeyValuePair<string, string>("grant_type", "client_credentials"),
                new KeyValuePair<string, string>("client_id", _clientId),
                new KeyValuePair<string, string>("client_secret", _clientSecret),
                new KeyValuePair<string, string>("scope", "notify.windows.com"),
            ]),
        };

        using HttpResponseMessage response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        OAuthTokenResponse? token = JsonSerializer.Deserialize(body, FcmJsonContext.Default.OAuthTokenResponse);
        if (token?.AccessToken is not { Length: > 0 } accessToken)
        {
            throw new InvalidOperationException("WNS token endpoint returned no access_token.");
        }

        return (accessToken, TimeSpan.FromSeconds(token.ExpiresIn > 0 ? token.ExpiresIn : 86400));
    }
}
