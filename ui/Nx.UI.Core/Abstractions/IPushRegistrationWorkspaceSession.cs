// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for push device registration. Sessions without push support
/// (showcase mode) simply do not implement it.
/// </summary>
public interface IPushRegistrationWorkspaceSession
{
    /// <summary>
    /// Unregisters this device's push token (best effort, never throws). Call on explicit sign-out only;
    /// plain disposal (app quit) must keep the registration so pushes continue.
    /// </summary>
    Task UnregisterPushAsync(CancellationToken ct = default);
}
