// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Infrastructure.Persistence.Identity.Members;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Identity.Roles;

namespace Nx.Infrastructure.Persistence.Identity.Sessions;

/// <summary>
/// Reads the whole session-resume snapshot (session, member, organization, role assignments, role catalog)
/// in one pinned tenant transaction: the session row first (it fixes the member id), then the four dependent
/// reads in a single batch. No statement is added; every one is an existing identity SQL constant
/// that already carries <c>organization_id</c> (the organization lookup is the existing global-table read by id).
/// </summary>
internal static class SessionResumeSnapshotQuery
{
    public static async Task<SessionResumeSnapshot?> ReadAsync(
        NpgsqlDataSource dataSource,
        OrganizationId organizationId,
        DeviceSessionId sessionId,
        CancellationToken ct)
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(dataSource, organizationId, ct).ConfigureAwait(false);
        await using (db.ConfigureAwait(false))
        {
            NpgsqlBatchCommand first = db.CreateFirstCommand(DeviceSessionSql.GetDeviceSession);
            _ = first.Parameters.AddWithValue(organizationId.Value);
            _ = first.Parameters.AddWithValue(sessionId.Value);

            DeviceSessionRecord? session = null;
            NpgsqlDataReader sessionReader = await db.ExecuteFirstReaderAsync(ct).ConfigureAwait(false);
            await using (sessionReader.ConfigureAwait(false))
            {
                if (await sessionReader.ReadAsync(ct).ConfigureAwait(false))
                {
                    session = await IdentityDataReaderMapper.ReadDeviceSessionAsync(sessionReader, ct).ConfigureAwait(false);
                }
            }

            if (session is null)
            {
                return null;
            }

            NpgsqlBatch batch = new(db.Connection) { Transaction = db.Transaction };
            await using (batch.ConfigureAwait(false))
            {
                NpgsqlBatchCommand memberCmd = new(MemberSql.GetMember);
                _ = memberCmd.Parameters.AddWithValue(organizationId.Value);
                _ = memberCmd.Parameters.AddWithValue(session.MemberId.Value);
                batch.BatchCommands.Add(memberCmd);

                NpgsqlBatchCommand organizationCmd = new(OrganizationSql.GetOrganizationById);
                _ = organizationCmd.Parameters.AddWithValue(organizationId.Value);
                batch.BatchCommands.Add(organizationCmd);

                NpgsqlBatchCommand assignmentsCmd = new(OrganizationRoleSql.ListMemberRoleAssignments);
                _ = assignmentsCmd.Parameters.AddWithValue(organizationId.Value);
                _ = assignmentsCmd.Parameters.AddWithValue(session.MemberId.Value);
                batch.BatchCommands.Add(assignmentsCmd);

                NpgsqlBatchCommand catalogCmd = new(OrganizationRoleSql.ListOrganizationRoles);
                _ = catalogCmd.Parameters.AddWithValue(organizationId.Value);
                batch.BatchCommands.Add(catalogCmd);

                MemberRecord? member = null;
                OrganizationRecord? organization = null;
                List<MemberAssignedRole> assignments = [];
                List<OrganizationRoleDefinition> catalog = [];

                NpgsqlDataReader reader = await batch.ExecuteReaderAsync(ct).ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        member = await IdentityDataReaderMapper.ReadMemberAsync(reader, ct).ConfigureAwait(false);
                    }

                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    if (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        organization = await IdentityDataReaderMapper.ReadOrganizationAsync(reader, ct).ConfigureAwait(false);
                    }

                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        OrganizationRoleDefinition role = await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false);
                        DateTimeOffset? expiresAt = await reader.IsDBNullAsync(11, ct).ConfigureAwait(false)
                            ? null
                            : await reader.GetFieldValueAsync<DateTimeOffset>(11, ct).ConfigureAwait(false);
                        assignments.Add(new MemberAssignedRole(role, expiresAt));
                    }

                    _ = await reader.NextResultAsync(ct).ConfigureAwait(false);
                    while (await reader.ReadAsync(ct).ConfigureAwait(false))
                    {
                        catalog.Add(await IdentityDataReaderMapper.ReadRoleDefinitionAsync(reader, ct).ConfigureAwait(false));
                    }
                }

                // The catalog is only consumed when the member has assignments (same rule as the separate reads).
                bool hasAssignments = member is not null && assignments.Count > 0;
                return new SessionResumeSnapshot
                {
                    Session = session,
                    Organization = organization,
                    Member = member,
                    Permissions = new MemberPermissionInputs
                    {
                        Assignments = hasAssignments ? assignments : [],
                        Catalog = hasAssignments ? catalog : [],
                    },
                };
            }
        }
    }
}
