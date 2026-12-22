// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Storage;

/// <summary>Chunked AES-GCM file format for the media cache (header | chunk*(ciphertext || tag)).</summary>
internal static class MediaFileCipher
{
    internal const int HeaderLength = 25;
    internal const int ChunkSize = 65536;
    internal const int TagLength = 16;

    private const byte Version = 0x01;
    private const int SaltLength = 16;
    private const int NonceLength = 12;
    private static readonly byte[] s_magic = "NXMC"u8.ToArray();
    private static readonly byte[] s_info = "Nx.media.v1"u8.ToArray();

    /// <summary>False when the runtime has no AES-GCM; the cache then behaves as disabled (never plaintext).</summary>
    internal static bool IsAvailable => AesGcm.IsSupported;

    internal static bool HasHeader(ReadOnlySpan<byte> firstBytes)
        => firstBytes.Length >= 5
            && firstBytes[..4].SequenceEqual(s_magic)
            && firstBytes[4] == Version;

    internal static async Task EncryptAsync(Stream destination, ReadOnlyMemory<byte> plaintext, byte[] dbKey, Guid objectId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(dbKey);
        if (plaintext.Length == 0)
        {
            throw new ArgumentException("Plaintext must not be empty.", nameof(plaintext));
        }

        byte[] header = new byte[HeaderLength];
        s_magic.CopyTo(header, 0);
        header[4] = Version;
        RandomNumberGenerator.Fill(header.AsSpan(5, SaltLength));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(21, 4), ChunkSize);

        byte[] fileKey = DeriveKey(dbKey, header.AsSpan(5, SaltLength), objectId);
        try
        {
            using AesGcm aes = new(fileKey, TagLength);
            await destination.WriteAsync(header, ct).ConfigureAwait(false);

            byte[] buffer = new byte[ChunkSize + TagLength];
            byte[] aad = new byte[HeaderLength + 1];
            header.CopyTo(aad, 0);
            byte[] nonce = new byte[NonceLength];
            int chunks = (plaintext.Length + ChunkSize - 1) / ChunkSize;
            for (int i = 0; i < chunks; i++)
            {
                int offset = i * ChunkSize;
                int len = Math.Min(ChunkSize, plaintext.Length - offset);
                aad[HeaderLength] = i == chunks - 1 ? (byte)1 : (byte)0;
                BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4, 8), (ulong)i);
                aes.Encrypt(nonce, plaintext.Span.Slice(offset, len), buffer.AsSpan(0, len), buffer.AsSpan(len, TagLength), aad);
                await destination.WriteAsync(buffer.AsMemory(0, len + TagLength), ct).ConfigureAwait(false);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fileKey);
        }
    }

    internal static async Task<byte[]> DecryptAsync(Stream source, long length, byte[] dbKey, Guid objectId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(dbKey);

        long body = length - HeaderLength;
        if (body <= TagLength)
        {
            throw new CryptographicException("Invalid media file length.");
        }

        long fullRecord = ChunkSize + TagLength;
        long chunks = (body + fullRecord - 1) / fullRecord;
        long plainLength = body - (chunks * TagLength);
        long lastRecord = body - ((chunks - 1) * fullRecord);
        if (plainLength <= 0 || plainLength > int.MaxValue || lastRecord <= TagLength)
        {
            throw new CryptographicException("Invalid media file length.");
        }

        byte[] header = new byte[HeaderLength];
        await source.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        if (!HasHeader(header) || BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(21, 4)) != ChunkSize)
        {
            throw new CryptographicException("Invalid media file header.");
        }

        byte[] result = new byte[plainLength];
        byte[] fileKey = DeriveKey(dbKey, header.AsSpan(5, SaltLength), objectId);
        try
        {
            using AesGcm aes = new(fileKey, TagLength);
            byte[] buffer = new byte[ChunkSize + TagLength];
            byte[] aad = new byte[HeaderLength + 1];
            header.CopyTo(aad, 0);
            byte[] nonce = new byte[NonceLength];
            int written = 0;
            for (long i = 0; i < chunks; i++)
            {
                int record = i == chunks - 1 ? (int)lastRecord : (int)fullRecord;
                int len = record - TagLength;
                await source.ReadExactlyAsync(buffer.AsMemory(0, record), ct).ConfigureAwait(false);
                aad[HeaderLength] = i == chunks - 1 ? (byte)1 : (byte)0;
                BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4, 8), (ulong)i);
                aes.Decrypt(nonce, buffer.AsSpan(0, len), buffer.AsSpan(len, TagLength), result.AsSpan(written, len), aad);
                written += len;
            }

            return result;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(result);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(fileKey);
        }
    }

    private static byte[] DeriveKey(byte[] dbKey, ReadOnlySpan<byte> salt, Guid objectId)
    {
        byte[] info = new byte[s_info.Length + 16];
        s_info.CopyTo(info, 0);
        _ = objectId.TryWriteBytes(info.AsSpan(s_info.Length));
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, dbKey, 32, salt.ToArray(), info);
    }
}
