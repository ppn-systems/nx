// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Globalization;

namespace Nx.Contracts.Common.Server;

/// <summary>
/// Formats a server X25519 public key as the grouped verification code shown to users during trust confirmation.
/// This is the single implementation shared by the app and the admin portal.
/// </summary>
public static class ServerKeyFingerprint
{
    private const int CodeLength = 24;
    private const int GroupLength = 4;

    /// <summary>Formats <paramref name="publicKeyHex"/> as six dash-separated groups of four upper-case hex characters.</summary>
    /// <param name="publicKeyHex">Server public key as hexadecimal text.</param>
    /// <returns>The code; empty for blank input; the upper-cased text when shorter than 24 characters.</returns>
    public static string Format(string? publicKeyHex)
    {
        if (string.IsNullOrWhiteSpace(publicKeyHex))
        {
            return string.Empty;
        }

        string upper = publicKeyHex.Trim().ToUpperInvariant();
        return upper.Length < CodeLength
            ? upper
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{upper[..GroupLength]}-{upper[4..8]}-{upper[8..12]}-{upper[12..16]}-{upper[16..20]}-{upper[20..CodeLength]}");
    }
}
