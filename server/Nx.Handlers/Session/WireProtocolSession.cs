using System;
using Nalix.Abstractions;
using Nalix.Abstractions.Networking;
using Nx.Contracts.Common;

namespace Nx.Handlers.Session;

/// <summary>
/// Records the completed <c>WireHello</c> negotiation on an <see cref="IConnection"/>.
/// Presence of this attribute is the authoritative gate checked by <c>ProtocolGateMiddleware</c>.
/// </summary>
internal sealed class WireProtocolSession
{
    private static readonly AttributeKey s_key = AttributeKey.FromName("nx.wire.session");

    /// <summary>Gets the negotiated application wire protocol version.</summary>
    public ushort ProtocolVersion { get; init; }

    /// <summary>Gets the diagnostic client platform declared in <c>WireHello</c>.</summary>
    public ClientPlatform Platform { get; init; }

    /// <summary>Gets the diagnostic build identifier declared in <c>WireHello</c>.</summary>
    public string Build { get; init; } = string.Empty;

    public static void Write(IConnection connection, ClientPlatform platform, string build)
    {
        ArgumentNullException.ThrowIfNull(connection);

        connection.Attributes[s_key] = new WireProtocolSession
        {
            ProtocolVersion = WireProtocol.Version,
            Platform = platform,
            Build = build ?? string.Empty,
        };
    }

    public static WireProtocolSession? TryRead(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        try
        {
            return connection.Attributes.TryGetValue(s_key, out object? value) ? value as WireProtocolSession : null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    public static bool HasNegotiated(IConnection connection) => TryRead(connection) is not null;
}
