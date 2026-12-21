// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Socket.Trust;

namespace Nx.Web.ViewModels.Configuration;

/// <summary>
/// Server connection settings read from <c>appsettings.json</c>.
/// The X25519 public key is optional: when configured it is pinned and wins; when empty the user confirms the
/// server key through the TOFU flow (see <c>ServerTrust</c>). A non-empty but malformed key is a configuration error.
/// </summary>
public sealed class ServerOptions
{
    private const int PublicKeyHexLength = 64;

    /// <summary>Gets or sets the Nalix WebSocket endpoint (<c>wss://host/ws/</c>).</summary>
    public string WebSocketUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional pinned 64-character hex X25519 server public key (takes precedence when present).</summary>
    public string PublicKeyHex { get; set; } = string.Empty;

    /// <summary>Gets a value indicating whether a well-formed 64-hex key is configured.</summary>
    public bool HasConfiguredKey => IsValidPublicKeyHex(this.PublicKeyHex);

    /// <summary>Gets or sets the organization slug; when empty the sign-in form asks for it.</summary>
    public string OrganizationSlug { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating that <c>appsettings.json</c> could not be downloaded (the browser is offline),
    /// so the real configuration is unknown. The portal then waits instead of reporting a configuration error.
    /// </summary>
    public bool Unavailable { get; set; }

    /// <summary>Validates the options for a page served from <paramref name="pageHost"/>.</summary>
    /// <param name="pageHost">Host name the portal page itself is served from.</param>
    /// <returns>The first problem found, or <see cref="ServerConfigStatus.Valid"/>.</returns>
    public ServerConfigStatus Validate(string pageHost)
    {
        if (this.Unavailable)
        {
            return ServerConfigStatus.Unavailable;
        }

        if (string.IsNullOrWhiteSpace(this.WebSocketUrl))
        {
            return !string.IsNullOrWhiteSpace(this.PublicKeyHex) && !this.HasConfiguredKey
                ? ServerConfigStatus.InvalidPublicKey
                : ServerConfigStatus.NoDefaultServer;
        }

        if (!ServerEndpointNormalizer.TryNormalize(this.WebSocketUrl, out NormalizedServerEndpoint endpoint))
        {
            return ServerConfigStatus.InvalidUrl;
        }

        if (!string.IsNullOrWhiteSpace(this.PublicKeyHex) && !this.HasConfiguredKey)
        {
            return ServerConfigStatus.InvalidPublicKey;
        }

        if (string.Equals(endpoint.WebSocketUri.Scheme, "ws", StringComparison.Ordinal) && !IsLoopbackHost(pageHost))
        {
            return ServerConfigStatus.InsecureTransport;
        }

        return ServerConfigStatus.Valid;
    }

    /// <summary>Gets the lower-case <c>host:port</c> of the configured server, or empty when it does not normalise.</summary>
    public string ConfiguredHostKey
        => ServerEndpointNormalizer.TryNormalize(this.WebSocketUrl, out NormalizedServerEndpoint endpoint) ? endpoint.HostKey : string.Empty;

    /// <summary>Gets the parsed WebSocket URI; only meaningful after <see cref="Validate"/> returned valid.</summary>
    public Uri GetWebSocketUri()
        => ServerEndpointNormalizer.TryNormalize(this.WebSocketUrl, out NormalizedServerEndpoint endpoint)
            ? endpoint.WebSocketUri
            : new Uri(this.WebSocketUrl, UriKind.Absolute);

    internal static bool IsLoopbackHost(string? host)
        => string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.Ordinal);

    private static bool IsValidPublicKeyHex(string? hex)
    {
        if (hex is null || hex.Trim().Length != PublicKeyHexLength)
        {
            return false;
        }

        foreach (char c in hex.Trim())
        {
            bool isHex = c is (>= '0' and <= '9') or (>= 'a' and <= 'f') or (>= 'A' and <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}
