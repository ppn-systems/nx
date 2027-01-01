// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers.Text;
using System.Text;
using Nalix.Codec.Security.Hashing;
using Nalix.Codec.Security.Primitives;
using Nalix.Environment.Random;
using Nx.Domain.Identifiers;

namespace Nx.Application.Identity.Sessions;

/// <summary>
/// Mints, derives and hashes (Keccak-256) opaque <c>nxs_</c> device session tokens using Nalix cryptography.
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
            return Encode(random);
        }
        finally
        {
            MemorySecurity.ZeroMemory(random);
        }
    }

    /// <summary>
    /// Derives the token that replaces <paramref name="previousToken"/> in the session <paramref name="sessionId"/>,
    /// <c>HmacKeccak256(key, session id || previous token)</c>, so that the same request can be answered again
    /// while only hashes are stored. <paramref name="previousToken"/> must have passed <see cref="TryHash"/>.
    /// </summary>
    internal static (string Token, byte[] TokenHash) Derive(byte[] key, DeviceSessionId sessionId, string previousToken)
    {
        const int SessionIdByteLength = 16;
        Span<byte> message = stackalloc byte[SessionIdByteLength + MaxTokenLength];
        Span<byte> mac = stackalloc byte[TokenByteLength];
        try
        {
            _ = sessionId.Value.TryWriteBytes(message);
            int tokenLength = Encoding.ASCII.GetBytes(previousToken.AsSpan().Trim(), message[SessionIdByteLength..]);
            HmacKeccak256.Compute(key, message[..(SessionIdByteLength + tokenLength)], mac);
            return Encode(mac);
        }
        finally
        {
            MemorySecurity.ZeroMemory(message);
            MemorySecurity.ZeroMemory(mac);
        }
    }

    private static (string Token, byte[] TokenHash) Encode(ReadOnlySpan<byte> secret)
    {
        string token = TokenPrefix + Base64Url.EncodeToString(secret);
        byte[] tokenBytes = Encoding.ASCII.GetBytes(token);
        try
        {
            return (token, Keccak256.HashData(tokenBytes));
        }
        finally
        {
            MemorySecurity.ZeroMemory(tokenBytes);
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
