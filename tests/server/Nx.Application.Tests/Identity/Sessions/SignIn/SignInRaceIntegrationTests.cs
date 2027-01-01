// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Identity.Sessions;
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
/// A password sign-in overlapping a change that ends sessions, against PostgreSQL under the runtime role. Each pair runs
/// with the change holding the member first and with the sign-in holding it first.
/// </summary>
[Trait("Category", "Integration")]
public sealed class SignInRaceIntegrationTests : IAsyncLifetime
{
    private const string Password = "Test-Password-123!";
    private const string NewPassword = "New-Password-456!";
    private const string Email = "race@x.vn";

    private readonly PostgresTestDatabase _postgres = new();

    // Whole seconds, so that values survive the microsecond precision of timestamptz.
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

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
    [InlineData(Change.Disable, true)]
    [InlineData(Change.Disable, false)]
    [InlineData(Change.Reset, true)]
    [InlineData(Change.Reset, false)]
    [InlineData(Change.OwnPassword, false)]
    [InlineData(Change.Erasure, true)]
    [InlineData(Change.Erasure, false)]
    public async Task ChangeCommittingWhileASignInIsVerified_LeavesNoNewSession(Change change, bool firstSignIn)
    {
        Seeded s = await this.SeedAsync(firstSignIn).ConfigureAwait(true);
        Task changing;
        Task<SignInWithPasswordOutcome> signingIn;

        // The change takes the member row and then stops at a table the sign-in does not read before it asks for that row.
        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction hold = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (hold.ConfigureAwait(true))
            {
                string table = change == Change.Erasure ? "push_device" : "audit_log";
                await LockAsync(holder, hold, $"LOCK TABLE {table} IN EXCLUSIVE MODE;").ConfigureAwait(true);
                changing = this.ApplyAsync(s, change);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                signingIn = s.SignInAsync();
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await hold.CommitAsync().ConfigureAwait(true);
            }
        }

