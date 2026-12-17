// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Text;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Nalix.Environment.Random;
using Nx.Abstractions.Security;

namespace Nx.Infrastructure.Security;

/// <summary>
/// Mints, hashes (Keccak-256), and constant-time compares opaque <c>nxs_</c> device session tokens
/// using Nalix <see cref="Csprng"/>, <see cref="Keccak256"/>, and <see cref="BitwiseOperations"/>.
/// </summary>
public sealed class SessionTokenCodec : ISessionTokenCodec
{
    /// <summary>Prefix applied to all Nx opaque device session tokens for secret scanning.</summary>
    public const string TokenPrefix = "nxs_";

    private const int TokenByteLength = 32;
    private const int MinTokenLength = 40;
    private const int MaxTokenLength = 128;

    /// <inheritdoc />
    public (string Token, byte[] TokenHash) MintToken()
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

    /// <inheritdoc />
    public bool TryHashToken(string? rawToken, out byte[] hash)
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

    /// <inheritdoc />
    public bool HashesEqual(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        => left.Length == right.Length && BitwiseOperations.FixedTimeEquals(left, right);
}
