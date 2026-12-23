// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using Nalix.Codec.Security.Aead;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Nalix.Environment.Random;

namespace Nx.Infrastructure.Security;

/// <summary>
/// The Nalix ChaCha20-Poly1305 envelope of the secrets one process writes and another reads. The working key is
/// <c>HmacKeccak256(master, label)</c> so the master key is never used directly. Blob layout:
/// <c>0x01 || nonce(12) || tag(16) || ciphertext</c>.
/// </summary>
internal sealed class ChaChaSecretBox : IDisposable
{
    private const byte Version = 0x01;
    private const int KeyLength = 32;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int HeaderLength = 1 + NonceLength + TagLength;

    private readonly byte[] _key;
    private bool _disposed;

    private ChaChaSecretBox(byte[] key) => _key = key;

    /// <summary>Creates a box from the base64 master key; <see langword="false"/> unless it decodes to exactly 32 bytes.</summary>
    public static bool TryCreate(string? base64MasterKey, string label, out ChaChaSecretBox? box)
    {
        box = null;
        if (string.IsNullOrWhiteSpace(base64MasterKey))
        {
            return false;
        }

        byte[] master = new byte[KeyLength + 1];
        try
        {
            if (!Convert.TryFromBase64String(base64MasterKey.Trim(), master, out int written) || written != KeyLength)
            {
                return false;
            }

            byte[] key = new byte[KeyLength];
            HmacKeccak256.Compute(master.AsSpan(0, KeyLength), Encoding.UTF8.GetBytes(label), key);
            box = new ChaChaSecretBox(key);
            return true;
        }
        finally
        {
            MemorySecurity.ZeroMemory(master);
        }
    }

    /// <summary>Encrypts <paramref name="plaintext"/> bound to <paramref name="associatedData"/>.</summary>
    public byte[] Protect(ReadOnlySpan<byte> plaintext, byte[] associatedData)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] blob = new byte[HeaderLength + plaintext.Length];
        blob[0] = Version;
        Span<byte> nonce = blob.AsSpan(1, NonceLength);
        Csprng.Fill(nonce);
        _ = ChaCha20Poly1305.Encrypt(
            _key,
            nonce,
            plaintext,
            associatedData,
            blob.AsSpan(HeaderLength),
            blob.AsSpan(1 + NonceLength, TagLength));
        return blob;
    }

    /// <summary>Decrypts into a new array the caller zeroes; <see langword="null"/> when the blob cannot be read.</summary>
    public byte[]? Unprotect(ReadOnlySpan<byte> blob, byte[] associatedData)
    {
        if (_disposed || blob.Length <= HeaderLength || blob[0] != Version)
        {
            return null;
        }

        byte[] plaintext = new byte[blob.Length - HeaderLength];
        try
        {
            int result = ChaCha20Poly1305.Decrypt(
                _key,
                blob.Slice(1, NonceLength),
                blob[HeaderLength..],
                associatedData,
                blob.Slice(1 + NonceLength, TagLength),
                plaintext);
            if (result == plaintext.Length)
            {
                return plaintext;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
        {
            // A blob of another key or binding reads like a damaged one.
        }

        MemorySecurity.ZeroMemory(plaintext);
        return null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            MemorySecurity.ZeroMemory(_key);
        }
    }
}
