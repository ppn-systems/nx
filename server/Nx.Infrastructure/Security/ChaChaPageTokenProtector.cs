// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using Nalix.Codec.Security.Aead;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Nalix.Environment.Random;
using Nx.Abstractions.Omnichannel;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Security;

/// <summary>
/// Encrypts Facebook Page access tokens with Nalix ChaCha20-Poly1305. The working key is
/// <c>HmacKeccak256(NX_PAGE_TOKEN_KEY, "nx:facebook-page-token:v1")</c> so the master key is never used directly.
/// Blob layout: <c>0x01 || nonce(12) || tag(16) || ciphertext</c>; associated data binds organization and account.
/// </summary>
public sealed class ChaChaPageTokenProtector : IPageTokenProtector, IDisposable
{
    private const byte Version = 0x01;
    private const int KeyLength = 32;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int HeaderLength = 1 + NonceLength + TagLength;

    private static readonly byte[] s_keyLabel = Encoding.UTF8.GetBytes("nx:facebook-page-token:v1");

    private readonly byte[] _key;
    private bool _disposed;

    private ChaChaPageTokenProtector(byte[] key) => _key = key;

    /// <summary>Creates a protector from the base64 master key; returns <see langword="false"/> unless it decodes to exactly 32 bytes.</summary>
    public static bool TryCreate(string? base64MasterKey, out ChaChaPageTokenProtector? protector)
    {
        protector = null;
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
            HmacKeccak256.Compute(master.AsSpan(0, KeyLength), s_keyLabel, key);
            protector = new ChaChaPageTokenProtector(key);
            return true;
        }
        finally
        {
            MemorySecurity.ZeroMemory(master);
        }
    }

    /// <inheritdoc />
    public byte[] Protect(OrganizationId organizationId, Guid channelAccountId, string pageAccessToken)
    {
        ArgumentNullException.ThrowIfNull(pageAccessToken);
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] plaintext = Encoding.UTF8.GetBytes(pageAccessToken);
        try
        {
            byte[] blob = new byte[HeaderLength + plaintext.Length];
            blob[0] = Version;
            Span<byte> nonce = blob.AsSpan(1, NonceLength);
            Csprng.Fill(nonce);
            _ = ChaCha20Poly1305.Encrypt(
                _key,
                nonce,
                plaintext,
                AssociatedData(organizationId, channelAccountId),
                blob.AsSpan(HeaderLength),
                blob.AsSpan(1 + NonceLength, TagLength));
            return blob;
        }
        finally
        {
            MemorySecurity.ZeroMemory(plaintext);
        }
    }

    /// <inheritdoc />
    public bool TryUnprotect(OrganizationId organizationId, Guid channelAccountId, ReadOnlySpan<byte> blob, out string? pageAccessToken)
    {
        pageAccessToken = null;
        if (_disposed || blob.Length <= HeaderLength || blob[0] != Version)
        {
            return false;
        }

        byte[] plaintext = new byte[blob.Length - HeaderLength];
        try
        {
            int result = ChaCha20Poly1305.Decrypt(
                _key,
                blob.Slice(1, NonceLength),
                blob[HeaderLength..],
                AssociatedData(organizationId, channelAccountId),
                blob.Slice(1 + NonceLength, TagLength),
                plaintext);
            if (result != plaintext.Length)
            {
                return false;
            }

            pageAccessToken = Encoding.UTF8.GetString(plaintext);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
        {
            return false;
        }
        finally
        {
            MemorySecurity.ZeroMemory(plaintext);
        }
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

    private static byte[] AssociatedData(OrganizationId organizationId, Guid channelAccountId)
        => Encoding.UTF8.GetBytes(string.Concat("nx-facebook-page-token:v1:", organizationId.Value.ToString("D"), ":", channelAccountId.ToString("D")));
}
