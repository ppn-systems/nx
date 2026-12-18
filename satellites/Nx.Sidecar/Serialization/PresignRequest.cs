// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;

namespace Nx.Sidecar.Serialization;

internal sealed record PresignRequest(
    [property: JsonPropertyName("ticket")] string Ticket);
