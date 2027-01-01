// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Socket.Sessions.Abstractions;

namespace Nx.Shell.Platform.Vault;

/// <summary>
/// A platform head sets this before the shell starts to supply an OS keychain/keystore vault;
/// <see langword="null"/> uses <see cref="DesktopSessionTokenVaultFactory.Create"/>.
/// </summary>
public static class SessionVaultHost
{
    /// <summary>Gets or sets the vault supplied by the platform head; <see langword="null"/> selects the desktop default.</summary>
    public static ISessionTokenVault? Vault { get; set; }
}
