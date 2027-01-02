// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;
using Nx.Contracts.Identity.Push.C2S;
using Nx.Contracts.Identity.Push.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;

namespace Nx.Socket.Identity.Sessions;

/// <summary>Push device registration.</summary>
internal sealed class PushDeviceSocketClient : IPushDeviceSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public PushDeviceSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid DeviceId)> RegisterPushDeviceAsync(
        PushDeviceProvider provider,
        PushDevicePlatform platform,
        string token,
        string appId,
        string locale,
        CancellationToken ct = default)
        => _channel.RequestPooledAsync<RegisterPushDevice, RegisterPushDeviceReply, (OpStatus, Guid)>(
            packet =>
            {
                packet.Provider = provider;
                packet.Platform = platform;
                packet.Token = token ?? string.Empty;
                packet.AppId = appId ?? string.Empty;
                packet.Locale = locale ?? string.Empty;
            },
            static reply => (reply.Status, reply.PushDeviceId),
            ct,
            RequestRetryMode.None);

    /// <inheritdoc />
    public Task<OpStatus> UnregisterPushDeviceAsync(Guid deviceId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<UnregisterPushDevice, MutationResult, OpStatus>(
            packet => packet.PushDeviceId = deviceId,
            static reply => reply.Status,
            ct,
            RequestRetryMode.None);
}
