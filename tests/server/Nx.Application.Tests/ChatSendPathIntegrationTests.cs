// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence.Chat;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Chat;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Shared PostgreSQL container, runtime-role data source and seeding helpers for the chat send-path integration tests.</summary>
internal sealed class SendPathHarness : IAsyncDisposable
{
    private readonly Func<ValueTask> _disposePostgres;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));

    private bool _withDevices;

    private SendPathHarness(Func<ValueTask> disposePostgres) => _disposePostgres = disposePostgres;

    internal DateTimeOffset Now => _time.GetUtcNow();

    internal FakeTimeProvider Time => _time;

    internal NpgsqlDataSource Admin { get; private set; } = null!;

    internal NpgsqlDataSource Runtime { get; private set; } = null!;

    internal string RuntimeConnectionString { get; private set; } = string.Empty;

    internal PostgresIdentityStores Identity { get; private set; } = null!;

    internal PostgresRoomStore Rooms { get; private set; } = null!;

    internal PostgresRoomAccessStore RoomAccess { get; private set; } = null!;

    internal PostgresRoomTimelineStore Timeline { get; private set; } = null!;

    internal PostgresRoomSendPrecheckStore Precheck { get; private set; } = null!;

    internal PostgresRoomModerationStore Moderation { get; private set; } = null!;

    internal static async Task<SendPathHarness> StartAsync(bool withStatements = false, bool withDevices = false)
    {
        Func<ValueTask> dispose;
        string adminConnStr;
        if (withStatements)
        {
            // Dedicated container: pg_stat_statements preload and cluster-wide reset must not share a server with parallel classes.
            PostgreSqlContainer container = new PostgreSqlBuilder()
                .WithImage("postgres:17-alpine")
                .WithCommand("-c", "shared_preload_libraries=pg_stat_statements")
                .Build();
            await container.StartAsync().ConfigureAwait(false);
            dispose = container.DisposeAsync;
            adminConnStr = container.GetConnectionString();
        }
        else
        {
#pragma warning disable CA2000 // ownership passes to the harness, which disposes it
            PostgresTestDatabase database = new();
#pragma warning restore CA2000
            await database.StartAsync().ConfigureAwait(false);
            dispose = database.DisposeAsync;
            adminConnStr = database.GetConnectionString();
        }

        SendPathHarness harness = new(dispose) { Admin = PostgresDataSourceFactory.Create(adminConnStr), _withDevices = withDevices };
        await SqlMigrationRunner.MigrateAsync(harness.Admin).ConfigureAwait(false);

        await harness.ExecAdminAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);
        if (withStatements)
        {
            await harness.ExecAdminAsync("CREATE EXTENSION IF NOT EXISTS pg_stat_statements;").ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        harness.RuntimeConnectionString = runtimeBuilder.ConnectionString;
        harness.Runtime = PostgresDataSourceFactory.Create(harness.RuntimeConnectionString);
        harness.Identity = new PostgresIdentityStores(harness.Runtime);
        harness.Rooms = new PostgresRoomStore(harness.Runtime);
        harness.RoomAccess = new PostgresRoomAccessStore(harness.Runtime);
        harness.Timeline = new PostgresRoomTimelineStore(harness.Runtime);
        harness.Precheck = new PostgresRoomSendPrecheckStore(harness.Runtime);
        harness.Moderation = new PostgresRoomModerationStore(harness.Runtime);
        return harness;
    }

    public async ValueTask DisposeAsync()
    {
        if (this.Runtime is not null)
        {
            await this.Runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (this.Admin is not null)
        {
            await this.Admin.DisposeAsync().ConfigureAwait(false);
        }

        await _disposePostgres().ConfigureAwait(false);
    }

    internal async Task ExecAdminAsync(string sql)
    {
        NpgsqlConnection conn = await this.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    internal async Task<T> AdminScalarAsync<T>(string sql, params object[] args)
    {
        NpgsqlConnection conn = await this.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            for (int i = 0; i < args.Length; i++)
            {
                _ = cmd.Parameters.AddWithValue(args[i]);
            }

            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)Convert.ChangeType(value!, typeof(T), CultureInfo.InvariantCulture);
        }
    }

    internal async Task<List<object?[]>> AdminRowsAsync(string sql, params object[] args)
    {
        NpgsqlConnection conn = await this.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            for (int i = 0; i < args.Length; i++)
            {
                _ = cmd.Parameters.AddWithValue(args[i]);
            }

            List<object?[]> rows = [];
            NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    object?[] row = new object?[reader.FieldCount];
                    for (int i = 0; i < row.Length; i++)
                    {
                        row[i] = await reader.IsDBNullAsync(i).ConfigureAwait(false) ? null : reader.GetValue(i);
                    }

                    rows.Add(row);
                }
            }

            return rows;
        }
    }

    internal async Task<(OrganizationId Organization, List<MemberId> Members)> SeedOrganizationAsync(string slugPrefix, int memberCount)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        string slug = $"{slugPrefix}-{organization.Value:N}"[..30];
        await this.Identity.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = this.Now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organization, this.Now);
        await this.Identity.Roles.EnsureSystemRolesSeededAsync(organization, systemRoles).ConfigureAwait(false);
        RoleId memberRoleId = systemRoles.First(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;

        List<MemberId> members = [.. Enumerable.Range(0, memberCount).Select(static _ => MemberId.NewVersion7())];
        foreach (MemberId[] batch in members.Chunk(8))
        {
            await Task.WhenAll(batch.Select(m => this.ProvisionAsync(organization, m, memberRoleId, MemberStatus.Active))).ConfigureAwait(false);
        }
        return (organization, members);
    }

    internal async Task<MemberId> AddMemberAsync(OrganizationId organization, MemberStatus status)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await this.Identity.Roles.ListOrganizationRolesAsync(organization).ConfigureAwait(false);
        RoleId memberRoleId = roles.First(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;
        MemberId id = MemberId.NewVersion7();
        await this.ProvisionAsync(organization, id, memberRoleId, status).ConfigureAwait(false);
        return id;
    }

    internal async Task<RoomId> CreateChannelAsync(
        OrganizationId organization,
        RoomKind kind,
        MemberId owner,
        IReadOnlyList<MemberId> members)
    {
        RoomId roomId = RoomId.NewVersion7();
        RoomRecord room = new()
        {
            OrganizationId = organization,
            Id = roomId,
            Kind = kind,
            Name = "send-path",
            CreatedBy = owner,
            CreatedAt = this.Now,
            PostPolicy = RoomPostPolicy.AllMembers,
        };
        List<RoomMemberRecord> initial =
        [
            .. members.Select(m => new RoomMemberRecord
            {
                OrganizationId = organization,
                RoomId = roomId,
                MemberId = m,
                Role = m == owner ? RoomMemberRole.Owner : RoomMemberRole.Member,
                JoinedAt = this.Now,
            }),
        ];
        _ = await this.Rooms.CreateChannelAsync(organization, room, initial).ConfigureAwait(false);
        return roomId;
    }

    internal async Task<RoomId> OpenDirectAsync(OrganizationId organization, MemberId a, MemberId b)
    {
        (MemberId low, MemberId high) = a.Value.CompareTo(b.Value) <= 0 ? (a, b) : (b, a);
        (RoomRecord room, _) = await this.Rooms.OpenOrCreateDirectRoomAsync(organization, RoomId.NewVersion7(), a, low, high, this.Now).ConfigureAwait(false);
        return room.Id;
    }

    internal ChatStoreAppendRequest Request(
        RoomId room,
        MemberId sender,
        string body = "hello",
        Guid? clientMessageId = null,
        IReadOnlyList<MemberId>? mentions = null,
        bool mentionAll = false,
        MessageId? replyTo = null)
    {
        return new ChatStoreAppendRequest
        {
            RoomId = room,
            CandidateMessageId = MessageId.NewVersion7(),
            SenderId = sender,
            ClientMessageId = clientMessageId ?? Guid.CreateVersion7(),
            Kind = MessageKind.User,
            Body = body,
            MentionIds = mentions ?? [],
            MentionAll = mentionAll,
            ReplyToMessageId = replyTo,
            NowUtc = this.Now,
        };
    }

    internal RoomMessagingService CreateMessaging()
    {
        return new RoomMessagingService(
            this.RoomAccess,
            this.Timeline,
            new NoopNotifier(),
            _time,
            NullLogger.Instance,
            new InMemoryStorageObjectStore(),
            this.Precheck, new SilentPresenceNotifier());
    }

    internal RequestContext Context(OrganizationId organization, MemberId member)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, this.Now);
        EffectivePermissionSet permissions = EffectivePermissionSet.FromDefinitions(
            [.. roles.Where(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))]);
        return new RequestContext(organization, member, DeviceSessionId.NewVersion7(), Guid.NewGuid(), OrganizationRole.Member, OrganizationCapabilities.None, permissions, 1, 1, CancellationToken.None);
    }

    /// <summary>Registers a push device for the member, without which no push row is written for them.</summary>
    internal async Task<Guid> AddDeviceAsync(OrganizationId organization, MemberId member)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAdminAsync(
            $"INSERT INTO push_device (organization_id, id, member_id, provider, platform, token) VALUES ('{organization.Value}', '{id}', '{member.Value}', 1, 1, 'tok-{id:N}')").ConfigureAwait(false);
        return id;
    }

    private async Task ProvisionAsync(OrganizationId organization, MemberId memberId, RoleId memberRoleId, MemberStatus status)
    {
        await this.Identity.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = memberId,
                DisplayName = "Member " + memberId.Value.ToString("N")[..6],
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = status,
                PasswordHash = "test-hash",
                CreatedAt = this.Now,
            },
            [new MemberRoleAssignment(memberRoleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = this.Now,
            }).ConfigureAwait(false);

        if (_withDevices)
        {
            _ = await this.AddDeviceAsync(organization, memberId).ConfigureAwait(false);
        }
    }

    internal sealed class NoopNotifier : IChatRealtimeNotifier
    {
        public Task PublishRoomMembersChangedAsync(OrganizationId organizationId, RoomId roomId, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomMessageChangedAsync(OrganizationId organizationId, MessageRecord message, MessageHiddenMembers hiddenFrom, RoomTimelineEventKind kind, ulong? excludeConnectionKey = null, CancellationToken ct = default) => Task.CompletedTask;

        public Task PublishRoomMessageCreatedAsync(OrganizationId organizationId, MessageRecord message, ulong? excludeConnectionKey = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishRoomListChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            RoomId roomId,
            RoomListChangeKind changeKind,
            long lastReadSeq = 0,
            int mentionCount = 0,
            int metadataVersion = 0,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishConversationLabelsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            IReadOnlyList<ConversationLabelRecord> labels,
            ulong? excludeConnectionKey = null,
            CancellationToken ct = default)
            => Task.CompletedTask;

        public Task PublishContactsChangedAsync(
            OrganizationId organizationId,
            MemberId memberId,
            ContactsChangeKind changeKind,
            Guid subjectId,
            CancellationToken ct = default)
            => Task.CompletedTask;
    }
}

