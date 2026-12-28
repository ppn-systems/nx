// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using Avalonia.Data.Converters;
using Nx.UI.Components.Media;

namespace Nx.UI.Components.Converters;

/// <summary>
/// Converts raw image byte arrays into decoded Avalonia <see cref="Avalonia.Media.Imaging.Bitmap"/> instances for compiled bindings.
/// </summary>
public sealed class ByteArrayToBitmapConverter : IValueConverter
{
    /// <summary>Shared singleton instance.</summary>
    public static ByteArrayToBitmapConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is byte[] bytes ? ThumbnailDecoder.TryDecodeFull(bytes) : null;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
