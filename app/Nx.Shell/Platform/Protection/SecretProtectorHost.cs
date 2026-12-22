// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Socket.Sessions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// A platform head sets this before the shell starts to supply its own secure store (the Android head sets a Keystore protector);
/// <see langword="null"/> selects the desktop default through <see cref="SecretProtectorFactory"/>.
/// </summary>
public static class SecretProtectorHost
{
    /// <summary>Gets or sets the protector supplied by the platform head; <see langword="null"/> selects the platform default.</summary>
    public static ISecretProtector? Protector { get; set; }

    /// <summary>
    /// Returns <see langword="true"/> when the vault, its backup or any scope's database key is already stored in an envelope of <paramref name="scheme"/>
    /// (or when that cannot be determined). A head protector must not create a new key while this is <see langword="true"/>.
    /// </summary>
    /// <param name="scheme">The scheme to look for.</param>
    /// <returns>Whether data protected by that scheme exists.</returns>
    public static bool HasProtectedData(SecretScheme scheme)
        => ProtectedDataProbe.Exists((header, _) => header.Scheme == scheme);
}
