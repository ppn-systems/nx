// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Security.Cryptography;

namespace Nx.Socket.Trust;

/// <summary>
/// Formats and validates 32-byte X25519 server public keys and SSH-style SHA-256 fingerprints.
/// </summary>
public static class ServerKeyFingerprint
{
    /// <summary>Returns true when <paramref name="hexKey"/> is a valid 64-character hex X25519 key.</summary>
    public static bool IsValidHexKey32(string? hexKey)
    {
        if (string.IsNullOrWhiteSpace(hexKey))
        {
            return false;
        }

        string trimmed = hexKey.Trim();
        if (trimmed.Length != 64)
        {
            return false;
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            char c = trimmed[i];
            bool isHex = (c is >= '0' and <= '9')
                || (c is >= 'a' and <= 'f')
                || (c is >= 'A' and <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Computes an OpenSSH-style <c>SHA256:&lt;base64-unpadded&gt;</c> fingerprint from a 64-char hex X25519 key.
    /// </summary>
    public static string ComputeSshSha256(string publicKeyHex)
    {
        if (!IsValidHexKey32(publicKeyHex))
        {
            throw new ArgumentException("Public key must be 64 hex characters (32 bytes).", nameof(publicKeyHex));
        }

        byte[] raw = Convert.FromHexString(publicKeyHex.Trim());
        byte[] digest = SHA256.HashData(raw);
        string b64 = Convert.ToBase64String(digest).TrimEnd('=');
        return string.Create(CultureInfo.InvariantCulture, $"SHA256:{b64}");
    }

    /// <summary>Formats a shortened hex preview (<c>abcd1234…ef567890</c>).</summary>
    public static string FormatShortHex(string? publicKeyHex)
    {
        if (string.IsNullOrWhiteSpace(publicKeyHex))
        {
            return string.Empty;
        }

        string trimmed = publicKeyHex.Trim().ToLowerInvariant();
        if (trimmed.Length < 16)
        {
            return trimmed;
        }

        return string.Create(CultureInfo.InvariantCulture, $"{trimmed[..8]}…{trimmed[^8..]}");
    }
}
