// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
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
    public async Task<(OpStatus Status, Guid DeviceId)> RegisterPushDeviceAsync(
        PushDeviceProvider provider,
        PushDevicePlatform platform,
        string token,
        string appId,
        string locale,
        CancellationToken ct = default)
    {
        using PacketScope<RegisterPushDevice> lease = PacketFactory<RegisterPushDevice>.Acquire();
        lease.Value.Provider = provider;
        lease.Value.Platform = platform;
        lease.Value.Token = token ?? string.Empty;
        lease.Value.AppId = appId ?? string.Empty;
        lease.Value.Locale = locale ?? string.Empty;

        using RegisterPushDeviceReply reply = await _channel
            .RequestAsync<RegisterPushDeviceReply>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.PushDeviceId);
    }

    /// <inheritdoc />
    public async Task<OpStatus> UnregisterPushDeviceAsync(Guid deviceId, CancellationToken ct = default)
    {
        using PacketScope<UnregisterPushDevice> lease = PacketFactory<UnregisterPushDevice>.Acquire();
        lease.Value.PushDeviceId = deviceId;

        using MutationResult reply = await _channel
            .RequestAsync<MutationResult>(lease.Value, RequestTimeouts.Default, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }
}
