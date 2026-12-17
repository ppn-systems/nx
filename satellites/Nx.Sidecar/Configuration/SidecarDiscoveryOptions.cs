// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Configuration;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Discovery;

namespace Nx.Sidecar.Configuration;

/// <summary>
/// Reads and validates discovery metadata from the <c>Discovery</c> configuration section without reflection.
/// </summary>
internal sealed class SidecarDiscoveryOptions
{
    public Guid ServerId { get; init; }

    public string ServerName { get; init; } = string.Empty;

    public string? LogoUrl { get; init; }

    public string WebSocketUrl { get; init; } = string.Empty;

    public string ServerPublicKeyHex { get; init; } = string.Empty;

    public string[] AuthProviders { get; init; } = [];

    public string EycActivationToken { get; init; } = string.Empty;

    public static SidecarDiscoveryOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        IConfigurationSection section = configuration.GetSection("Discovery");
        _ = Guid.TryParse(section["ServerId"], out Guid serverId);

        List<string> providers = [];
        foreach (IConfigurationSection child in section.GetSection("AuthProviders").GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(child.Value))
            {
                providers.Add(child.Value.Trim());
            }
        }

        if (providers.Count == 0 && section["AuthProviders"] is { Length: > 0 } csv)
        {
            foreach (string item in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                providers.Add(item);
            }
        }

        return new SidecarDiscoveryOptions
        {
            ServerId = serverId,
            ServerName = section["ServerName"] ?? string.Empty,
            LogoUrl = string.IsNullOrWhiteSpace(section["LogoUrl"]) ? null : section["LogoUrl"],
            WebSocketUrl = section["WebSocketUrl"] ?? string.Empty,
            ServerPublicKeyHex = section["ServerPublicKeyHex"] ?? string.Empty,
            AuthProviders = [.. providers],
            EycActivationToken = section["EycActivationToken"] ?? string.Empty,
        };
    }

    public bool TryBuildDocument(out ServerDiscoveryDocument? document)
    {
        if (this.ServerId == Guid.Empty
            || string.IsNullOrWhiteSpace(this.ServerName)
            || !Uri.TryCreate(this.WebSocketUrl, UriKind.Absolute, out Uri? wsUri)
            || (wsUri.Scheme != "ws" && wsUri.Scheme != "wss")
            || !IsValidHexKey32(this.ServerPublicKeyHex)
            || string.IsNullOrWhiteSpace(this.EycActivationToken))
        {
            document = null;
            return false;
        }

        document = new ServerDiscoveryDocument
        {
            ServerId = this.ServerId,
            ServerName = this.ServerName.Trim(),
            LogoUrl = this.LogoUrl,
            WireProtocolVersion = WireProtocol.Version,
            WebSocketUrl = this.WebSocketUrl.Trim(),
            ServerPublicKeyHex = this.ServerPublicKeyHex.Trim().ToLowerInvariant(),
            AuthProviders = this.AuthProviders,
            EycActivationToken = this.EycActivationToken.Trim(),
        };
        return true;
    }

    private static bool IsValidHexKey32(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        ReadOnlySpan<char> span = hex.AsSpan().Trim();
        if (span.Length != 64)
        {
            return false;
        }

        for (int i = 0; i < span.Length; i++)
        {
            char c = span[i];
            bool isHex = (c >= '0' && c <= '9')
                || (c >= 'a' && c <= 'f')
                || (c >= 'A' && c <= 'F');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }
}
