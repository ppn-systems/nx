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
using Nx.Application.Identity.Organizations;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Application.Tests.Identity.Organizations;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Push;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Identity.Sessions;
using Nx.Domain.Push;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions.SignIn;

/// <summary>The sign-in rules an organization sets for itself, against PostgreSQL under the runtime role.</summary>
[Trait("Category", "Integration")]
public sealed class SignInRulesIntegrationTests : IAsyncLifetime
{
    private const string Password = "Pass-1234";

    private readonly PostgresTestDatabase _postgres = new();

    // Whole seconds, so that values survive the microsecond precision of timestamptz.
    private readonly FakeTimeProvider _time = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    private readonly OpenConnections _open = new();
    private readonly ISessionRealtimeControl _realtime = Substitute.For<ISessionRealtimeControl>();
    private readonly InMemoryPushDeviceRegistry _push = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;
    private PostgresIdentityStores _stores = null!;
    private IdentitySessionService _identity = null!;
    private OrganizationSettingsService _settings = null!;
    private MemberAccountService _accounts = null!;
    private MemberAdminService _members = null!;
    private OpenSessionPass _pass = null!;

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
        MemberPermissionResolver permissions = new(_stores.Roles, _stores.RoleBatch, _stores.Members, _realtime, _time);
        _identity = new IdentitySessionService(
            _stores.Organizations, _stores.Members, _stores.Sessions, new ConnectionAuthThrottle(), permissions, _realtime, _time,
            NullLogger<IdentitySessionService>.Instance, _push, _stores.AuditWriter, _open);
        _settings = new OrganizationSettingsService(_stores.Organizations, Substitute.For<IOrganizationRealtimeNotifier>(), _time, _stores.Sessions, _open);
        _accounts = new MemberAccountService(
            _stores.Members, _stores.Credentials, _stores.Roles, _stores.Sessions, _realtime, _time, new InMemoryStorageObjectStore(), _push, _stores.Organizations);
        _members = new MemberAdminService(
            _stores.Members, _stores.Administration, _stores.Sessions, permissions, _realtime, _time, _push, new InMemoryDataSubjectStore(), _stores.Organizations);
        _pass = new OpenSessionPass(_stores.Organizations, _stores.Sessions, _open, _time, NullLogger.Instance);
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

