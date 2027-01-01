// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>Two writers of one role or of one member: exactly one is saved, and the other writes nothing.</summary>
[Trait("Category", "Integration")]
public sealed class PostgresRoleWriteConflictIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _dataSource;
    private PostgresIdentityStores? _store;

    private PostgresIdentityStores Store => _store!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        _dataSource = PostgresDataSourceFactory.Create(_postgres.GetConnectionString());
        await SqlMigrationRunner.MigrateAsync(_dataSource).ConfigureAwait(false);
        _store = new PostgresIdentityStores(_dataSource);
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task TwoEditsOfOneRole_ExactlyOneIsSaved_AndOneAuditRowIsWritten()
    {
        Organization organization = await this.SeedAsync("rw-edit").ConfigureAwait(true);
        OrganizationRoleDefinition stored = await this.CreateRoleAsync(organization, "support").ConfigureAwait(true);
        long auditBefore = await this.AuditCountAsync(organization, AuditAction.CustomRoleUpserted).ConfigureAwait(true);

        OrganizationRoleDefinition?[] outcomes = await this.RaceAsync(
            organization,
            () => this.UpsertAsync(organization, stored with { DisplayName = "First" }),
            () => this.UpsertAsync(organization, stored with { DisplayName = "Second" })).ConfigureAwait(true);

        OrganizationRoleDefinition saved = Assert.Single(outcomes, static o => o is not null)!;
        OrganizationRoleDefinition now = await this.RoleAsync(organization, "support").ConfigureAwait(true);
        Assert.Equal(saved.DisplayName, now.DisplayName);
        Assert.NotEqual(stored.Revision, now.Revision);
        Assert.Equal(auditBefore + 1, await this.AuditCountAsync(organization, AuditAction.CustomRoleUpserted).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoCreationsOfOneRole_ExactlyOneIsSaved_AndOneAuditRowIsWritten()
    {
        Organization organization = await this.SeedAsync("rw-create").ConfigureAwait(true);

        OrganizationRoleDefinition?[] outcomes = await this.RaceAsync(
            organization,
            () => this.UpsertAsync(organization, NewRole(organization, "support", "First")),
            () => this.UpsertAsync(organization, NewRole(organization, "support", "Second"))).ConfigureAwait(true);

        OrganizationRoleDefinition saved = Assert.Single(outcomes, static o => o is not null)!;
        Assert.Equal(saved.DisplayName, (await this.RoleAsync(organization, "support").ConfigureAwait(true)).DisplayName);
        Assert.Equal(1L, await this.AuditCountAsync(organization, AuditAction.CustomRoleUpserted).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoChangesOfOneMember_ExactlyOneIsSaved_AndOneAuditRowIsWritten()
    {
        Organization organization = await this.SeedAsync("rw-member").ConfigureAwait(true);
        MemberId member = await this.AddMemberAsync(organization).ConfigureAwait(true);
        MemberRoleGrant[] basedOn = [new(SystemRoleCatalog.MemberSlug, null)];

        SetMemberRolesOutcome[] outcomes = await this.RaceAsync(
            organization,
            () => this.SetRolesAsync(organization, member, basedOn, (SystemRoleCatalog.AuditorSlug, null)),
            () => this.SetRolesAsync(organization, member, basedOn, (SystemRoleCatalog.SupervisorSlug, null))).ConfigureAwait(true);

        _ = Assert.Single(outcomes, static o => o.Status == MemberMutationStatus.Applied);
        _ = Assert.Single(outcomes, static o => o.Status == MemberMutationStatus.Stale);
        string slug = Assert.Single(await this.GrantsAsync(organization, member).ConfigureAwait(true)).Slug;
        Assert.Equal(outcomes[0].Status == MemberMutationStatus.Applied ? SystemRoleCatalog.AuditorSlug : SystemRoleCatalog.SupervisorSlug, slug);
        Assert.Equal(1L, await this.AuditCountAsync(organization, AuditAction.MemberRolesUpdated).ConfigureAwait(true));
    }

    [Fact]
    public async Task TimeLimitedRole_KeepsItsDate_WhenAnotherRoleIsAdded()
    {
        Organization organization = await this.SeedAsync("rw-expiry").ConfigureAwait(true);
        MemberId member = await this.AddMemberAsync(organization).ConfigureAwait(true);
        DateTimeOffset end = s_now.AddDays(3);
        _ = await this.SetRolesAsync(organization, member, null, (SystemRoleCatalog.AuditorSlug, end)).ConfigureAwait(true);
        MemberRoleGrant[] basedOn = [.. await this.GrantsAsync(organization, member).ConfigureAwait(true)];

        SetMemberRolesOutcome outcome = await this.SetRolesAsync(
            organization, member, basedOn, (SystemRoleCatalog.AuditorSlug, basedOn[0].ExpiresAtUtc), (SystemRoleCatalog.SupervisorSlug, null)).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Applied, outcome.Status);
        IReadOnlyList<MemberRoleGrant> after = await this.GrantsAsync(organization, member).ConfigureAwait(true);
        Assert.Equal(end, after.Single(static g => g.Slug == SystemRoleCatalog.AuditorSlug).ExpiresAtUtc);
        Assert.Null(after.Single(static g => g.Slug == SystemRoleCatalog.SupervisorSlug).ExpiresAtUtc);
    }

    [Fact]
    public async Task ARoleThatRanOutSinceItWasRead_IsNoConflict()
    {
        Organization organization = await this.SeedAsync("rw-ranout").ConfigureAwait(true);
        MemberId member = await this.AddMemberAsync(organization).ConfigureAwait(true);
        _ = await this.SetRolesAsync(organization, member, null, (SystemRoleCatalog.MemberSlug, null), (SystemRoleCatalog.AuditorSlug, s_now.AddHours(1))).ConfigureAwait(true);
        MemberRoleGrant[] basedOn = [.. await this.GrantsAsync(organization, member).ConfigureAwait(true)];

        SetMemberRolesOutcome outcome = await this.Store.Roles.SetMemberRolesAsync(
            organization.Id,
            member,
            [new MemberRoleAssignment(organization.Role(SystemRoleCatalog.SupervisorSlug), null)],
            keepsPermanentOwnerRole: false,
            s_now.AddHours(2),
            AuditLogEntry.Create(organization.Id, member, AuditAction.MemberRolesUpdated, s_now, targetMemberId: member),
            basedOn, null).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Applied, outcome.Status);
    }

    [Fact]
    public async Task Delete_NamingAnOlderRevision_DeletesNothing_AndARecreatedRoleHasANewRevision()
    {
        Organization organization = await this.SeedAsync("rw-delete").ConfigureAwait(true);
        OrganizationRoleDefinition first = await this.CreateRoleAsync(organization, "support").ConfigureAwait(true);
        OrganizationRoleDefinition edited = (await this.UpsertAsync(organization, first with { DisplayName = "Edited" }).ConfigureAwait(true))!;

        Assert.Null(await this.DeleteAsync(organization, first).ConfigureAwait(true));
        Assert.Equal(0L, await this.AuditCountAsync(organization, AuditAction.CustomRoleDeleted).ConfigureAwait(true));
        Assert.NotNull(await this.DeleteAsync(organization, edited).ConfigureAwait(true));
        OrganizationRoleDefinition again = await this.CreateRoleAsync(organization, "support").ConfigureAwait(true);

        Assert.NotEqual(first.Revision, again.Revision);
        Assert.NotEqual(edited.Revision, again.Revision);
        Assert.Null(await this.UpsertAsync(organization, edited with { DisplayName = "Late" }).ConfigureAwait(true));
    }

    [Fact]
    public async Task RoleAndRevisionOfAnotherOrganization_AreNotFound()
    {
        Organization organization = await this.SeedAsync("rw-mine").ConfigureAwait(true);
        Organization other = await this.SeedAsync("rw-other").ConfigureAwait(true);
        OrganizationRoleDefinition theirs = await this.CreateRoleAsync(other, "support").ConfigureAwait(true);

        OrganizationRoleDefinition? written = await this.UpsertAsync(organization, theirs with { OrganizationId = organization.Id, DisplayName = "Taken" }).ConfigureAwait(true);
        IReadOnlyList<MemberId>? deleted = await this.DeleteAsync(organization, theirs).ConfigureAwait(true);

        Assert.Null(written);
        Assert.Null(deleted);
        OrganizationRoleDefinition kept = await this.RoleAsync(other, "support").ConfigureAwait(true);
        Assert.Equal((theirs.DisplayName, theirs.Revision), (kept.DisplayName, kept.Revision));
        Assert.DoesNotContain(await this.Store.Roles.ListOrganizationRolesAsync(organization.Id).ConfigureAwait(true), static r => r.Slug == "support");
    }

    /// <summary>Holds the organization's permission-write lock until both writers wait for it, so the two really overlap.</summary>
    private async Task<T[]> RaceAsync<T>(Organization organization, Func<Task<T>> first, Func<Task<T>> second)
    {
        NpgsqlConnection gate = await _dataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (gate.ConfigureAwait(false))
        {
            NpgsqlTransaction transaction = await gate.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                using NpgsqlCommand take = new("SELECT pg_advisory_xact_lock(hashtextextended('member-permissions:' || $1::text, 0))", gate, transaction);
                _ = take.Parameters.AddWithValue(organization.Id.Value);
                _ = await take.ExecuteNonQueryAsync().ConfigureAwait(false);

                Task<T> one = Task.Run(first);
                Task<T> two = Task.Run(second);
                long waiting = 0;
                for (int i = 0; i < 500 && waiting < 2; i++)
                {
                    await Task.Delay(20).ConfigureAwait(false);
                    waiting = await this.ScalarAsync("SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())").ConfigureAwait(false);
                }

                Assert.Equal(2, waiting);
                await transaction.RollbackAsync().ConfigureAwait(false);
                return await Task.WhenAll(one, two).ConfigureAwait(false);
            }
        }
    }

    private static OrganizationRoleDefinition NewRole(Organization organization, string slug, string name)
        => new()
        {
            Id = RoleId.NewVersion7(),
            OrganizationId = organization.Id,
            Slug = slug,
            DisplayName = name,
            Priority = 50,
            AuthorityTier = Nalix.Abstractions.Security.PermissionLevel.USER,
            Permissions = [Permissions.ChatMessagePost],
            CreatedAt = s_now,
        };

    private async Task<OrganizationRoleDefinition?> UpsertAsync(Organization organization, OrganizationRoleDefinition role)
        => (await this.Store.Roles.UpsertOrganizationRoleAsync(organization.Id, role, AuditLogEntry.Create(organization.Id, null, AuditAction.CustomRoleUpserted, s_now), null).ConfigureAwait(false)).Saved;

    private async Task<OrganizationRoleDefinition> CreateRoleAsync(Organization organization, string slug)
        => (await this.UpsertAsync(organization, NewRole(organization, slug, slug)).ConfigureAwait(false))!;

    private async Task<IReadOnlyList<MemberId>?> DeleteAsync(Organization organization, OrganizationRoleDefinition role)
        => (await this.Store.Roles.DeleteCustomOrganizationRoleAsync(
            organization.Id, role.Id, role.Slug, role.Revision, s_now, AuditLogEntry.Create(organization.Id, null, AuditAction.CustomRoleDeleted, s_now), null).ConfigureAwait(false)).Holders;

    private async Task<OrganizationRoleDefinition> RoleAsync(Organization organization, string slug)
        => (await this.Store.Roles.ListOrganizationRolesAsync(organization.Id).ConfigureAwait(false)).Single(r => r.Slug == slug);

    private Task<SetMemberRolesOutcome> SetRolesAsync(Organization organization, MemberId member, MemberRoleGrant[]? basedOn, params (string Slug, DateTimeOffset? Ends)[] roles)
        => this.Store.Roles.SetMemberRolesAsync(
            organization.Id,
            member,
            [.. roles.Select(r => new MemberRoleAssignment(organization.Role(r.Slug), r.Ends))],
            keepsPermanentOwnerRole: false,
            s_now,
            AuditLogEntry.Create(organization.Id, member, AuditAction.MemberRolesUpdated, s_now, targetMemberId: member),
            basedOn, null);

    private async Task<IReadOnlyList<MemberRoleGrant>> GrantsAsync(Organization organization, MemberId member)
        => (await this.Store.Members.ListMembersForAdminAsync(organization.Id, s_now).ConfigureAwait(false)).Single(r => r.Id == member).RoleGrants;

    private Task<long> AuditCountAsync(Organization organization, AuditAction action)
        => this.ScalarAsync(
            "SELECT count(*) FROM audit_log WHERE organization_id = $1 AND action = $2",
            organization.Id.Value,
            (short)action);

    private async Task<long> ScalarAsync(string sql, params object[] args)
    {
        NpgsqlConnection connection = await _dataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            using NpgsqlCommand command = new(sql, connection);
            foreach (object value in args)
            {
                _ = command.Parameters.AddWithValue(value);
            }

            return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task<Organization> SeedAsync(string slug)
    {
        OrganizationId id = OrganizationId.NewVersion7();
        await this.Store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = id,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(id, s_now);
        await this.Store.Roles.EnsureSystemRolesSeededAsync(id, roles).ConfigureAwait(false);
        return new Organization(id, roles);
    }

    private async Task<MemberId> AddMemberAsync(Organization organization)
    {
        MemberId id = MemberId.NewVersion7();
        await this.Store.Credentials.CreateProvisionedMemberAsync(
            organization.Id,
            new MemberRecord
            {
                OrganizationId = organization.Id,
                Id = id,
                DisplayName = "Target",
                EmailNormalized = $"{id.Value:N}@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(organization.Role(SystemRoleCatalog.MemberSlug), null)],
            AuditLogEntry.Create(organization.Id, id, AuditAction.MemberProvisioned, s_now, targetMemberId: id)).ConfigureAwait(false);
        return id;
    }

    private sealed record Organization(OrganizationId Id, IReadOnlyList<OrganizationRoleDefinition> Roles)
    {
        public RoleId Role(string slug) => this.Roles.Single(r => r.Slug == slug).Id;
    }
}
