// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using Avalonia.Data.Converters;

namespace Nx.UI.Components.Controls;

/// <summary>Builds the name a screen reader says for a row that shows more than one text.</summary>
public static class AccessibleNames
{
    /// <summary>Joins the texts that are there with a comma, and skips the empty ones.</summary>
    public static FuncMultiValueConverter<object?, string> Lines { get; } =
        new(parts => string.Join(", ", parts.OfType<string>().Where(part => part.Length > 0)));

    /// <summary>The second value while the first is true, otherwise the third, or nothing without one.</summary>
    public static FuncMultiValueConverter<object?, string> Choice { get; } = new(values =>
    {
        object?[] parts = [.. values];
        int chosen = parts is [true, ..] ? 1 : 2;
        return chosen < parts.Length ? parts[chosen] as string ?? string.Empty : string.Empty;
    });
}
