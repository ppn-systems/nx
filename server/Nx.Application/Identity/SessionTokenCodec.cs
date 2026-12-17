// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Security.Cryptography;
using System.Text;

namespace Nx.Application.Identity;

/// <summary>
/// Mints, hashes, and constant-time compares opaque <c>nxs_</c> device session tokens.
/// </summary>
public static class SessionTokenCodec
{
    /// <summary>Prefix applied to all Nx opaque device session tokens for secret scanning.</summary>
    public const string TokenPrefix = "nxs_";

    private const int TokenByteLength = 32;
    private const int MinTokenLength = 40;
    private const int MaxTokenLength = 128;

    /// <summary>Mints a new CSPRNG <c>nxs_</c> token together with its SHA-256 hash.</summary>
    public static (string Token, byte[] TokenHash) MintToken()
    {
        Span<byte> random = stackalloc byte[TokenByteLength];
        RandomNumberGenerator.Fill(random);

        string encoded = Convert.ToBase64String(random)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

        string token = TokenPrefix + encoded;
        byte[] hash = SHA256.HashData(Encoding.ASCII.GetBytes(token));
        return (token, hash);
    }

    /// <summary>
    /// Validates the <c>nxs_</c> prefix and computes the SHA-256 hash of <paramref name="rawToken"/>.
    /// </summary>
    public static bool TryHashToken(string? rawToken, out byte[] hash)
    {
        hash = [];
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return false;
        }

        string trimmed = rawToken.Trim();
        if (trimmed.Length is < MinTokenLength or > MaxTokenLength
            || !trimmed.StartsWith(TokenPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        for (int i = 0; i < trimmed.Length; i++)
        {
            if (trimmed[i] > 0x7F)
            {
                return false;
            }
        }

        hash = SHA256.HashData(Encoding.ASCII.GetBytes(trimmed));
        return true;
    }

    /// <summary>Compares two SHA-256 token hashes in constant time.</summary>
    public static bool HashesEqual(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        => left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
}
