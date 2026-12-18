// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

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
    public string VerificationCode
    {
        get
        {
            if (string.IsNullOrWhiteSpace(this.ServerPublicKeyHex))
            {
                return string.Empty;
            }

            string upper = this.ServerPublicKeyHex.Trim().ToUpperInvariant();
            return upper.Length < 24
                ? upper
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{upper[..4]}-{upper[4..8]}-{upper[8..12]}-{upper[12..16]}-{upper[16..20]}-{upper[20..24]}");
        }
    }

    /// <summary>Shortened hex preview (<c>abcd1234…ef567890</c>) for UI display.</summary>
    public string ShortPublicKeyHex
    {
        get
        {
            if (string.IsNullOrWhiteSpace(this.ServerPublicKeyHex))
            {
                return string.Empty;
            }

            string trimmed = this.ServerPublicKeyHex.Trim().ToLowerInvariant();
            return trimmed.Length < 16
                ? trimmed
                : string.Create(CultureInfo.InvariantCulture, $"{trimmed[..8]}…{trimmed[^8..]}");
        }
    }
}
