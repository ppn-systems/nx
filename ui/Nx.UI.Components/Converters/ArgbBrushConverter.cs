// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nx.UI.Components.Converters;

/// <summary>Turns a colour the organization chose, as <c>0xAARRGGBB</c>, into a brush.</summary>
public sealed class ArgbBrushConverter : IValueConverter
{
    /// <summary>Shared singleton instance.</summary>
    public static ArgbBrushConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is uint argb ? new ImmutableSolidColorBrush(Color.FromUInt32(argb)) : null;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
