// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;

namespace Nx.Host.Configuration;

/// <summary>
/// Runtime host options for <c>Nx.Host</c>.
/// </summary>
internal sealed class NxHostOptions
{
    public string EnvironmentName { get; init; } = "Production";

    public string WebSocketHost { get; init; } = "*";

    public ushort WebSocketPort { get; init; } = 57300;

    public string WebSocketPath { get; init; } = "/ws/";

    public string? CertificatePath { get; init; }

    public int MaxConnections { get; init; } = 4096;

    public string? PostgresConnectionString { get; init; }

    public bool AutoMigrate { get; init; } = true;

    public bool UseSandboxAuth { get; init; }

    public string ServerId { get; init; } = "nx-local";

    public static NxHostOptions FromEnvironment()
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

        bool useSandboxAuth = false;
        if (bool.TryParse(Environment.GetEnvironmentVariable("NX_USE_SANDBOX_AUTH"), out bool envSandbox))
        {
            useSandboxAuth = envSandbox;
        }

        string environmentName = Environment.GetEnvironmentVariable("NX_ENVIRONMENT") is { Length: > 0 } envName
            ? envName.Trim()
            : "Production";
        string host = Environment.GetEnvironmentVariable("NX_WS_HOST") is { Length: > 0 } envHost ? envHost.Trim() : "*";
        string rawPath = Environment.GetEnvironmentVariable("NX_WS_PATH") is { Length: > 0 } envPath ? envPath.Trim() : "/ws/";
        string path = NormalizeWebSocketPath(rawPath);
        string? certPath = Environment.GetEnvironmentVariable("NX_CERT_PATH") is { Length: > 0 } envCert ? envCert.Trim() : null;
        string? pgConn = Environment.GetEnvironmentVariable("NX_POSTGRES_CONNECTION_STRING") is { Length: > 0 } envPg ? envPg.Trim() : null;
        string serverId = Environment.GetEnvironmentVariable("NX_SERVER_ID") is { Length: > 0 } envServerId ? envServerId.Trim() : "nx-local";

        return new NxHostOptions
        {
            EnvironmentName = environmentName,
            WebSocketHost = host,
            WebSocketPort = port,
            WebSocketPath = path,
            CertificatePath = certPath,
            MaxConnections = maxConnections,
            PostgresConnectionString = pgConn,
            AutoMigrate = autoMigrate,
            UseSandboxAuth = useSandboxAuth,
            ServerId = serverId,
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
}
