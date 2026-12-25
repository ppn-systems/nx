// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Nx.Infrastructure.Storage;

internal sealed record SidecarInspectorPresignRequest(
    [property: JsonPropertyName("ticket")] string Ticket);

internal sealed record SidecarInspectorPresignResponse(
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("expiresAtUnixMs")] long ExpiresAtUnixMs,
    [property: JsonPropertyName("headers")] Dictionary<string, string>? Headers = null);

/// <summary>Source-generated JSON metadata for the Host-to-sidecar presign handoff.</summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(SidecarInspectorPresignRequest))]
[JsonSerializable(typeof(SidecarInspectorPresignResponse))]
internal sealed partial class SidecarInspectorJsonContext : JsonSerializerContext;
