// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Registers or unregisters the client application to launch automatically on system startup.
/// </summary>
public interface IStartupRegistrationService
{
    /// <summary>Returns <see langword="true"/> when system startup registration is currently active.</summary>
    Task<bool> IsRegisteredAsync(CancellationToken ct = default);

    /// <summary>Enables or disables automatic launch on system startup.</summary>
    Task SetRegisteredAsync(bool enabled, CancellationToken ct = default);
}