    [Fact]
    public async Task WithoutAnyChange_TheRulesAreTheOnesFromBefore()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);

        (OpStatus status, SignInRules rules, int version) = await _settings.GetSignInRulesAsync(tenant.Admin).ConfigureAwait(true);
        List<Session> sessions = [];
        for (int i = 0; i < 4; i++)
        {
            sessions.Add(await this.SignInAsync(tenant).ConfigureAwait(true));
        }

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal(new SignInRules(8, 30, 90, 0), rules);
        Assert.Equal(0, version);
        Assert.Equal(4, (await this.LiveAsync(tenant).ConfigureAwait(true)).Count);
        DeviceSessionRecord stored = await this.ReadAsync(tenant, sessions[0]).ConfigureAwait(true);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromDays(30), stored.IdleExpiresAt);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromDays(90), stored.AbsoluteExpiresAt);
        Assert.Equal(OpStatus.Ok, (await this.ProvisionAsync(tenant, "eight@x.vn", "12345678").ConfigureAwait(true)).Status);
    }

    [Theory]
    [InlineData(7, 30, 90, 0)]
    [InlineData(65, 30, 90, 0)]
    [InlineData(8, 0, 90, 0)]
    [InlineData(8, 31, 90, 0)]
    [InlineData(8, 1, 0, 0)]
    [InlineData(8, 30, 91, 0)]
    [InlineData(8, 30, 29, 0)]
    [InlineData(8, 30, 90, -1)]
    [InlineData(8, 30, 90, 21)]
    public async Task ARuleOutsideItsRange_IsRefusedByTheServiceAndByTheDatabase(int password, int idle, int max, int devices)
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);

        OpStatus status = await _settings.SetSignInRulesAsync(tenant.Admin, new SignInRules(password, idle, max, devices), 0).ConfigureAwait(true);
        PostgresException refused = await Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(
            $"UPDATE organization SET min_password_length = {password}, session_idle_days = {idle}, session_max_days = {max}, max_devices = {devices} WHERE id = '{tenant.Id.Value}';")).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        Assert.Equal(SignInRules.Default, (await _settings.GetSignInRulesAsync(tenant.Admin).ConfigureAwait(true)).Rules);
    }

    [Theory]
    [InlineData(2, 90)]
    [InlineData(2, 2)]
    public async Task AShorterSessionRule_EndsAnExistingSessionAtResume_AndALongerOneDoesNotReviveIt(int idle, int max)
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Session session = await this.SignInAsync(tenant).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromDays(3));

        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(8, idle, max, 0)).ConfigureAwait(true));
        AuthenticateSessionOutcome ended = await _identity.AuthenticateSessionAsync(session.Token, session.Device).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, SignInRules.Default).ConfigureAwait(true));
        AuthenticateSessionOutcome stillEnded = await _identity.AuthenticateSessionAsync(session.Token, session.Device).ConfigureAwait(true);

        Assert.False(ended.Succeeded);
        Assert.False(stillEnded.Succeeded);
    }

    [Fact]
    public async Task AShorterSessionRule_ClosesAnOpenConnectionAtTheNextPass()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Session old = await this.SignInAsync(tenant).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromDays(10));
        Session recent = await this.SignInAsync(tenant).ConfigureAwait(true);
        _open.Add(tenant, old.Id);
        _open.Add(tenant, recent.Id);

        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(8, 5, 5, 0)).ConfigureAwait(true));
        await _pass.RunOnceAsync().ConfigureAwait(true);

        Assert.Equal([old.Id], _open.Closed);
    }

    [Fact]
    public async Task AShorterIdleRule_DoesNotEndTheSessionOfAnOpenConnection()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Session session = await this.SignInAsync(tenant).ConfigureAwait(true);
        _open.Add(tenant, session.Id);
        _time.Advance(TimeSpan.FromDays(3));

        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(8, 2, 90, 0)).ConfigureAwait(true));
        await _pass.RunOnceAsync().ConfigureAwait(true);

        Assert.Empty(_open.Closed);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromDays(2), (await this.ReadAsync(tenant, session).ConfigureAwait(true)).IdleExpiresAt);
    }

    [Fact]
    public async Task OverTheDeviceLimit_TheSessionUnusedForLongestEnds_AndItsAuditRowSaysWhy()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(8, 30, 90, 2)).ConfigureAwait(true));
        Session first = await this.SignInLaterAsync(tenant).ConfigureAwait(true);
        Session second = await this.SignInLaterAsync(tenant).ConfigureAwait(true);
        await this.RegisterPushAsync(tenant, first).ConfigureAwait(true);
        await this.RegisterPushAsync(tenant, second).ConfigureAwait(true);

        Session third = await this.SignInLaterAsync(tenant).ConfigureAwait(true);

        Assert.Equal(Ids(second, third), await this.LiveAsync(tenant).ConfigureAwait(true));
        Assert.Equal(SessionRevokeReason.DeviceLimit, (await this.ReadAsync(tenant, first).ConfigureAwait(true)).RevokeReason);
        AuditLogEntry row = Assert.Single(await this.AuditsAsync(tenant, AuditAction.SessionRevoked).ConfigureAwait(true));
        Assert.Equal(first.Id, row.TargetSessionId);
        Assert.Contains("\"reason\":8", row.DetailJson!.Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        await _realtime.Received(1).DisconnectDeviceSessionAsync(tenant.Id, tenant.Member, first.Id, SessionRevokeReason.DeviceLimit, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(second.Id.Value, Assert.Single(_push.Active(tenant.Id, tenant.Member)).DeviceSessionId);
    }

    [Fact]
    public async Task TheSameDeviceSigningInAgain_DoesNotCountTwice()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(8, 30, 90, 2)).ConfigureAwait(true));
        Session first = await this.SignInLaterAsync(tenant).ConfigureAwait(true);
        Session second = await this.SignInLaterAsync(tenant).ConfigureAwait(true);

        Session again = await this.SignInLaterAsync(tenant, second.Device).ConfigureAwait(true);

        Assert.Equal(Ids(first, again), await this.LiveAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task ALoweredDeviceLimit_EndsNobodyUntilTheNextSignIn_AndKeepsAnOpenConnectionFirst()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Session first = await this.SignInLaterAsync(tenant).ConfigureAwait(true);
        Session second = await this.SignInLaterAsync(tenant).ConfigureAwait(true);
        Session third = await this.SignInLaterAsync(tenant).ConfigureAwait(true);
        _open.Add(tenant, first.Id);

        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(8, 30, 90, 2)).ConfigureAwait(true));
        Assert.Equal(3, (await this.LiveAsync(tenant).ConfigureAwait(true)).Count);
        Session fourth = await this.SignInLaterAsync(tenant).ConfigureAwait(true);

        Assert.Equal(Ids(first, fourth), await this.LiveAsync(tenant).ConfigureAwait(true));
        Assert.Equal(SessionRevokeReason.DeviceLimit, (await this.ReadAsync(tenant, second).ConfigureAwait(true)).RevokeReason);
        Assert.Equal(SessionRevokeReason.DeviceLimit, (await this.ReadAsync(tenant, third).ConfigureAwait(true)).RevokeReason);
    }

    [Fact]
    public async Task TwoSignInsAtOnce_CannotExceedTheDeviceLimit()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(8, 30, 90, 1)).ConfigureAwait(true));
        Task<Session> one;
        Task<Session> two;

        // Holding audit_log keeps the first sign-in open, with its session written, while the second one starts.
        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction hold = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (hold.ConfigureAwait(true))
            {
                using (NpgsqlCommand command = new("LOCK TABLE audit_log IN EXCLUSIVE MODE;", holder, hold))
                {
                    _ = await command.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                one = this.SignInAsync(tenant);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                two = this.SignInAsync(tenant);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await hold.CommitAsync().ConfigureAwait(true);
            }
        }

        _ = await Task.WhenAll(one, two).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        _ = Assert.Single(await this.LiveAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task ALongerPasswordRule_AppliesWhereAPasswordIsSet_AndKeepsAShorterOneSigningIn()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(12, 30, 90, 0)).ConfigureAwait(true));
        Session session = await this.SignInAsync(tenant).ConfigureAwait(true);

        ProvisionMemberOutcome provision = await this.ProvisionAsync(tenant, "new@x.vn", "elevenchars").ConfigureAwait(true);
        PasswordWriteOutcome reset = await _members.ResetPasswordAsync(tenant.Admin, tenant.Member, "elevenchars").ConfigureAwait(true);
        PasswordWriteOutcome own = await _accounts.ChangeOwnPasswordAsync(
            session.Context, new ChangeOwnPasswordCommand { CurrentPassword = Password, NewPassword = "elevenchars" }).ConfigureAwait(true);
        PasswordWriteOutcome longEnough = await _accounts.ChangeOwnPasswordAsync(
            session.Context, new ChangeOwnPasswordCommand { CurrentPassword = Password, NewPassword = "twelve-chars" }).ConfigureAwait(true);

        Assert.Equal((OpStatus.Invalid, 12), (provision.Status, provision.MinPasswordLength));
        Assert.Equal(new PasswordWriteOutcome(OpStatus.Invalid, 12), reset);
        Assert.Equal(new PasswordWriteOutcome(OpStatus.Invalid, 12), own);
        Assert.Equal(OpStatus.Ok, longEnough.Status);
    }

    [Fact]
    public async Task EachOrganizationKeepsItsOwnRules()
    {
        Organization strict = await this.SeedAsync().ConfigureAwait(true);
        Organization other = await this.SeedAsync().ConfigureAwait(true);
        Session untouched = await this.SignInAsync(other).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromDays(3));

        Assert.Equal(OpStatus.Ok, await this.SaveAsync(strict, new SignInRules(16, 1, 1, 1)).ConfigureAwait(true));

        Assert.Equal(SignInRules.Default, (await _settings.GetSignInRulesAsync(other.Admin).ConfigureAwait(true)).Rules);
        Assert.True((await _identity.AuthenticateSessionAsync(untouched.Token, untouched.Device).ConfigureAwait(true)).Succeeded);
        _ = await this.SignInAsync(other).ConfigureAwait(true);
        Assert.Equal(2, (await this.LiveAsync(other).ConfigureAwait(true)).Count);
        Assert.Empty(await this.AuditsAsync(other, AuditAction.SignInRulesChanged).ConfigureAwait(true));
    }

    [Fact]
    public async Task WithoutSettingsManage_TheRulesCanBeNeitherReadNorChanged()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        RequestContext member = Context(tenant.Id, tenant.Member, Permissions.OrganizationMemberUpdate);

        (OpStatus read, _, _) = await _settings.GetSignInRulesAsync(member).ConfigureAwait(true);
        OpStatus write = await _settings.SetSignInRulesAsync(member, new SignInRules(12, 30, 90, 0), 0).ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, read);
        Assert.Equal(OpStatus.Forbidden, write);
        Assert.Equal(SignInRules.Default, (await _settings.GetSignInRulesAsync(tenant.Admin).ConfigureAwait(true)).Rules);
    }

    [Fact]
    public async Task ASaveFromAnOlderView_IsRefused_AndOneAuditRowNamesOnlyWhatChanged()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);

        Task<OpStatus> one;
        Task<OpStatus> two;

        // Both saves read version 0 before either can write it.
        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction hold = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (hold.ConfigureAwait(true))
            {
                using (NpgsqlCommand command = new($"SELECT 1 FROM organization WHERE id = '{tenant.Id.Value}' FOR UPDATE;", holder, hold))
                {
                    _ = await command.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                one = _settings.SetSignInRulesAsync(tenant.Admin, new SignInRules(12, 30, 90, 0), 0);
                two = _settings.SetSignInRulesAsync(tenant.Admin, new SignInRules(8, 30, 90, 3), 0);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await hold.CommitAsync().ConfigureAwait(true);
            }
        }

        OpStatus[] both = await Task.WhenAll(one, two).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal([OpStatus.Ok, OpStatus.Stale], both.Order());
        AuditLogEntry row = Assert.Single(await this.AuditsAsync(tenant, AuditAction.SignInRulesChanged).ConfigureAwait(true));
        string detail = row.DetailJson!.Replace(" ", string.Empty, StringComparison.Ordinal);
        Assert.Contains(both[0] == OpStatus.Ok ? "\"minPasswordLength\":12" : "\"maxDevices\":3", detail, StringComparison.Ordinal);
        Assert.DoesNotContain("sessionIdleDays", detail, StringComparison.Ordinal);
        Assert.Equal(1, (await _settings.GetSignInRulesAsync(tenant.Admin).ConfigureAwait(true)).Version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AResumeDuringASave_StoresTheEndTheNewRuleAllows(bool overlap)
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Session session = await this.SignInAsync(tenant).ConfigureAwait(true);
        if (overlap)
        {
            // The first resume rotates, so the old token resumes through the overlap window.
            Assert.True((await _identity.AuthenticateSessionAsync(session.Token, session.Device).ConfigureAwait(true)).Succeeded);
        }

        _time.Advance(overlap ? TimeSpan.FromSeconds(5) : TimeSpan.FromHours(30));
        Task<AuthenticateSessionOutcome>? resume = null;
        await this.DuringASaveAsync(tenant, new SignInRules(8, 2, 90, 0), () => resume = _identity.AuthenticateSessionAsync(session.Token, session.Device))
            .ConfigureAwait(true);

        Assert.True((await resume!.ConfigureAwait(true)).Succeeded);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromDays(2), (await this.ReadAsync(tenant, session).ConfigureAwait(true)).IdleExpiresAt);
        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, SignInRules.Default).ConfigureAwait(true));
        _time.Advance(TimeSpan.FromDays(5));
        Assert.Empty(await this.LiveAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task AResumeDuringASaveThatEndsTheSession_DoesNotBringItBack()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Session session = await this.SignInAsync(tenant).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromDays(3));
        Task<AuthenticateSessionOutcome>? resume = null;

        await this.DuringASaveAsync(tenant, new SignInRules(8, 2, 90, 0), () => resume = _identity.AuthenticateSessionAsync(session.Token, session.Device))
            .ConfigureAwait(true);

        Assert.False((await resume!.ConfigureAwait(true)).Succeeded);
        Assert.Empty(await this.LiveAsync(tenant).ConfigureAwait(true));
    }

    [Fact]
    public async Task APassDuringASave_StoresTheEndTheNewRuleAllows()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Session session = await this.SignInAsync(tenant).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromHours(30));
        Task? pass = null;

        // The connection appears after the save has renewed what was open, so only the pass renews it.
        await this.DuringASaveAsync(tenant, new SignInRules(8, 2, 90, 0), () =>
        {
            _open.Add(tenant, session.Id);
            return pass = _pass.RunOnceAsync();
        }).ConfigureAwait(true);
        await pass!.ConfigureAwait(true);

        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromDays(2), (await this.ReadAsync(tenant, session).ConfigureAwait(true)).IdleExpiresAt);
    }

    [Fact]
    public async Task ASignInDuringASave_StoresTheEndTheNewRuleAllows()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Task<Session>? signIn = null;

        await this.DuringASaveAsync(tenant, new SignInRules(8, 2, 3, 0), () => signIn = this.SignInAsync(tenant)).ConfigureAwait(true);

        DeviceSessionRecord stored = await this.ReadAsync(tenant, await signIn!.ConfigureAwait(true)).ConfigureAwait(true);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromDays(2), stored.IdleExpiresAt);
        Assert.Equal(_time.GetUtcNow() + TimeSpan.FromDays(3), stored.AbsoluteExpiresAt);
    }

    [Fact]
    public async Task ASignInOnAKnownDevice_DuringARenewal_DoesNotDeadlock()
    {
        Organization tenant = await this.SeedAsync().ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, await this.SaveAsync(tenant, new SignInRules(8, 30, 90, 5)).ConfigureAwait(true));
        Session first = await this.SignInLaterAsync(tenant).ConfigureAwait(true);
        Session second = await this.SignInLaterAsync(tenant).ConfigureAwait(true);
        Assert.True(first.Id.Value.CompareTo(second.Id.Value) < 0);
        _time.Advance(TimeSpan.FromDays(2));
        DateTimeOffset now = _time.GetUtcNow();
        Task<IReadOnlyList<DeviceSessionId>> renewal;
        Task<Session> signIn;

        // The renewal waits for the first session before the sign-in does, so it is the one to get it.
        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction hold = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (hold.ConfigureAwait(true))
            {
                using (NpgsqlCommand command = new($"SELECT 1 FROM device_session WHERE id = '{first.Id.Value}' FOR NO KEY UPDATE;", holder, hold))
                {
                    _ = await command.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                renewal = _stores.Sessions.RenewOpenSessionsAsync(
                    tenant.Id, [first.Id, second.Id], now, now + TimeSpan.FromDays(30), now + TimeSpan.FromDays(29));
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(true);
                signIn = this.SignInAsync(tenant, second.Device);
                await this.WaitForLockWaitersAsync(2).ConfigureAwait(true);
                await hold.CommitAsync().ConfigureAwait(true);
            }
        }

        await Task.WhenAll(renewal, signIn).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Equal(Ids(first, await signIn.ConfigureAwait(true)), await this.LiveAsync(tenant).ConfigureAwait(true));
    }

    private static List<DeviceSessionId> Ids(params Session[] sessions)
        => [.. sessions.Select(static s => s.Id).OrderBy(static id => id.Value)];

    private static RequestContext Context(OrganizationId organization, MemberId member, params string[] permissions)
        => OrganizationUnitHarness.ContextWithPermissions(organization, member, permissions);

    private async Task<OpStatus> SaveAsync(Organization tenant, SignInRules rules)
    {
        (_, _, int version) = await _settings.GetSignInRulesAsync(tenant.Admin).ConfigureAwait(false);
        return await _settings.SetSignInRulesAsync(tenant.Admin, rules, version).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs <paramref name="other"/> while a save of <paramref name="rules"/> is open: holding audit_log stops the save
    /// just before its commit, after it has locked the organization and shortened the sessions.
    /// </summary>
    private async Task DuringASaveAsync(Organization tenant, SignInRules rules, Func<Task> other)
    {
        Task<OpStatus> save;
        Task waiting;
        NpgsqlConnection holder = await _admin!.OpenConnectionAsync().ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            NpgsqlTransaction hold = await holder.BeginTransactionAsync().ConfigureAwait(false);
            await using (hold.ConfigureAwait(false))
            {
                using (NpgsqlCommand command = new("LOCK TABLE audit_log IN EXCLUSIVE MODE;", holder, hold))
                {
                    _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                save = this.SaveAsync(tenant, rules);
                await this.WaitForLockWaitersAsync(1).ConfigureAwait(false);
                waiting = other();

                // Either it waits for the save (the expected case) or it finishes without waiting.
                await this.WaitForLockWaitersAsync(2, orFinished: waiting).ConfigureAwait(false);
                await hold.CommitAsync().ConfigureAwait(false);
            }
        }

        Assert.Equal(OpStatus.Ok, await save.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false));
        await waiting.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
    }

    private Task RegisterPushAsync(Organization tenant, Session session)
        => _push.UpsertDeviceAsync(new PushDeviceRecord
        {
            OrganizationId = tenant.Id,
            Id = Guid.CreateVersion7(),
            MemberId = tenant.Member,
            DeviceSessionId = session.Id.Value,
            Provider = PushProvider.Fcm,
            Platform = PushPlatform.Android,
            Token = "token-" + session.Device.ToString("N"),
        });

    private async Task<Organization> SeedAsync()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        string slug = "rules-" + organization.Value.ToString("N")[20..];
        DateTimeOffset now = _time.GetUtcNow();
        await _stores.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, now);
        await _stores.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(false);

        MemberId admin = await this.SeedMemberAsync(organization, "admin@x.vn", SystemRoleCatalog.OwnerSlug, OrganizationRole.Owner, roles).ConfigureAwait(false);
        MemberId member = await this.SeedMemberAsync(organization, "member@x.vn", SystemRoleCatalog.MemberSlug, OrganizationRole.Member, roles).ConfigureAwait(false);
        RequestContext context = new(
            organization,
            admin,
            DeviceSessionId.NewVersion7(),
            Guid.NewGuid(),
            OrganizationRole.Owner,
            OrganizationCapabilities.None,
            EffectivePermissionSet.FromDefinitions([.. roles.Where(static r => r.Slug == SystemRoleCatalog.OwnerSlug)]),
            1,
            1UL,
            CancellationToken.None);
        return new Organization(organization, slug, context, member);
    }

    private async Task<MemberId> SeedMemberAsync(
        OrganizationId organization, string email, string roleSlug, OrganizationRole role, IReadOnlyList<OrganizationRoleDefinition> roles)
    {
        MemberId member = MemberId.NewVersion7();
        await _stores.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = email,
                PasswordHash = Pbkdf2.Encoded.Hash(Password),
                Role = role,
                Status = MemberStatus.Active,
                CreatedAt = _time.GetUtcNow(),
            },
            [new MemberRoleAssignment(roles.Single(r => r.Slug == roleSlug).Id, null)],
            AuditLogEntry.Create(organization, member, AuditAction.MemberProvisioned, _time.GetUtcNow(), targetMemberId: member)).ConfigureAwait(false);
        return member;
    }

    private async Task<Session> SignInLaterAsync(Organization tenant, Guid? device = null)
    {
        _time.Advance(TimeSpan.FromMinutes(1));
        return await this.SignInAsync(tenant, device).ConfigureAwait(false);
    }

    private async Task<Session> SignInAsync(Organization tenant, Guid? device = null)
    {
        Guid deviceId = device ?? Guid.NewGuid();
        SignInWithPasswordOutcome outcome = await _identity.SignInWithPasswordAsync(new SignInWithPasswordCommand
        {
            ConnectionKey = 1,
            OrganizationSlug = tenant.Slug,
            Email = "member@x.vn",
            Password = Password,
            DeviceId = deviceId,
            DeviceName = "test",
        }).ConfigureAwait(false);
        Assert.True(outcome.Succeeded);
        RequestContext context = new(
            tenant.Id,
            tenant.Member,
            outcome.DeviceSessionId,
            deviceId,
            outcome.Role,
            outcome.Capabilities,
            outcome.Permissions,
            1,
            1UL,
            CancellationToken.None);
        return new Session(new DeviceSessionId(outcome.DeviceSessionId.Value), deviceId, outcome.SessionToken, context);
    }

    private Task<ProvisionMemberOutcome> ProvisionAsync(Organization tenant, string email, string password)
        => _accounts.ProvisionMemberAsync(tenant.Admin, new ProvisionMemberCommand { Email = email, DisplayName = "New", InitialPassword = password });

    private async Task<DeviceSessionRecord> ReadAsync(Organization tenant, Session session)
        => (await _stores.Sessions.GetDeviceSessionAsync(tenant.Id, session.Id).ConfigureAwait(false))!;

    private async Task<List<DeviceSessionId>> LiveAsync(Organization tenant)
    {
        IReadOnlyList<DeviceSessionRecord> live = await _stores.Sessions
            .ListActiveDeviceSessionsAsync(tenant.Id, tenant.Member, _time.GetUtcNow(), 50)
            .ConfigureAwait(false);
        return [.. live.Select(static s => s.Id).OrderBy(static id => id.Value)];
    }

    private async Task<List<AuditLogEntry>> AuditsAsync(Organization tenant, AuditAction action)
    {
        IReadOnlyList<AuditLogListItem> rows = await _stores.Audit
            .ListAuditEntriesAsync(tenant.Id, new AuditLogQuery { Actions = [action], Limit = 50 })
            .ConfigureAwait(false);
        return [.. rows.Select(static r => r.Entry)];
    }

    private async Task ExecAsync(string sql)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task WaitForLockWaitersAsync(int waiters, Task? orFinished = null)
    {
        for (int attempt = 0; attempt < 600; attempt++)
        {
            if (orFinished is { IsCompleted: true })
            {
                return;
            }

            using NpgsqlCommand command = _admin!.CreateCommand(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock';");
            if ((long)(await command.ExecuteScalarAsync().ConfigureAwait(false))! >= waiters)
            {
                return;
            }

            await Task.Delay(50).ConfigureAwait(false);
        }

        Assert.Fail($"Fewer than {waiters} sessions are waiting for a lock.");
    }

    private sealed record Organization(OrganizationId Id, string Slug, RequestContext Admin, MemberId Member);

    private sealed record Session(DeviceSessionId Id, Guid Device, string Token, RequestContext Context);

    private sealed class OpenConnections : IOpenSessionConnections
    {
        private readonly List<OpenSession> _open = [];

        public List<DeviceSessionId> Closed { get; } = [];

        public void Add(Organization tenant, DeviceSessionId session) => _open.Add(new OpenSession(tenant.Id, tenant.Member, session));

        public IReadOnlyCollection<OpenSession> ListOpenSessions() => [.. _open];

        public Task CloseSessionAsync(OpenSession session, CancellationToken ct = default)
        {
            this.Closed.Add(session.SessionId);
            _ = _open.Remove(session);
            return Task.CompletedTask;
        }
    }
}
