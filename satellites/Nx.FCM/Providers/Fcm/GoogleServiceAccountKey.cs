// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nx.FCM.Providers.Fcm;

/// <summary>The three fields of a Google service-account JSON that Nx needs.</summary>
internal sealed record GoogleServiceAccountKey(
    [property: JsonPropertyName("client_email")] string ClientEmail,
    [property: JsonPropertyName("private_key")] string PrivateKey,
    [property: JsonPropertyName("token_uri")] string TokenUri)
{
    /// <summary>Decodes the single-line base64 secret into a key.</summary>
    public static GoogleServiceAccountKey FromBase64(string base64)
    {
        byte[] json = Convert.FromBase64String(base64);
        GoogleServiceAccountKey? key = JsonSerializer.Deserialize(Encoding.UTF8.GetString(json), FcmJsonContext.Default.GoogleServiceAccountKey);
        if (key is null
            || string.IsNullOrWhiteSpace(key.ClientEmail)
            || string.IsNullOrWhiteSpace(key.PrivateKey)
            || !Uri.TryCreate(key.TokenUri, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new FormatException("Service account JSON is missing client_email, private_key, or an https token_uri.");
        }

        return key;
    }
}

/// <summary>OAuth2 token endpoint response (also used for WNS).</summary>
internal sealed record OAuthTokenResponse(
    [property: JsonPropertyName("access_token")] string? AccessToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GoogleServiceAccountKey))]
[JsonSerializable(typeof(OAuthTokenResponse))]
[JsonSerializable(typeof(string))]
internal sealed partial class FcmJsonContext : JsonSerializerContext;
