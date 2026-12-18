// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading.Tasks;
using Nalix.Hosting;
using Nalix.Network.Connections;
using Nalix.Runtime.Groups;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Realtime;
using Nx.Handlers.Session;

namespace Nx.Host;

/// <summary>
/// Owns the live Nalix <see cref="NetworkApplication"/> and associated Nx handler/connection services.
/// </summary>
internal sealed class HostRuntime : IAsyncDisposable
{
    public required NetworkApplication Application { get; init; }

    public required ConnectionHub ConnectionHub { get; init; }

    public required GroupMembershipObserver GroupObserver { get; init; }

    public required ConnectionRegistry ConnectionRegistry { get; init; }

    public required IRealtimePublisher RealtimePublisher { get; init; }

    public required IOmnichannelRealtimeNotifier OmnichannelNotifier { get; init; }

    public async ValueTask DisposeAsync()
    {
        await this.Application.DisposeAsync().ConfigureAwait(false);
        if (this.RealtimePublisher is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }

        this.ConnectionRegistry.Dispose();
        this.GroupObserver.Dispose();
        this.ConnectionHub.Dispose();
    }
}
