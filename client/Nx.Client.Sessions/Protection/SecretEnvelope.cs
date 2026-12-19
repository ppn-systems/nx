// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Client.Sessions.Protection;

/// <summary>The fixed header of a <see cref="SecretEnvelope"/>.</summary>
/// <param name="Version">Envelope format version.</param>
/// <param name="Scheme">How the payload is wrapped.</param>
/// <param name="Purpose">What the payload is.</param>
public readonly record struct SecretEnvelopeHeader(byte Version, SecretScheme Scheme, SecretPurpose Purpose);

/// <summary>
/// Pure format of a protected secret on disk: <c>0x89 'N' 'X' 'S' | version | scheme | purpose | payload</c>.
/// The first byte cannot start JSON and cannot start a Windows DPAPI blob (<c>01 00 00 00</c>), and every envelope is longer
/// than 32 bytes, so the legacy forms (plaintext JSON, 32 raw key bytes, raw DPAPI) are told apart without a flag file.
/// </summary>
public static class SecretEnvelope
{
    /// <summary>The length of the fixed header in bytes.</summary>
    public const int HeaderLength = 7;

    /// <summary>The only envelope version written today.</summary>
    public const byte CurrentVersion = 1;

    private const int DatabaseKeyLength = 32;
    private static readonly byte[] s_magic = [0x89, (byte)'N', (byte)'X', (byte)'S'];

    /// <summary>Builds an envelope.</summary>
    /// <param name="scheme">The scheme that produced <paramref name="payload"/>.</param>
    /// <param name="purpose">What the payload is.</param>
    /// <param name="payload">The scheme-specific payload.</param>
    /// <returns>Header followed by payload.</returns>
    public static byte[] Write(SecretScheme scheme, SecretPurpose purpose, ReadOnlySpan<byte> payload)
    {
        byte[] result = new byte[HeaderLength + payload.Length];
        s_magic.CopyTo(result, 0);
        result[4] = CurrentVersion;
        result[5] = (byte)scheme;
        result[6] = (byte)purpose;
        payload.CopyTo(result.AsSpan(HeaderLength));
        return result;
    }

    /// <summary>Parses an envelope without copying the payload.</summary>
    /// <param name="bytes">The stored bytes.</param>
    /// <param name="header">The parsed header when this returns <see langword="true"/>.</param>
    /// <param name="payload">The payload slice when this returns <see langword="true"/>.</param>
    /// <returns><see langword="true"/> for a well-formed envelope of a known version with a non-empty payload.</returns>
    public static bool TryParse(ReadOnlySpan<byte> bytes, out SecretEnvelopeHeader header, out ReadOnlySpan<byte> payload)
    {
        header = default;
        payload = default;
        if (bytes.Length <= HeaderLength || !bytes[..4].SequenceEqual(s_magic) || bytes[4] != CurrentVersion)
        {
            return false;
        }

        header = new SecretEnvelopeHeader(bytes[4], (SecretScheme)bytes[5], (SecretPurpose)bytes[6]);
        payload = bytes[HeaderLength..];
        return true;
    }

    /// <summary>Returns the AES-GCM associated data for <paramref name="header"/>: the whole header, so purpose and scheme are authenticated.</summary>
    /// <param name="header">The envelope header.</param>
    /// <returns>A new array.</returns>
    public static byte[] AssociatedData(SecretEnvelopeHeader header)
        => [s_magic[0], s_magic[1], s_magic[2], s_magic[3], header.Version, (byte)header.Scheme, (byte)header.Purpose];

    /// <summary>Returns <see langword="true"/> when <paramref name="bytes"/> carry the envelope magic with a version newer than this build understands.</summary>
    /// <param name="bytes">The stored bytes.</param>
    /// <returns>Whether a newer app wrote them; such bytes must be left untouched.</returns>
    public static bool IsNewerVersion(ReadOnlySpan<byte> bytes)
        => bytes.Length > HeaderLength && bytes[..4].SequenceEqual(s_magic) && bytes[4] > CurrentVersion;

    /// <summary>Returns <see langword="true"/> when <paramref name="stored"/> is not an envelope (plaintext JSON or a raw DPAPI blob).</summary>
    /// <param name="stored">The stored vault bytes.</param>
    /// <returns>Whether the bytes are a pre-envelope vault.</returns>
    public static bool IsLegacyVault(ReadOnlySpan<byte> stored)
        => !TryParse(stored, out _, out _);

    /// <summary>Returns <see langword="true"/> when <paramref name="stored"/> is exactly 32 raw bytes, or is not an envelope (a raw DPAPI blob).</summary>
    /// <param name="stored">The stored database key bytes.</param>
    /// <returns>Whether the bytes are a pre-envelope database key.</returns>
    public static bool IsLegacyDatabaseKey(ReadOnlySpan<byte> stored)
        => stored.Length == DatabaseKeyLength || !TryParse(stored, out _, out _);

    /// <summary>Returns <see langword="true"/> when <paramref name="stored"/> is the unwrapped legacy form: JSON text for the vault, 32 raw bytes for a key.</summary>
    /// <param name="purpose">What the bytes should be.</param>
    /// <param name="stored">The stored bytes.</param>
    /// <returns>Whether the bytes are legacy plaintext.</returns>
    public static bool IsLegacyPlaintext(SecretPurpose purpose, ReadOnlySpan<byte> stored)
        => purpose == SecretPurpose.DatabaseKey ? stored.Length == DatabaseKeyLength : stored.Length > 0 && stored[0] == (byte)'{';
}
