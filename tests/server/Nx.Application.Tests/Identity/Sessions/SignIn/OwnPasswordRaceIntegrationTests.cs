// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Realtime;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

/// <summary>
/// A member's own password change overlapping another change to the account, against PostgreSQL under the runtime role.
/// The other change commits after the service has read the member and before it writes.
/// </summary>
[Trait("Category", "Integration")]
public sealed class OwnPasswordRaceIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";
    private const string NewPassword = "New-Password-456!";
    private const string OtherPassword = "Other-Password-789!";

    private readonly PostgresTestDatabase _postgres = new();

    // Whole seconds, so that values survive the microsecond precision of timestamptz.
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresIdentityStores? _stores;

    public async Task InitializeAsync()
    {
        TestPbkdf2Config.EnsureFastIterations();
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnectionString = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnectionString);
        await SqlMigrationRunner.MigrateAsync(_admin).ConfigureAwait(false);
        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        NpgsqlConnectionStringBuilder runtime = new(adminConnectionString) { Username = "nx_runtime", Password = "nx_runtime_test" };
        _runtime = PostgresDataSourceFactory.Create(runtime.ConnectionString);
        _stores = new PostgresIdentityStores(_runtime);
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (_admin is not null)
        {
            await _admin.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    [InlineData(Change.Reset, true)]
    [InlineData(Change.Reset, false)]
    [InlineData(Change.Disable, true)]
    [InlineData(Change.Disable, false)]
    [InlineData(Change.Erasure, true)]
    [InlineData(Change.Erasure, false)]
    public async Task ChangeCommittingBetweenTheCheckAndTheWrite_IsNotUndone(Change change, bool hasPassword)
    {
        Seeded s = await this.SeedAsync(hasPassword).ConfigureAwait(true);
        (string? Hash, bool MustChange) left = default;

        (OpStatus status, _) = await this.ChangeAsync(s, NewPassword, async () =>
        {
            await this.ApplyAsync(s, change).ConfigureAwait(false);
            left = await this.CredentialAsync(s).ConfigureAwait(false);
        }).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, status);
        Assert.Equal(left, await this.CredentialAsync(s).ConfigureAwait(true));
        Assert.Equal(0, await this.PasswordChangedRowsAsync(s).ConfigureAwait(true));
        if (change == Change.Erasure)
        {
            Assert.Null(left.Hash);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OwnChangeCommittingFirst_LeavesTheSecondWithNoWriteAuditOrRevocation(bool hasPassword)
    {
        Seeded s = await this.SeedAsync(hasPassword).ConfigureAwait(true);

        (OpStatus second, _) = await this.ChangeAsync(s, NewPassword, async () =>
            Assert.Equal(OpStatus.Ok, await this.ChangeAsync(s, OtherPassword, revokeOthers: false).ConfigureAwait(false))).ConfigureAwait(true);

        Assert.Equal(OpStatus.Conflict, second);
        Assert.True(Pbkdf2.Encoded.Verify(OtherPassword, (await this.CredentialAsync(s).ConfigureAwait(true)).Hash!));
        Assert.Equal(1, await this.PasswordChangedRowsAsync(s).ConfigureAwait(true));
        Assert.Equal(s.Sessions.OrderBy(static id => id.Value), await this.LiveSessionsAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoOwnChangesAtOnce_ExactlyOneWins()
    {
        Seeded s = await this.SeedAsync(hasPassword: true).ConfigureAwait(true);
        TaskCompletionSource bothHaveRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        Task BarrierAsync()
        {
            if (Interlocked.Increment(ref reads) == 2)
            {
                bothHaveRead.SetResult();
            }

            return bothHaveRead.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        PasswordWriteOutcome[] writes = await Task.WhenAll(
            this.ChangeAsync(s, NewPassword, BarrierAsync),
            this.ChangeAsync(s, OtherPassword, BarrierAsync)).ConfigureAwait(true);

        OpStatus[] outcomes = [.. writes.Select(static write => write.Status)];
        Assert.Equal([OpStatus.Ok, OpStatus.Conflict], outcomes.Order());
        string winner = outcomes[0] == OpStatus.Ok ? NewPassword : OtherPassword;
        Assert.True(Pbkdf2.Encoded.Verify(winner, (await this.CredentialAsync(s).ConfigureAwait(true)).Hash!));
        Assert.Equal(1, await this.PasswordChangedRowsAsync(s).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithoutARace_ChangesThePasswordAndRevokesTheOtherSessions(bool hasPassword)
    {
        Seeded s = await this.SeedAsync(hasPassword).ConfigureAwait(true);

        (OpStatus status, _) = await this.ChangeAsync(s, NewPassword).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        (string? hash, bool mustChange) = await this.CredentialAsync(s).ConfigureAwait(true);
        Assert.True(Pbkdf2.Encoded.Verify(NewPassword, hash!));
        Assert.False(mustChange);
        Assert.Equal(1, await this.PasswordChangedRowsAsync(s).ConfigureAwait(true));
        Assert.Equal([s.Sessions[0]], await this.LiveSessionsAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task RevocationThatFails_LeavesThePasswordUnchanged()
    {
        Seeded s = await this.SeedAsync(hasPassword: true).ConfigureAwait(true);
        (string? Hash, bool MustChange) before = await this.CredentialAsync(s).ConfigureAwait(true);
        await this.ExecAsync(
            """
            CREATE FUNCTION refuse_revocation() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'revocation refused'; END $$;
            CREATE TRIGGER refuse_revocation BEFORE UPDATE OF revoked_at ON device_session FOR EACH ROW EXECUTE FUNCTION refuse_revocation();
            """).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(() => this.ChangeAsync(s, NewPassword)).ConfigureAwait(true);

        Assert.Equal(before, await this.CredentialAsync(s).ConfigureAwait(true));
        Assert.Equal(0, await this.PasswordChangedRowsAsync(s).ConfigureAwait(true));
    }

    // The service reads the member once; the hook runs after that read and before the write.
    private Task<PasswordWriteOutcome> ChangeAsync(Seeded s, string newPassword, Func<Task>? afterRead = null, bool revokeOthers = true)
    {
        IMemberDirectoryReader directory = Substitute.For<IMemberDirectoryReader>();
        _ = directory.GetMemberAsync(s.Organization, s.Member, Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            MemberRecord? member = await _stores!.Members.GetMemberAsync(s.Organization, s.Member).ConfigureAwait(false);
            if (afterRead is not null)
            {
                await afterRead().ConfigureAwait(false);
            }

            return member;
        });
        MemberAccountService accounts = new(
            directory,
            _stores!.Credentials,
            _stores.Roles,
            _stores.Sessions,
            Substitute.For<ISessionRealtimeControl>(),
            _time,
            new InMemoryStorageObjectStore(),
            new InMemoryPushDeviceRegistry(), _stores.Organizations);
        return accounts.ChangeOwnPasswordAsync(
            s.Context,
            new ChangeOwnPasswordCommand { CurrentPassword = Password, NewPassword = newPassword, RevokeOtherSessions = revokeOthers });
    }

    private async Task ApplyAsync(Seeded s, Change change)
    {
        DateTimeOffset now = _time.GetUtcNow();
        AuditLogEntry audit = AuditLogEntry.Create(s.Organization, s.Member, AuditAction.SessionRevoked, now, targetMemberId: s.Member);
        switch (change)
        {
            case Change.Reset:
                MemberMutationOutcome reset = await _stores!.Administration
                    .ResetMemberPasswordAsync(s.Organization, s.Member, Pbkdf2.Encoded.Hash(OtherPassword), SessionRevokeReason.AdminRevoked, now, audit)
                    .ConfigureAwait(false);
                Assert.Equal(MemberMutationStatus.Applied, reset.Status);
                break;
            case Change.Disable:
                MemberMutationOutcome disabled = await _stores!.Administration
                    .DisableMemberAsync(s.Organization, s.Member, SessionRevokeReason.AdminRevoked, now, audit)
                    .ConfigureAwait(false);
                Assert.Equal(MemberMutationStatus.Applied, disabled.Status);
                break;
            case Change.Erasure:
            default:
                _ = await _stores!.DataSubjects.Erasure
                    .ScrubMemberAsync(s.Organization, s.Member, now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted)
                    .ConfigureAwait(false);
                break;
        }
    }

    private async Task<Seeded> SeedAsync(bool hasPassword)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        string slug = "own-" + organization.Value.ToString("N")[20..];
        DateTimeOffset now = _time.GetUtcNow();
        await _stores!.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, now);
        await _stores.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);

        MemberId member = MemberId.NewVersion7();
        MemberRecord record = new()
        {
            OrganizationId = organization,
            Id = member,
            DisplayName = "Member",
            EmailNormalized = "own@x.vn",
            PasswordHash = hasPassword ? Pbkdf2.Encoded.Hash(Password) : null,
            MustChangePassword = true,
            Role = OrganizationRole.Member,
            Status = MemberStatus.Active,
            CreatedAt = now,
        };
        await _stores.Credentials.CreateProvisionedMemberAsync(
            organization,
            record,
            [new MemberRoleAssignment(roles.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Id, null)],
            AuditLogEntry.Create(organization, member, AuditAction.MemberProvisioned, now, targetMemberId: member)).ConfigureAwait(false);

        // The first session is the one the change is made from; the second is another device.
        List<DeviceSessionId> sessions = [];
        for (int i = 0; i < 2; i++)
        {
            (_, byte[] hash) = SessionToken.Mint();
            DeviceSessionRecord session = DeviceSessionRecord.CreateNew(organization, member, Guid.NewGuid(), "Device", hash, now, SignInRules.Default);
            MemberRecord current = (await _stores.Members.GetMemberAsync(organization, member).ConfigureAwait(false))!;
            Assert.NotNull(await _stores.Sessions.CompletePasswordSignInAsync(
                organization,
                current,
                session,
                AuditLogEntry.Create(organization, member, AuditAction.PasswordSignInSucceeded, now, targetMemberId: member), [], static _ => throw new InvalidOperationException("No device limit is set.")).ConfigureAwait(false));
            sessions.Add(session.Id);
        }

        EffectivePermissionSet permissions = await new MemberPermissionResolver(
                _stores.Roles, _stores.RoleBatch, _stores.Members, Substitute.For<ISessionRealtimeControl>(), _time)
            .ResolveEffectivePermissionsAsync(record)
            .ConfigureAwait(false);
        RequestContext context = new(
            organization,
            member,
            sessions[0],
            Guid.NewGuid(),
            permissions.ToSummaryRole(),
            permissions.ToSummaryCapabilities(),
            permissions,
            1,
            1UL,
            CancellationToken.None);
        return new Seeded(organization, member, context, sessions);
    }

    private async Task<(string? Hash, bool MustChange)> CredentialAsync(Seeded s)
    {
        MemberRecord member = (await _stores!.Members.GetMemberAsync(s.Organization, s.Member).ConfigureAwait(false))!;
        return (member.PasswordHash, member.MustChangePassword);
    }

    private async Task<List<DeviceSessionId>> LiveSessionsAsync(Seeded s)
    {
        IReadOnlyList<DeviceSessionRecord> live = await _stores!.Sessions
            .ListActiveDeviceSessionsAsync(s.Organization, s.Member, _time.GetUtcNow(), 10)
            .ConfigureAwait(false);
        return [.. live.Select(static session => session.Id).OrderBy(static id => id.Value)];
    }

    private async Task<long> PasswordChangedRowsAsync(Seeded s)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(
            $"SELECT count(*) FROM audit_log WHERE organization_id = '{s.Organization.Value}' AND action = {(int)AuditAction.PasswordChanged};");
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    /// <summary>The change that commits between the check and the write.</summary>
    public enum Change
    {
        /// <summary>An administrator resets the password.</summary>
        Reset,

        /// <summary>An administrator disables the member.</summary>
        Disable,

        /// <summary>The member is erased.</summary>
        Erasure,
    }

    private sealed record Seeded(OrganizationId Organization, MemberId Member, RequestContext Context, List<DeviceSessionId> Sessions);
}
