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
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Identity.Sessions;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Xunit;

namespace Nx.Application.Tests.Identity.Sessions;

/// <summary>The store as production runs it: through the runtime role, under row-level security.</summary>
[Trait("Category", "Integration")]
public sealed class LocalDataKeyShareStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _admin;
    private NpgsqlDataSource? _runtime;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnection = _postgres.GetConnectionString();
        _admin = PostgresDataSourceFactory.Create(adminConnection);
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
        NpgsqlConnectionStringBuilder runtime = new(adminConnection) { Username = "nx_runtime", Password = "nx_runtime_test" };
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

    [Fact]
    public async Task FirstRequest_StoresTheCandidate_AndLaterRequestsKeepIt()
    {
        Caller caller = await this.SeedCallerAsync("share-stable");

        byte[]? first = await this.GetAsync(caller, Value(1));
        byte[]? second = await this.GetAsync(caller, Value(2), s_now.AddDays(1));

        Assert.Equal(Value(1), first);
        Assert.Equal(Value(1), second);
        Assert.Equal(1L, await this.CountAsync());
    }

    [Fact]
    public async Task FirstRequestsAtOnce_AllGetTheSameValue()
    {
        Caller caller = await this.SeedCallerAsync("share-race");

        byte[]?[] values = await Task.WhenAll(Enumerable.Range(1, 8).Select(i => this.GetAsync(caller, Value((byte)i))));

        Assert.All(values, v => Assert.Equal(values[0], v));
        Assert.NotNull(values[0]);
        Assert.Equal(1L, await this.CountAsync());
    }

    [Fact]
    public async Task ARequestThatWaitsForAnotherFirstRequest_GetsThatValue()
    {
        Caller caller = await this.SeedCallerAsync("share-wait");
        NpgsqlConnection other = await _admin!.OpenConnectionAsync();
        await using (other)
        {
            NpgsqlTransaction transaction = await other.BeginTransactionAsync();
            await using (transaction)
            {
                using NpgsqlCommand insert = new(
                    "INSERT INTO local_data_key_share (organization_id, member_id, key_share, created_at) VALUES ($1, $2, $3, now())",
                    other,
                    transaction);
                _ = insert.Parameters.AddWithValue(caller.Organization.Value);
                _ = insert.Parameters.AddWithValue(caller.Member.Value);
                _ = insert.Parameters.AddWithValue(Value(9));
                _ = await insert.ExecuteNonQueryAsync();

                Task<byte[]?> waiting = this.GetAsync(caller, Value(1));
                await this.WaitForALockWaiterAsync(waiting);
                await transaction.CommitAsync();

                Assert.Equal(Value(9), await waiting.ConfigureAwait(true));
            }
        }
    }

    [Fact]
    public async Task ARequestDuringAnErasureInFlight_MakesNoValue()
    {
        Caller caller = await this.SeedCallerAsync("share-erasing");
        NpgsqlConnection other = await _admin!.OpenConnectionAsync();
        await using (other)
        {
            NpgsqlTransaction transaction = await other.BeginTransactionAsync();
            await using (transaction)
            {
                // What the erasure does: it scrubs the member, then deletes the value.
                using NpgsqlCommand scrub = new("UPDATE member SET status = 3, display_name = '' WHERE id = $1", other, transaction);
                _ = scrub.Parameters.AddWithValue(caller.Member.Value);
                _ = await scrub.ExecuteNonQueryAsync();

                Task<byte[]?> waiting = this.GetAsync(caller, Value(1));
                await this.WaitForALockWaiterAsync(waiting);
                await transaction.CommitAsync();

                Assert.Null(await waiting.ConfigureAwait(true));
            }
        }

        Assert.Equal(0L, await this.CountAsync());
    }

    [Fact]
    public async Task TwoOrganizationsAndTwoMembers_EachHaveTheirOwnValue()
    {
        Caller first = await this.SeedCallerAsync("share-a");
        Caller second = await this.SeedMemberAsync(first.Organization, "second");
        Caller elsewhere = await this.SeedCallerAsync("share-b");

        Assert.Equal(Value(1), await this.GetAsync(first, Value(1)));
        Assert.Equal(Value(2), await this.GetAsync(second, Value(2)));
        Assert.Equal(Value(3), await this.GetAsync(elsewhere, Value(3)));

        // Organization B with A's member, and a member with another member's session.
        Assert.Null(await this.GetAsync(elsewhere with { Member = first.Member }, Value(4)));
        Assert.Null(await this.GetAsync(elsewhere with { Member = first.Member, Session = first.Session }, Value(4)));
        Assert.Null(await this.GetAsync(first with { Session = second.Session }, Value(4)));
        Assert.Equal(3L, await this.CountAsync());
    }

    [Theory]
    [InlineData("UPDATE member SET status = 1 WHERE id = $1", false)]
    [InlineData("UPDATE member SET status = 3 WHERE id = $1", false)]
    [InlineData("UPDATE member SET must_change_password = true WHERE id = $1", false)]
    [InlineData("UPDATE organization SET status = 2 WHERE id = (SELECT organization_id FROM member WHERE id = $1)", false)]
    [InlineData("UPDATE device_session SET revoked_at = now(), revoke_reason = 1 WHERE member_id = $1", false)]
    [InlineData("UPDATE device_session SET idle_expires_at = '2026-12-25T11:59:59Z' WHERE member_id = $1", false)]
    [InlineData("UPDATE device_session SET absolute_expires_at = '2026-12-25T11:59:59Z' WHERE member_id = $1", false)]
    [InlineData("UPDATE member SET status = 3 WHERE id = $1", true)]
    [InlineData("UPDATE member SET must_change_password = true WHERE id = $1", true)]
    [InlineData("UPDATE organization SET status = 2 WHERE id = (SELECT organization_id FROM member WHERE id = $1)", true)]
    [InlineData("UPDATE device_session SET revoked_at = now(), revoke_reason = 1 WHERE member_id = $1", true)]
    [InlineData("UPDATE device_session SET idle_expires_at = '2026-12-25T11:59:59Z' WHERE member_id = $1", true)]
    [InlineData("UPDATE device_session SET absolute_expires_at = '2026-12-25T11:59:59Z' WHERE member_id = $1", true)]
    public async Task ACallerWhoMayNotHaveIt_GetsNothing_WhetherOrNotAValueExists(string change, bool valueExists)
    {
        Caller caller = await this.SeedCallerAsync("share-refused");
        if (valueExists)
        {
            Assert.Equal(Value(1), await this.GetAsync(caller, Value(1)));
        }

        await this.ExecAsync(change, caller.Member.Value);

        Assert.Null(await this.GetAsync(caller, Value(2)));
        Assert.Equal(valueExists ? 1L : 0L, await this.CountAsync());
    }

    [Fact]
    public async Task AMemberWhoIsUnlockedAgain_GetsTheSameValue()
    {
        Caller caller = await this.SeedCallerAsync("share-unlock");
        _ = await this.GetAsync(caller, Value(1));
        await this.ExecAsync("UPDATE member SET status = 3 WHERE id = $1", caller.Member.Value);
        await this.ExecAsync("UPDATE member SET status = 2 WHERE id = $1", caller.Member.Value);

        Assert.Equal(Value(1), await this.GetAsync(caller, Value(2)));
    }

    [Fact]
    public async Task Erasure_DeletesTheValueOfThatMemberOnly()
    {
        Caller erased = await this.SeedCallerAsync("share-erase");
        Caller kept = await this.SeedMemberAsync(erased.Organization, "kept");
        Caller elsewhere = await this.SeedCallerAsync("share-erase-b");
        _ = await this.GetAsync(erased, Value(1));
        _ = await this.GetAsync(kept, Value(2));
        _ = await this.GetAsync(elsewhere, Value(3));
        PostgresIdentityStores store = new(_runtime!);

        _ = await store.DataSubjects.Erasure.ScrubMemberAsync(elsewhere.Organization, erased.Member, s_now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted);
        Assert.Equal(3L, await this.CountAsync());
        _ = await store.DataSubjects.Erasure.ScrubMemberAsync(erased.Organization, erased.Member, s_now, (byte)SessionRevokeReason.MemberErased, NoStaffFiles.Deleted);

        Assert.Equal(2L, await this.CountAsync());
        Assert.Null(await this.GetAsync(erased, Value(4)));
        Assert.Equal(Value(2), await this.GetAsync(kept, Value(4)));
        Assert.Equal(Value(3), await this.GetAsync(elsewhere, Value(4)));
    }

    [Fact]
    public async Task TheRuntimeRole_CannotChangeAValue_OrReachAnotherOrganization()
    {
        Caller caller = await this.SeedCallerAsync("share-role");
        Caller elsewhere = await this.SeedCallerAsync("share-role-b");
        _ = await this.GetAsync(caller, Value(1));

        // In the owner's own organization, so that only the missing right can refuse.
        foreach (string sql in new[] { "UPDATE local_data_key_share SET created_at = now()", "TRUNCATE local_data_key_share" })
        {
            OrganizationDbSession own = await OrganizationDbSession.OpenAsync(_runtime!, caller.Organization);
            await using (own)
            {
                using NpgsqlCommand denied = new(sql, own.Connection, own.Transaction);
                PostgresException failure = await Assert.ThrowsAsync<PostgresException>(denied.ExecuteNonQueryAsync);
                Assert.Equal("42501", failure.SqlState);
            }
        }

        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_runtime!, elsewhere.Organization);
        await using (db)
        {
            using NpgsqlCommand count = new("SELECT count(*) FROM local_data_key_share", db.Connection, db.Transaction);
            Assert.Equal(0L, await count.ExecuteScalarAsync());

            using NpgsqlCommand insert = new(
                "INSERT INTO local_data_key_share (organization_id, member_id, key_share, created_at) VALUES ($1, $2, $3, now())",
                db.Connection,
                db.Transaction);
            _ = insert.Parameters.AddWithValue(caller.Organization.Value);
            _ = insert.Parameters.AddWithValue(caller.Member.Value);
            _ = insert.Parameters.AddWithValue(Value(5));
            PostgresException failure = await Assert.ThrowsAsync<PostgresException>(insert.ExecuteNonQueryAsync);
            Assert.Equal("42501", failure.SqlState);
        }
    }

    private static byte[] Value(byte seed) => [.. Enumerable.Repeat(seed, 32)];

    private async Task<byte[]?> GetAsync(Caller caller, byte[] candidate, DateTimeOffset? at = null)
        => await new PostgresLocalDataKeyShareStore(_runtime!)
            .GetOrCreateAsync(caller.Organization, caller.Member, caller.Session, candidate, at ?? s_now)
            .ConfigureAwait(false);

    private async Task ExecAsync(string sql, params object[] parameters)
    {
        using NpgsqlCommand command = _admin!.CreateCommand(sql);
        foreach (object parameter in parameters)
        {
            _ = command.Parameters.AddWithValue(parameter);
        }

        _ = await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private async Task<long> CountAsync()
    {
        using NpgsqlCommand command = _admin!.CreateCommand("SELECT count(*) FROM local_data_key_share");
        return (long)(await command.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    // Waits until a statement of this database waits for a lock, so the other transaction is known to hold it up.
    private async Task WaitForALockWaiterAsync(Task waiting)
    {
        using System.Threading.CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (true)
        {
            Assert.False(waiting.IsCompleted, "the request did not wait");
            using NpgsqlCommand command = _admin!.CreateCommand(
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'");
            if ((long)(await command.ExecuteScalarAsync(limit.Token).ConfigureAwait(false))! > 0)
            {
                return;
            }

            await Task.Delay(20, limit.Token).ConfigureAwait(false);
        }
    }

    private async Task<Caller> SeedCallerAsync(string slug)
    {
        PostgresIdentityStores store = new(_runtime!);
        OrganizationId organization = OrganizationId.NewVersion7();
        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(false);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, SystemRoleCatalog.CreateSystemRoles(organization, s_now)).ConfigureAwait(false);
        return await this.SeedMemberAsync(organization, slug).ConfigureAwait(false);
    }

    private async Task<Caller> SeedMemberAsync(OrganizationId organization, string name)
    {
        PostgresIdentityStores store = new(_runtime!);
        MemberId member = MemberId.NewVersion7();
        IReadOnlyList<OrganizationRoleDefinition> roles = await store.Roles.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
        await store.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = name,
                EmailNormalized = $"{name}@share.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(roles.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug).Id, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(s_now),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).ConfigureAwait(false);

        DeviceSessionId session = DeviceSessionId.NewVersion7();
        await this.ExecAsync(
            """
            INSERT INTO device_session (organization_id, id, member_id, device_id, device_name, token_hash,
                                        created_at, last_seen_at, idle_expires_at, absolute_expires_at, revocation_epoch)
            VALUES ($1, $2, $3, $4, 'd', $5, $6, $6, $7, $7, 0)
            """,
            organization.Value,
            session.Value,
            member.Value,
            Guid.NewGuid(),
            Guid.NewGuid().ToByteArray().Concat(Guid.NewGuid().ToByteArray()).ToArray(),
            s_now.UtcDateTime,
            s_now.AddDays(30).UtcDateTime).ConfigureAwait(false);
        return new Caller(organization, member, session);
    }

    private sealed record Caller(OrganizationId Organization, MemberId Member, DeviceSessionId Session);
}
