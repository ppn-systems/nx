// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Platform.Abstractions;

/// <summary>
/// Registers or unregisters the client application to launch automatically on system startup.
/// </summary>
public interface IStartupRegistrationService
{
    /// <summary>Whether the app starts with this system until the member chooses otherwise.</summary>
    bool IsOnByDefault { get; }

    /// <summary>Returns <see langword="true"/> when system startup registration is currently active.</summary>
    Task<bool> IsRegisteredAsync(CancellationToken ct = default);

    /// <summary>Enables or disables automatic launch on system startup.</summary>
    Task SetRegisteredAsync(bool enabled, CancellationToken ct = default);
}
