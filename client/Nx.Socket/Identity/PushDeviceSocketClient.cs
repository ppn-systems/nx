// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Codec.Pooling;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Push;
using Nx.Contracts.Identity.Push.C2S;
using Nx.Contracts.Identity.Push.S2C;
using Nx.Socket.Abstractions;
using Nx.Socket.Session;

namespace Nx.Socket.Identity;

/// <summary>
/// <see cref="IPushDeviceSocketClient"/> over an authenticated <see cref="SocketSession"/>.
/// </summary>
public sealed class PushDeviceSocketClient : IPushDeviceSocketClient
{
    private readonly SocketSession _session;
    private readonly int _requestTimeoutMs;

    /// <summary>Initializes a new <see cref="PushDeviceSocketClient"/>.</summary>
    public PushDeviceSocketClient(SocketSession session, int requestTimeoutMs = 10_000)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(requestTimeoutMs, 0);
        _session = session;
        _requestTimeoutMs = requestTimeoutMs;
    }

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

        using RegisterPushDeviceReply reply = await _session
            .RequestAsync<RegisterPushDeviceReply>(lease.Value, _requestTimeoutMs, ct)
            .ConfigureAwait(false);

        return (reply.Status, reply.PushDeviceId);
    }

    /// <inheritdoc />
    public async Task<OpStatus> UnregisterPushDeviceAsync(Guid deviceId, CancellationToken ct = default)
    {
        using PacketScope<UnregisterPushDevice> lease = PacketFactory<UnregisterPushDevice>.Acquire();
        lease.Value.PushDeviceId = deviceId;

        using MutationResult reply = await _session
            .RequestAsync<MutationResult>(lease.Value, _requestTimeoutMs, ct)
            .ConfigureAwait(false);

        return reply.Status;
    }
}
