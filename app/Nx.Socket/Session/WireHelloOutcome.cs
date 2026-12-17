using Nx.Contracts.Common;

namespace Nx.Socket.Session;

/// <summary>
/// Outcome of connecting and negotiating <c>WireHello</c> with an Nx server.
/// </summary>
/// <param name="Status">Negotiation status returned by the server.</param>
/// <param name="RequiredVersion">Wire protocol version required by the server.</param>
public sealed record WireHelloOutcome(WireHelloStatus Status, ushort RequiredVersion)
{
    /// <summary>Gets a value indicating whether protocol negotiation succeeded.</summary>
    public bool IsOk => this.Status == WireHelloStatus.Ok;
}
