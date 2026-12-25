// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Data.Converters;
using Avalonia.Media.Imaging;
using Nx.UI.Components.Media;

namespace Nx.UI.Components.Views.Timeline;

/// <summary>
/// The picture of a sender beside a row, decoded small and once: every row holds the same bytes, so the decoded picture
/// is found by them.
/// </summary>
public sealed class SenderPictureConverter : IValueConverter
{
    // Three times the 34 units the picture is drawn at, enough for a dense phone screen.
    private const int DecodeWidth = 102;

    private readonly ConditionalWeakTable<byte[], Bitmap> _decoded = new();

    /// <summary>The one instance the rows bind to.</summary>
    public static SenderPictureConverter Instance { get; } = new();

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not byte[] bytes)
        {
            return null;
        }

        if (_decoded.TryGetValue(bytes, out Bitmap? held))
        {
            return held;
        }

        Bitmap? decoded = ThumbnailDecoder.TryDecodeToWidth(bytes, DecodeWidth);
        if (decoded is not null)
        {
            _decoded.AddOrUpdate(bytes, decoded);
        }

        return decoded;
    }

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
