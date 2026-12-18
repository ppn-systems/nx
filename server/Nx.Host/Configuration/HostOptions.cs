// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;

namespace Nx.Host.Configuration;

/// <summary>
/// Runtime host options for <c>Nx.Host</c>.
/// </summary>
internal sealed class HostOptions
{
    public string EnvironmentName { get; init; } = "Production";

    public string WebSocketHost { get; init; } = "*";

    public ushort WebSocketPort { get; init; } = 57300;

    public string WebSocketPath { get; init; } = "/ws/";

    public string? CertificatePath { get; init; }

    public int MaxConnections { get; init; } = 4096;

    public string? PostgresConnectionString { get; init; }

    public bool AutoMigrate { get; init; } = true;

    public string? BootstrapOrganizationSlug { get; init; }

    public string? BootstrapOrganizationName { get; init; }

    public string? BootstrapOwnerEmail { get; init; }

    public string? BootstrapOwnerDisplayName { get; init; }

    public string? BootstrapOwnerPassword { get; init; }

    public string SidecarPublicUrl { get; init; } = "http://localhost:57301";

    public string? StorageTicketSecret { get; init; }

    public static HostOptions FromEnvironment()
    {
        ushort port = 57300;
        if (ushort.TryParse(Environment.GetEnvironmentVariable("NX_WS_PORT"), NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort envPort) && envPort > 0)
        {
            port = envPort;
        }

        int maxConnections = 4096;
        if (int.TryParse(Environment.GetEnvironmentVariable("NX_MAX_CONNECTIONS"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int envMax) && envMax > 0)
        {
            maxConnections = envMax;
        }

        bool autoMigrate = true;
        if (bool.TryParse(Environment.GetEnvironmentVariable("NX_AUTO_MIGRATE"), out bool envMigrate))
        {
            autoMigrate = envMigrate;
        }

        string environmentName = ReadOptional("NX_ENVIRONMENT") ?? "Production";
        string host = ReadOptional("NX_WS_HOST") ?? "*";
        string path = NormalizeWebSocketPath(ReadOptional("NX_WS_PATH") ?? "/ws/");

        return new HostOptions
        {
            EnvironmentName = environmentName,
            WebSocketHost = host,
            WebSocketPort = port,
            WebSocketPath = path,
            CertificatePath = ReadOptional("NX_CERT_PATH"),
            MaxConnections = maxConnections,
            PostgresConnectionString = ReadOptional("NX_POSTGRES_CONNECTION_STRING"),
            AutoMigrate = autoMigrate,
            BootstrapOrganizationSlug = ReadOptional("NX_BOOTSTRAP_ORG_SLUG"),
            BootstrapOrganizationName = ReadOptional("NX_BOOTSTRAP_ORG_NAME"),
            BootstrapOwnerEmail = ReadOptional("NX_BOOTSTRAP_OWNER_EMAIL"),
            BootstrapOwnerDisplayName = ReadOptional("NX_BOOTSTRAP_OWNER_NAME"),
            BootstrapOwnerPassword = ReadOptional("NX_BOOTSTRAP_OWNER_PASSWORD"),
            SidecarPublicUrl = ReadOptional("NX_SIDECAR_PUBLIC_URL") ?? "http://localhost:57301",
            StorageTicketSecret = ReadOptional("NX_STORAGE_TICKET_SECRET"),
        };
    }

    internal static string NormalizeWebSocketPath(string path)
    {
        string trimmed = string.IsNullOrWhiteSpace(path) ? "/ws/" : path.Trim();
        if (!trimmed.StartsWith('/'))
        {
            trimmed = "/" + trimmed;
        }

        if (!trimmed.EndsWith('/'))
        {
            trimmed += "/";
        }

        return trimmed;
    }

    private static string? ReadOptional(string name)
        => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value.Trim() : null;
}
