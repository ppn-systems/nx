// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;

namespace Nx.Socket.Trust;

/// <summary>
/// Normalized WebSocket server endpoint and canonical host-pin key.
/// </summary>
/// <param name="WebSocketUri">Normalized <c>wss://</c> or <c>ws://</c> endpoint URI ending in <c>/ws/</c> or custom path.</param>
/// <param name="HostKey">Canonical host identity key (<c>host:port</c> lowercase).</param>
public readonly record struct NormalizedServerEndpoint(Uri WebSocketUri, string HostKey);

/// <summary>
/// Normalizes user-entered server addresses into WebSocket URIs (`wss://` by default, `ws://` for loopback).
/// </summary>
public static class ServerEndpointNormalizer
{
    /// <summary>Default local server WebSocket port when connecting to loopback without an explicit port.</summary>
    public const int DefaultLocalPort = 57300;

    /// <summary>Attempts to normalize a host, host:port, https://, wss://, or ws:// input.</summary>
    public static bool TryNormalize(string? rawInput, out NormalizedServerEndpoint endpoint)
    {
        endpoint = default;
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        string trimmed = rawInput.Trim();
        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            bool isLoopback = trimmed.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("[::1]", StringComparison.OrdinalIgnoreCase);

            trimmed = (isLoopback ? "ws://" : "wss://") + trimmed;
        }
        else if (trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "wss://" + trimmed["https://".Length..];
        }
        else if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = "ws://" + trimmed["http://".Length..];
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? parsed))
        {
            return false;
        }

        if (parsed.Scheme is not ("wss" or "ws") || string.IsNullOrWhiteSpace(parsed.Host))
        {
            return false;
        }

        if (parsed.Scheme == "ws" && !parsed.IsLoopback)
        {
            return false;
        }

        int port = parsed.IsDefaultPort
            ? (parsed.Scheme == "wss"
                ? 443
                : (parsed.IsLoopback && !HasExplicitPort80(trimmed) ? DefaultLocalPort : 80))
            : parsed.Port;

        string path = string.IsNullOrWhiteSpace(parsed.AbsolutePath) || parsed.AbsolutePath == "/"
            ? "/ws/"
            : parsed.AbsolutePath;
        if (!path.EndsWith('/'))
        {
            path += "/";
        }

        UriBuilder builder = new(parsed.Scheme, parsed.Host, port, path);
        string hostKey = string.Create(
            CultureInfo.InvariantCulture,
            $"{parsed.Host.ToLowerInvariant()}:{port}");

        endpoint = new NormalizedServerEndpoint(builder.Uri, hostKey);
        return true;
    }

    private static bool HasExplicitPort80(string normalizedWithScheme)
    {
        int schemeIdx = normalizedWithScheme.IndexOf("://", StringComparison.Ordinal);
        string afterScheme = schemeIdx >= 0
            ? normalizedWithScheme[(schemeIdx + 3)..]
            : normalizedWithScheme;

        int slashIdx = afterScheme.IndexOf('/', StringComparison.Ordinal);
        string authority = slashIdx >= 0 ? afterScheme[..slashIdx] : afterScheme;

        return authority.EndsWith(":80", StringComparison.Ordinal);
    }
}
