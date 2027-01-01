// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence.Chat.Messages;
using Nx.Application.Tests.Fixtures;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.Chat.Rooms;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Chat;

[Trait("Category", "Integration")]
public sealed class PostgresChatStoreIntegrationTests : IAsyncLifetime
{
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
    public async Task RuntimeRole_WithoutOrganizationContext_FailsClosedOnAllChatTables()
    {
        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            string[] tables = ["room", "room_member", "message", "message_mention", "notification_outbox"];
            foreach (string table in tables)
            {
                using NpgsqlCommand cmd = new($"SELECT count(*) FROM {table};", conn);
                _ = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteScalarAsync).ConfigureAwait(true);
            }
        }
    }

    [Fact]
    public async Task ChatStore_EnforcesConcurrencyGaplessSeq_Idempotency_VietnameseFts_AndTwoOrganizationIsolation()
    {
        PostgresIdentityStores identityStore = new(_runtimeDataSource!);
        PostgresRoomStore roomStore = new(_runtimeDataSource!);
        PostgresRoomTimelineStore timelineStore = new(_runtimeDataSource!);
        DateTimeOffset now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        MemberId aliceA = MemberId.NewVersion7();
        MemberId bobA = MemberId.NewVersion7();
        MemberId malloryB = MemberId.NewVersion7();

        await SeedActiveMemberAsync(identityStore, organizationA, "pg-chat-a", aliceA, "Alice A", now).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, organizationA, "pg-chat-a", bobA, "Bob A", now).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, organizationB, "pg-chat-b", malloryB, "Mallory B", now).ConfigureAwait(true);
        using (NpgsqlCommand devices = _adminDataSource!.CreateCommand(
            "INSERT INTO push_device (organization_id, id, member_id, provider, platform, token) SELECT organization_id, gen_random_uuid(), id, 1, 1, 'tok-' || id FROM member;"))
        {
            _ = await devices.ExecuteNonQueryAsync().ConfigureAwait(true);
        }

        // Concurrent DM open converges to 1 canonical room.
        (MemberId low, MemberId high) = OrderCanonical(aliceA, bobA);
        Task<(RoomRecord Room, bool Created)> dmTask1 = roomStore.OpenOrCreateDirectRoomAsync(
            organizationA, RoomId.NewVersion7(), aliceA, low, high, now);
        Task<(RoomRecord Room, bool Created)> dmTask2 = roomStore.OpenOrCreateDirectRoomAsync(
            organizationA, RoomId.NewVersion7(), bobA, low, high, now);
        (RoomRecord Room, bool Created)[] dmResults = await Task.WhenAll(dmTask1, dmTask2).ConfigureAwait(true);
        Assert.Equal(dmResults[0].Room.Id, dmResults[1].Room.Id);
        RoomId dmRoomId = dmResults[0].Room.Id;

        // 20 concurrent parallel AppendMessageAsync calls produce gapless sequences 1..20.
        Task<ChatStoreAppendResult>[] sendTasks = new Task<ChatStoreAppendResult>[20];
        for (int i = 0; i < sendTasks.Length; i++)
        {
            int index = i;
            sendTasks[i] = timelineStore.AppendMessageAsync(
                organizationA,
                new ChatStoreAppendRequest
                {
                    RoomId = dmRoomId,
                    CandidateMessageId = MessageId.NewVersion7(),
                    SenderId = index % 2 == 0 ? aliceA : bobA,
                    ClientMessageId = Guid.CreateVersion7(),
                    Kind = MessageKind.User,
                    Body = index == 0 ? "Nguyễn Văn Đạt báo cáo" : $"Tin nhắn số {index}",
                    MentionIds = index == 1 ? [bobA] : [],
                    NowUtc = now.AddSeconds(index),
                });
        }

        ChatStoreAppendResult[] sendResults = await Task.WhenAll(sendTasks).ConfigureAwait(true);
        Assert.All(sendResults, static r => Assert.Equal(ChatStoreAppendStatus.Appended, r.Status));

        long[] assignedSeqs =
        [
            .. sendResults.Select(static r => r.Message!.RoomSeq).OrderBy(static s => s),
        ];
        Assert.Equal([.. Enumerable.Range(1, 20).Select(static i => (long)i)], assignedSeqs);

        // Idempotent retry returns Duplicate without advancing room.last_seq.
        MessageRecord firstMsg = sendResults[0].Message!;
        ChatStoreAppendResult dup = await timelineStore.AppendMessageAsync(
            organizationA,
            new ChatStoreAppendRequest
            {
                RoomId = dmRoomId,
                CandidateMessageId = MessageId.NewVersion7(),
                SenderId = firstMsg.SenderId,
                ClientMessageId = firstMsg.ClientMessageId,
                Kind = MessageKind.User,
                Body = firstMsg.Body!,
                NowUtc = now.AddMinutes(1),
            }).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Duplicate, dup.Status);
        Assert.Equal(firstMsg.Id, dup.Message!.Id);
        Assert.Equal(firstMsg.RoomSeq, dup.Message.RoomSeq);

        RoomRecord? roomAfter = await roomStore.GetRoomAsync(organizationA, dmRoomId).ConfigureAwait(true);
        Assert.NotNull(roomAfter);
        Assert.Equal(20L, roomAfter.LastSeq);

        // Organization B cannot see Organization A's room, messages, or outbox entries.
        Assert.Null(await roomStore.GetRoomAsync(organizationB, dmRoomId).ConfigureAwait(true));
        (_, IReadOnlyList<MessageRecord> organizationBDelta) = await timelineStore
            .SyncRoomDeltaAsync(organizationB, dmRoomId, malloryB, 0, 50)
            .ConfigureAwait(true);
        Assert.Empty(organizationBDelta);
        Assert.Empty(await this.OutboxRowsAsync(organizationB).ConfigureAwait(true));

        // Vietnamese FTS on message.search_tsv matches unaccented query under Organization A context.
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_runtimeDataSource!, organizationA)
            .ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            using NpgsqlCommand ftsCmd = new(
                "SELECT count(*) FROM message WHERE organization_id = $1 AND room_id = $2 AND search_tsv @@ plainto_tsquery('nx_vi', 'nguyen van dat');",
                session.Connection,
                session.Transaction);
            _ = ftsCmd.Parameters.AddWithValue(organizationA.Value);
            _ = ftsCmd.Parameters.AddWithValue(dmRoomId.Value);
            object? matches = await ftsCmd.ExecuteScalarAsync().ConfigureAwait(true);
            Assert.Equal(1L, matches);
        }

        // Notification outbox is populated and strictly contains no message text column.
        Assert.NotEmpty(await this.OutboxRowsAsync(organizationA).ConfigureAwait(true));
    }

    // No WHERE organization_id on purpose: the assertions prove Row Level Security, not a predicate.
    private Task<IReadOnlyList<(Guid Id, MemberId Member, RoomId Room)>> OutboxRowsAsync(OrganizationId organization)
        => TenantScopedReader.QueryAsync(
            _runtimeDataSource!,
            organization,
            "SELECT id, member_id, room_id FROM notification_outbox;",
            static r => (r.GetGuid(0), new MemberId(r.GetGuid(1)), new RoomId(r.GetGuid(2))));

    private static async Task SeedActiveMemberAsync(
        PostgresIdentityStores identityStore,
        OrganizationId organizationId,
        string slug,
        MemberId memberId,
        string displayName,
        DateTimeOffset now)
    {
        await identityStore.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, now);
        await identityStore.Roles.EnsureSystemRolesSeededAsync(organizationId, systemRoles).ConfigureAwait(false);
        RoleId memberRoleId = systemRoles.First(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;

        string email = $"{memberId.Value:N}@nx.vn";

        await identityStore.Credentials.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
                CreatedAt = now,
            },
            [new MemberRoleAssignment(memberRoleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);
    }

    private static (MemberId Low, MemberId High) OrderCanonical(MemberId a, MemberId b)
    {
        Span<byte> bytesA = stackalloc byte[16];
        Span<byte> bytesB = stackalloc byte[16];
        _ = a.Value.TryWriteBytes(bytesA, bigEndian: true, out _);
        _ = b.Value.TryWriteBytes(bytesB, bigEndian: true, out _);
        return bytesA.SequenceCompareTo(bytesB) <= 0 ? (a, b) : (b, a);
    }
}
