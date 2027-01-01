// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using System.Text;

namespace Nx.UI.Storage.LocalStore.ScopeKeys;

/// <summary>
/// The data key of an account sealed with the value the server keeps for the member:
/// <c>magic | nonce | ciphertext | tag</c>, AES-256-GCM under a key derived from that value for this scope.
/// </summary>
internal static class LocalDataKeySeal
{
    /// <summary>Length of the server's value.</summary>
    public const int ShareLength = 32;

    private const int KeyLength = 32;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int SealedLength = 4 + NonceLength + KeyLength + TagLength;

    private static ReadOnlySpan<byte> Magic => "NXK2"u8;

    public static bool IsSealed(ReadOnlySpan<byte> payload)
        => payload.Length == SealedLength && payload.StartsWith(Magic);

    public static byte[] Seal(ReadOnlySpan<byte> dataKey, ReadOnlySpan<byte> share, string scopeKey)
    {
        byte[] result = new byte[SealedLength];
        Magic.CopyTo(result);
        Span<byte> nonce = result.AsSpan(Magic.Length, NonceLength);
        RandomNumberGenerator.Fill(nonce);
        Span<byte> wrapping = stackalloc byte[KeyLength];
        try
        {
            byte[] scope = Derive(share, scopeKey, wrapping);
            using AesGcm aes = new(wrapping, TagLength);
            aes.Encrypt(nonce, dataKey, result.AsSpan(Magic.Length + NonceLength, KeyLength), result.AsSpan(SealedLength - TagLength), scope);
            return result;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrapping);
        }
    }

    /// <exception cref="CryptographicException">The value does not open these bytes.</exception>
    public static byte[] Open(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> share, string scopeKey)
    {
        if (!IsSealed(payload))
        {
            throw new CryptographicException("The database key file has an unexpected form.");
        }

        byte[] dataKey = new byte[KeyLength];
        Span<byte> wrapping = stackalloc byte[KeyLength];
        try
        {
            byte[] scope = Derive(share, scopeKey, wrapping);
            using AesGcm aes = new(wrapping, TagLength);
            aes.Decrypt(payload.Slice(Magic.Length, NonceLength), payload.Slice(Magic.Length + NonceLength, KeyLength), payload[^TagLength..], dataKey, scope);
            return dataKey;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(dataKey);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(wrapping);
        }
    }

    // The scope is in the derivation and in the authenticated data: a file never opens for another account.
    private static byte[] Derive(ReadOnlySpan<byte> share, string scopeKey, Span<byte> wrapping)
    {
        byte[] info = Encoding.UTF8.GetBytes("Nx.local-data.v1:" + scopeKey);
        HKDF.DeriveKey(HashAlgorithmName.SHA256, share, wrapping, salt: default, info);
        return info;
    }
}
