// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using Nx.Client.Sessions.Abstractions;
using Nx.Client.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// Writes with one protector and reads every envelope by dispatching on (scheme, key source) to the protector that owns it,
/// plus the legacy pre-envelope forms (plaintext JSON, 32 raw key bytes, raw DPAPI). A scheme with no protector on this OS
/// (for example an Android blob read on Windows) is a permanent <see cref="CryptographicException"/>, never an "unavailable".
/// </summary>
internal sealed class EnvelopeSecretProtector : ISecretProtector
{
    private readonly ISecretProtector _writer;
    private readonly ISecretProtector? _legacyDpapi;
    private readonly Dictionary<(SecretScheme Scheme, byte KeySource), ISecretProtector> _readers = [];

    /// <summary>Initializes a new <see cref="EnvelopeSecretProtector"/>.</summary>
    /// <param name="writer">The protector used for every write.</param>
    /// <param name="legacyDpapi">Decodes legacy raw DPAPI blobs; <see langword="null"/> off Windows.</param>
    public EnvelopeSecretProtector(ISecretProtector writer, ISecretProtector? legacyDpapi)
    {
        ArgumentNullException.ThrowIfNull(writer);
        _writer = writer;
        _legacyDpapi = legacyDpapi;
    }

    /// <inheritdoc />
    public SecretScheme Scheme => _writer.Scheme;

    /// <summary>Registers the protector that reads envelopes of <paramref name="scheme"/> and <paramref name="keySource"/> (0 for schemes without a key source).</summary>
    /// <param name="scheme">The envelope scheme.</param>
    /// <param name="keySource">The key source tag, or 0.</param>
    /// <param name="reader">The protector that decodes it.</param>
    /// <returns>This instance.</returns>
    public EnvelopeSecretProtector WithReader(SecretScheme scheme, byte keySource, ISecretProtector reader)
    {
        _readers[(scheme, keySource)] = reader;
        return this;
    }

    /// <inheritdoc />
    public byte[] Protect(byte[] plain, SecretPurpose purpose) => _writer.Protect(plain, purpose);

    /// <inheritdoc />
    public byte[] Unprotect(byte[] stored, SecretPurpose purpose, out bool needsUpgrade)
    {
        ArgumentNullException.ThrowIfNull(stored);
        bool isKeyPlaintext = purpose == SecretPurpose.DatabaseKey && stored.Length == 32;
        if (!isKeyPlaintext && SecretEnvelope.TryParse(stored, out SecretEnvelopeHeader header, out ReadOnlySpan<byte> payload))
        {
            if (header.Purpose != purpose)
            {
                throw new CryptographicException("The stored secret has a different purpose.");
            }

            byte keySource = header.Scheme == SecretScheme.AesGcmWrapKey ? payload[0] : (byte)0;
            if (!_readers.TryGetValue((header.Scheme, keySource), out ISecretProtector? reader))
            {
                throw new CryptographicException("The stored secret uses a scheme that is not available on this platform.");
            }

            byte[] plain = reader.Unprotect(stored, purpose, out bool readerUpgrade);
            needsUpgrade = readerUpgrade || !ReferenceEquals(reader, _writer);
            return plain;
        }

        if (isKeyPlaintext || SecretEnvelope.IsLegacyPlaintext(purpose, stored))
        {
            needsUpgrade = true;
            return (byte[])stored.Clone();
        }

        if (_legacyDpapi is null)
        {
            throw new CryptographicException("The stored secret is not in a format this platform can read.");
        }

        byte[] legacy = _legacyDpapi.Unprotect(stored, purpose, out _);
        needsUpgrade = true;
        return legacy;
    }
}
