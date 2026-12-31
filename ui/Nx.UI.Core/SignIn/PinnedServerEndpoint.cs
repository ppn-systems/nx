// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nx.Contracts.Common.Server;

namespace Nx.UI.Core.Models;

/// <summary>
/// Pinned WebSocket server endpoint ready for authentication.
/// </summary>
[SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Client endpoint record stores WebSocket URL string.")]
public sealed record PinnedServerEndpoint
{
    /// <summary>Canonical host identity (<c>host:port</c>).</summary>
    public required string HostKey { get; init; }

    /// <summary>Normalized WebSocket endpoint URL (<c>wss://...</c> or loopback <c>ws://...</c>).</summary>
    public required string WebSocketUrl { get; init; }

    /// <summary>Pinned 64-char hex X25519 public key.</summary>
    public required string ServerPublicKeyHex { get; init; }

    /// <summary>Clean hostname for UI display (strips default <c>:443</c> and <c>:80</c> ports).</summary>
    public string DisplayHost
    {
        get
        {
            if (string.IsNullOrWhiteSpace(this.HostKey))
            {
                return string.Empty;
            }

            string trimmed = this.HostKey.Trim();
            if (trimmed.EndsWith(":443", StringComparison.Ordinal))
            {
                return trimmed[..^4];
            }

            return trimmed.EndsWith(":80", StringComparison.Ordinal)
                ? trimmed[..^3]
                : trimmed;
        }
    }

    /// <summary>Friendly grouped verification code for first-time server confirmation.</summary>
    public string VerificationCode => ServerKeyFingerprint.Format(this.ServerPublicKeyHex);
}
