// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nalix.Abstractions.Security;
using Nalix.Codec.Security.Primitives;
using Npgsql;
using Nx.Application.Identity.Sessions;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>
/// Proves on PostgreSQL that the single-session session-resume snapshot and permission-input reads return the same data as the
/// separate reads they replace, with strictly fewer client-to-server turns, and never cross an organization boundary.
/// </summary>
[Trait("Category", "Integration")]
#pragma warning disable CA1001 // Owned disposables are released by IAsyncLifetime.DisposeAsync.
public sealed class SessionResumeRoundTripIntegrationTests : IAsyncLifetime
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;
    private SendPathHarness _harness = null!;
    private PgTurnCountingRelay _relay = null!;
    private NpgsqlDataSource _relayed = null!;
    private PostgresIdentityStores _identity = null!;

    public SessionResumeRoundTripIntegrationTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    public async Task InitializeAsync()
    {
        _harness = await SendPathHarness.StartAsync().ConfigureAwait(false);

        NpgsqlConnectionStringBuilder upstream = new(_harness.RuntimeConnectionString);
        _relay = new PgTurnCountingRelay(upstream.Host!, upstream.Port);
        _relay.Start();

        NpgsqlConnectionStringBuilder relayed = new(_harness.RuntimeConnectionString)
        {
            Host = "127.0.0.1",
            Port = _relay.Port,
            SslMode = SslMode.Disable,
            MaxPoolSize = 1,
            MinPoolSize = 1,
        };
        _relayed = PostgresDataSourceFactory.Create(relayed.ConnectionString);
        _identity = new PostgresIdentityStores(_relayed);
    }

    public async Task DisposeAsync()
    {
        if (_relayed is not null)
        {
            await _relayed.DisposeAsync().ConfigureAwait(false);
        }

        if (_relay is not null)
        {
            await _relay.DisposeAsync().ConfigureAwait(false);
        }

        if (_harness is not null)
        {
            await _harness.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task ResumeSnapshot_ReadPhase_UsesFewerTurnsThanTheFiveOldCalls()
    {
        Seeded s = await this.SeedAsync("rs-turns").ConfigureAwait(true);

        // Warm-up so both blocks are measured against the same connection and statement state.
        _ = await this.OldFiveCallsAsync(s).ConfigureAwait(true);
        _ = await _identity.Organizations.LoadSessionResumeSnapshotAsync(s.Organization, s.Session.Id).ConfigureAwait(true);

        _relay.Reset();
        OldReads old = await this.OldFiveCallsAsync(s).ConfigureAwait(true);
        int turnsA = _relay.Turns;

        _relay.Reset();
        SessionResumeSnapshot? snapshot = await _identity.Organizations.LoadSessionResumeSnapshotAsync(s.Organization, s.Session.Id).ConfigureAwait(true);
        int turnsB = _relay.Turns;

        _output.WriteLine($"MEASURED resume read phase: old five calls = {turnsA} turns, single snapshot = {turnsB} turns");
        Assert.True(turnsB < turnsA, $"snapshot {turnsB} turns, old five calls {turnsA} turns");
        Assert.True(turnsB <= 5, $"snapshot took {turnsB} turns");

        Assert.NotNull(snapshot);
        AssertSameSession(old.Session!, snapshot.Session);
        Assert.Equal(old.Organization, snapshot.Organization);
        Assert.Equal(old.Member, snapshot.Member);
        AssertSameAssignments(old.Assignments, snapshot.Permissions.Assignments);
        AssertSameRoles(old.Catalog, snapshot.Permissions.Catalog);
        Assert.Equal(2, snapshot.Permissions.Assignments.Count);
    }

    [Fact]
    public async Task PermissionInputs_OneSession_FewerTurnsThanTwoOldCalls()
    {
        Seeded s = await this.SeedAsync("rs-perm").ConfigureAwait(true);

        _ = (await _identity.Roles.LoadMemberPermissionInputsAsync(s.Organization, s.Member).ConfigureAwait(true)).Assignments;
        _ = await _identity.Roles.ListOrganizationRolesAsync(s.Organization).ConfigureAwait(true);
        _ = await _identity.Roles.LoadMemberPermissionInputsAsync(s.Organization, s.Member).ConfigureAwait(true);

        _relay.Reset();
        IReadOnlyList<MemberAssignedRole> assignments = (await _identity.Roles.LoadMemberPermissionInputsAsync(s.Organization, s.Member).ConfigureAwait(true)).Assignments;
        IReadOnlyList<OrganizationRoleDefinition> catalog = await _identity.Roles.ListOrganizationRolesAsync(s.Organization).ConfigureAwait(true);
        int turnsA = _relay.Turns;

        _relay.Reset();
        MemberPermissionInputs inputs = await _identity.Roles.LoadMemberPermissionInputsAsync(s.Organization, s.Member).ConfigureAwait(true);
        int turnsB = _relay.Turns;

        _output.WriteLine($"MEASURED permission inputs: old two calls = {turnsA} turns, single read = {turnsB} turns");
        Assert.True(turnsB < turnsA, $"single read {turnsB} turns, old two calls {turnsA} turns");
        AssertSameAssignments(assignments, inputs.Assignments);
        AssertSameRoles(catalog, inputs.Catalog);
    }

    [Fact]
    public async Task PermissionInputs_MemberWithoutAssignments_ReturnsEmptyCatalog()
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync("rs-none", 1).ConfigureAwait(true);
        _ = await _harness.Identity.Roles.SetMemberRolesAsync(
            organization,
            members[0],
            [],
            keepsPermanentOwnerRole: true,
            _harness.Now,
            AuditLogEntry.Create(organization, members[0], AuditAction.MemberRolesUpdated, _harness.Now, targetMemberId: members[0]), basedOn: null, null).ConfigureAwait(true);

        MemberPermissionInputs inputs = await _identity.Roles.LoadMemberPermissionInputsAsync(organization, members[0]).ConfigureAwait(true);

        Assert.Empty(inputs.Assignments);
        Assert.Empty(inputs.Catalog);
    }

    [Fact]
    public async Task ResumeSnapshot_ReturnsStoredStatuses_AndOrdersTheCatalogByPriorityThenSlug()
    {
        Seeded s = await this.SeedAsync("rs-stored").ConfigureAwait(true);

        // Same priority as "support" and created after it, so only the slug puts it first.
        _ = await _harness.Identity.Roles.UpsertOrganizationRoleAsync(
            s.Organization,
            new OrganizationRoleDefinition
            {
                Id = RoleId.NewVersion7(),
                OrganizationId = s.Organization,
                Slug = "billing",
                DisplayName = "Billing",
                Priority = 50,
                AuthorityTier = PermissionLevel.USER,
                Permissions = [Permissions.ChatMessagePost],
                CreatedAt = _harness.Now,
            },
            AuditLogEntry.Create(s.Organization, s.Member, AuditAction.CustomRoleUpserted, _harness.Now), null).ConfigureAwait(true);
        NpgsqlCommand update = _harness.Admin.CreateCommand(
            $"UPDATE organization SET status = {(short)OrganizationStatus.Suspended} WHERE id = '{s.Organization.Value}';"
            + $"UPDATE member SET status = {(short)MemberStatus.Invited} WHERE organization_id = '{s.Organization.Value}' AND id = '{s.Member.Value}';");
        await using (update.ConfigureAwait(true))
        {
            Assert.Equal(2, await update.ExecuteNonQueryAsync().ConfigureAwait(true));
        }

        SessionResumeSnapshot? snapshot = await _identity.Organizations.LoadSessionResumeSnapshotAsync(s.Organization, s.Session.Id).ConfigureAwait(true);

        Assert.NotNull(snapshot);
        Assert.Equal(OrganizationStatus.Suspended, snapshot.Organization!.Status);
        Assert.Equal(MemberStatus.Invited, snapshot.Member!.Status);
        IReadOnlyList<OrganizationRoleDefinition> catalog = snapshot.Permissions.Catalog;
        Assert.Equal(
            catalog.OrderByDescending(static r => r.Priority).ThenBy(static r => r.Slug, StringComparer.Ordinal).Select(static r => r.Slug),
            catalog.Select(static r => r.Slug));
        Assert.Equal(["billing", "support"], catalog.Where(static r => r.Priority == 50).Select(static r => r.Slug));
    }

    [Fact]
    public async Task ResumeSnapshot_SessionOfAnotherOrganization_ReturnsNull()
    {
        Seeded a = await this.SeedAsync("rs-iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await _harness.SeedOrganizationAsync("rs-iso-b", 1).ConfigureAwait(true);

        SessionResumeSnapshot? cross = await _identity.Organizations.LoadSessionResumeSnapshotAsync(organizationB, a.Session.Id).ConfigureAwait(true);
        MemberPermissionInputs crossInputs = await _identity.Roles.LoadMemberPermissionInputsAsync(organizationB, a.Member).ConfigureAwait(true);
        SessionResumeSnapshot? own = await _identity.Organizations.LoadSessionResumeSnapshotAsync(a.Organization, a.Session.Id).ConfigureAwait(true);

        Assert.Null(cross);
        Assert.Empty(crossInputs.Assignments);
        Assert.Empty(crossInputs.Catalog);
        Assert.NotNull(own);
    }

    [Fact]
    public async Task ResumeSnapshot_RevokedSessionRow_IsReturnedWithRevokedAt()
    {
        Seeded s = await this.SeedAsync("rs-revoked").ConfigureAwait(true);
        bool revoked = await _identity.Sessions.RevokeDeviceSessionAsync(
            s.Organization,
            s.Session.Id,
            requiredOwnerMemberId: null,
            SessionRevokeReason.AdminRevoked,
            _harness.Now,
            AuditLogEntry.Create(s.Organization, s.Member, AuditAction.SessionRevoked, _harness.Now, targetMemberId: s.Member, targetSessionId: s.Session.Id)).ConfigureAwait(true);
        Assert.True(revoked);

        SessionResumeSnapshot? snapshot = await _identity.Organizations.LoadSessionResumeSnapshotAsync(s.Organization, s.Session.Id).ConfigureAwait(true);

        Assert.NotNull(snapshot);
        _ = Assert.NotNull(snapshot.Session.RevokedAt);
    }

    private static void AssertSameSession(DeviceSessionRecord expected, DeviceSessionRecord actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.OrganizationId, actual.OrganizationId);
        Assert.Equal(expected.MemberId, actual.MemberId);
        Assert.Equal(expected.DeviceId, actual.DeviceId);
        Assert.True(BitwiseOperations.FixedTimeEquals(expected.TokenHash, actual.TokenHash));
        Assert.Equal(expected.CreatedAt, actual.CreatedAt);
        Assert.Equal(expected.LastSeenAt, actual.LastSeenAt);
        Assert.Equal(expected.IdleExpiresAt, actual.IdleExpiresAt);
        Assert.Equal(expected.AbsoluteExpiresAt, actual.AbsoluteExpiresAt);
        Assert.Equal(expected.RevokedAt, actual.RevokedAt);
        Assert.Equal(expected.RevocationEpoch, actual.RevocationEpoch);
    }

    private static void AssertSameRoles(IReadOnlyList<OrganizationRoleDefinition> expected, IReadOnlyList<OrganizationRoleDefinition> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            AssertSameRole(expected[i], actual[i]);
        }
    }

    private static void AssertSameAssignments(IReadOnlyList<MemberAssignedRole> expected, IReadOnlyList<MemberAssignedRole> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            AssertSameRole(expected[i].Role, actual[i].Role);
            Assert.Equal(expected[i].ExpiresAtUtc, actual[i].ExpiresAtUtc);
        }
    }

    private static void AssertSameRole(OrganizationRoleDefinition expected, OrganizationRoleDefinition actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.OrganizationId, actual.OrganizationId);
        Assert.Equal(expected.Slug, actual.Slug);
        Assert.Equal(expected.DisplayName, actual.DisplayName);
        Assert.Equal(expected.Priority, actual.Priority);
        Assert.Equal(expected.AuthorityTier, actual.AuthorityTier);
        Assert.Equal(expected.IsSystem, actual.IsSystem);
        Assert.Equal(expected.Permissions, actual.Permissions);
        Assert.Equal(expected.Inherits, actual.Inherits);
        Assert.Equal(expected.CreatedAt, actual.CreatedAt);
    }

    private async Task<OldReads> OldFiveCallsAsync(Seeded s)
    {
        DeviceSessionRecord? session = await _identity.Sessions.GetDeviceSessionAsync(s.Organization, s.Session.Id).ConfigureAwait(false);
        OrganizationRecord? organization = await _identity.Organizations.GetOrganizationAsync(s.Organization).ConfigureAwait(false);
        MemberRecord? member = await _identity.Members.GetMemberAsync(s.Organization, s.Member).ConfigureAwait(false);
        IReadOnlyList<MemberAssignedRole> assignments = (await _identity.Roles.LoadMemberPermissionInputsAsync(s.Organization, s.Member).ConfigureAwait(false)).Assignments;
        IReadOnlyList<OrganizationRoleDefinition> catalog = await _identity.Roles.ListOrganizationRolesAsync(s.Organization).ConfigureAwait(false);
        return new OldReads(session, organization, member, assignments, catalog);
    }

    /// <summary>One organization, one member with the system member role plus a custom role, and one live device session.</summary>
    private async Task<Seeded> SeedAsync(string prefix)
    {
        (OrganizationId organization, List<MemberId> members) = await _harness.SeedOrganizationAsync(prefix, 1).ConfigureAwait(false);
        MemberId member = members[0];

        IReadOnlyList<OrganizationRoleDefinition> roles = await _harness.Identity.Roles.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
        RoleId memberRole = roles.Single(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        OrganizationRoleDefinition support = (await _harness.Identity.Roles.UpsertOrganizationRoleAsync(
            organization,
            new OrganizationRoleDefinition
            {
                Id = RoleId.NewVersion7(),
                OrganizationId = organization,
                Slug = "support",
                DisplayName = "Support",
                Priority = 50,
                AuthorityTier = PermissionLevel.USER,
                Permissions = [Permissions.ChatMessagePost],
                CreatedAt = _harness.Now,
            },
            AuditLogEntry.Create(organization, member, AuditAction.CustomRoleUpserted, _harness.Now), null).ConfigureAwait(false)).Saved!;
        _ = await _harness.Identity.Roles.SetMemberRolesAsync(
            organization,
            member,
            [new MemberRoleAssignment(memberRole, null), new MemberRoleAssignment(support.Id, null)],
            keepsPermanentOwnerRole: true,
            _harness.Now,
            AuditLogEntry.Create(organization, member, AuditAction.MemberRolesUpdated, _harness.Now, targetMemberId: member), basedOn: null, null).ConfigureAwait(false);

        (_, byte[] hash) = SessionToken.Mint();
        DeviceSessionRecord session = DeviceSessionRecord.CreateNew(organization, member, Guid.NewGuid(), "TestDevice", hash, _harness.Now, SignInRules.Default);
        _ = await _harness.Identity.Sessions.CompletePasswordSignInAsync(
            organization,
            (await _harness.Identity.Members.GetMemberAsync(organization, member).ConfigureAwait(false))!,
            session,
            AuditLogEntry.Create(organization, member, AuditAction.PasswordSignInSucceeded, _harness.Now, targetMemberId: member, targetSessionId: session.Id), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false);
        return new Seeded(organization, member, session);
    }

    private sealed record Seeded(OrganizationId Organization, MemberId Member, DeviceSessionRecord Session);

    private sealed record OldReads(
        DeviceSessionRecord? Session,
        OrganizationRecord? Organization,
        MemberRecord? Member,
        IReadOnlyList<MemberAssignedRole> Assignments,
        IReadOnlyList<OrganizationRoleDefinition> Catalog);
}
