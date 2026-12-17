// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Security;

/// <summary>
/// Mints, hashes, and constant-time compares opaque <c>nxs_</c> device session tokens.
/// </summary>
public interface ISessionTokenCodec
{
    /// <summary>Mints a new CSPRNG <c>nxs_</c> token together with its cryptographic hash.</summary>
    (string Token, byte[] TokenHash) MintToken();

    /// <summary>
    /// Validates the <c>nxs_</c> prefix and computes the cryptographic hash of <paramref name="rawToken"/>.
    /// </summary>
    bool TryHashToken(string? rawToken, out byte[] hash);

    /// <summary>Compares two token hashes in constant time.</summary>
    bool HashesEqual(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right);
}
