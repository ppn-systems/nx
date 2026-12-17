// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;

namespace Nx.Contracts.Common.Activation;

/// <summary>
/// Canonical server activation proof payload signed with ECDSA P-256 and embedded in
/// <c>ServerDiscoveryDocument.ActivationToken</c>.
/// </summary>
public sealed record ServerActivationProofPayload
{
    /// <summary>Proof schema version.</summary>
    public int Version { get; init; } = 1;

    /// <summary>Unique identifier of the activated Nx server.</summary>
    public Guid ServerId { get; init; }

    /// <summary>Optional tenant registry organization ID (null for shared SaaS nodes).</summary>
    public string? RegistryOrganizationId { get; init; }

    /// <summary>Public hostname bound to this server activation.</summary>
    public string PublicHostname { get; init; } = string.Empty;

    /// <summary>Hex-encoded 32-byte X25519 server public key pinned by clients.</summary>
    public string ServerPublicKeyHex { get; init; } = string.Empty;

    /// <summary>Realtime WebSocket endpoint URL bound to this activation.</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "JSON activation proof payload serialized with System.Text.Json source generation.")]
    public string WebSocketUrl { get; init; } = string.Empty;

    /// <summary>Application wire protocol version bound to this activation.</summary>
    public ushort WireProtocolVersion { get; init; } = WireProtocol.Version;

    /// <summary>Activation validity start timestamp in Unix seconds (UTC).</summary>
    public long NotBeforeUnixSeconds { get; init; }

    /// <summary>Activation expiration timestamp in Unix seconds (UTC).</summary>
    public long NotAfterUnixSeconds { get; init; }

    /// <summary>Identifier of the tenant registry root signing key used to sign this proof.</summary>
    public string KeyId { get; init; } = string.Empty;
}
