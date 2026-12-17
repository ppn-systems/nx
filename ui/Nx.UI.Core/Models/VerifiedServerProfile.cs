// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.UI.Core.Models;

/// <summary>
/// Server discovery identity verified against Tenant Registry activation signature and X25519 key pinning.
/// </summary>
public sealed record VerifiedServerProfile
{
    /// <summary>Stable server identifier issued by Tenant Registry.</summary>
    public required string ServerId { get; init; }

    /// <summary>Human-readable server or organization display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Normalized discovery origin URL.</summary>
    public required string OriginUrl { get; init; }

    /// <summary>Nalix WebSocket endpoint (<c>wss://...</c> or dev <c>ws://...</c>).</summary>
    public required string WebSocketUrl { get; init; }

    /// <summary>Pinned X25519 server public key (64-character lowercase hex).</summary>
    public required string ServerPublicKeyHex { get; init; }

    /// <summary>Deployment mode (<c>saas</c> or <c>selfhost</c>).</summary>
    public string Deployment { get; init; } = "saas";

    /// <summary>UTC timestamp when the server identity was verified.</summary>
    public DateTimeOffset VerifiedAtUtc { get; init; }
}
