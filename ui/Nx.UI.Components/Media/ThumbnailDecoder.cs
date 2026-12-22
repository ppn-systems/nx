// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Avalonia.Media.Imaging;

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

    /// <summary>Largest encoded payload accepted for decoding.</summary>
    public const int MaxSourceBytes = 32 * 1024 * 1024;

    /// <summary>Decodes <paramref name="bytes"/> so the result is no wider than <paramref name="targetWidth"/> (clamped to <see cref="MaxDecodeDimension"/>) and no wider than the source.</summary>
    /// <param name="bytes">Encoded image.</param>
    /// <param name="targetWidth">Requested width in device pixels.</param>
    /// <returns>The bitmap, or <see langword="null"/> when the input is empty, oversized or undecodable.</returns>
    public static Bitmap? TryDecodeToWidth(byte[]? bytes, int targetWidth)
    {
        if (!IsAcceptable(bytes) || targetWidth <= 0)
        {
            return null;
        }

        return Decode(bytes, Math.Clamp(targetWidth, 1, MaxDecodeDimension));
    }

    /// <summary>Decodes for full-size viewing, capping hostile images at <see cref="MaxDecodeDimension"/> pixels wide.</summary>
    /// <param name="bytes">Encoded image.</param>
    /// <returns>The bitmap, or <see langword="null"/> when the input is empty, oversized or undecodable.</returns>
    public static Bitmap? TryDecodeFull(byte[]? bytes)
        => !IsAcceptable(bytes) ? null : Decode(bytes, MaxDecodeDimension);

    private static bool IsAcceptable([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] byte[]? bytes)
        => bytes is { Length: > 0 and <= MaxSourceBytes };

    // Bitmap.DecodeToWidth upscales sources narrower than the requested width (verified in ThumbnailDecodingTests),
    // so the source width is read from the header and the scaling decoder is used only to shrink.
    private static Bitmap? Decode(byte[] bytes, int width)
    {
        // The header is trusted only to refuse: a few KB can declare a gigapixel frame, so anything over the
        // pixel budget, and anything whose header cannot be read, is rejected before a decoder sees it.
        if (!TryReadDimensions(bytes, out int sourceWidth, out int sourceHeight)
            || (long)sourceWidth * sourceHeight > MaxDecodePixels)
        {
            return null;
        }

        try
        {
            using MemoryStream stream = new(bytes, writable: false);
            if (sourceWidth <= width)
            {
                return new Bitmap(stream);
            }

            return Bitmap.DecodeToWidth(stream, width, BitmapInterpolationMode.MediumQuality);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException or OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Reads the pixel size from the image header (PNG, GIF, JPEG, WebP) without decoding pixels.</summary>
    /// <param name="b">Encoded image.</param>
    /// <param name="width">Header width.</param>
    /// <param name="height">Header height.</param>
    /// <returns><see langword="true"/> when the format is recognised and both sizes are positive.</returns>
    public static bool TryReadDimensions(byte[]? b, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (b is null)
        {
            return false;
        }

        // PNG: IHDR width/height at 16/20 (big endian).
        if (b.Length >= 24 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47)
        {
            width = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
            height = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
            return width > 0 && height > 0;
        }

        // GIF: logical screen width/height at 6/8 (little endian).
        if (b.Length >= 10 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46)
        {
            width = b[6] | (b[7] << 8);
            height = b[8] | (b[9] << 8);
            return width > 0 && height > 0;
        }

        // JPEG: walk segments to the first SOFn marker; height then width, big endian at +5/+7.
        if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xD8)
        {
            int i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF)
                {
                    i++;
                    continue;
                }

                byte marker = b[i + 1];
                if (marker is 0xFF)
                {
                    i++;
                    continue;
                }

                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
                {
                    height = (b[i + 5] << 8) | b[i + 6];
                    width = (b[i + 7] << 8) | b[i + 8];
                    return width > 0 && height > 0;
                }

                if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
                {
                    i += 2;
                    continue;
                }

                i += 2 + ((b[i + 2] << 8) | b[i + 3]);
            }

            return false;
        }

        // WebP: RIFF....WEBP then VP8 / VP8L / VP8X chunk.
        if (b.Length >= 30 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 && b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50
            && b[12] == 0x56 && b[13] == 0x50 && b[14] == 0x38)
        {
            switch (b[15])
            {
                case 0x58: // VP8X: 24-bit (width-1) at 24, (height-1) at 27.
                    width = 1 + (b[24] | (b[25] << 8) | (b[26] << 16));
                    height = 1 + (b[27] | (b[28] << 8) | (b[29] << 16));
                    return true;
                case 0x20: // VP8: 14-bit width/height at 26/28.
                    width = (b[26] | (b[27] << 8)) & 0x3FFF;
                    height = (b[28] | (b[29] << 8)) & 0x3FFF;
                    return width > 0 && height > 0;
                case 0x4C: // VP8L: 14-bit (width-1) then (height-1) packed from byte 21.
                    int packed = b[21] | (b[22] << 8) | (b[23] << 16) | (b[24] << 24);
                    width = 1 + (packed & 0x3FFF);
                    height = 1 + ((packed >> 14) & 0x3FFF);
                    return true;
                default:
                    return false;
            }
        }

        return false;
    }
}
