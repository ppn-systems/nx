// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Security.Cryptography;
using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.UI.Tests.Protection;

/// <summary>Deterministic reversible protector: the payload is the XOR of the plaintext; envelopes of any other scheme decode but report an upgrade.</summary>
internal sealed class FakeProtector(SecretScheme scheme = SecretScheme.AesGcmWrapKey) : ISecretProtector
{
    /// <inheritdoc />
    public SecretScheme Scheme { get; } = scheme;

    /// <summary>Gets or sets a value indicating whether both operations throw <see cref="SecretStoreUnavailableException"/>.</summary>
    public bool Unavailable { get; set; }

    /// <summary>Gets or sets a value indicating whether <see cref="Protect"/> emits bytes that decode to different content.</summary>
    public bool CorruptOnProtect { get; set; }

    /// <summary>Gets how many times <see cref="Protect"/> ran.</summary>
    public int ProtectCalls { get; private set; }

    /// <inheritdoc />
    public byte[] Protect(byte[] plain, SecretPurpose purpose)
    {
        this.ThrowIfUnavailable();
        this.ProtectCalls++;
        byte[] payload = [.. plain.Select(static b => (byte)(b ^ 0x5A))];
        if (this.CorruptOnProtect && payload.Length > 0)
        {
            payload[^1] ^= 0xFF;
        }

        return SecretEnvelope.Write(this.Scheme, purpose, payload);
    }

    /// <inheritdoc />
    public byte[] Unprotect(byte[] stored, SecretPurpose purpose, out bool needsUpgrade)
    {
        this.ThrowIfUnavailable();
        if (SecretEnvelope.IsLegacyPlaintext(purpose, stored))
        {
            needsUpgrade = true;
            return (byte[])stored.Clone();
        }

        if (!SecretEnvelope.TryParse(stored, out SecretEnvelopeHeader header, out ReadOnlySpan<byte> payload) || header.Purpose != purpose)
        {
            throw new CryptographicException("not decodable");
        }

        needsUpgrade = header.Scheme != this.Scheme;
        return [.. payload.ToArray().Select(static b => (byte)(b ^ 0x5A))];
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="stored"/> needs no upgrade.</summary>
    /// <param name="stored">Stored bytes.</param>
    /// <param name="purpose">Purpose.</param>
    /// <returns>Whether the bytes are current.</returns>
    public bool IsCurrent(byte[] stored, SecretPurpose purpose)
    {
        _ = this.Unprotect(stored, purpose, out bool needsUpgrade);
        return !needsUpgrade;
    }

    private void ThrowIfUnavailable()
    {
        if (this.Unavailable)
        {
            throw new SecretStoreUnavailableException("fake protector unavailable");
        }
    }
}
