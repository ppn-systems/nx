// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json.Serialization;

namespace Nx.Sidecar.Serialization;

internal sealed record PresignRequest(
    [property: JsonPropertyName("ticket")] string Ticket);
