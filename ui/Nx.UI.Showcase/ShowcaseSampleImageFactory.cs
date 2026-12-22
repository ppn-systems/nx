// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace Nx.UI.Showcase;

/// <summary>
/// Generates crisp, dependency-free PNG artwork for Showcase image attachments and Photo Viewer galleries.
/// </summary>
internal static class ShowcaseSampleImageFactory
{
    private static readonly byte[] s_pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] s_crcTable = BuildCrcTable();
    private static readonly byte[]?[] s_cachedDefaultBanners = new byte[]?[4];

    public static byte[] CreateBannerPng(int themeIndex, int width = 760, int height = 480)
    {
        int normalizedTheme = ((themeIndex % 4) + 4) % 4;
        if (width == 760 && height == 480 && s_cachedDefaultBanners[normalizedTheme] is { } cached)
        {
            return cached;
        }

        (byte r1, byte g1, byte b1, byte r2, byte g2, byte b2, byte ar, byte ag, byte ab) = normalizedTheme switch
        {
            0 => ((byte)29, (byte)78, (byte)216, (byte)14, (byte)165, (byte)233, (byte)56, (byte)189, (byte)248),
            1 => ((byte)4, (byte)120, (byte)87, (byte)20, (byte)184, (byte)166, (byte)110, (byte)231, (byte)183),
            2 => ((byte)194, (byte)65, (byte)12, (byte)245, (byte)158, (byte)11, (byte)253, (byte)224, (byte)71),
            _ => ((byte)67, (byte)56, (byte)202, (byte)139, (byte)92, (byte)246, (byte)196, (byte)181, (byte)253),
        };

        int stride = 1 + (width * 4);
        byte[] raw = new byte[stride * height];
        int cardLeft = width / 8;
        int cardRight = width - cardLeft;
        int cardTop = height / 6;
        int cardBottom = height - cardTop;

        for (int y = 0; y < height; y++)
        {
            int rowStart = y * stride;
            raw[rowStart] = 0;
            double ty = (double)y / Math.Max(1, height - 1);

            for (int x = 0; x < width; x++)
            {
                double tx = (double)x / Math.Max(1, width - 1);
                double t = (tx * 0.6) + (ty * 0.4);
                byte r = (byte)(r1 + ((r2 - r1) * t));
                byte g = (byte)(g1 + ((g2 - g1) * t));
                byte b = (byte)(b1 + ((b2 - b1) * t));

                bool inCard = x >= cardLeft && x < cardRight && y >= cardTop && y < cardBottom;
                if (inCard)
                {
                    bool isCardBorder = x < cardLeft + 2 || x >= cardRight - 2 || y < cardTop + 2 || y >= cardBottom - 2;
                    if (isCardBorder)
                    {
                        r = ar;
                        g = ag;
                        b = ab;
                    }
                    else if (y < cardTop + (height / 8))
                    {
                        r = 250;
                        g = 252;
                        b = 255;
                    }
                    else
                    {
                        int bar1Y = cardTop + (height / 5);
                        int bar2Y = bar1Y + (height / 12);
                        int bar3Y = bar2Y + (height / 12);
                        bool isAccentBar =
                            (y >= bar1Y && y < bar1Y + 12 && x >= cardLeft + 24 && x < cardRight - 48)
                            || (y >= bar2Y && y < bar2Y + 10 && x >= cardLeft + 24 && x < cardRight - 96)
                            || (y >= bar3Y && y < bar3Y + 10 && x >= cardLeft + 24 && x < cardRight - 130);

                        if (isAccentBar)
                        {
                            r = ar;
                            g = ag;
                            b = ab;
                        }
                        else
                        {
                            r = 18;
                            g = 24;
                            b = 38;
                        }
                    }
                }

                int px = rowStart + 1 + (x * 4);
                raw[px] = r;
                raw[px + 1] = g;
                raw[px + 2] = b;
                raw[px + 3] = 255;
            }
        }

        byte[] compressed;
        using (MemoryStream zlibOut = new())
        {
            using (ZLibStream zlib = new(zlibOut, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }

            compressed = zlibOut.ToArray();
        }

        using MemoryStream png = new();
        png.Write(s_pngSignature, 0, s_pngSignature.Length);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, compressed);
        WriteChunk(png, "IEND"u8, []);

        byte[] result = png.ToArray();
        if (width == 760 && height == 480)
        {
            s_cachedDefaultBanners[normalizedTheme] = result;
        }

        return result;
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> chunkType, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        output.Write(lenBytes);
        output.Write(chunkType);
        output.Write(data);

        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc(crc, chunkType);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFFu;

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> buffer)
    {
        for (int i = 0; i < buffer.Length; i++)
        {
            crc = s_crcTable[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }

            table[n] = c;
        }

        return table;
    }
}
