namespace Nx.Contracts.Common;

/// <summary>
/// Diagnostic client platform reported in <see cref="C2S.WireHello"/>.
/// </summary>
public enum ClientPlatform : byte
{
    /// <summary>Unspecified platform.</summary>
    Unknown = 0,

    /// <summary>Windows desktop client.</summary>
    Windows = 1,

    /// <summary>macOS desktop client.</summary>
    MacOs = 2,

    /// <summary>Android mobile client.</summary>
    Android = 3,

    /// <summary>iOS mobile client.</summary>
    Ios = 4,
}
