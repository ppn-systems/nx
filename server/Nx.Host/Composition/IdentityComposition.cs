// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Hosting;
using Nx.Handlers.Identity;
using Nx.Handlers.Push;
using Nx.Handlers.Realtime;
using Nx.Handlers.Session;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Identity;
using Nx.Abstractions.Identity.Organizations;
using Nx.Abstractions.Identity.People;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Realtime;
using Nx.Abstractions.Storage;
using Nx.Application.Identity;
using Nx.Application.Identity.DataSubjects;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Identity.People;
using Nx.Application.Identity.StaffRecords;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.DataSubjects;
using Nx.Host.Configuration;
using Nx.Host.Internal;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.StaffRecords;
using Nx.Infrastructure.Security;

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
        ILogger logger,
        IRoomStore rooms)
    {
        ArgumentNullException.ThrowIfNull(realtime);
        return new OrganizationUnitService(store, realtime, realtime, time, logger, rooms);
    }

    private static readonly Action<ILogger, Exception?> s_staffRecordKeyUnusable = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(3422, "StaffRecordKeyUnusable"),
        "NX_STAFF_RECORD_KEY is set but is not the base64 of exactly 32 bytes, or repeats another key: protected values of staff records are unavailable.");

    private static readonly Action<ILogger, Exception?> s_staffRecordKeyMissing = LoggerMessage.Define(
        LogLevel.Information,
        new EventId(3423, "StaffRecordKeyMissing"),
        "NX_STAFF_RECORD_KEY is not set: protected values of staff records are unavailable.");

    /// <summary>
    /// Builds the protector of staff record values. Returns <see langword="null"/> when the key is absent, malformed or the
    /// same as one of <paramref name="otherKeys"/>, and logs that once, without the value.
    /// </summary>
    internal static IStaffValueProtector? CreateStaffValueProtector(string? base64Key, IReadOnlyList<string?> otherKeys, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(otherKeys);
        ArgumentNullException.ThrowIfNull(logger);
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            s_staffRecordKeyMissing(logger, null);
            return null;
        }

        if (!otherKeys.Any(other => string.Equals(other?.Trim(), base64Key.Trim(), StringComparison.Ordinal))
            && ChaChaStaffValueProtector.TryCreate(base64Key, out ChaChaStaffValueProtector? protector))
        {
            return protector;
        }

        s_staffRecordKeyUnusable(logger, null);
        return null;
    }

    private static readonly Action<ILogger, Exception?> s_storageEncryptionUnreadable = LoggerMessage.Define(
        LogLevel.Warning,
        new EventId(2243, "StorageEncryptedAtRestUnreadable"),
        "NX_STORAGE_ENCRYPTED_AT_REST is neither true, 1, false, 0 nor empty, and counts as no: staff files are not taken in.");

    /// <summary>
    /// Whether the operator stated that the object store encrypts what it keeps: <c>true</c> or <c>1</c>, whatever the case
    /// and the surrounding spaces. Anything else is no; a word that is not a no either is warned about once, by name only.
    /// </summary>
    internal static bool ResolveStorageEncryptedAtRest(string? value, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        string word = value?.Trim() ?? string.Empty;
        if (word.Equals("true", StringComparison.OrdinalIgnoreCase) || word == "1")
        {
            return true;
        }

        if (word.Length > 0 && word != "0" && !word.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            s_storageEncryptionUnreadable(logger, null);
        }

        return false;
    }

    /// <summary>Creates the staff file service over PostgreSQL and the staff file transfer.</summary>
    internal static IStaffFileService CreateStaffFileService(NpgsqlDataSource dataSource, IStaffFileTransfer storage, bool storeEncrypts)
        => new StaffFileService(new PostgresStaffFileStore(dataSource), storage, storeEncrypts, TimeProvider.System);

    /// <summary>Creates the staff record service over PostgreSQL.</summary>
    internal static IStaffRecordService CreateStaffRecordService(
        NpgsqlDataSource dataSource,
        IStaffValueProtector? protector,
        MemberProvisioning provisioning,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        return new StaffRecordService(
            new PostgresStaffRecordStore(dataSource),
            protector,
            provisioning,
            TimeProvider.System,
            loggerFactory.CreateLogger<StaffRecordService>());
    }

    /// <summary>Creates the service of the list of people over PostgreSQL.</summary>
    internal static IPeopleService CreatePeopleService(
        NpgsqlDataSource dataSource,
        IStaffValueProtector? protector,
        ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(loggerFactory);
        return new PeopleService(
            new PostgresPeopleStore(dataSource),
            protector,
            TimeProvider.System,
            loggerFactory.CreateLogger<PeopleService>());
    }

    /// <summary>Creates the staff reminder service over PostgreSQL.</summary>
    internal static IStaffReminderService CreateStaffReminderService(NpgsqlDataSource dataSource)
        => new StaffReminderService(new PostgresStaffReminderStore(dataSource), TimeProvider.System);

    /// <summary>Creates the organization chat privacy settings service.</summary>
    internal static IOrganizationSettingsService CreateOrganizationSettingsService(
        IOrganizationStore store,
        IOrganizationRealtimeNotifier realtime,
        TimeProvider time,
        IDeviceSessionStore sessions,
        IOpenSessionConnections connections)
        => new OrganizationSettingsService(store, realtime, time, sessions, connections);

    /// <summary>Creates the announcement service.</summary>
    internal static IAnnouncementService CreateAnnouncementService(IAnnouncementStore store, IAnnouncementRealtimeNotifier realtime, TimeProvider time)
        => new AnnouncementService(store, realtime, time);

    /// <summary>Creates the sign-in, member account and RBAC services over the identity stores.</summary>
    /// <param name="stores">The composed stores.</param>
    /// <param name="authThrottle">The connection authentication throttle.</param>
    /// <param name="realtime">The realtime publisher.</param>
    /// <param name="loggerFactory">The logger factory.</param>
    /// <param name="openSessions">The signed-in connections of this host.</param>
    /// <returns>The identity services.</returns>
    internal static IdentityServices CreateIdentityServices(
        PostgresStores stores,
        ConnectionAuthThrottle authThrottle,
        IRealtimePublisher realtime,
        ILoggerFactory loggerFactory,
        IOpenSessionConnections openSessions)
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
            stores.Push,
            identity.Organizations);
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
            identity.AuditWriter,
            openSessions);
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
            organizations: identity.Organizations,
            dataSubjects: identity.DataSubjects.State);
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
    /// With <c>NX_BOOTSTRAP_ADD_OWNER</c>, adds an owner to an existing organization or fails the start. Otherwise
    /// bootstraps the first organization when all three bootstrap options are set; without them it keeps the system roles
    /// of the configured organization current and warns when no organization has a member, because nobody can then sign in.
    /// </summary>
    internal static async Task BootstrapAsync(HostOptions options, PostgresStores stores, ILogger logger, CancellationToken ct)
    {
        PostgresIdentityStores identity = stores.Identity;
        ServerBootstrapService bootstrapper = new(identity.Organizations, stores.Members, identity.Credentials, identity.Roles, TimeProvider.System);
        string missing = MissingBootstrapVariables(options);

        if (options.BootstrapAddOwner)
        {
            await AddOwnerAsync(options, bootstrapper, missing, ct).ConfigureAwait(false);
            logger.OwnerAddedByOperator();
        }
        else if (missing.Length == 0)
        {
            _ = await bootstrapper.BootstrapAsync(CreateBootstrapCommand(options), ct).ConfigureAwait(false);
        }
        else
        {
            if (options.BootstrapOrganizationSlug is { } slug && !string.IsNullOrWhiteSpace(slug))
            {
                await bootstrapper.SyncSystemRolesAsync(slug, ct).ConfigureAwait(false);
            }

            await WarnWhenNobodyCanSignInAsync(stores, logger, missing, ct).ConfigureAwait(false);
        }
    }

    // Errors name variables only, never their values.
    private static async Task AddOwnerAsync(HostOptions options, ServerBootstrapService bootstrapper, string missing, CancellationToken ct)
    {
        if (missing.Length != 0)
        {
            throw new InvalidOperationException($"{HostOptions.AddOwnerVariable} is set but these variables are missing: {missing}.");
        }

        AddOwnerOutcome outcome = await bootstrapper.AddOwnerAsync(CreateBootstrapCommand(options), ct).ConfigureAwait(false);
        if (outcome == AddOwnerOutcome.UnknownOrganization)
        {
            throw new InvalidOperationException($"{HostOptions.AddOwnerVariable}: no organization has the slug in NX_BOOTSTRAP_ORGANIZATION_SLUG; nothing was created.");
        }

        if (outcome == AddOwnerOutcome.EmailTaken)
        {
            throw new InvalidOperationException(
                $"{HostOptions.AddOwnerVariable}: a member already has the email in NX_BOOTSTRAP_OWNER_EMAIL; nothing was created. If an earlier start added this owner, remove {HostOptions.AddOwnerVariable}.");
        }
    }

    private static async Task WarnWhenNobodyCanSignInAsync(PostgresStores stores, ILogger logger, string missing, CancellationToken ct)
    {
        IReadOnlyList<OrganizationId> organizations = await stores.OrganizationDirectory.ListOrganizationIdsAsync(ct).ConfigureAwait(false);
        if (organizations.Count == 0)
        {
            logger.BootstrapSkippedWithoutOrganization(missing);
            return;
        }

        foreach (OrganizationId organization in organizations)
        {
            if (await stores.Identity.Credentials.HasAnyMemberAsync(organization, ct).ConfigureAwait(false))
            {
                return;
            }
        }

        logger.BootstrapSkippedWithoutMember(missing);
    }

    private static BootstrapOrganizationCommand CreateBootstrapCommand(HostOptions options)
        => new()
        {
            OrganizationSlug = options.BootstrapOrganizationSlug!,
            OrganizationName = options.BootstrapOrganizationName ?? options.BootstrapOrganizationSlug!,
            OwnerEmail = options.BootstrapOwnerEmail!,
            OwnerDisplayName = options.BootstrapOwnerDisplayName ?? "Owner",
            OwnerPassword = options.BootstrapOwnerPassword!,
        };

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

    /// <summary>Maps the handlers of this area; a null member of <paramref name="services"/> maps nothing.</summary>
    internal static void MapHandlers(
        INetworkApplicationBuilder builder,
        ConnectionRegistry registry,
        HostServices services,
        RealtimePublisher? realtimePublisher)
    {
        MapIdentityHandlers(builder, registry, services, realtimePublisher);
        MapAdministrationHandlers(builder, registry, services);
    }

    private static void MapIdentityHandlers(INetworkApplicationBuilder builder, ConnectionRegistry registry, HostServices services, RealtimePublisher? realtimePublisher)
    {
        IdentityServices? identityServices = services.Identity;
        if (identityServices is not null && realtimePublisher is not null)
        {
            _ = builder.MapHandlers(() => new IdentityHandlers(identityServices.Sessions, registry, realtimePublisher, services.Chat?.RoomBinder));
            _ = builder.MapHandlers(() => new MemberAccountHandlers(identityServices.Members, registry, realtimePublisher, services.Chat?.RoomBinder));
        }

        if (services.PushDevices is { } pushDeviceService)
        {
            _ = builder.MapHandlers(() => new PushDeviceHandlers(pushDeviceService, registry));
        }

        if (identityServices is not null)
        {
            _ = builder.MapHandlers(() => new OrganizationRbacHandlers(identityServices.Rbac, registry));
        }
    }

    private static void MapAdministrationHandlers(INetworkApplicationBuilder builder, ConnectionRegistry registry, HostServices services)
    {
        if (services.AuditLog is { } auditLogService)
        {
            _ = builder.MapHandlers(() => new AuditLogHandlers(auditLogService, registry));
        }

        if (services.PrivacyNotices is { } privacyNoticeService)
        {
            _ = builder.MapHandlers(() => new PrivacyNoticeHandlers(privacyNoticeService, registry));
        }

        if (services.LocalDataKeyShares is { } localDataKeyShareService)
        {
            _ = builder.MapHandlers(() => new LocalDataKeyShareHandlers(localDataKeyShareService, registry));
        }

        if (services.DataSubjects is { } dataSubjectService)
        {
            _ = builder.MapHandlers(() => new DataSubjectHandlers(dataSubjectService, registry));
        }

        if (services.OrganizationUnits is { } organizationUnitService)
        {
            _ = builder.MapHandlers(() => new OrganizationUnitHandlers(organizationUnitService, registry));
        }

        if (services.OrganizationSettings is { } organizationSettingsService)
        {
            _ = builder.MapHandlers(() => new OrganizationSettingsHandlers(organizationSettingsService, registry));
        }

        if (services.Announcements is { } announcementService)
        {
            _ = builder.MapHandlers(() => new AnnouncementHandlers(announcementService, registry));
        }

        if (services.StaffRecords is { } staffRecordService && services.People is { } peopleService
            && services.StaffReminders is { } staffReminderService)
        {
            _ = builder.MapHandlers(() => new StaffRecordHandlers(staffRecordService, peopleService, staffReminderService, registry));
        }

        if (services.StaffFiles is { } staffFileService)
        {
            _ = builder.MapHandlers(() => new StaffFileHandlers(staffFileService, registry));
        }

        if (services.MemberAdmin is { } memberAdminService)
        {
            _ = builder.MapHandlers(() => new MemberAdminHandlers(memberAdminService, registry));
        }
    }
}