        await changing.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        SignInWithPasswordOutcome outcome = await signingIn.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.False(outcome.Succeeded);
        Assert.Equal(change == Change.Disable ? IdentityAuthFailure.AccountDisabled : IdentityAuthFailure.InvalidCredentials, outcome.Failure);
        Assert.True(string.IsNullOrEmpty(outcome.SessionToken));
        Assert.Equal(s.KeptSessions(change), await this.LiveSessionsAsync(s).ConfigureAwait(true));
        Assert.Equal(StatusAfter(change, firstSignIn ? MemberStatus.Invited : MemberStatus.Active), await this.StatusAsync(s).ConfigureAwait(true));
        Assert.Equal(s.SucceededSignIns, await this.SucceededSignInsAsync(s).ConfigureAwait(true));
        if (firstSignIn || change == Change.Erasure)
        {
            Assert.Null(await this.LastSeenAsync(s).ConfigureAwait(true));
        }
    }

    [Theory]
    [InlineData(Change.Disable, true)]
    [InlineData(Change.Disable, false)]
    [InlineData(Change.Reset, true)]
    [InlineData(Change.Reset, false)]
    [InlineData(Change.OwnPassword, false)]
    [InlineData(Change.Erasure, true)]
    [InlineData(Change.Erasure, false)]
    public async Task ChangeWaitingForASignIn_RevokesTheSessionItWrote(Change change, bool firstSignIn)
    {
        Seeded s = await this.SeedAsync(firstSignIn).ConfigureAwait(true);
        Task<SignInWithPasswordOutcome> signingIn;
        Task changing;

        // The sign-in takes the member row and writes the session, then stops at its audit row.
        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction hold = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (hold.ConfigureAwait(true))
            {
                await LockAsync(holder, hold, "LOCK TABLE audit_log IN EXCLUSIVE MODE;").ConfigureAwait(true);
                signingIn = s.SignInAsync();
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                changing = this.ApplyAsync(s, change);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await hold.CommitAsync().ConfigureAwait(true);
            }
        }

        SignInWithPasswordOutcome outcome = await signingIn.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
        await changing.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.True(outcome.Succeeded);
        Assert.Equal(s.KeptSessions(change), await this.LiveSessionsAsync(s).ConfigureAwait(true));
        Assert.Equal(StatusAfter(change, MemberStatus.Active), await this.StatusAsync(s).ConfigureAwait(true));
    }

    [Fact]
    public async Task ErasureOverlappingADisable_DoesNotDeadlock()
    {
        Seeded s = await this.SeedAsync(firstSignIn: false).ConfigureAwait(true);
        Task disabling;
        Task erasing;

        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction hold = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (hold.ConfigureAwait(true))
            {
                await LockAsync(holder, hold, $"SELECT 1 FROM member WHERE organization_id = '{s.Organization.Value}' AND id = '{s.Member.Value}' FOR UPDATE;").ConfigureAwait(true);
                disabling = this.ApplyAsync(s, Change.Disable);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                erasing = this.ApplyAsync(s, Change.Erasure);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await hold.CommitAsync().ConfigureAwait(true);
            }
        }

        await Task.WhenAll(disabling, erasing).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Empty(await this.LiveSessionsAsync(s).ConfigureAwait(true));
        Assert.Equal(MemberStatus.Disabled, await this.StatusAsync(s).ConfigureAwait(true));
    }

    private static MemberStatus StatusAfter(Change change, MemberStatus before)
        => change is Change.Disable or Change.Erasure ? MemberStatus.Disabled : before;

    private static async Task LockAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        using NpgsqlCommand command = new(sql, connection, transaction);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task ApplyAsync(Seeded s, Change change)
    {
        DateTimeOffset now = _time.GetUtcNow();
        AuditLogEntry audit = AuditLogEntry.Create(s.Organization, s.Member, AuditAction.SessionRevoked, now, targetMemberId: s.Member);
        switch (change)
        {
            case Change.Disable:
                MemberMutationOutcome disabled = await s.Stores.Administration
                    .DisableMemberAsync(s.Organization, s.Member, SessionRevokeReason.AdminRevoked, now, audit)
                    .ConfigureAwait(false);
                Assert.Equal(MemberMutationStatus.Applied, disabled.Status);
                break;
            case Change.Reset:
                MemberMutationOutcome reset = await s.Stores.Administration
                    .ResetMemberPasswordAsync(s.Organization, s.Member, Pbkdf2.Encoded.Hash(NewPassword), SessionRevokeReason.AdminRevoked, now, audit)
                    .ConfigureAwait(false);
                Assert.Equal(MemberMutationStatus.Applied, reset.Status);
                break;
            case Change.OwnPassword:
                (OpStatus changed, _) = await s.Accounts.ChangeOwnPasswordAsync(
                    s.Current!.Value,
                    new ChangeOwnPasswordCommand { CurrentPassword = Password, NewPassword = NewPassword, RevokeOtherSessions = true })
                    .ConfigureAwait(false);
                Assert.Equal(OpStatus.Ok, changed);
                break;
            case Change.Erasure:
            default:
                _ = await s.Stores.DataSubjects.Erasure
                    .ScrubMemberAsync(s.Organization, s.Member, now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted)
                    .ConfigureAwait(false);
                break;
        }
    }

    private async Task<Seeded> SeedAsync(bool firstSignIn)
    {
        PostgresIdentityStores stores = new(_runtime!);
        OrganizationId organization = OrganizationId.NewVersion7();
        string slug = "race-" + organization.Value.ToString("N")[20..];
        DateTimeOffset now = _time.GetUtcNow();
        await stores.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, now);
        await stores.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);

        MemberId member = MemberId.NewVersion7();
        await stores.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = Email,
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
                Role = OrganizationRole.Member,
                Status = firstSignIn ? MemberStatus.Invited : MemberStatus.Active,
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roles.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Id, null)],
            AuditLogEntry.Create(organization, member, AuditAction.MemberProvisioned, now, targetMemberId: member)).ConfigureAwait(false);

        ISessionRealtimeControl realtime = Substitute.For<ISessionRealtimeControl>();
        MemberPermissionResolver permissions = new(stores.Roles, stores.RoleBatch, stores.Members, realtime, _time);
        IdentitySessionService identity = new(
            stores.Organizations,
            stores.Members,
            stores.Sessions,
            new ConnectionAuthThrottle(),
            permissions,
            realtime,
            _time,
            NullLogger<IdentitySessionService>.Instance,
            new InMemoryPushDeviceRegistry(),
            stores.AuditWriter);
        MemberAccountService accounts = new(
            stores.Members,
            stores.Credentials,
            stores.Roles,
            stores.Sessions,
            realtime,
            _time,
            new InMemoryStorageObjectStore(),
            new InMemoryPushDeviceRegistry(), stores.Organizations);

        Seeded seeded = new(stores, organization, member, slug, identity, accounts);
        if (!firstSignIn)
        {
            // A session on another device, which the own password change is made from.
            SignInWithPasswordOutcome earlier = await seeded.SignInAsync().ConfigureAwait(false);
            Assert.True(earlier.Succeeded);
            seeded.Earlier = new DeviceSessionId(earlier.DeviceSessionId.Value);
            seeded.SucceededSignIns = 1;
            seeded.Current = new RequestContext(
                organization,
                member,
                earlier.DeviceSessionId,
                earlier.DeviceId,
                earlier.Role,
                earlier.Capabilities,
                earlier.Permissions!,
                1,
                1UL,
                CancellationToken.None);
        }

        return seeded;
    }

    private async Task<List<DeviceSessionId>> LiveSessionsAsync(Seeded s)
    {
        IReadOnlyList<DeviceSessionRecord> live = await s.Stores.Sessions
            .ListActiveDeviceSessionsAsync(s.Organization, s.Member, _time.GetUtcNow(), 10)
            .ConfigureAwait(false);
        return [.. live.Select(static session => session.Id)];
    }

    private async Task<MemberStatus> StatusAsync(Seeded s)
        => (MemberStatus)(byte)(short)(await this.ScalarAsync(
            $"SELECT status FROM member WHERE organization_id = '{s.Organization.Value}' AND id = '{s.Member.Value}';").ConfigureAwait(false))!;

    private async Task<object?> LastSeenAsync(Seeded s)
    {
        object? value = await this.ScalarAsync(
            $"SELECT last_seen_at FROM member WHERE organization_id = '{s.Organization.Value}' AND id = '{s.Member.Value}';").ConfigureAwait(false);
        return value is DBNull ? null : value;
    }

    private async Task<long> SucceededSignInsAsync(Seeded s)
        => (long)(await this.ScalarAsync(
            $"SELECT count(*) FROM audit_log WHERE organization_id = '{s.Organization.Value}' AND action = {(int)AuditAction.PasswordSignInSucceeded};").ConfigureAwait(false))!;

    private async Task<object?> ScalarAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        return await command.ExecuteScalarAsync().ConfigureAwait(false);
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task WaitForLockWaitersAsync(int waiters)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        using NpgsqlCommand command = _admin!.CreateCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock';");
        while ((long)(await command.ExecuteScalarAsync(timeout.Token).ConfigureAwait(false))! < waiters)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token).ConfigureAwait(false);
        }
    }

    /// <summary>The change that overlaps the sign-in.</summary>
    public enum Change
    {
        /// <summary>An administrator disables the member.</summary>
        Disable,

        /// <summary>An administrator resets the password.</summary>
        Reset,

        /// <summary>The member changes the password and signs out other devices.</summary>
        OwnPassword,

        /// <summary>The member is erased.</summary>
        Erasure,
    }

    private sealed class Seeded(
        PostgresIdentityStores stores,
        OrganizationId organization,
        MemberId member,
        string slug,
        IdentitySessionService identity,
        MemberAccountService accounts)
    {
        public PostgresIdentityStores Stores { get; } = stores;

        public OrganizationId Organization { get; } = organization;

        public MemberId Member { get; } = member;

        public MemberAccountService Accounts { get; } = accounts;

        public DeviceSessionId? Earlier { get; set; }

        public RequestContext? Current { get; set; }

        public long SucceededSignIns { get; set; }

        public Task<SignInWithPasswordOutcome> SignInAsync()
            => identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
            {
                ConnectionKey = 1,
                OrganizationSlug = slug,
                Email = Email,
                Password = Password,
                DeviceId = Guid.NewGuid(),
                DeviceName = "Phone",
            });

        // Only the own password change keeps a session: the one it was made from.
        public List<DeviceSessionId> KeptSessions(Change change)
            => change == Change.OwnPassword ? [this.Earlier!.Value] : [];
    }
}
