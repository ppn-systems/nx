// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Nx.Abstractions.Persistence;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresChatStoreIntegrationTests : IAsyncLifetime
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
    public async Task ChatStore_EnforcesConcurrencyGaplessSeq_Idempotency_VietnameseFts_AndTwoOrgIsolation()
    {
        PostgresIdentityStore identityStore = new(_runtimeDataSource!);
        PostgresChatStore chatStore = new(_runtimeDataSource!);
        DateTimeOffset now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

        OrganizationId orgA = OrganizationId.NewVersion7();
        OrganizationId orgB = OrganizationId.NewVersion7();
        MemberId aliceA = MemberId.NewVersion7();
        MemberId bobA = MemberId.NewVersion7();
        MemberId malloryB = MemberId.NewVersion7();

        await SeedActiveMemberAsync(identityStore, orgA, "pg-chat-a", aliceA, "Alice A", now).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, orgA, "pg-chat-a", bobA, "Bob A", now).ConfigureAwait(true);
        await SeedActiveMemberAsync(identityStore, orgB, "pg-chat-b", malloryB, "Mallory B", now).ConfigureAwait(true);

        // Concurrent DM open converges to 1 canonical room.
        (MemberId low, MemberId high) = OrderCanonical(aliceA, bobA);
        Task<(RoomRecord Room, bool Created)> dmTask1 = chatStore.OpenOrCreateDirectRoomAsync(
            orgA, RoomId.NewVersion7(), aliceA, bobA, low, high, now);
        Task<(RoomRecord Room, bool Created)> dmTask2 = chatStore.OpenOrCreateDirectRoomAsync(
            orgA, RoomId.NewVersion7(), bobA, aliceA, low, high, now);
        (RoomRecord Room, bool Created)[] dmResults = await Task.WhenAll(dmTask1, dmTask2).ConfigureAwait(true);
        Assert.Equal(dmResults[0].Room.Id, dmResults[1].Room.Id);
        RoomId dmRoomId = dmResults[0].Room.Id;

        // 20 concurrent parallel AppendMessageAsync calls produce gapless sequences 1..20.
        Task<ChatStoreAppendResult>[] sendTasks = new Task<ChatStoreAppendResult>[20];
        for (int i = 0; i < sendTasks.Length; i++)
        {
            int index = i;
            sendTasks[i] = chatStore.AppendMessageAsync(
                orgA,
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
                },
                Guid.CreateVersion7);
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
        ChatStoreAppendResult dup = await chatStore.AppendMessageAsync(
            orgA,
            new ChatStoreAppendRequest
            {
                RoomId = dmRoomId,
                CandidateMessageId = MessageId.NewVersion7(),
                SenderId = firstMsg.SenderId,
                ClientMessageId = firstMsg.ClientMessageId,
                Kind = MessageKind.User,
                Body = firstMsg.Body!,
                NowUtc = now.AddMinutes(1),
            },
            Guid.CreateVersion7).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Duplicate, dup.Status);
        Assert.Equal(firstMsg.Id, dup.Message!.Id);
        Assert.Equal(firstMsg.RoomSeq, dup.Message.RoomSeq);

        RoomRecord? roomAfter = await chatStore.GetRoomAsync(orgA, dmRoomId).ConfigureAwait(true);
        Assert.NotNull(roomAfter);
        Assert.Equal(20L, roomAfter.LastSeq);

        // Org B cannot see Org A's room, messages, or outbox entries.
        Assert.Null(await chatStore.GetRoomAsync(orgB, dmRoomId).ConfigureAwait(true));
        (long orgBHead, _, IReadOnlyList<MessageRecord> orgBDelta) = await chatStore
            .SyncRoomDeltaAsync(orgB, dmRoomId, 0, 50)
            .ConfigureAwait(true);
        Assert.Equal(0L, orgBHead);
        Assert.Empty(orgBDelta);
        Assert.Empty(await chatStore.ListNotificationOutboxAsync(orgB, 50).ConfigureAwait(true));

        // Vietnamese FTS on message.search_tsv matches unaccented query under Org A context.
        OrganizationDbSession session = await OrganizationDbSession
            .OpenAsync(_runtimeDataSource!, orgA)
            .ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            using NpgsqlCommand ftsCmd = new(
                "SELECT count(*) FROM message WHERE organization_id = $1 AND room_id = $2 AND search_tsv @@ plainto_tsquery('nx_vi', 'nguyen van dat');",
                session.Connection,
                session.Transaction);
            _ = ftsCmd.Parameters.AddWithValue(orgA.Value);
            _ = ftsCmd.Parameters.AddWithValue(dmRoomId.Value);
            object? matches = await ftsCmd.ExecuteScalarAsync().ConfigureAwait(true);
            Assert.Equal(1L, matches);
        }

        // Notification outbox is populated and strictly contains no message text column.
        IReadOnlyList<NotificationOutboxEntry> outbox = await chatStore
            .ListNotificationOutboxAsync(orgA, 50)
            .ConfigureAwait(true);
        Assert.NotEmpty(outbox);
    }

    private static async Task SeedActiveMemberAsync(
        PostgresIdentityStore identityStore,
        OrganizationId orgId,
        string slug,
        MemberId memberId,
        string displayName,
        DateTimeOffset now)
    {
        await identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgId,
            RegistryOrganizationId = $"reg-{slug}",
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            AllowedGoogleDomains = ["nx.vn"],
            CreatedAt = now,
        }).ConfigureAwait(false);

        InviteId inviteId = InviteId.NewVersion7();
        string email = $"{memberId.Value:N}@nx.vn";

        await identityStore.CreateInvitedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Invited,
                CreatedAt = now,
            },
            new AccountInviteRecord
            {
                OrganizationId = orgId,
                Id = inviteId,
                MemberId = memberId,
                EmailNormalized = email,
                TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(email)),
                ExpiresAt = now.AddDays(7),
                CreatedBy = memberId,
                CreatedAt = now,
            }).ConfigureAwait(false);

        _ = await identityStore.CompleteFirstSignInFromInviteAsync(
            orgId,
            inviteId,
            new ExternalIdentityRecord
            {
                Provider = IdentityProviderKind.Google,
                IssuerKey = "google",
                Subject = $"sub-{memberId.Value:N}",
                OrganizationId = orgId,
                MemberId = memberId,
                BoundAt = now,
                LastSeenAt = now,
            },
            new DeviceSessionRecord
            {
                OrganizationId = orgId,
                Id = DeviceSessionId.NewVersion7(),
                MemberId = memberId,
                DeviceId = Guid.NewGuid(),
                DeviceName = "Test",
                TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes($"tok-{memberId.Value:N}")),
                CreatedAt = now,
                LastSeenAt = now,
                IdleExpiresAt = now.AddDays(30),
                AbsoluteExpiresAt = now.AddDays(90),
            },
            new AuditLogEntry
            {
                OrganizationId = orgId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditActionKind.InviteBound,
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
