// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Hosting;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;

namespace Nx.Host.Composition;

/// <summary>Maps the handlers of the composed areas in a fixed order; each area maps its own in its composition file.</summary>
internal static class HandlerRegistration
{
    /// <summary>Maps the handlers of every composed area onto <paramref name="builder"/>.</summary>
    /// <param name="builder">The application builder.</param>
    /// <param name="registry">The connection registry.</param>
    /// <param name="services">The composed services; a null member skips that area.</param>
    /// <param name="realtimePublisher">The realtime publisher.</param>
    internal static void Register(
        INetworkApplicationBuilder builder,
        ConnectionRegistry registry,
        HostServices services,
        RealtimePublisher? realtimePublisher)
    {
        IdentityComposition.MapHandlers(builder, registry, services, realtimePublisher);
        ChatComposition.MapHandlers(builder, registry, services);
        StorageComposition.MapHandlers(builder, registry, services);
        OmnichannelComposition.MapHandlers(builder, registry, services);
    }
}
