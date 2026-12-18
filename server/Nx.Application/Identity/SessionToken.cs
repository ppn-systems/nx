// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Nalix.Environment.Random;

namespace Nx.Application.Identity;

/// <summary>
/// Mints and hashes (Keccak-256) opaque <c>nxs_</c> device session tokens using Nalix cryptography.
/// </summary>
public static class SessionToken
{
    /// <summary>Prefix applied to all Nx opaque device session tokens for secret scanning.</summary>
    public const string TokenPrefix = "nxs_";

    private const int TokenByteLength = 32;
    private const int MinTokenLength = 40;
    private const int MaxTokenLength = 128;

    /// <summary>Mints a new CSPRNG <c>nxs_</c> token together with its Keccak-256 hash.</summary>
    public static (string Token, byte[] TokenHash) Mint()
    {
        Span<byte> random = stackalloc byte[TokenByteLength];
        try
        {
            Csprng.Fill(random);

            string encoded = Convert.ToBase64String(random)
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');

            string token = TokenPrefix + encoded;
            byte[] hash = Keccak256.HashData(Encoding.ASCII.GetBytes(token));
            return (token, hash);
        }
        finally
        {
            MemorySecurity.ZeroMemory(random);
        }
    }

    /// <summary>Validates the <c>nxs_</c> format and computes the Keccak-256 hash of <paramref name="rawToken"/>.</summary>
    public static bool TryHash(string? rawToken, out byte[] hash)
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

        hash = Keccak256.HashData(Encoding.ASCII.GetBytes(trimmed));
        return true;
    }
}
