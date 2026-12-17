// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresIdentityStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);

        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);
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
    public async Task Migrations_VietnameseUnaccentAndFtsConfig_WorkAsExpected()
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand unaccentCmd = new("SELECT nx_unaccent('Nguyễn Văn Đạt');", conn);
            object? scalar = await unaccentCmd.ExecuteScalarAsync().ConfigureAwait(true);
            Assert.Equal("Nguyen Van Dat", scalar as string);

            using NpgsqlCommand ftsCmd = new(
                "SELECT to_tsvector('nx_vi', 'Trường Đại học') @@ plainto_tsquery('nx_vi', 'truong dai hoc');",
                conn);
            object? matched = await ftsCmd.ExecuteScalarAsync().ConfigureAwait(true);
            Assert.Equal(true, matched);
        }
    }

    [Fact]
    public async Task RuntimeRole_WithoutOrganizationContext_FailsClosedOnTenantTablesAndBlocksAuditDelete()
    {
        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand memberCmd = new("SELECT count(*) FROM member;", conn);
            _ = await Assert.ThrowsAsync<PostgresException>(memberCmd.ExecuteScalarAsync).ConfigureAwait(true);

            using NpgsqlCommand auditDeleteCmd = new("DELETE FROM audit_log;", conn);
            PostgresException deleteEx = await Assert.ThrowsAsync<PostgresException>(auditDeleteCmd.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("42501", deleteEx.SqlState);
        }
    }

    [Fact]
    public async Task Store_EnforcesTwoOrganizationIsolationAndTokenRotation()
    {
        PostgresIdentityStore store = new(_runtimeDataSource!);
        DateTimeOffset now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        OrganizationId orgA = OrganizationId.NewVersion7();
        OrganizationId orgB = OrganizationId.NewVersion7();
        MemberId memberA = MemberId.NewVersion7();
        MemberId memberB = MemberId.NewVersion7();

        await store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgA,
            RegistryOrganizationId = "reg-pg-a",
            Slug = "pg-a",
            Name = "PG Org A",
            Status = OrganizationStatus.Active,
            AllowedGoogleDomains = ["a.vn"],
            CreatedAt = now,
        }).ConfigureAwait(true);

        await store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgB,
            RegistryOrganizationId = "reg-pg-b",
            Slug = "pg-b",
            Name = "PG Org B",
            Status = OrganizationStatus.Active,
            AllowedGoogleDomains = ["b.vn"],
            CreatedAt = now,
        }).ConfigureAwait(true);

        await store.CreateInvitedMemberAsync(
            orgA,
            new MemberRecord
            {
                OrganizationId = orgA,
                Id = memberA,
                DisplayName = "Nguyễn Văn A",
                EmailNormalized = "a@a.vn",
                Role = OrganizationRole.Admin,
                Status = MemberStatus.Invited,
                CreatedAt = now,
            },
            new AccountInviteRecord
            {
                OrganizationId = orgA,
                Id = InviteId.NewVersion7(),
                MemberId = memberA,
                EmailNormalized = "a@a.vn",
                TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes("inv-a")),
                ExpiresAt = now.AddDays(7),
                CreatedBy = memberA,
                CreatedAt = now,
            }).ConfigureAwait(true);

        InviteId inviteBId = InviteId.NewVersion7();
        await store.CreateInvitedMemberAsync(
            orgB,
            new MemberRecord
            {
                OrganizationId = orgB,
                Id = memberB,
                DisplayName = "Trần Thị B",
                EmailNormalized = "b@b.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Invited,
                CreatedAt = now,
            },
            new AccountInviteRecord
            {
                OrganizationId = orgB,
                Id = inviteBId,
                MemberId = memberB,
                EmailNormalized = "b@b.vn",
                TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes("inv-b")),
                ExpiresAt = now.AddDays(7),
                CreatedBy = memberB,
                CreatedAt = now,
            }).ConfigureAwait(true);

        // Org A cannot read Org B's member or invite even when passing Org B's IDs!
        Assert.Null(await store.GetMemberAsync(orgA, memberB).ConfigureAwait(true));
        Assert.Null(await store.FindPendingInviteByEmailAsync(orgA, "b@b.vn", now).ConfigureAwait(true));

        byte[] hashB1 = SHA256.HashData(Encoding.UTF8.GetBytes("nxs_b1"));
        DeviceSessionId sessionBId = DeviceSessionId.NewVersion7();
        _ = await store.CompleteFirstSignInFromInviteAsync(
            orgB,
            inviteBId,
            new ExternalIdentityRecord
            {
                Provider = IdentityProviderKind.Google,
                IssuerKey = "google",
                Subject = "sub-pg-b",
                OrganizationId = orgB,
                MemberId = memberB,
                BoundAt = now,
                LastSeenAt = now,
            },
            new DeviceSessionRecord
            {
                OrganizationId = orgB,
                Id = sessionBId,
                MemberId = memberB,
                DeviceId = Guid.NewGuid(),
                DeviceName = "Phone",
                TokenHash = hashB1,
                CreatedAt = now,
                LastSeenAt = now,
                IdleExpiresAt = now.AddDays(30),
                AbsoluteExpiresAt = now.AddDays(90),
            },
            new AuditLogEntry
            {
                OrganizationId = orgB,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberB,
                TargetMemberId = memberB,
                TargetSessionId = sessionBId,
                Action = AuditActionKind.InviteBound,
                CreatedAt = now,
            }).ConfigureAwait(true);

        // Org A cannot read, revoke, or see audit logs for Org B's session.
        Assert.Null(await store.GetDeviceSessionAsync(orgA, sessionBId).ConfigureAwait(true));
        Assert.Empty(await store.ListAuditLogsAsync(orgA, 50).ConfigureAwait(true));
        bool crossRevoke = await store.RevokeDeviceSessionAsync(
            orgA,
            sessionBId,
            null,
            SessionRevokeReason.AdminRevoked,
            now,
            new AuditLogEntry
            {
                OrganizationId = orgA,
                Id = Guid.CreateVersion7(),
                Action = AuditActionKind.SessionRevoked,
                CreatedAt = now,
            }).ConfigureAwait(true);
        Assert.False(crossRevoke);

        // Org B rotation keeps lookup table working for active and previous tokens.
        byte[] hashB2 = SHA256.HashData(Encoding.UTF8.GetBytes("nxs_b2"));
        DeviceSessionRecord? rotated = await store.RotateDeviceSessionTokenAsync(
            orgB,
            sessionBId,
            hashB1,
            hashB2,
            now.AddSeconds(60),
            now.AddSeconds(1),
            now.AddDays(30)).ConfigureAwait(true);
        Assert.NotNull(rotated);
        _ = Assert.NotNull(await store.ResolveSessionByTokenHashAsync(hashB1).ConfigureAwait(true));
        _ = Assert.NotNull(await store.ResolveSessionByTokenHashAsync(hashB2).ConfigureAwait(true));

        IReadOnlyList<AuditLogEntry> orgBAudits = await store.ListAuditLogsAsync(orgB, 50).ConfigureAwait(true);
        _ = Assert.Single(orgBAudits);
    }
}
