// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nx.Infrastructure.Oidc;

[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = false)]
[JsonSerializable(typeof(OidcJwkSet))]
[JsonSerializable(typeof(OidcJwkKey))]
[JsonSerializable(typeof(OidcTokenEndpointResponse))]
[JsonSerializable(typeof(OidcJwtHeader))]
[JsonSerializable(typeof(OidcJwtPayload))]
internal sealed partial class OidcJsonContext : JsonSerializerContext;

internal sealed class OidcJwkSet
{
    [JsonPropertyName("keys")]
    public List<OidcJwkKey>? Keys { get; set; }
}

internal sealed class OidcJwkKey
{
    [JsonPropertyName("kty")]
    public string? Kty { get; set; }

    [JsonPropertyName("kid")]
    public string? Kid { get; set; }

    [JsonPropertyName("use")]
    public string? Use { get; set; }

    [JsonPropertyName("alg")]
    public string? Alg { get; set; }

    [JsonPropertyName("n")]
    public string? N { get; set; }

    [JsonPropertyName("e")]
    public string? E { get; set; }
}

internal sealed class OidcTokenEndpointResponse
{
    [JsonPropertyName("id_token")]
    public string? IdToken { get; set; }
}

internal sealed class OidcJwtHeader
{
    [JsonPropertyName("alg")]
    public string? Alg { get; set; }

    [JsonPropertyName("kid")]
    public string? Kid { get; set; }

    [JsonPropertyName("typ")]
    public string? Typ { get; set; }

    [JsonPropertyName("jwk")]
    public JsonElement? Jwk { get; set; }

    [JsonPropertyName("jku")]
    public string? Jku { get; set; }

    [JsonPropertyName("x5u")]
    public string? X5u { get; set; }
}

internal sealed class OidcJwtPayload
{
    [JsonPropertyName("iss")]
    public string? Iss { get; set; }

    [JsonPropertyName("sub")]
    public string? Sub { get; set; }

    [JsonPropertyName("aud")]
    public JsonElement? Aud { get; set; }

    [JsonPropertyName("azp")]
    public string? Azp { get; set; }

    [JsonPropertyName("exp")]
    public long? Exp { get; set; }

    [JsonPropertyName("iat")]
    public long? Iat { get; set; }

    [JsonPropertyName("nbf")]
    public long? Nbf { get; set; }

    [JsonPropertyName("nonce")]
    public string? Nonce { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("email_verified")]
    public JsonElement? EmailVerified { get; set; }

    [JsonPropertyName("hd")]
    public string? Hd { get; set; }

    [JsonPropertyName("tid")]
    public string? Tid { get; set; }

    [JsonPropertyName("oid")]
    public string? Oid { get; set; }

    [JsonPropertyName("ver")]
    public string? Ver { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }
}
