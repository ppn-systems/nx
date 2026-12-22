// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;

namespace Nx.Satellites.Media;

/// <summary>The media family a provider declares for an attachment; the sniffed type must belong to it.</summary>
public enum MediaFamily
{
    /// <summary>Sniffed type must be <c>image/*</c>.</summary>
    Image,

    /// <summary>Sniffed type must be <c>video/*</c>.</summary>
    Video,

    /// <summary>Sniffed type must be <c>audio/*</c> or <c>video/mp4</c>.</summary>
    Audio,

    /// <summary>Any sniffed type is acceptable.</summary>
    Any,
}

/// <summary>Content-type and dimension detection from magic bytes; the provider's declared type is never trusted.</summary>
public static class MediaSniffer
{
    /// <summary>Returns whether <paramref name="sniffedContentType"/> agrees with the declared <paramref name="family"/>.</summary>
    public static bool IsAcceptable(string sniffedContentType, MediaFamily family)
    {
        ArgumentNullException.ThrowIfNull(sniffedContentType);
        return family switch
        {
            MediaFamily.Image => sniffedContentType.StartsWith("image/", StringComparison.Ordinal),
            MediaFamily.Video => sniffedContentType.StartsWith("video/", StringComparison.Ordinal),
            MediaFamily.Audio => sniffedContentType.StartsWith("audio/", StringComparison.Ordinal) || sniffedContentType == "video/mp4",
            MediaFamily.Any => true,
            _ => false,
        };
    }

    /// <summary>Content type returned for unrecognised bytes.</summary>
    public const string OctetStream = "application/octet-stream";

    /// <summary>
    /// Returns the sniffed type: JPEG, PNG, GIF, WebP, MP4, QuickTime, WebM, MP3, ADTS AAC, M4A, Ogg, WAV and PDF are recognised; anything
    /// else (including HTML) is <c>application/octet-stream</c>.
    /// </summary>
    public static string SniffContentType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (bytes.Length >= 8 && bytes[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "image/png";
        }

        if (bytes.Length >= 6 && bytes[..4].SequenceEqual("GIF8"u8))
        {
            return "image/gif";
        }

        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8))
        {
            if (bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
            {
                return "image/webp";
            }

            if (bytes.Slice(8, 4).SequenceEqual("WAVE"u8))
            {
                return "audio/wav";
            }
        }

        if (bytes.Length >= 12 && bytes.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            ReadOnlySpan<byte> brand = bytes.Slice(8, 4);
            if (brand.SequenceEqual("qt  "u8))
            {
                return "video/quicktime";
            }

            if (brand.SequenceEqual("M4A "u8))
            {
                return "audio/mp4";
            }

            if (brand.SequenceEqual("isom"u8) || brand.SequenceEqual("iso2"u8) || brand.SequenceEqual("mp41"u8)
                || brand.SequenceEqual("mp42"u8) || brand.SequenceEqual("avc1"u8) || brand.SequenceEqual("M4V "u8))
            {
                return "video/mp4";
            }
        }

        if (bytes.Length >= 4 && bytes[0] == 0x1A && bytes[1] == 0x45 && bytes[2] == 0xDF && bytes[3] == 0xA3)
        {
            return "video/webm";
        }

        if (bytes.Length >= 4 && bytes[..4].SequenceEqual("OggS"u8))
        {
            return "audio/ogg";
        }

        if (bytes.Length >= 3 && bytes[..3].SequenceEqual("ID3"u8))
        {
            return "audio/mpeg";
        }

        // ADTS AAC (0xFF 0xF1 / 0xFF 0xF9) must be tested before the looser MP3 frame-sync below; Layer-III MP3 (0xFF 0xFB / 0xFF 0xFA) stays audio/mpeg.
        if (bytes.Length >= 2 && bytes[0] == 0xFF && (bytes[1] & 0xF6) == 0xF0)
        {
            return "audio/aac";
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && (bytes[1] & 0xF0) == 0xF0)
        {
            return "audio/mpeg";
        }

        if (bytes.Length >= 5 && bytes[..5].SequenceEqual("%PDF-"u8))
        {
            return "application/pdf";
        }

        return OctetStream;
    }

    /// <summary>Reads pixel dimensions of PNG, GIF and JPEG cheaply; <c>(0, 0)</c> when unknown.</summary>
    public static (int Width, int Height) TryGetDimensions(ReadOnlySpan<byte> bytes, string contentType)
    {
        return contentType switch
        {
            "image/png" when bytes.Length >= 24 => (ClampDimension(BinaryPrimitives.ReadUInt32BigEndian(bytes[16..])), ClampDimension(BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]))),
            "image/gif" when bytes.Length >= 10 => (BinaryPrimitives.ReadUInt16LittleEndian(bytes[6..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[8..])),
            "image/jpeg" => JpegDimensions(bytes),
            _ => (0, 0),
        };
    }

    private static int ClampDimension(uint value) => value > 65535 ? 0 : (int)value;

    private static (int Width, int Height) JpegDimensions(ReadOnlySpan<byte> bytes)
    {
        int i = 2;
        while (i + 9 < bytes.Length)
        {
            if (bytes[i] != 0xFF)
            {
                i++;
                continue;
            }

            byte marker = bytes[i + 1];
            if (marker == 0xFF)
            {
                i++;
                continue;
            }

            // SOF0..SOF15 except DHT (C4), JPG (C8) and DAC (CC) carry the frame size.
            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                return (BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 5)..]));
            }

            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                i += 2;
                continue;
            }

            i += 2 + BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 2)..]);
        }

        return (0, 0);
    }
}
