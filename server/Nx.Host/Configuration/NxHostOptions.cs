using System;
using System.Globalization;

namespace Nx.Host.Configuration;

/// <summary>
/// Runtime host options for <c>Nx.Host</c>.
/// </summary>
internal sealed class NxHostOptions
{
    public string WebSocketHost { get; init; } = "*";

    public ushort WebSocketPort { get; init; } = 57300;

    public string WebSocketPath { get; init; } = "/ws/";

    public string? CertificatePath { get; init; }

    public int MaxConnections { get; init; } = 4096;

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

        string host = Environment.GetEnvironmentVariable("NX_WS_HOST") is { Length: > 0 } envHost ? envHost.Trim() : "*";
        string rawPath = Environment.GetEnvironmentVariable("NX_WS_PATH") is { Length: > 0 } envPath ? envPath.Trim() : "/ws/";
        string path = NormalizeWebSocketPath(rawPath);
        string? certPath = Environment.GetEnvironmentVariable("NX_CERT_PATH") is { Length: > 0 } envCert ? envCert.Trim() : null;

        return new NxHostOptions
        {
            WebSocketHost = host,
            WebSocketPort = port,
            WebSocketPath = path,
            CertificatePath = certPath,
            MaxConnections = maxConnections,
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
