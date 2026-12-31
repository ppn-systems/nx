// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Avalonia.Media.Imaging;
using Nx.UI.Core.Messages;

namespace Nx.UI.Components.Media;

/// <summary>
/// Decodes image bytes to a bounded size. Public so the test assembly can reach it without InternalsVisibleTo.
/// </summary>
public static class ThumbnailDecoder
{
    /// <summary>Largest width, in pixels, any decode may produce.</summary>
    public const int MaxDecodeDimension = 4096;

    /// <summary>Largest declared pixel count (width * height from the header) accepted for decoding.</summary>
    public const long MaxDecodePixels = 64L * 1000 * 1000;

    /// <summary>Largest pixel count of a thumbnail that fills its tile, so that an extreme shape stays small.</summary>
    public const long MaxFillPixels = 1024L * 1024;

    /// <summary>Largest encoded payload accepted for decoding.</summary>
    public const int MaxSourceBytes = 32 * 1024 * 1024;

    /// <summary>Decodes <paramref name="bytes"/> so the result is no wider than <paramref name="targetWidth"/> (clamped to <see cref="MaxDecodeDimension"/>) and no wider than the source.</summary>
    /// <param name="bytes">Encoded image.</param>
    /// <param name="targetWidth">Requested width in device pixels.</param>
    /// <returns>The bitmap, or <see langword="null"/> when the input is empty, oversized or undecodable.</returns>
    public static Bitmap? TryDecodeToWidth(byte[]? bytes, int targetWidth)
        => TryDecodeToWidth(bytes, targetWidth, out _);

    /// <summary>
    /// As <see cref="TryDecodeToWidth(byte[], int)"/>, and tells a payload that cannot be shown from a decode that
    /// failed for lack of resources and may succeed later.
    /// </summary>
    /// <param name="bytes">Encoded image.</param>
    /// <param name="targetWidth">Requested width in device pixels; zero or less when no acceptable width exists.</param>
    /// <param name="unreadable"><see langword="true"/> when these bytes will never decode to this request.</param>
    /// <param name="codec">Replaces the platform codec; it receives the stream and the width to shrink to, or <see langword="null"/> for the source size.</param>
    /// <returns>The bitmap, or <see langword="null"/> when none was produced.</returns>
    public static Bitmap? TryDecodeToWidth(byte[]? bytes, int targetWidth, out bool unreadable, Func<Stream, int?, Bitmap>? codec = null)
    {
        if (!IsAcceptable(bytes) || targetWidth <= 0)
        {
            unreadable = true;
            return null;
        }

        return Decode(bytes, Math.Clamp(targetWidth, 1, MaxDecodeDimension), codec ?? PlatformDecode, out unreadable);
    }

    /// <summary>Decodes for full-size viewing, capping hostile images at <see cref="MaxDecodeDimension"/> pixels wide.</summary>
    /// <param name="bytes">Encoded image.</param>
    /// <returns>The bitmap, or <see langword="null"/> when the input is empty, oversized or undecodable.</returns>
    public static Bitmap? TryDecodeFull(byte[]? bytes)
        => !IsAcceptable(bytes) ? null : Decode(bytes, MaxDecodeDimension, PlatformDecode, out _);

    /// <summary>
    /// The width to decode to so that the picture covers a square of <paramref name="side"/> pixels in both
    /// directions without being scaled up, within <see cref="MaxFillPixels"/> and <see cref="MaxDecodeDimension"/>.
    /// </summary>
    /// <param name="sourceWidth">Header width.</param>
    /// <param name="sourceHeight">Header height.</param>
    /// <param name="side">Side of the square in device pixels.</param>
    /// <returns>The width, or zero when the shape is too narrow for any width to stay within the pixel limit.</returns>
    public static int FillWidth(int sourceWidth, int sourceHeight, int side)
        => FillWidth(sourceWidth, sourceHeight, side, side);

    /// <summary>As <see cref="FillWidth(int, int, int)"/>, for a box that is not a square.</summary>
    /// <param name="sourceWidth">Header width.</param>
    /// <param name="sourceHeight">Header height.</param>
    /// <param name="boxWidth">Width of the box in device pixels.</param>
    /// <param name="boxHeight">Height of the box in device pixels.</param>
    /// <returns>The width, or zero when the shape is too narrow for any width to stay within the pixel limit.</returns>
    public static int FillWidth(int sourceWidth, int sourceHeight, int boxWidth, int boxHeight)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sourceHeight);

        long covering = Math.Max(boxWidth, (((long)boxHeight * sourceWidth) + sourceHeight - 1) / sourceHeight);
        long limit = (long)Math.Sqrt((double)MaxFillPixels * sourceWidth / sourceHeight);
        return (int)Math.Min(Math.Min(covering, limit), MaxDecodeDimension);
    }

    private static bool IsAcceptable([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] byte[]? bytes)
        => bytes is { Length: > 0 and <= MaxSourceBytes };

    private static Bitmap PlatformDecode(Stream stream, int? width)
        => width is int target
            ? Bitmap.DecodeToWidth(stream, target, BitmapInterpolationMode.MediumQuality)
            : new Bitmap(stream);

    // Bitmap.DecodeToWidth upscales sources narrower than the requested width (verified in ThumbnailDecodingTests),
    // so the source width is read from the header and the scaling decoder is used only to shrink.
    private static Bitmap? Decode(byte[] bytes, int width, Func<Stream, int?, Bitmap> codec, out bool unreadable)
    {
        // The header is trusted only to refuse: a few KB can declare a gigapixel frame, so anything over the
        // pixel budget, and anything whose header cannot be read, is rejected before a decoder sees it.
        // A shape whose scaled height would be zero is rejected too: the platform decoder cannot produce it.
        if (!ImageHeader.TryReadDimensions(bytes, out int sourceWidth, out int sourceHeight)
            || (long)sourceWidth * sourceHeight > MaxDecodePixels
            || (sourceWidth > width && (long)sourceHeight * width < sourceWidth))
        {
            unreadable = true;
            return null;
        }

        unreadable = false;
        try
        {
            using MemoryStream stream = new(bytes, writable: false);
            return codec(stream, sourceWidth > width ? width : null);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            // What the platform throws for data it cannot read.
            unreadable = true;
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or OutOfMemoryException)
        {
            return null;
        }
    }
}
