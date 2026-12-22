// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Nx.Domain.Identifiers;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Security;

/// <summary>Raised when stored session material cannot be decrypted or parsed (wrong key, tampering, wrong account).</summary>
internal sealed class SessionMaterialUnreadableException : Exception
{
    public SessionMaterialUnreadableException()
        : base("Stored Zalo session material is unreadable.")
    {
    }
}

/// <summary>
/// AES-256-GCM protection of <see cref="ZaloSessionMaterial"/>. Blob = 0x01 ‖ 12-byte nonce ‖ 16-byte tag ‖ ciphertext,
/// bound to (organization, channel account) through the associated data so a blob cannot be moved between accounts.
/// </summary>
internal sealed class SessionMaterialProtector : IDisposable
{
    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 1 + NonceSize + TagSize;

    // AesGcm instances are not thread-safe (one native cipher context each), so one is created per call from this key.
    private readonly byte[] _key;
    private volatile bool _disposed;

    public SessionMaterialProtector(ReadOnlySpan<byte> key)
    {
        if (key.Length != 32)
        {
            throw new ArgumentException("The session material key must be exactly 32 bytes.", nameof(key));
        }

        _key = key.ToArray();
    }

    public byte[] Protect(OrganizationId organizationId, Guid channelAccountId, ZaloSessionMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        byte[] key = this.CopyKey();
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(material, ZaloJsonContext.Default.ZaloSessionMaterial);
        try
        {
            byte[] blob = new byte[HeaderSize + plaintext.Length];
            blob[0] = Version;
            Span<byte> nonce = blob.AsSpan(1, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            using AesGcm aes = new(key, TagSize);
            aes.Encrypt(
                nonce,
                plaintext,
                blob.AsSpan(HeaderSize),
                blob.AsSpan(1 + NonceSize, TagSize),
                AssociatedData(organizationId, channelAccountId));
            return blob;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public ZaloSessionMaterial Unprotect(OrganizationId organizationId, Guid channelAccountId, ReadOnlySpan<byte> blob)
    {
        if (blob.Length <= HeaderSize || blob[0] != Version)
        {
            throw new SessionMaterialUnreadableException();
        }

        byte[] key = this.CopyKey();
        byte[] plaintext = new byte[blob.Length - HeaderSize];
        try
        {
            using AesGcm aes = new(key, TagSize);
            aes.Decrypt(
                blob.Slice(1, NonceSize),
                blob[HeaderSize..],
                blob.Slice(1 + NonceSize, TagSize),
                plaintext,
                AssociatedData(organizationId, channelAccountId));

            return JsonSerializer.Deserialize(plaintext, ZaloJsonContext.Default.ZaloSessionMaterial)
                ?? throw new SessionMaterialUnreadableException();
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            throw new SessionMaterialUnreadableException();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(_key);
    }

    // Dispose sets the flag before zeroing the stored key, so a copy that finished while the flag was still clear
    // is a complete key; a flag seen after the copy means the copy may be partly zeroed and is discarded.
    private byte[] CopyKey()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        byte[] key = (byte[])_key.Clone();
        if (_disposed)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new ObjectDisposedException(nameof(SessionMaterialProtector));
        }

        return key;
    }

    private static byte[] AssociatedData(OrganizationId organizationId, Guid channelAccountId)
        => Encoding.UTF8.GetBytes($"nx-zalo-session:v1:{organizationId.Value:D}:{channelAccountId:D}");
}
