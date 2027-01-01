// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using Nx.Shell.Platform.Protection.Abstractions.Abstractions;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// <see cref="SecretScheme.AesGcmWrapKey"/>: AES-256-GCM under a wrap key from an <see cref="IWrapKeyStore"/>.
/// Payload: <c>keySource(1) | nonce(12) | ciphertext | tag(16)</c>; the header and key source are authenticated.
/// A blob written with one key source is never decoded with another, and a missing wrap key is never regenerated
/// while protected data exists.
/// </summary>
internal sealed class WrapKeySecretProtector : ISecretProtector
{
    /// <summary>Key source tag: the key lives in the OS store (Keychain, Secret Service).</summary>
    internal const byte OsStoreSource = 1;

    /// <summary>Key source tag: the key lives in an owner-only file.</summary>
    internal const byte FileSource = 2;

    private const int NonceLength = 12;
    private const int TagLength = 16;

    private readonly IWrapKeyStore _store;
    private readonly byte _keySource;
    private readonly Func<bool> _protectedDataExists;

    /// <summary>Initializes a new <see cref="WrapKeySecretProtector"/>.</summary>
    /// <param name="store">Where the wrap key lives.</param>
    /// <param name="keySource">The key source tag written into and required of every blob.</param>
    /// <param name="protectedDataExists">Returns <see langword="true"/> when wrap-key-protected data already exists, which forbids creating a key.</param>
    public WrapKeySecretProtector(IWrapKeyStore store, byte keySource, Func<bool> protectedDataExists)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(protectedDataExists);
        _store = store;
        _keySource = keySource;
        _protectedDataExists = protectedDataExists;
    }

    /// <inheritdoc />
    public SecretScheme Scheme => SecretScheme.AesGcmWrapKey;

    /// <inheritdoc />
    public byte[] Protect(byte[] plain, SecretPurpose purpose)
    {
        ArgumentNullException.ThrowIfNull(plain);
        RequireAesGcm();
        byte[] key = this.GetKeyForWrite();
        byte[] payload = new byte[1 + NonceLength + plain.Length + TagLength];
        try
        {
            payload[0] = _keySource;
            Span<byte> nonce = payload.AsSpan(1, NonceLength);
            RandomNumberGenerator.Fill(nonce);
            Span<byte> cipher = payload.AsSpan(1 + NonceLength, plain.Length);
            Span<byte> tag = payload.AsSpan(1 + NonceLength + plain.Length, TagLength);
            byte[] aad = this.AssociatedData(new SecretEnvelopeHeader(SecretEnvelope.CurrentVersion, SecretScheme.AesGcmWrapKey, purpose));
            using AesGcm aes = new(key, TagLength);
            aes.Encrypt(nonce, plain, cipher, tag, aad);
            return SecretEnvelope.Write(SecretScheme.AesGcmWrapKey, purpose, payload);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(payload);
        }
    }

    /// <inheritdoc />
    public byte[] Unprotect(byte[] stored, SecretPurpose purpose, out bool needsUpgrade)
    {
        ArgumentNullException.ThrowIfNull(stored);
        RequireAesGcm();
        needsUpgrade = false;
        if (!SecretEnvelope.TryParse(stored, out SecretEnvelopeHeader header, out ReadOnlySpan<byte> payload))
        {
            throw new CryptographicException("The stored secret is not an envelope.");
        }

        if (header.Scheme != SecretScheme.AesGcmWrapKey || header.Purpose != purpose)
        {
            throw new CryptographicException("The stored secret has a different scheme or purpose.");
        }

        if (payload.Length < 1 + NonceLength + TagLength || payload[0] != _keySource)
        {
            throw new CryptographicException("The stored secret was written with a different key source.");
        }

        if (!_store.TryGetKey(out byte[]? key) || key is null)
        {
            throw new SecretKeyLostException("The wrap key is absent; it is never regenerated over existing data.");
        }

        byte[] plain = new byte[payload.Length - 1 - NonceLength - TagLength];
        try
        {
            ReadOnlySpan<byte> nonce = payload.Slice(1, NonceLength);
            ReadOnlySpan<byte> cipher = payload.Slice(1 + NonceLength, plain.Length);
            ReadOnlySpan<byte> tag = payload.Slice(1 + NonceLength + plain.Length, TagLength);
            using AesGcm aes = new(key, TagLength);
            aes.Decrypt(nonce, cipher, tag, plain, this.AssociatedData(header));
            return plain;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plain);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static void RequireAesGcm()
    {
        if (!AesGcm.IsSupported)
        {
            throw new PlatformNotSupportedException("AES-GCM is not supported on this platform.");
        }
    }

    private byte[] GetKeyForWrite()
    {
        if (_store.TryGetKey(out byte[]? existing) && existing is not null)
        {
            return existing;
        }

        // Creation is allowed only when no wrap-key-protected blob exists; otherwise a lost key would orphan that data.
        if (_protectedDataExists())
        {
            throw new SecretKeyLostException("The wrap key is absent while protected data exists; no key was created.");
        }

        return _store.CreateKey();
    }

    private byte[] AssociatedData(SecretEnvelopeHeader header)
    {
        byte[] baseData = SecretEnvelope.AssociatedData(header);
        byte[] aad = new byte[baseData.Length + 1];
        baseData.CopyTo(aad, 0);
        aad[^1] = _keySource;
        return aad;
    }
}
