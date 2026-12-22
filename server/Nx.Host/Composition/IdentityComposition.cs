// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.OrganizationUnits;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Domain.Identity;
using Nx.Host.Configuration;
using Nx.Host.Internal;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.OrganizationUnits;

namespace Nx.Host.Composition;

/// <summary>Composes the identity services, organization-unit (class, campus, team) store and service, and the first-organization bootstrap.</summary>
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
    internal static IOrganizationSettingsService CreateOrganizationSettingsService(IOrganizationStore store, TimeProvider time, ChatReceiptsSettingCache? receiptsCache = null)
        => new OrganizationSettingsService(store, time, receiptsCache);

    /// <summary>Creates the sign-in, member account and RBAC services over the identity stores.</summary>
    /// <param name="stores">The composed stores.</param>
    /// <param name="authThrottle">The connection authentication throttle.</param>
    /// <param name="realtime">The realtime publisher.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <returns>The identity services.</returns>
    internal static IdentityServices CreateIdentityServices(
        PostgresStores stores,
        ConnectionAuthThrottle authThrottle,
        IRealtimePublisher realtime,
        ILoggerFactory loggerFactory)
    {
        PostgresIdentityStores identity = stores.Identity;
        PostgresMemberDirectory store = stores.Members;
        MemberPermissionResolver permissionResolver = new(identity.Roles, identity.RoleBatch, store, realtime, TimeProvider.System);
        OrganizationRbacService rbacService = new(
            identity.Roles,
            store,
            permissionResolver,
            realtime,
            TimeProvider.System);
        MemberAccountService memberAccountService = new(
            store,
            identity.Credentials,
            identity.Roles,
            identity.Sessions,
            realtime,
            TimeProvider.System,
            stores.StorageObjects,
            stores.Push);
        IdentitySessionService service = new(
            identity.Organizations,
            store,
            identity.Sessions,
            authThrottle,
            permissionResolver,
            realtime,
            TimeProvider.System,
            loggerFactory.CreateLogger<IdentitySessionService>(),
            stores.Push,
            identity.AuditWriter);
        return new IdentityServices
        {
            Sessions = service,
            Members = memberAccountService,
            Rbac = rbacService,
            PermissionResolver = permissionResolver,
            OnConnectionRemoved = authThrottle.ClearConnection,
        };
    }

    /// <summary>Creates the member administration service.</summary>
    internal static MemberAdminService CreateMemberAdminService(PostgresStores stores, IRealtimePublisher realtime)
    {
        PostgresIdentityStores identity = stores.Identity;
        PostgresMemberDirectory store = stores.Members;
        return new MemberAdminService(
            store,
            identity.Administration,
            identity.Sessions,
            new MemberPermissionResolver(identity.Roles, identity.RoleBatch, store, realtime, TimeProvider.System),
            realtime,
            TimeProvider.System,
            stores.Push,
            identity.DataSubjects.State);
    }

    /// <summary>Creates the data-subject request service.</summary>
    internal static DataSubjectService CreateDataSubjectService(
        PostgresStores stores,
        StorageServices storage,
        IRealtimePublisher realtime,
        DataSubjectSettings settings)
    {
        PostgresIdentityStores identity = stores.Identity;
        PostgresMemberDirectory store = stores.Members;
        return new DataSubjectService(
            identity.DataSubjects.Requests,
            identity.DataSubjects.State,
            store,
            new MemberPermissionResolver(identity.Roles, identity.RoleBatch, store, realtime, TimeProvider.System),
            stores.StorageObjects,
            storage.Writer,
            identity.AuditWriter,
            TimeProvider.System,
            settings);
    }

    /// <summary>
    /// Bootstraps the first organization when all three bootstrap options are set; otherwise only warns when no
    /// organization exists yet, because nobody can then sign in.
    /// </summary>
    internal static async Task BootstrapAsync(HostOptions options, PostgresStores stores, ILogger logger, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(options.BootstrapOrganizationSlug)
            && !string.IsNullOrWhiteSpace(options.BootstrapOwnerEmail)
            && !string.IsNullOrWhiteSpace(options.BootstrapOwnerPassword))
        {
            PostgresIdentityStores identity = stores.Identity;
            ServerBootstrapService bootstrapper = new(identity.Organizations, stores.Members, identity.Credentials, identity.Roles, TimeProvider.System);
            _ = await bootstrapper.BootstrapAsync(
                new BootstrapOrganizationCommand
                {
                    OrganizationSlug = options.BootstrapOrganizationSlug,
                    OrganizationName = options.BootstrapOrganizationName ?? options.BootstrapOrganizationSlug,
                    OwnerEmail = options.BootstrapOwnerEmail,
                    OwnerDisplayName = options.BootstrapOwnerDisplayName ?? "Owner",
                    OwnerPassword = options.BootstrapOwnerPassword,
                },
                ct).ConfigureAwait(false);
        }
        else if ((await stores.StorageObjects.ListOrganizationIdsAsync(ct).ConfigureAwait(false)).Count == 0)
        {
            logger.BootstrapSkippedWithoutOrganization(MissingBootstrapVariables(options));
        }
    }

    // Names only: the values (an owner e-mail and password) are never logged.
    private static string MissingBootstrapVariables(HostOptions options)
    {
        (string Name, string? Value)[] required =
        [
            ("NX_BOOTSTRAP_ORGANIZATION_SLUG", options.BootstrapOrganizationSlug),
            ("NX_BOOTSTRAP_OWNER_EMAIL", options.BootstrapOwnerEmail),
            ("NX_BOOTSTRAP_OWNER_PASSWORD", options.BootstrapOwnerPassword),
        ];
        return string.Join(", ", required.Where(v => string.IsNullOrWhiteSpace(v.Value)).Select(v => v.Name));
    }
}
