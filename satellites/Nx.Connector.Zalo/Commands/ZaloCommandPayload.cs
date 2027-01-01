// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Nx.Connector.Zalo.Commands;

/// <summary>Reads the request of a connector command.</summary>
internal static class ZaloCommandPayload
{
    /// <summary>The request; <see langword="null"/> when it cannot be read.</summary>
    public static T? TryRead<T>(string json, JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
