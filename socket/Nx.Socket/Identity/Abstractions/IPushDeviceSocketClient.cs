// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;

namespace Nx.Socket.Identity.Abstractions;

/// <summary>
/// Registers and unregisters this device's push token for the authenticated member over Nalix packets.
/// </summary>
public interface IPushDeviceSocketClient
{
    /// <summary>Registers (or refreshes) the caller's push token for the current device session.</summary>
    Task<(OpStatus Status, Guid DeviceId)> RegisterPushDeviceAsync(
        PushDeviceProvider provider,
        PushDevicePlatform platform,
        string token,
        string appId,
        string locale,
        CancellationToken ct = default);

    /// <summary>Unregisters a push device previously registered by the caller.</summary>
    Task<OpStatus> UnregisterPushDeviceAsync(Guid deviceId, CancellationToken ct = default);
}
