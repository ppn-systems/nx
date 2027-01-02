// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Nx.Domain.Identity.Audit;

/// <summary>
/// Writes the JSON detail of an audit entry. A detail holds ids, numbers, dates, enum values and fixed words, never a
/// name, a text somebody wrote or a secret.
/// </summary>
public static class AuditDetailJson
{
    /// <summary>One JSON object with the properties <paramref name="properties"/> writes, in that order.</summary>
    public static string Write(Action<Utf8JsonWriter> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        using MemoryStream stream = new();
        using (Utf8JsonWriter w = new(stream))
        {
            w.WriteStartObject();
            properties(w);
            w.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, (int)stream.Length);
    }

    /// <summary>An array of fixed words, such as field names or permission nodes.</summary>
    public static void WriteWords(Utf8JsonWriter writer, string key, IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(words);
        writer.WriteStartArray(key);
        for (int i = 0; i < words.Count; i++)
        {
            writer.WriteStringValue(words[i]);
        }

        writer.WriteEndArray();
    }

    /// <summary>An array of identifiers.</summary>
    public static void WriteIds(Utf8JsonWriter writer, string key, IReadOnlyList<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(ids);
        writer.WriteStartArray(key);
        for (int i = 0; i < ids.Count; i++)
        {
            writer.WriteStringValue(ids[i]);
        }

        writer.WriteEndArray();
    }
}
