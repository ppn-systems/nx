// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging.Abstractions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Application.Omnichannel;
using Nx.Server.TestDoubles;

namespace Nx.Application.Tests;

/// <summary>Builds an <see cref="OmnichannelService"/> whose store ports are all backed by one in-memory store.</summary>
internal static class OmnichannelServiceComposer
{
    /// <summary>Creates the service with <paramref name="store"/> behind every store port.</summary>
    internal static OmnichannelService Create(
        InMemoryOmnichannelStore store,
        IMemberDirectoryReader memberDirectory,
        IOmnichannelRealtimeNotifier realtime,
        TimeProvider time,
        IOmniRoutingStore? routing = null)
    {
        return new OmnichannelService(
            store,
            store,
            store,
            store,
            store,
            store,
            store,
            memberDirectory,
            realtime,
            time,
            NullLogger<OmnichannelService>.Instance,
            routing);
    }
}