[Trait("Category", "Integration")]
public sealed class ChatSendPathIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(60);

    private SendPathHarness _db = null!;

    public async Task InitializeAsync() => _db = await SendPathHarness.StartAsync(withDevices: true).ConfigureAwait(false);

    public async Task DisposeAsync() => await _db.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task AppendMessage_ParallelSenders_ProduceGaplessMonotonicSeq()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("seq", 20).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        Task<ChatStoreAppendResult>[] tasks = [.. Enumerable.Range(0, 60).Select(i =>
            _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[i % 6], $"m{i}")))];
        ChatStoreAppendResult[] results = await Task.WhenAll(tasks).WaitAsync(s_bound).ConfigureAwait(true);

        Assert.All(results, static r => Assert.Equal(ChatStoreAppendStatus.Appended, r.Status));
        Assert.Equal(
            [.. Enumerable.Range(1, 60).Select(static i => (long)i)],
            [.. results.Select(static r => r.Message!.RoomSeq).OrderBy(static s => s)]);
        Assert.Equal(60L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        List<object?[]> agg = await _db.AdminRowsAsync("SELECT count(*), max(seq) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true);
        Assert.Equal(60L, agg[0][0]);
        Assert.Equal(60L, agg[0][1]);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1 AND seq <> mod_seq", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_SameClientMessageIdRace_ReturnsOneAppendedAndRestDuplicate()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("race", 6).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();

        Task<ChatStoreAppendResult>[] tasks = [.. Enumerable.Range(0, 20).Select(_ =>
            _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], "same", clientId)))];
        ChatStoreAppendResult[] results = await Task.WhenAll(tasks).WaitAsync(s_bound).ConfigureAwait(true);

        Assert.Equal(1, results.Count(static r => r.Status == ChatStoreAppendStatus.Appended));
        Assert.Equal(19, results.Count(static r => r.Status == ChatStoreAppendStatus.Duplicate));
        _ = Assert.Single(results.Select(static r => r.Message!.Id).Distinct());
        _ = Assert.Single(results.Select(static r => r.Message!.RoomSeq).Distinct());
        _ = Assert.Single(results.Select(static r => r.Message!.CreatedAt).Distinct());
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(1L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(5L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_DuplicateRacesInterleavedWithDistinctSends_StaysGapless()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("mix", 6).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        Guid[] dupIds = [.. Enumerable.Range(0, 10).Select(static _ => Guid.CreateVersion7())];
        List<Task<ChatStoreAppendResult>> tasks = [];
        for (int i = 0; i < 10; i++)
        {
            Guid id = dupIds[i];
            for (int rep = 0; rep < 3; rep++)
            {
                tasks.Add(_db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], $"dup{i}", id)));
            }

            tasks.Add(_db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[2], $"distinct{i}")));
        }

        ChatStoreAppendResult[] results = await Task.WhenAll(tasks).WaitAsync(s_bound).ConfigureAwait(true);
        Assert.All(results, static r => Assert.True(r.Status is ChatStoreAppendStatus.Appended or ChatStoreAppendStatus.Duplicate));
        Assert.Equal(20L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));

        List<long> seqs = [.. results.Select(static r => r.Message!.RoomSeq).Distinct().OrderBy(static s => s)];
        Assert.Equal([.. Enumerable.Range(1, 20).Select(static i => (long)i)], seqs);

        foreach (IGrouping<Guid?, ChatStoreAppendResult> group in results.Where(static r => r.Message!.ClientMessageId is not null).GroupBy(static r => r.Message!.ClientMessageId))
        {
            _ = Assert.Single(group.Select(static r => r.Message!.RoomSeq).Distinct());
        }
    }

    [Fact]
    public async Task AppendMessage_RejectedSend_DoesNotConsumeSeq()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("rej", 4).ConfigureAwait(true);
        MemberId outsider = members[3];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1], members[2]]).ConfigureAwait(true);
        RoomId archived = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        _ = await _db.Moderation.DeleteRoomAsync(organization, archived, default, _db.Now).ConfigureAwait(true);
        RoomId modOnly = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        _ = await _db.Moderation.UpdateRoomManagementAsync(organization, modOnly, RoomMemberPermissions.None, false, true, 0).ConfigureAwait(true);
        RoomId other = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], [members[0], members[1]]).ConfigureAwait(true);
        ChatStoreAppendResult foreign = await _db.Timeline.AppendMessageAsync(organization, _db.Request(other, members[0])).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.NotMember, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, outsider)).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.RoomArchived, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(archived, members[1])).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.PostForbidden, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(modOnly, members[1])).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.InvalidReplyTarget, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1], replyTo: foreign.Message!.Id)).ConfigureAwait(true)).Status);
        Assert.Equal(ChatStoreAppendStatus.RoomNotFound, (await _db.Timeline.AppendMessageAsync(organization, _db.Request(RoomId.NewVersion7(), members[1])).ConfigureAwait(true)).Status);

        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", archived.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", modOnly.Value).ConfigureAwait(true));
        ChatStoreAppendResult ok = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[1])).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, ok.Status);
        Assert.Equal(1L, ok.Message!.RoomSeq);
    }

    [Fact]
    public async Task AppendMessage_OutboxRows_MatchNotificationPolicyOracle()
    {
        (OrganizationId organization, List<MemberId> pool) = await _db.SeedOrganizationAsync("oracle", 9).ConfigureAwait(true);
        MemberId sender = pool[0];
        List<MemberId> recipients = pool[1..];
        NotifyLevel[] levels = [NotifyLevel.Default, NotifyLevel.All, NotifyLevel.Mentions, NotifyLevel.None];
        List<(RoomKind Kind, RoomId Room)> rooms = [];

        // Direct: one room per (level, muted) combination of the peer.
        // Channels: one room whose recipients cover every (level, muted) combination.
        foreach (RoomKind kind in new[] { RoomKind.PrivateChannel, RoomKind.PublicChannel })
        {
            rooms.Add((kind, await _db.CreateChannelAsync(organization, kind, sender, pool).ConfigureAwait(true)));
        }

        for (int r = 0; r < recipients.Count; r++)
        {
            rooms.Add((RoomKind.Direct, await _db.OpenDirectAsync(organization, sender, recipients[r]).ConfigureAwait(true)));
        }

        // Apply every (level, muted) combination to the recipients, in every room.
        for (int r = 0; r < recipients.Count; r++)
        {
            NotifyLevel level = levels[r / 2 % levels.Length];
            bool muted = r % 2 == 1;
            string muteSql = muted ? "now() + interval '1 hour'" : "NULL";
            await _db.ExecAdminAsync(
                $"UPDATE room_member SET notify_level = {(short)level}, muted_until = {muteSql} WHERE organization_id = '{organization.Value}' AND member_id = '{recipients[r].Value}'").ConfigureAwait(true);
        }

        // Mute window must be relative to the fixed NowUtc used by the sender, so rewrite it explicitly.
        await _db.ExecAdminAsync(
            $"UPDATE room_member SET muted_until = TIMESTAMPTZ '2026-12-17 13:00:00+00' WHERE organization_id = '{organization.Value}' AND muted_until IS NOT NULL").ConfigureAwait(true);

        string[] scenarios = ["plain", "mention", "mentionAll", "quote"];
        foreach ((RoomKind kind, RoomId room) in rooms)
        {
            IReadOnlyList<RoomMemberRecord> members = await _db.Rooms.ListRoomMembersAsync(organization, room).ConfigureAwait(true);
            MemberId quoted = members.First(m => m.MemberId != sender).MemberId;
            ChatStoreAppendResult seed = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, quoted, "to-quote")).ConfigureAwait(true);
            Assert.Equal(ChatStoreAppendStatus.Appended, seed.Status);

            foreach (string scenario in scenarios)
            {
                MemberId mentioned = quoted;
                ChatStoreAppendResult result = await _db.Timeline.AppendMessageAsync(
                    organization,
                    _db.Request(
                        room,
                        sender,
                        scenario,
                        mentions: scenario == "mention" ? [mentioned] : [],
                        mentionAll: scenario == "mentionAll",
                        replyTo: scenario == "quote" ? seed.Message!.Id : null)).ConfigureAwait(true);
                Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
                long seq = result.Message!.RoomSeq;

                List<(Guid Member, short Reason)> expected = [];
                foreach (RoomMemberRecord rec in members)
                {
                    if (rec.MemberId == sender || (rec.MutedUntil is { } mu && mu > _db.Now))
                    {
                        continue;
                    }

                    NotificationReason? reason = NotificationPolicy.EvaluateReason(
                        kind,
                        rec,
                        scenario == "mention" && rec.MemberId == mentioned,
                        scenario == "mentionAll",
                        scenario == "quote" && rec.MemberId == quoted);
                    if (reason is not null)
                    {
                        expected.Add((rec.MemberId.Value, (short)reason.Value));
                    }
                }

                List<object?[]> rows = await _db.AdminRowsAsync(
                    "SELECT member_id, reason, attempts, state, due_at, room_id, seq FROM notification_outbox WHERE room_id = $1 AND seq = $2",
                    room.Value,
                    seq).ConfigureAwait(true);
                List<(Guid, short)> actual = [.. rows.Select(static r => ((Guid)r[0]!, (short)r[1]!))];
                Assert.Equal(
                    [.. expected.OrderBy(static e => e.Member).ThenBy(static e => e.Reason)],
                    [.. actual.OrderBy(static e => e.Item1).ThenBy(static e => e.Item2)]);
                Assert.Equal(expected.Count, rows.Select(static r => r[0]).Distinct().Count());
                Assert.All(rows, row =>
                {
                    Assert.Equal((short)0, row[2]);
                    Assert.Equal((short)1, row[3]);
                    Assert.Equal(_db.Now, new DateTimeOffset((DateTime)row[4]!, TimeSpan.Zero));
                    Assert.Equal(room.Value, row[5]);
                    Assert.Equal(seq, row[6]);
                    Assert.NotEqual(sender.Value, (Guid)row[0]!);
                });
            }
        }
    }

    [Fact]
    public async Task AppendMessage_Mentions_InsertRowsAndIncrementCountsExactlyOnce()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("men", 5).ConfigureAwait(true);
        MemberId sender = members[0];
        MemberId m1 = members[1];
        MemberId m2 = members[2];
        MemberId bystander = members[3];
        MemberId nonMember = members[4];
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, sender, [sender, m1, m2, bystander]).ConfigureAwait(true);

        ChatStoreAppendResult result = await _db.Timeline.AppendMessageAsync(
            organization,
            _db.Request(room, sender, mentions: [m1, sender, nonMember, m2, m1])).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        Assert.Equal([m1, m2], result.Message!.MentionIds);
        List<object?[]> mentionRows = await _db.AdminRowsAsync(
            "SELECT member_id FROM message_mention WHERE room_id = $1 AND seq = $2 ORDER BY member_id", room.Value, result.Message.RoomSeq).ConfigureAwait(true);
        Assert.Equal(
            [.. new[] { m1.Value, m2.Value }.OrderBy(static g => g)],
            [.. mentionRows.Select(static r => (Guid)r[0]!)]);

        foreach ((MemberId member, int expected) in new[] { (sender, 0), (m1, 1), (m2, 1), (bystander, 0) })
        {
            Assert.Equal(
                expected,
                await _db.AdminScalarAsync<int>("SELECT mention_count FROM room_member WHERE room_id = $1 AND member_id = $2", room.Value, member.Value).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task AppendMessage_LargeRoom_FanOutInOneStatement()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("big", 200).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        ChatStoreAppendResult result = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).WaitAsync(s_bound).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);
        Assert.Equal(199L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(199L, await _db.AdminScalarAsync<long>("SELECT count(DISTINCT id) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_OrganizationIsolation_FanOutUnderWrongOrganizationInsertsNothing()
    {
        (OrganizationId organizationA, List<MemberId> a) = await _db.SeedOrganizationAsync("isoa", 3).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> b) = await _db.SeedOrganizationAsync("isob", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, a[0], a).ConfigureAwait(true);
        ChatStoreAppendResult first = await _db.Timeline.AppendMessageAsync(organizationA, _db.Request(room, a[0])).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.Appended, first.Status);

        async Task<(long Messages, long Mentions, long Outbox, long MentionCounts)> CountsAsync()
        {
            return (
                await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE organization_id = $1", organizationA.Value).ConfigureAwait(false),
                await _db.AdminScalarAsync<long>("SELECT count(*) FROM message_mention WHERE organization_id = $1", organizationA.Value).ConfigureAwait(false),
                await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE organization_id = $1", organizationA.Value).ConfigureAwait(false),
                await _db.AdminScalarAsync<long>("SELECT COALESCE(sum(mention_count), 0) FROM room_member WHERE organization_id = $1", organizationA.Value).ConfigureAwait(false));
        }

        (long, long, long, long) before = await CountsAsync().ConfigureAwait(true);

        ChatStoreAppendResult crossOrganization = await _db.Timeline.AppendMessageAsync(
            organizationB,
            _db.Request(room, b[0], mentions: [a[1], a[2]])).ConfigureAwait(true);
        Assert.Equal(ChatStoreAppendStatus.RoomNotFound, crossOrganization.Status);

        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_db.Runtime, organizationB).ConfigureAwait(true);
        await using (session.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new(RoomMessageAppendSql.FanOutMessage, session.Connection, session.Transaction);
            _ = cmd.Parameters.AddWithValue(organizationA.Value);
            _ = cmd.Parameters.AddWithValue(room.Value);
            _ = cmd.Parameters.AddWithValue(first.Message!.RoomSeq);
            _ = cmd.Parameters.AddWithValue(_db.Now);
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = new[] { a[1].Value }, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Uuid });
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = new[] { Guid.CreateVersion7() }, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Uuid });
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = new[] { a[1].Value }, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Uuid });
            _ = cmd.Parameters.Add(new NpgsqlParameter { Value = new short[] { 5 }, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Smallint });
            try
            {
                _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(true);
            }
            catch (PostgresException)
            {
                // RLS WITH CHECK rejection is the expected backstop.
            }
        }

        Assert.Equal(before, await CountsAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_NoMessageTextInNotifyOrOutbox()
    {
        const string Secret = "NX-SECRET-BODY-49";
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("priv", 4).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        NpgsqlConnectionStringBuilder listenBuilder = new(_db.RuntimeConnectionString) { Pooling = false };
        ConcurrentQueue<string> payloads = new();
        NpgsqlConnection listener = new(listenBuilder.ConnectionString);
        await using (listener.ConfigureAwait(true))
        {
            await listener.OpenAsync().ConfigureAwait(true);
            listener.Notification += (_, e) => payloads.Enqueue(e.Payload);
            using (NpgsqlCommand listen = new("LISTEN nx_push", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            ChatStoreAppendResult result = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0], Secret)).ConfigureAwait(true);
            Assert.Equal(ChatStoreAppendStatus.Appended, result.Status);

            long outboxRows = await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE room_id = $1", room.Value).ConfigureAwait(true);
            Assert.Equal(3L, outboxRows);

            using CancellationTokenSource cts = new(s_bound);
            while (payloads.IsEmpty)
            {
                await listener.WaitAsync(cts.Token).ConfigureAwait(true);
            }
        }

        string payload = Assert.Single(payloads);
        Assert.Equal(organization.Value.ToString("D"), payload);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM notification_outbox WHERE last_error LIKE '%' || $1 || '%'", Secret).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetSendPrecheck_ReturnsRoomMembershipStatusesAndDirectPolicy()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("pre", 4).ConfigureAwait(true);
        MemberId caller = members[0];
        MemberId peerFriend = members[1];
        MemberId peerStranger = members[2];
        MemberId disabled = await _db.AddMemberAsync(organization, MemberStatus.Disabled).ConfigureAwait(true);
        RoomId channel = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, caller, [caller, members[3]]).ConfigureAwait(true);
        RoomId dmFriend = await _db.OpenDirectAsync(organization, caller, peerFriend).ConfigureAwait(true);
        RoomId dmStranger = await _db.OpenDirectAsync(organization, caller, peerStranger).ConfigureAwait(true);

        PostgresDirectMessagePolicyStore policy = new(_db.Runtime);
        await policy.SetAllowStrangerMessagesAsync(organization, peerFriend, false).ConfigureAwait(true);
        await policy.SetAllowStrangerMessagesAsync(organization, peerStranger, false).ConfigureAwait(true);
        PostgresFriendshipStore friends = new(_db.Runtime);
        _ = await friends.CreateOrAutoAcceptFriendRequestAsync(organization, FriendRequestId.NewVersion7(), caller, peerFriend, "hi", "test", _db.Now).ConfigureAwait(true);
        _ = await friends.CreateOrAutoAcceptFriendRequestAsync(organization, FriendRequestId.NewVersion7(), peerFriend, caller, "hi", "test", _db.Now).ConfigureAwait(true);

        MemberId unknown = MemberId.NewVersion7();
        RoomSendPrecheck chan = await _db.Precheck.GetSendPrecheckAsync(organization, channel, caller, [members[3], disabled, unknown, disabled]).ConfigureAwait(true);
        Assert.NotNull(chan.Room);
        Assert.Equal(channel, chan.Room.Id);
        Assert.NotNull(chan.Membership);
        Assert.Null(chan.DirectMessageAllowed);
        Assert.Equal(MemberStatus.Active, chan.MemberStatuses[caller]);
        Assert.Equal(MemberStatus.Active, chan.MemberStatuses[members[3]]);
        Assert.Equal(MemberStatus.Disabled, chan.MemberStatuses[disabled]);
        Assert.False(chan.MemberStatuses.ContainsKey(unknown));

        RoomSendPrecheck friend = await _db.Precheck.GetSendPrecheckAsync(organization, dmFriend, caller, []).ConfigureAwait(true);
        Assert.Equal(true, friend.DirectMessageAllowed);
        RoomSendPrecheck stranger = await _db.Precheck.GetSendPrecheckAsync(organization, dmStranger, caller, []).ConfigureAwait(true);
        Assert.Equal(false, stranger.DirectMessageAllowed);
        RoomSendPrecheck nonMember = await _db.Precheck.GetSendPrecheckAsync(organization, channel, members[1], []).ConfigureAwait(true);
        Assert.NotNull(nonMember.Room);
        Assert.Null(nonMember.Membership);
    }

    [Fact]
    public async Task GetSendPrecheck_OtherOrganization_ReturnsNothing()
    {
        (OrganizationId organizationA, List<MemberId> a) = await _db.SeedOrganizationAsync("pra", 2).ConfigureAwait(true);
        (OrganizationId organizationB, List<MemberId> b) = await _db.SeedOrganizationAsync("prb", 1).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organizationA, RoomKind.PrivateChannel, a[0], a).ConfigureAwait(true);

        RoomSendPrecheck result = await _db.Precheck.GetSendPrecheckAsync(organizationB, room, a[0], [a[1]]).ConfigureAwait(true);

        Assert.Null(result.Room);
        Assert.Null(result.Membership);
        Assert.Null(result.DirectMessageAllowed);
        Assert.Empty(result.MemberStatuses);
        Assert.NotNull(b);
    }

    [Fact]
    public async Task SendMessageThroughService_PostgresStores_MatchesInMemoryStatuses()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("svc", 3).ConfigureAwait(true);
        MemberId alice = members[0];
        MemberId bob = members[1];
        RoomMessagingService service = _db.CreateMessaging();

        RoomId archived = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, alice, [alice, bob]).ConfigureAwait(true);
        _ = await _db.Moderation.DeleteRoomAsync(organization, archived, default, _db.Now).ConfigureAwait(true);
        SendMessageResult archivedResult = await service.SendMessageAsync(
            _db.Context(organization, bob),
            new SendMessageCommand { RoomId = archived, ClientMessageId = Guid.CreateVersion7(), Body = "x" }).ConfigureAwait(true);
        Assert.Equal(OpStatus.NotFound, archivedResult.Status);

        RoomId dm = await _db.OpenDirectAsync(organization, alice, bob).ConfigureAwait(true);
        await new PostgresDirectMessagePolicyStore(_db.Runtime).SetAllowStrangerMessagesAsync(organization, bob, false).ConfigureAwait(true);
        SendMessageResult strangerResult = await service.SendMessageAsync(
            _db.Context(organization, alice),
            new SendMessageCommand { RoomId = dm, ClientMessageId = Guid.CreateVersion7(), Body = "x" }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, strangerResult.Status);

        RoomId channel = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, alice, [alice, bob]).ConfigureAwait(true);
        SendMessageResult unknownMention = await service.SendMessageAsync(
            _db.Context(organization, alice),
            new SendMessageCommand { RoomId = channel, ClientMessageId = Guid.CreateVersion7(), Body = "x", MentionIds = [MemberId.NewVersion7()] }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, unknownMention.Status);

        SendMessageResult ok = await service.SendMessageAsync(
            _db.Context(organization, alice),
            new SendMessageCommand { RoomId = channel, ClientMessageId = Guid.CreateVersion7(), Body = "x", MentionIds = [bob] }).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ok.Status);
        Assert.Equal(1L, ok.RoomSeq);
    }

    [Fact]
    public async Task AppendMessage_SenderRemovedWhileWaitingForRoomLock_ReturnsNotMember()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("lockrm", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PrivateChannel, members[0], members).ConfigureAwait(true);

        ChatStoreAppendResult result = await this.SendWhileLockedAsync(
            organization,
            room,
            _db.Request(room, members[1]),
            $"DELETE FROM room_member WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}'").ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.NotMember, result.Status);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT count(*) FROM message WHERE room_id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_SenderDemotedWhileWaitingForRoomLock_ReturnsPostForbidden()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("lockdm", 3).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        _ = await _db.Moderation.UpdateRoomManagementAsync(organization, room, RoomMemberPermissions.None, false, true, 0).ConfigureAwait(true);
        await _db.ExecAdminAsync($"UPDATE room_member SET role = 2 WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}'").ConfigureAwait(true);

        ChatStoreAppendResult result = await this.SendWhileLockedAsync(
            organization,
            room,
            _db.Request(room, members[1]),
            $"UPDATE room_member SET role = 1 WHERE room_id = '{room.Value}' AND member_id = '{members[1].Value}'").ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.PostForbidden, result.Status);
        Assert.Equal(0L, await _db.AdminScalarAsync<long>("SELECT last_seq FROM room WHERE id = $1", room.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task AppendMessage_SameIdStoredAndFileGoneWhileWaitingForRoomLock_ReturnsTheStoredMessage()
    {
        (OrganizationId organization, List<MemberId> members) = await _db.SeedOrganizationAsync("late", 2).ConfigureAwait(true);
        RoomId room = await _db.CreateChannelAsync(organization, RoomKind.PublicChannel, members[0], members).ConfigureAwait(true);
        Guid fileId = Guid.CreateVersion7();
        await _db.ExecAdminAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at, committed_at)
            VALUES ('{organization.Value}', '{fileId}', '{members[0].Value}', '{room.Value}', 4, 'k/{fileId}', 'plan.pdf', 'application/pdf', 10, 2, now(), now());
            """).ConfigureAwait(true);
        ChatStoreAppendResult first = await _db.Timeline.AppendMessageAsync(organization, _db.Request(room, members[0])).ConfigureAwait(true);
        Guid clientId = Guid.CreateVersion7();
        ChatStoreAppendRequest repeated = _db.Request(room, members[0], clientMessageId: clientId) with { AttachmentObjectId = new StorageObjectId(fileId), AttachmentFileName = "plan.pdf" };

        // The repeat finds nothing before the lock; the other send's message and the file's removal commit while it waits.
        ChatStoreAppendResult result = await this.SendWhileLockedAsync(
            organization,
            room,
            repeated,
            $"""
            UPDATE message SET client_msg_id = '{clientId}' WHERE organization_id = '{organization.Value}' AND id = '{first.Message!.Id.Value}';
            UPDATE storage_object SET status = 4 WHERE organization_id = '{organization.Value}' AND id = '{fileId}';
            """).ConfigureAwait(true);

        Assert.Equal(ChatStoreAppendStatus.Duplicate, result.Status);
        Assert.Equal(first.Message.Id, result.Message!.Id);
    }

    /// <summary>
    /// Holds the room row lock in an admin transaction, starts a send that must queue behind it, applies
    /// <paramref name="changeSql"/> inside the locking transaction, commits, and returns the send result.
    /// </summary>
    private async Task<ChatStoreAppendResult> SendWhileLockedAsync(OrganizationId organization, RoomId room, ChatStoreAppendRequest request, string changeSql)
    {
        NpgsqlConnection holder = await _db.Admin.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                using (NpgsqlCommand lockCmd = new($"SELECT 1 FROM room WHERE id = '{room.Value}' FOR UPDATE", holder, tx))
                {
                    _ = await lockCmd.ExecuteScalarAsync().ConfigureAwait(true);
                }

                Task<ChatStoreAppendResult> send = _db.Timeline.AppendMessageAsync(organization, request);

                using CancellationTokenSource cts = new(s_bound);
                while (await _db.AdminScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE '%FOR UPDATE%' AND usename = 'nx_runtime'").ConfigureAwait(true) == 0)
                {
                    cts.Token.ThrowIfCancellationRequested();
                    await Task.Yield();
                }

                using (NpgsqlCommand change = new(changeSql, holder, tx))
                {
                    _ = await change.ExecuteNonQueryAsync().ConfigureAwait(true);
                }

                await tx.CommitAsync().ConfigureAwait(true);
                return await send.WaitAsync(s_bound).ConfigureAwait(true);
            }
        }
    }
}
