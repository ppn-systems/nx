// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Web.ViewModels.Configuration;

/// <summary>
/// Server connection settings read from <c>appsettings.json</c>.
/// The portal never probes for a key (no TOFU): the X25519 public key is pinned here.
/// </summary>
public sealed class ServerOptions
{
    private const int PublicKeyHexLength = 64;

    /// <summary>Gets or sets the Nalix WebSocket endpoint (<c>wss://host/ws/</c>).</summary>
    public string WebSocketUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the pinned 64-character hex X25519 server public key.</summary>
    public string PublicKeyHex { get; set; } = string.Empty;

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

        if (!Uri.TryCreate(this.WebSocketUrl, UriKind.Absolute, out Uri? uri)
            || uri.Scheme is not ("ws" or "wss"))
        {
            return ServerConfigStatus.InvalidUrl;
        }

        if (!IsValidPublicKeyHex(this.PublicKeyHex))
        {
            return ServerConfigStatus.InvalidPublicKey;
        }

        if (string.Equals(uri.Scheme, "ws", StringComparison.Ordinal) && !IsLoopbackHost(pageHost))
        {
            return ServerConfigStatus.InsecureTransport;
        }

        return ServerConfigStatus.Valid;
    }

    /// <summary>Gets the parsed WebSocket URI; only meaningful after <see cref="Validate"/> returned valid.</summary>
    public Uri GetWebSocketUri() => new(this.WebSocketUrl, UriKind.Absolute);

    private static bool IsLoopbackHost(string? host)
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
