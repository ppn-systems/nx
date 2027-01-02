// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Npgsql;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity.Audit;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Roles;
using Nx.Infrastructure.Persistence.Identity.Sessions;

namespace Nx.Infrastructure.Persistence.Identity;

/// <summary>
/// Composition helper that builds one instance of every identity persistence store from a single data source.
/// </summary>
public sealed class PostgresIdentityStores
{
    /// <summary>Announcements.</summary>
    public PostgresAnnouncementStore Announcements { get; }

    /// <summary>Gets the organization store.</summary>
    public PostgresOrganizationStore Organizations { get; }

    /// <summary>Gets the member directory.</summary>
    public PostgresMemberDirectory Members { get; }

    /// <summary>Gets the member credential store.</summary>
    public PostgresMemberCredentialStore Credentials { get; }

    /// <summary>Gets the member administration store.</summary>
    public PostgresMemberAdministrationStore Administration { get; }

    /// <summary>Gets the device session store.</summary>
    public PostgresDeviceSessionStore Sessions { get; }

    /// <summary>Gets the organization role store.</summary>
    public PostgresOrganizationRoleStore Roles { get; }

    /// <summary>Gets the batched member role store.</summary>
    public PostgresMemberRoleBatchStore RoleBatch { get; }

    /// <summary>Gets the audit log reader.</summary>
    public PostgresAuditLogReader Audit { get; }

    /// <summary>Gets the standalone audit log writer.</summary>
    public PostgresAuditLogWriter AuditWriter { get; }

    /// <summary>Gets the privacy-notice acknowledgement store.</summary>
    public PostgresPrivacyNoticeStore PrivacyNotices { get; }

    /// <summary>Gets the local data key share store.</summary>
    public PostgresLocalDataKeyShareStore LocalDataKeyShares { get; }

    /// <summary>Gets the data-subject request store.</summary>
    public PostgresDataSubjectStores DataSubjects { get; }

    /// <summary>Initializes a new <see cref="PostgresIdentityStores"/>.</summary>
    public PostgresIdentityStores(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        this.Organizations = new PostgresOrganizationStore(dataSource);
        this.Announcements = new PostgresAnnouncementStore(dataSource);
        this.Members = new PostgresMemberDirectory(dataSource);
        this.Credentials = new PostgresMemberCredentialStore(dataSource);
        this.Administration = new PostgresMemberAdministrationStore(dataSource);
        this.Sessions = new PostgresDeviceSessionStore(dataSource);
        this.Roles = new PostgresOrganizationRoleStore(dataSource);
        this.RoleBatch = new PostgresMemberRoleBatchStore(dataSource);
        this.Audit = new PostgresAuditLogReader(dataSource);
        this.AuditWriter = new PostgresAuditLogWriter(dataSource);
        this.PrivacyNotices = new PostgresPrivacyNoticeStore(dataSource);
        this.LocalDataKeyShares = new PostgresLocalDataKeyShareStore(dataSource);
        this.DataSubjects = new PostgresDataSubjectStores(dataSource);
    }
}
