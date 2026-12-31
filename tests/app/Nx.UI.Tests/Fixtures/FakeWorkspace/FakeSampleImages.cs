// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>
/// Plain PNG pictures of the size of a photo, one colour each, for the image attachments of the fake rooms.
/// </summary>
internal static class FakeSampleImages
{
    private static readonly byte[] s_pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] s_crcTable = BuildCrcTable();
    private const int Width = 760;
    private const int Height = 480;

    public static byte[] CreatePng(int themeIndex)
    {
        (byte r, byte g, byte b) = (themeIndex % 4) switch
        {
            0 => ((byte)29, (byte)78, (byte)216),
            1 => ((byte)4, (byte)120, (byte)87),
            2 => ((byte)194, (byte)65, (byte)12),
            _ => ((byte)67, (byte)56, (byte)202),
        };

        // Each line starts with its filter type, none.
        int stride = 1 + (Width * 4);
        byte[] raw = new byte[stride * Height];
        for (int i = 0; i < raw.Length; i++)
        {
            int column = i % stride;
            if (column != 0)
            {
                raw[i] = ((column - 1) % 4) switch { 0 => r, 1 => g, 2 => b, _ => 255 };
            }
        }

        using MemoryStream zlibOut = new();
        using (ZLibStream zlib = new(zlibOut, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }

        using MemoryStream png = new();
        png.Write(s_pngSignature, 0, s_pngSignature.Length);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), Width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), Height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        WriteChunk(png, "IHDR"u8, ihdr);
        WriteChunk(png, "IDAT"u8, zlibOut.ToArray());
        WriteChunk(png, "IEND"u8, []);
        return png.ToArray();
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
