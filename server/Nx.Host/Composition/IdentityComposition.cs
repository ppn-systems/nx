// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity;
using Nx.Infrastructure.Persistence.OrganizationUnits;

namespace Nx.Host.Composition;

/// <summary>Composes the organization-unit (class, campus, team) store, service and packet handlers.</summary>
internal static class IdentityComposition
{
    /// <summary>Creates the PostgreSQL-backed organization-unit store.</summary>
    internal static IOrganizationUnitStore CreateOrganizationUnitStore(NpgsqlDataSource dataSource) => new PostgresOrganizationUnitStore(dataSource);

    /// <summary>Creates the organization-unit service over <paramref name="realtime"/> (notifier and room-group binder).</summary>
    internal static IOrganizationUnitService CreateOrganizationUnitService(
        IOrganizationUnitStore store,
        IRealtimePublisher realtime,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(realtime);
        return new OrganizationUnitService(store, realtime, realtime, time, logger);
    }

    /// <summary>Creates the organization chat privacy settings service.</summary>
    internal static IOrganizationSettingsService CreateOrganizationSettingsService(IOrganizationStore store, TimeProvider time)
        => new OrganizationSettingsService(store, time);
}
