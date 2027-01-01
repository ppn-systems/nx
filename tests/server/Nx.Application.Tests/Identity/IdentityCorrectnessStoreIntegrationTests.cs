// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity;

[Trait("Category", "Integration")]
public sealed class IdentityCorrectnessStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

        NpgsqlConnection conn = await _adminDataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                        CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                    END IF;
                END
                $$;
                """,
                conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task UpdateMemberProfile_PersistsAllFieldsAndReturnsTheUpdatedRow()
    {
        Seeded s = await this.SeedAsync("idc-profile").ConfigureAwait(true);
        MemberId id = await s.AddMemberAsync("profile@x.vn", "Before", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberRecord current = (await s.Store.Members.GetMemberAsync(s.Organization, id).ConfigureAwait(true))!;

        (OpStatus status, MemberRecord? updated) = await s.Store.Credentials.UpdateMemberProfileAsync(
            s.Organization,
            current with
            {
                DisplayName = "Nguyễn Văn A",
                BioDescription = "Tiểu sử",
                Gender = MemberGender.Male,
                BirthDay = 7,
                BirthMonth = 11,
                BirthYear = 1990,
                PhoneNumber = "+84901234567",
                AvatarObjectId = null,
                CoverObjectId = null,
            }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.NotNull(updated);
        AssertProfile(updated);
        MemberRecord? reread = await s.Store.Members.GetMemberAsync(s.Organization, id).ConfigureAwait(true);
        Assert.NotNull(reread);
        AssertProfile(reread);

        static void AssertProfile(MemberRecord m)
        {
            Assert.Equal("Nguyễn Văn A", m.DisplayName);
            Assert.Equal("Tiểu sử", m.BioDescription);
            Assert.Equal(MemberGender.Male, m.Gender);
            Assert.Equal((byte)7, m.BirthDay);
            Assert.Equal((byte)11, m.BirthMonth);
            Assert.Equal((short)1990, m.BirthYear);
            Assert.Equal("+84901234567", m.PhoneNumber);
            Assert.Null(m.AvatarObjectId);
            Assert.Null(m.CoverObjectId);
        }
    }

    [Fact]
    public async Task UpdateMemberProfile_MemberOfAnotherOrganization_IsNotFoundAndChangesNothing()
    {
        Seeded a = await this.SeedAsync("idc-prof-a").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("idc-prof-b").ConfigureAwait(true);
        MemberId victim = await b.AddMemberAsync("victim@x.vn", "Victim", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberRecord original = (await b.Store.Members.GetMemberAsync(b.Organization, victim).ConfigureAwait(true))!;

        (OpStatus status, MemberRecord? result) = await a.Store.Credentials.UpdateMemberProfileAsync(
            a.Organization,
            original with { OrganizationId = a.Organization, DisplayName = "Hijacked", PhoneNumber = "000" }).ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, status);
        Assert.Null(result);
        MemberRecord? unchanged = await b.Store.Members.GetMemberAsync(b.Organization, victim).ConfigureAwait(true);
        Assert.Equal("Victim", unchanged!.DisplayName);
        Assert.Equal(original.PhoneNumber, unchanged.PhoneNumber);
    }

    [Fact]
    public async Task SetMemberRoles_DemotingTheOnlyActiveOwner_ReturnsConflictAndWritesNothing()
    {
        Seeded s = await this.SeedAsync("idc-sole").ConfigureAwait(true);
        int epochBefore = (await s.Store.Members.GetMemberAsync(s.Organization, s.Owner).ConfigureAwait(true))!.PermissionEpoch;

        SetMemberRolesOutcome outcome = await s.DemoteAsync(s.Owner, s.Owner).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Conflict, outcome.Status);
        Assert.Equal([s.Owner], await s.Store.Roles.ListMembersByRolesAsync(s.Organization, [s.OwnerRoleId], s_now).ConfigureAwait(true));
        Assert.Empty(await s.Store.Audit.ListAuditEntriesAsync(s.Organization, new AuditLogQuery { Actions = [AuditAction.MemberRolesUpdated], Limit = 10 }).ConfigureAwait(true));
        Assert.Equal(epochBefore, (await s.Store.Members.GetMemberAsync(s.Organization, s.Owner).ConfigureAwait(true))!.PermissionEpoch);
    }

    [Fact]
    public async Task SetMemberRoles_DemotingAnOwnerWhenAnotherActiveOwnerExists_Applies()
    {
        Seeded s = await this.SeedAsync("idc-two").ConfigureAwait(true);
        MemberId second = await s.AddMemberAsync("second@x.vn", "Second", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);

        SetMemberRolesOutcome outcome = await s.DemoteAsync(s.Owner, second).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Applied, outcome.Status);
        Assert.True(outcome.PermissionEpoch > 0);
        Assert.Equal([s.Owner], await s.Store.Roles.ListMembersByRolesAsync(s.Organization, [s.OwnerRoleId], s_now).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetMemberRoles_OnlyOtherOwnerIsDisabled_DemotionIsConflict()
    {
        Seeded s = await this.SeedAsync("idc-disabled").ConfigureAwait(true);
        MemberId second = await s.AddMemberAsync("second@x.vn", "Second", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        MemberMutationOutcome disabled = await s.Store.Administration.DisableMemberAsync(
            s.Organization,
            second,
            SessionRevokeReason.AccountDisabled,
            s_now,
            AuditLogEntry.Create(s.Organization, s.Owner, AuditAction.MemberDisabled, s_now, targetMemberId: second)).ConfigureAwait(true);
        Assert.Equal(MemberMutationStatus.Applied, disabled.Status);

        SetMemberRolesOutcome outcome = await s.DemoteAsync(second, s.Owner).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Conflict, outcome.Status);
    }

    [Fact]
    public async Task SetMemberRoles_TwoOwnersDemoteEachOtherConcurrently_ExactlyOneWins()
    {
        for (int i = 0; i < 20; i++)
        {
            Seeded s = await this.SeedAsync($"idc-mutual-{i}").ConfigureAwait(true);
            MemberId other = await s.AddMemberAsync($"other{i}@x.vn", "Other", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);

            TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<SetMemberRolesOutcome> first = Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                return await s.DemoteAsync(other, s.Owner).ConfigureAwait(false);
            });
            Task<SetMemberRolesOutcome> second = Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                return await s.DemoteAsync(s.Owner, other).ConfigureAwait(false);
            });
            gate.SetResult();
            SetMemberRolesOutcome[] outcomes = await Task.WhenAll(first, second).ConfigureAwait(true);

            Assert.Equal(1, outcomes.Count(static o => o.Status == MemberMutationStatus.Applied));
            Assert.Equal(1, outcomes.Count(static o => o.Status == MemberMutationStatus.Conflict));
            _ = Assert.Single(await s.Store.Roles.ListMembersByRolesAsync(s.Organization, [s.OwnerRoleId], s_now).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task SetMemberRoles_DemoteVersusDisableOfTheOtherOwner_ExactlyOneWins()
    {
        for (int i = 0; i < 20; i++)
        {
            Seeded s = await this.SeedAsync($"idc-race-{i}").ConfigureAwait(true);
            MemberId b = await s.AddMemberAsync($"b{i}@x.vn", "B", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);

            TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            // A demotes B while B disables A.
            Task<MemberMutationStatus> demote = Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                return (await s.DemoteAsync(s.Owner, b).ConfigureAwait(false)).Status;
            });
            Task<MemberMutationStatus> disable = Task.Run(async () =>
            {
                await gate.Task.ConfigureAwait(false);
                MemberMutationOutcome o = await s.Store.Administration.DisableMemberAsync(
                    s.Organization,
                    s.Owner,
                    SessionRevokeReason.AccountDisabled,
                    s_now,
                    AuditLogEntry.Create(s.Organization, b, AuditAction.MemberDisabled, s_now, targetMemberId: s.Owner)).ConfigureAwait(false);
                return o.Status;
            });
            gate.SetResult();
            MemberMutationStatus[] statuses = await Task.WhenAll(demote, disable).ConfigureAwait(true);

            Assert.Equal(1, statuses.Count(static x => x == MemberMutationStatus.Applied));
            Assert.Equal(1, statuses.Count(static x => x == MemberMutationStatus.Conflict));

            int activeOwners = 0;
            foreach (MemberId owner in await s.Store.Roles.ListMembersByRolesAsync(s.Organization, [s.OwnerRoleId], s_now).ConfigureAwait(true))
            {
                MemberRecord? m = await s.Store.Members.GetMemberAsync(s.Organization, owner).ConfigureAwait(true);
                if (m is { Status: MemberStatus.Active })
                {
                    activeOwners++;
                }
            }

            Assert.Equal(1, activeOwners);
        }
    }

    [Fact]
    public async Task EnsureSystemRolesSeeded_SecondCallWithSameCatalog_ChangesNoEpoch()
    {
        Seeded s = await this.SeedAsync("seed-steady").ConfigureAwait(true);
        MemberId holder = await s.AddMemberAsync("steady@x.vn", "Steady", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        int before = (await s.Store.Members.GetMemberAsync(s.Organization, holder).ConfigureAwait(true))!.PermissionEpoch;

        await s.Store.Roles.EnsureSystemRolesSeededAsync(s.Organization, SystemRoleCatalog.CreateSystemRoles(s.Organization, s_now)).ConfigureAwait(true);

        Assert.Equal(before, (await s.Store.Members.GetMemberAsync(s.Organization, holder).ConfigureAwait(true))!.PermissionEpoch);
    }

    [Fact]
    public async Task EnsureSystemRolesSeeded_StaleGrants_SyncedAndHoldersEpochBumpedInOneOrganizationOnly()
    {
        Seeded a = await this.SeedAsync("seed-stale-a").ConfigureAwait(true);
        Seeded b = await this.SeedAsync("seed-stale-b").ConfigureAwait(true);
        MemberId holderA = await a.AddMemberAsync("a-member@x.vn", "A", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId otherRoleA = await a.AddMemberAsync("a-guest@x.vn", "A guest", SystemRoleCatalog.GuestSlug).ConfigureAwait(true);
        MemberId holderB = await b.AddMemberAsync("b-member@x.vn", "B", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        int epochA = (await a.Store.Members.GetMemberAsync(a.Organization, holderA).ConfigureAwait(true))!.PermissionEpoch;
        int epochOther = (await a.Store.Members.GetMemberAsync(a.Organization, otherRoleA).ConfigureAwait(true))!.PermissionEpoch;
        int epochB = (await b.Store.Members.GetMemberAsync(b.Organization, holderB).ConfigureAwait(true))!.PermissionEpoch;

        IReadOnlyList<OrganizationRoleDefinition> original = SystemRoleCatalog.CreateSystemRoles(a.Organization, s_now);
        List<OrganizationRoleDefinition> altered = [.. original];
        int index = altered.FindIndex(static r => r.Slug == SystemRoleCatalog.MemberSlug);
        altered[index] = altered[index] with { Permissions = [Permissions.ChatMessagePost] };
        await a.Store.Roles.EnsureSystemRolesSeededAsync(a.Organization, altered).ConfigureAwait(true);

        Assert.Equal(epochA + 1, (await a.Store.Members.GetMemberAsync(a.Organization, holderA).ConfigureAwait(true))!.PermissionEpoch);
        Assert.Equal(epochOther, (await a.Store.Members.GetMemberAsync(a.Organization, otherRoleA).ConfigureAwait(true))!.PermissionEpoch);
        Assert.Equal(epochB, (await b.Store.Members.GetMemberAsync(b.Organization, holderB).ConfigureAwait(true))!.PermissionEpoch);

        await a.Store.Roles.EnsureSystemRolesSeededAsync(a.Organization, original).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> stored = await a.Store.Roles.ListOrganizationRolesAsync(a.Organization).ConfigureAwait(true);
        Assert.Equal(
            original.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Permissions.OrderBy(static x => x, StringComparer.Ordinal),
            stored.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Permissions.OrderBy(static x => x, StringComparer.Ordinal));
    }

    [Fact]
    public async Task SetMemberRoles_ThreeRolesWithOneExpiry_PersistsEveryRowAndExpiry()
    {
        Seeded s = await this.SeedAsync("setroles-three").ConfigureAwait(true);
        MemberId target = await s.AddMemberAsync("t@x.vn", "T", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        DateTimeOffset expiry = s_now.AddDays(5);
        IReadOnlyList<OrganizationRoleDefinition> roles = await s.Store.Roles.ListOrganizationRolesAsync(s.Organization).ConfigureAwait(true);
        RoleId admin = roles.Single(static r => r.Slug == SystemRoleCatalog.AdminSlug).Id;
        RoleId auditor = roles.Single(static r => r.Slug == SystemRoleCatalog.AuditorSlug).Id;

        SetMemberRolesOutcome outcome = await s.Store.Roles.SetMemberRolesAsync(
            s.Organization,
            target,
            [new MemberRoleAssignment(s.MemberRoleId, null), new MemberRoleAssignment(admin, expiry), new MemberRoleAssignment(auditor, null)],
            keepsPermanentOwnerRole: false,
            s_now,
            AuditLogEntry.Create(s.Organization, s.Owner, AuditAction.MemberRolesUpdated, s_now, targetMemberId: target), basedOn: null, null).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Applied, outcome.Status);
        IReadOnlyList<MemberAssignedRole> stored = (await s.Store.Roles.LoadMemberPermissionInputsAsync(s.Organization, target).ConfigureAwait(true)).Assignments;
        Assert.Equal(3, stored.Count);
        Assert.Equal(expiry, stored.Single(r => r.Role.Id == admin).ExpiresAtUtc);
        Assert.Null(stored.Single(r => r.Role.Id == auditor).ExpiresAtUtc);
        Assert.Null(stored.Single(r => r.Role.Id == s.MemberRoleId).ExpiresAtUtc);
    }

    [Fact]
    public async Task CreateProvisionedMember_TwoRoles_PersistsBothRows()
    {
        Seeded s = await this.SeedAsync("provision-two").ConfigureAwait(true);

        MemberId id = await s.AddMemberAsync("two@x.vn", "Two", SystemRoleCatalog.MemberSlug, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        IReadOnlyList<MemberAssignedRole> stored = (await s.Store.Roles.LoadMemberPermissionInputsAsync(s.Organization, id).ConfigureAwait(true)).Assignments;
        Assert.Equal(
            [SystemRoleCatalog.AdminSlug, SystemRoleCatalog.MemberSlug],
            stored.Select(static r => r.Role.Slug).OrderBy(static x => x, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateMember_NameAndEmailByTwoAdministrators_BothChangesSurvive_AndEachAuditRowNamesItsField(bool atOnce)
    {
        Seeded s = await this.SeedAsync(atOnce ? "edit-at-once" : "edit-stale").ConfigureAwait(true);
        MemberId second = await s.AddMemberAsync("second@x.vn", "Second", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        MemberId target = await s.AddMemberAsync("typo@x.vn", "Old Name", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberAdminService service = this.CreateAdminService(s);
        RequestContext a = await ContextAsync(s, s.Owner, SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        RequestContext b = await ContextAsync(s, second, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        if (atOnce)
        {
            // Both commands are held at the row lock, so both are in flight when either one writes.
            NpgsqlConnection gate = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
            await using (gate.ConfigureAwait(true))
            {
                NpgsqlTransaction hold = await gate.BeginTransactionAsync().ConfigureAwait(true);
                await using (hold.ConfigureAwait(true))
                {
                    using (NpgsqlCommand lockRow = new("SELECT 1 FROM member WHERE organization_id = $1 AND id = $2 FOR UPDATE", gate, hold))
                    {
                        _ = lockRow.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = s.Organization.Value });
                        _ = lockRow.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = target.Value });
                        _ = await lockRow.ExecuteScalarAsync().ConfigureAwait(true);
                    }

                    Task<OpStatus> email = service.UpdateAsync(b, target, string.Empty, "right@x.vn");
                    Task<OpStatus> name = service.UpdateAsync(a, target, "New Name", string.Empty);
                    await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                    await hold.CommitAsync().ConfigureAwait(true);

                    Assert.Equal(OpStatus.Ok, await email.ConfigureAwait(true));
                    Assert.Equal(OpStatus.Ok, await name.ConfigureAwait(true));
                }
            }
        }
        else
        {
            Assert.Equal(OpStatus.Ok, await service.UpdateAsync(b, target, string.Empty, "right@x.vn").ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await service.UpdateAsync(a, target, "New Name", string.Empty).ConfigureAwait(true));
        }

        MemberRecord stored = (await s.Store.Members.GetMemberAsync(s.Organization, target).ConfigureAwait(true))!;
        Assert.Equal("New Name", stored.DisplayName);
        Assert.Equal("right@x.vn", stored.EmailNormalized);

        List<(Guid Actor, string Detail)> rows = await this.MemberUpdateAuditAsync(s, target).ConfigureAwait(true);
        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, r => r.Actor == b.MemberId.Value && r.Detail.Contains("email", StringComparison.Ordinal) && !r.Detail.Contains("displayName", StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Actor == a.MemberId.Value && r.Detail.Contains("displayName", StringComparison.Ordinal) && !r.Detail.Contains("email", StringComparison.Ordinal));
    }

    [Fact]
    public async Task UpdateMember_TwoAdministratorsTypingTheSameNewName_LeaveOneAuditRow()
    {
        Seeded s = await this.SeedAsync("edit-twice").ConfigureAwait(true);
        MemberId second = await s.AddMemberAsync("second@x.vn", "Second", SystemRoleCatalog.AdminSlug).ConfigureAwait(true);
        MemberId target = await s.AddMemberAsync("t@x.vn", "Old Name", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberAdminService service = this.CreateAdminService(s);
        RequestContext a = await ContextAsync(s, s.Owner, SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        RequestContext b = await ContextAsync(s, second, SystemRoleCatalog.AdminSlug).ConfigureAwait(true);

        NpgsqlConnection gate = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (gate.ConfigureAwait(true))
        {
            NpgsqlTransaction hold = await gate.BeginTransactionAsync().ConfigureAwait(true);
            await using (hold.ConfigureAwait(true))
            {
                using (NpgsqlCommand lockRow = new("SELECT 1 FROM member WHERE organization_id = $1 AND id = $2 FOR UPDATE", gate, hold))
                {
                    _ = lockRow.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = s.Organization.Value });
                    _ = lockRow.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = target.Value });
                    _ = await lockRow.ExecuteScalarAsync().ConfigureAwait(true);
                }

                Task<OpStatus> first = service.UpdateAsync(a, target, "New Name", string.Empty);
                Task<OpStatus> other = service.UpdateAsync(b, target, "New Name", string.Empty);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await hold.CommitAsync().ConfigureAwait(true);

                Assert.Equal(OpStatus.Ok, await first.ConfigureAwait(true));
                Assert.Equal(OpStatus.Ok, await other.ConfigureAwait(true));
            }
        }

        _ = Assert.Single(await this.MemberUpdateAuditAsync(s, target).ConfigureAwait(true));
    }

    [Fact]
    public async Task UpdateMemberIdentity_SameValues_WritesNoAudit_AndATakenEmailIsAConflict()
    {
        Seeded s = await this.SeedAsync("edit-same").ConfigureAwait(true);
        _ = await s.AddMemberAsync("taken@x.vn", "Taken", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        MemberId target = await s.AddMemberAsync("t@x.vn", "T", SystemRoleCatalog.MemberSlug).ConfigureAwait(true);
        AuditLogEntry Audit(bool name, bool email) => AuditLogEntry.Create(s.Organization, s.Owner, AuditAction.MemberUpdatedByAdmin, s_now, targetMemberId: target);

        MemberMutationOutcome same = await s.Store.Administration.UpdateMemberIdentityAsync(s.Organization, target, "T", "t@x.vn", Audit).ConfigureAwait(true);
        MemberMutationOutcome absent = await s.Store.Administration.UpdateMemberIdentityAsync(s.Organization, target, null, null, Audit).ConfigureAwait(true);
        MemberMutationOutcome taken = await s.Store.Administration.UpdateMemberIdentityAsync(s.Organization, target, "Renamed", "taken@x.vn", Audit).ConfigureAwait(true);

        Assert.Equal(MemberMutationStatus.Unchanged, same.Status);
        Assert.Equal(MemberMutationStatus.Unchanged, absent.Status);
        Assert.Equal(MemberMutationStatus.Conflict, taken.Status);
        Assert.Equal("T", (await s.Store.Members.GetMemberAsync(s.Organization, target).ConfigureAwait(true))!.DisplayName);
        Assert.Empty(await this.MemberUpdateAuditAsync(s, target).ConfigureAwait(true));
    }

    private MemberAdminService CreateAdminService(Seeded s)
    {
        SilentRealtimeControl realtime = new();
        FakeTimeProvider time = new(s_now);
        MemberPermissionResolver resolver = new(s.Store.Roles, s.Store.RoleBatch, s.Store.Members, realtime, time);
        return new MemberAdminService(
            s.Store.Members,
            s.Store.Administration,
            s.Store.Sessions,
            resolver,
            realtime,
            time,
            new InMemoryPushDeviceRegistry(),
            new InMemoryDataSubjectStore(),
            s.Store.Organizations);
    }

    private static async Task<RequestContext> ContextAsync(Seeded s, MemberId member, string roleSlug)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await s.Store.Roles.ListOrganizationRolesAsync(s.Organization).ConfigureAwait(true);
        return new RequestContext(
            s.Organization,
            member,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Member,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([roles.Single(r => r.Slug == roleSlug)]),
            1,
            1UL,
            CancellationToken.None);
    }

    private async Task WaitForLockWaitersAsync(int count)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        while (true)
        {
            using NpgsqlCommand cmd = _adminDataSource!.CreateCommand(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'");
            if ((long)(await cmd.ExecuteScalarAsync(timeout.Token).ConfigureAwait(true))! >= count)
            {
                return;
            }

            await Task.Delay(20, timeout.Token).ConfigureAwait(true);
        }
    }

    private async Task<List<(Guid Actor, string Detail)>> MemberUpdateAuditAsync(Seeded s, MemberId target)
    {
        using NpgsqlCommand cmd = _adminDataSource!.CreateCommand(
            "SELECT actor_member_id, detail_json::text FROM audit_log WHERE organization_id = $1 AND target_member_id = $2 AND action = $3");
        _ = cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = s.Organization.Value });
        _ = cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = target.Value });
        _ = cmd.Parameters.Add(new NpgsqlParameter<short> { TypedValue = (short)AuditAction.MemberUpdatedByAdmin });
        List<(Guid, string)> rows = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(true);
        await using (reader.ConfigureAwait(true))
        {
            while (await reader.ReadAsync().ConfigureAwait(true))
            {
                rows.Add((reader.GetGuid(0), await reader.IsDBNullAsync(1).ConfigureAwait(true) ? string.Empty : reader.GetString(1)));
            }
        }

        return rows;
    }

    private async Task<Seeded> SeedAsync(string slug)
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId owner = MemberId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(true);
        Seeded seeded = new(store, organization, owner, roles);
        await seeded.CreateMemberAsync(owner, $"{slug}-owner@x.vn", "Owner", SystemRoleCatalog.OwnerSlug).ConfigureAwait(true);
        return seeded;
    }

    private sealed class SilentRealtimeControl : ISessionRealtimeControl
    {
        public Task DisconnectDeviceSessionAsync(OrganizationId organizationId, MemberId memberId, DeviceSessionId sessionId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task DisconnectMemberAsync(OrganizationId organizationId, MemberId memberId, SessionRevokeReason reason, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task NotifyMemberPermissionsChangedAsync(OrganizationId organizationId, MemberId memberId, EffectivePermissionSet permissions, int permissionEpoch, CancellationToken ct = default)
            => Task.CompletedTask;
    }

    private sealed class Seeded(PostgresIdentityStores store, OrganizationId organization, MemberId owner, IReadOnlyList<OrganizationRoleDefinition> roles)
    {
        public PostgresIdentityStores Store { get; } = store;

        public OrganizationId Organization { get; } = organization;

        public MemberId Owner { get; } = owner;

        public RoleId OwnerRoleId { get; } = roles.Single(r => r.Slug == SystemRoleCatalog.OwnerSlug).Id;

        public RoleId MemberRoleId { get; } = roles.Single(r => r.Slug == SystemRoleCatalog.MemberSlug).Id;

        public async Task<MemberId> AddMemberAsync(string email, string name, params string[] roleSlugs)
        {
            MemberId id = MemberId.NewVersion7();
            await this.CreateMemberAsync(id, email, name, roleSlugs).ConfigureAwait(false);
            return id;
        }

        public async Task CreateMemberAsync(MemberId id, string email, string name, params string[] roleSlugs)
        {
            List<MemberRoleAssignment> assignments = [];
            for (int i = 0; i < roleSlugs.Length; i++)
            {
                assignments.Add(new MemberRoleAssignment(roles.Single(r => r.Slug == roleSlugs[i]).Id, null));
            }

            await this.Store.Credentials.CreateProvisionedMemberAsync(
                this.Organization,
                new MemberRecord
                {
                    OrganizationId = this.Organization,
                    Id = id,
                    DisplayName = name,
                    EmailNormalized = email,
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    PasswordHash = "hash",
                    CreatedAt = s_now,
                },
                assignments,
                AuditLogEntry.Create(this.Organization, null, AuditAction.MemberProvisioned, s_now, targetMemberId: id)).ConfigureAwait(false);
        }

        /// <summary>Assigns only the <c>member</c> role to <paramref name="target"/> without keeping the owner role.</summary>
        public Task<SetMemberRolesOutcome> DemoteAsync(MemberId actor, MemberId target)
            => this.Store.Roles.SetMemberRolesAsync(
                this.Organization,
                target,
                [new MemberRoleAssignment(this.MemberRoleId, null)],
                keepsPermanentOwnerRole: false,
                s_now,
                AuditLogEntry.Create(this.Organization, actor, AuditAction.MemberRolesUpdated, s_now, targetMemberId: target), basedOn: null, null);

        public async Task<DeviceSessionId> AddSessionAsync(
            MemberId member,
            DateTimeOffset idleExpiresAt,
            DateTimeOffset absoluteExpiresAt,
            DateTimeOffset? lastSeenAt = null)
        {
            DeviceSessionId id = DeviceSessionId.NewVersion7();
            _ = await this.Store.Sessions.CompletePasswordSignInAsync(
                this.Organization,
                (await this.Store.Members.GetMemberAsync(this.Organization, member).ConfigureAwait(false))!,
                new DeviceSessionRecord
                {
                    OrganizationId = this.Organization,
                    Id = id,
                    MemberId = member,
                    DeviceId = Guid.NewGuid(),
                    DeviceName = "Device",
                    TokenHash = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32),
                    CreatedAt = s_now.AddDays(-2),
                    LastSeenAt = lastSeenAt ?? s_now.AddDays(-2),
                    IdleExpiresAt = idleExpiresAt,
                    AbsoluteExpiresAt = absoluteExpiresAt,
                },
                AuditLogEntry.Create(this.Organization, member, AuditAction.PasswordSignInSucceeded, s_now, targetMemberId: member), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false);
            return id;
        }
    }
}
