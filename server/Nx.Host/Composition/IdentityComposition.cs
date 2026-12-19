// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Nalix.Hosting;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Handlers.Identity;
using Nx.Handlers.Session;
using Nx.Infrastructure.Persistence.Identity;

namespace Nx.Host.Composition;

/// <summary>Composes the organization-unit (class, campus, team) store, service and packet handlers.</summary>
internal static class IdentityComposition
{
    /// <summary>Creates the PostgreSQL-backed organization-unit store.</summary>
    internal static IOrgUnitStore CreateOrgUnitStore(NpgsqlDataSource dataSource) => new PostgresOrgUnitStore(dataSource);

    /// <summary>Creates the organization-unit service over <paramref name="realtime"/> (notifier and room-group binder).</summary>
    internal static IOrgUnitService CreateOrgUnitService(
        IOrgUnitStore store,
        IRealtimePublisher realtime,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(realtime);
        return new OrgUnitService(store, realtime, realtime, time, logger);
    }

    /// <summary>Maps the organization-unit packet handlers onto <paramref name="builder"/>.</summary>
    internal static void MapOrgUnitHandlers(INetworkApplicationBuilder builder, IOrgUnitService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(builder);
        _ = builder.MapHandlers(() => new OrgUnitHandlers(service, registry));
    }
}
