// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>
/// Proves on PostgreSQL that every writer of roles or assignments waits for the organization's permission write lock, and
/// holds no member row while it waits, so it cannot deadlock with a role change that holds the lock.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PermissionWriteLockIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    private SendPathHarness _harness = null!;
    private OrganizationId _organization;
    private MemberId _member;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);
        (_organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("lock", 2).ConfigureAwait(false);
        _member = members[1];
    }

    public async Task DisposeAsync()
    {
        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public Task ErasureScrub_WaitsForThePermissionLockBeforeAnyMemberRow()
        => this.AssertWaitsAsync(() => new PostgresDataSubjectErasureStore(_harness.Runtime)
            .ScrubMemberAsync(_organization, _member, _harness.Now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted));

    [Fact]
    public Task MemberProvisioning_WaitsForThePermissionLock()
        => this.AssertWaitsAsync(() => _harness.AddMemberAsync(_organization, MemberStatus.Active));

    [Fact]
    public Task SystemRoleSeeding_WaitsForThePermissionLock()
        => this.AssertWaitsAsync(() => _harness.Identity.Roles.EnsureSystemRolesSeededAsync(
            _organization, SystemRoleCatalog.CreateSystemRoles(_organization, _harness.Now)));

    [Fact]
    public async Task MemberProvisioning_StoresTheSummaryOfTheCommittedRoles_NotTheOneComputedEarlier()
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await _harness.Identity.Roles.ListOrganizationRolesAsync(_organization).ConfigureAwait(true);
        MemberId id = MemberId.NewVersion7();

        // The record carries the summary a caller computed while the assigned role still gave admin rights.
        await _harness.Identity.Credentials.CreateProvisionedMemberAsync(
            _organization,
            new MemberRecord
            {
                OrganizationId = _organization,
                Id = id,
                DisplayName = "Late",
                EmailNormalized = "late@nx.vn",
                PasswordHash = "test-hash",
                Role = OrganizationRole.Admin,
                Capabilities = OrganizationCapabilities.Oversee,
                Status = MemberStatus.Active,
                CreatedAt = _harness.Now,
            },
            [new MemberRoleAssignment(roles.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Id, null)],
            AuditLogEntry.Create(_organization, _member, AuditAction.MemberProvisioned, _harness.Now, targetMemberId: id)).ConfigureAwait(true);

        MemberRecord stored = (await _harness.Identity.Members.GetMemberAsync(_organization, id).ConfigureAwait(true))!;
        Assert.Equal(OrganizationRole.Member, stored.Role);
        Assert.Equal(OrganizationCapabilities.None, stored.Capabilities);
    }

    // Holds the lock as a role change would, starts the write, and requires it to be waiting with every member row free.
    private async Task AssertWaitsAsync(Func<Task> write)
    {
        NpgsqlConnection holder = await _harness.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                using (NpgsqlCommand take = new("SELECT pg_advisory_xact_lock(hashtextextended('member-permissions:' || $1::text, 0));", holder, transaction))
                {
                    _ = take.Parameters.AddWithValue(_organization.Value);
                    _ = await take.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                Task writing = write();
                DateTime deadline = DateTime.UtcNow + s_timeout;
                while (!writing.IsCompleted
                    && await _harness.AdminScalarAsync<long>(
                        """
                        SELECT count(*) FROM pg_locks
                        WHERE locktype = 'advisory' AND NOT granted
                          AND database = (SELECT oid FROM pg_database WHERE datname = current_database());
                        """).ConfigureAwait(false) == 0)
                {
                    Assert.True(DateTime.UtcNow < deadline, "No lock waiter appeared.");
                    await Task.Delay(TimeSpan.FromMilliseconds(20)).ConfigureAwait(false);
                }

                Assert.False(writing.IsCompleted, "The write did not wait for the permission lock.");
                using (NpgsqlCommand rows = new("SELECT id FROM member WHERE organization_id = $1 FOR UPDATE NOWAIT;", holder, transaction))
                {
                    _ = rows.Parameters.AddWithValue(_organization.Value);
                    _ = await rows.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                await transaction.RollbackAsync().ConfigureAwait(false);
                await writing.WaitAsync(s_timeout).ConfigureAwait(false);
            }
        }
    }
}
