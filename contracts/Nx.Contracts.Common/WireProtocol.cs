namespace Nx.Contracts.Common;

/// <summary>
/// Global Nx application-level wire protocol metadata shared across all modules.
/// </summary>
public static class WireProtocol
{
    /// <summary>
    /// Current application wire protocol version negotiated during <see cref="C2S.WireHello"/>.
    /// Compared strictly for equality (<c>==</c>) because Nalix formatters are positional.
    /// </summary>
    public const ushort Version = 1;
}
