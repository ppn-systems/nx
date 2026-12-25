// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Nx.Shell.Serialization;

internal sealed record SidecarPresignRequest(
    [property: JsonPropertyName("ticket")] string Ticket);

internal sealed record SidecarPresignResponse(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("expiresAtUnixMs")] long ExpiresAtUnixMs,
    [property: JsonPropertyName("contentType")] string? ContentType = null,
    [property: JsonPropertyName("headers")] Dictionary<string, string>? Headers = null);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SidecarPresignRequest))]
[JsonSerializable(typeof(SidecarPresignResponse))]
internal sealed partial class SidecarClientJsonContext : JsonSerializerContext;
