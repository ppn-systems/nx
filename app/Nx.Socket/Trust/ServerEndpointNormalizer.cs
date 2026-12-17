// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Net;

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
            if (trimmed.StartsWith("::1", StringComparison.Ordinal))
            {
                string rest = trimmed[3..];
                trimmed = rest.StartsWith(':') || rest.StartsWith('/') || rest.Length == 0
                    ? "[::1]" + rest
                    : trimmed;
            }

            bool isLoopbackInput = IsLoopbackAuthority(trimmed);
            trimmed = (isLoopbackInput ? "ws://" : "wss://") + trimmed;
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

        string normalizedHost = string.Equals(parsed.Host, "0.0.0.0", StringComparison.Ordinal)
            ? "127.0.0.1"
            : parsed.Host;

        bool isLoopback = IsLoopbackHost(normalizedHost);
        if (parsed.Scheme == "ws" && !isLoopback)
        {
            return false;
        }

        int port = parsed.IsDefaultPort
            ? (parsed.Scheme == "wss"
                ? 443
                : (isLoopback && !HasExplicitPort80(trimmed) ? DefaultLocalPort : 80))
            : parsed.Port;

        string path = string.IsNullOrWhiteSpace(parsed.AbsolutePath) || parsed.AbsolutePath == "/"
            ? "/ws/"
            : parsed.AbsolutePath;
        if (!path.EndsWith('/'))
        {
            path += "/";
        }

        UriBuilder builder = new(parsed.Scheme, normalizedHost, port, path);
        string hostKey = string.Create(
            CultureInfo.InvariantCulture,
            $"{normalizedHost.ToLowerInvariant()}:{port}");

        endpoint = new NormalizedServerEndpoint(builder.Uri, hostKey);
        return true;
    }

    private static bool IsLoopbackAuthority(string authorityAndPath)
    {
        int slashIdx = authorityAndPath.IndexOf('/', StringComparison.Ordinal);
        string authority = slashIdx >= 0 ? authorityAndPath[..slashIdx] : authorityAndPath;

        string host;
        if (authority.StartsWith('['))
        {
            int closeBracket = authority.IndexOf(']', StringComparison.Ordinal);
            if (closeBracket <= 1)
            {
                return false;
            }

            host = authority[1..closeBracket];
        }
        else
        {
            int colonIdx = authority.IndexOf(':', StringComparison.Ordinal);
            host = colonIdx >= 0 ? authority[..colonIdx] : authority;
        }

        return IsLoopbackHost(host);
    }

    private static bool IsLoopbackHost(string host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        string trimmed = host.Trim().Trim('[', ']');
        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "0.0.0.0", StringComparison.Ordinal))
        {
            return true;
        }

        return IPAddress.TryParse(trimmed, out IPAddress? ip) && IPAddress.IsLoopback(ip);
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
