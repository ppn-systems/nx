// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Buffers.Binary;

namespace Nx.Connector.Zalo.Media;

/// <summary>Content-type and dimension detection from magic bytes; the provider's declared type is never trusted.</summary>
internal static class MediaSniffer
{
    public const string OctetStream = "application/octet-stream";

    /// <summary>Returns <c>image/jpeg</c>, <c>image/png</c>, <c>image/gif</c>, <c>image/webp</c> or <c>application/octet-stream</c>.</summary>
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

        if (bytes.Length >= 6 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'8')
        {
            return "image/gif";
        }

        if (bytes.Length >= 12
            && bytes[..4].SequenceEqual("RIFF"u8)
            && bytes.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return "image/webp";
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
