// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Nx.Contracts.Common.Discovery;

/// <summary>
/// Public server discovery document served at <c>GET /.well-known/nx-chat</c> by <c>Nx.Sidecar</c>
/// for the client "choose server" screen.
/// </summary>
public sealed class ServerDiscoveryDocument
{
    /// <summary>Unique identifier of this Nx server instance issued by the tenant registry.</summary>
    [JsonPropertyName("serverId")]
    public Guid ServerId { get; set; }

    /// <summary>Display name of the organization or server shown on the server picker.</summary>
    [JsonPropertyName("serverName")]
    public string ServerName { get; set; } = string.Empty;

    /// <summary>Optional HTTPS logo URL for the server.</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "JSON discovery DTO serialized with System.Text.Json source generation.")]
    [JsonPropertyName("logoUrl")]
    public string? LogoUrl { get; set; }

    /// <summary>Application wire protocol version required by this server (<see cref="WireProtocol.Version"/>).</summary>
    [JsonPropertyName("wireProtocolVersion")]
    public ushort WireProtocolVersion { get; set; } = WireProtocol.Version;

    /// <summary>Realtime WebSocket endpoint URL (e.g. <c>wss://chat.example.com/ws/</c>).</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "JSON discovery DTO serialized with System.Text.Json source generation.")]
    [JsonPropertyName("webSocketUrl")]
    public string WebSocketUrl { get; set; } = string.Empty;

    /// <summary>Hex-encoded 32-byte X25519 server public key (64 hex chars) pinned by the client.</summary>
    [JsonPropertyName("serverPublicKeyHex")]
    public string ServerPublicKeyHex { get; set; } = string.Empty;

    /// <summary>Enabled authentication providers (e.g. <c>google</c>, <c>entra</c>).</summary>
    [JsonPropertyName("authProviders")]
    public string[] AuthProviders { get; set; } = [];

    /// <summary>Server activation proof token verified by clients during server registration.</summary>
    [JsonPropertyName("activationToken")]
    public string ActivationToken { get; set; } = string.Empty;
}
