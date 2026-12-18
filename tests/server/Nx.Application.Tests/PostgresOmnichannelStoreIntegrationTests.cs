// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresOmnichannelStoreIntegrationTests : IAsyncLifetime
{
    private static readonly string[] s_tenantTables =
    [
        "omni_channel_account",
        "omni_contact",
        "omni_channel_identity",
        "omni_conversation",
        "omni_message",
        "omni_inbound_event",
        "omni_outbound_job",
        "omni_connector_command",
    ];

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelStore? _store;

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
        _store = new PostgresOmnichannelStore(_runtimeDataSource);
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
    public async Task Migration0002_AppliesTwice_Idempotent()
    {
        string sql = ReadMigration0002();
        for (int i = 0; i < 2; i++)
        {
            NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
            await using (conn.ConfigureAwait(true))
            {
                using NpgsqlCommand cmd = new(sql, conn);
                _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(true);
            }
        }

        foreach (string table in s_tenantTables)
        {
            Assert.True(await this.ScalarAsync<bool>($"SELECT relforcerowsecurity FROM pg_class WHERE relname = '{table}';").ConfigureAwait(true), table);
        }

        Assert.False(await this.ScalarAsync<bool>("SELECT relrowsecurity FROM pg_class WHERE relname = 'omni_channel_account_registry';").ConfigureAwait(true));
    }

    [Fact]
    public async Task InboundEvent_SameProviderKey_InsertedOnce()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("evt-a").ConfigureAwait(true);

        bool first = await _store!.TryEnqueueInboundEventAsync(org, account, "evt-1", /*lang=json,strict*/ "{\"k\":1}").ConfigureAwait(true);
        bool second = await _store.TryEnqueueInboundEventAsync(org, account, "evt-1", /*lang=json,strict*/ "{\"k\":2}").ConfigureAwait(true);

        Assert.True(first);
        Assert.False(second);
        long rows = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true);
        Assert.Equal(1, rows);
    }

    [Fact]
    public async Task ApplyInboundMessage_Replay_CreatesOneMessage_AndReturnsCreatedFalse()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("replay-a").ConfigureAwait(true);
        InboundMessageInput input = NewInbound(account, "thread-1", "user-1", "msg-1", "Xin chào");

        ApplyInboundResult first = await _store!.ApplyInboundMessageAsync(org, input).ConfigureAwait(true);
        ApplyInboundResult second = await _store.ApplyInboundMessageAsync(org, input).ConfigureAwait(true);

        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Equal(first.ConversationId, second.ConversationId);
        Assert.Equal(first.Seq, second.Seq);
        Assert.Equal(first.MessageId, second.MessageId);
        Assert.Equal(1, first.Seq);

        long rows = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true);
        Assert.Equal(1, rows);
        OmniConversationRecord? conversation = await _store.GetConversationAsync(org, first.ConversationId).ConfigureAwait(true);
        Assert.NotNull(conversation);
        Assert.Equal(1, conversation.LastSeq);

        ApplyInboundResult next = await _store.ApplyInboundMessageAsync(org, NewInbound(account, "thread-1", "user-1", "msg-2", "Tiếp")).ConfigureAwait(true);
        Assert.True(next.Created);
        Assert.Equal(2, next.Seq);
    }

    [Fact]
    public async Task ApplyInboundMessage_ResolvedConversation_Reopens()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("reopen-a").ConfigureAwait(true);
        ApplyInboundResult first = await _store!.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_conversation SET state = 3 WHERE organization_id = '{org.Value}' AND id = '{first.ConversationId}';").ConfigureAwait(true);
        OmniConversationRecord? resolved = await _store.GetConversationAsync(org, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Resolved, resolved!.State);

        ApplyInboundResult second = await _store.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(first.ConversationId, second.ConversationId);
        OmniConversationRecord? reopened = await _store.GetConversationAsync(org, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Open, reopened!.State);
    }

    [Fact]
    public async Task ApplyInboundMessage_IsSelf_StoredAsOutboundSent()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("self-a").ConfigureAwait(true);
        InboundMessageInput input = NewInbound(account, "t", "u", "self-1", "tôi gửi") with { IsSelf = true };

        ApplyInboundResult result = await _store!.ApplyInboundMessageAsync(org, input).ConfigureAwait(true);

        OmniMessageRecord? message = await _store.GetMessageAsync(org, result.MessageId).ConfigureAwait(true);
        Assert.NotNull(message);
        Assert.Equal(MessageDirection.Outbound, message.Direction);
        Assert.Equal(DeliveryState.Sent, message.DeliveryState);
        OmniConversationRecord? conversation = await _store.GetConversationAsync(org, result.ConversationId).ConfigureAwait(true);
        Assert.Null(conversation!.LastInboundAt);
    }

    [Fact]
    public async Task InternalNote_HasNoOutboundJob_AndDirectInsertOfJobForNoteFails()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("note-a").ConfigureAwait(true);
        ApplyInboundResult inbound = await _store!.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();

        AppendOutboundResult? note = await _store.AppendInternalNoteAsync(org, inbound.ConversationId, Guid.CreateVersion7(), agent, "ghi chú nội bộ").ConfigureAwait(true);
        AppendOutboundResult? reply = await _store.AppendOutboundMessageAsync(org, inbound.ConversationId, Guid.CreateVersion7(), agent, "trả lời", null).ConfigureAwait(true);

        _ = Assert.NotNull(note);
        _ = Assert.NotNull(reply);
        Assert.Null(note.Value.JobId);
        _ = Assert.NotNull(reply.Value.JobId);
        long jobs = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_outbound_job WHERE organization_id = '{org.Value}' AND message_id = '{note.Value.MessageId}';").ConfigureAwait(true);
        Assert.Equal(0, jobs);

        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new(
                $"""
                INSERT INTO omni_outbound_job (organization_id, id, channel_account_id, conversation_id, message_id, state)
                VALUES ('{org.Value}', '{Guid.CreateVersion7()}', '{account}', '{inbound.ConversationId}', '{note.Value.MessageId}', 1);
                """,
                conn);
            PostgresException ex = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("23514", ex.SqlState);
        }
    }

    [Fact]
    public async Task AppendOutbound_SameClientMessageId_DedupesAndCompleteMarksSent()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("out-a").ConfigureAwait(true);
        ApplyInboundResult inbound = await _store!.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();
        Guid clientId = Guid.CreateVersion7();

        AppendOutboundResult? first = await _store.AppendOutboundMessageAsync(org, inbound.ConversationId, clientId, agent, "a", null).ConfigureAwait(true);
        AppendOutboundResult? second = await _store.AppendOutboundMessageAsync(org, inbound.ConversationId, clientId, agent, "a", null).ConfigureAwait(true);

        Assert.True(first!.Value.Created);
        Assert.False(second!.Value.Created);
        Assert.Equal(first.Value.MessageId, second.Value.MessageId);
        Assert.Equal(first.Value.JobId, second.Value.JobId);

        IReadOnlyList<OutboundJobRecord> claimed = await _store.ClaimOutboundJobsAsync(org, account, 10).ConfigureAwait(true);
        OutboundJobRecord job = Assert.Single(claimed);
        await _store.CompleteOutboundJobAsync(org, job.Id, "zalo-msg-9").ConfigureAwait(true);

        OmniMessageRecord? sent = await _store.GetMessageAsync(org, first.Value.MessageId).ConfigureAwait(true);
        Assert.Equal(DeliveryState.Sent, sent!.DeliveryState);
        Assert.Equal("zalo-msg-9", sent.ProviderMessageId);
        Assert.Empty(await _store.ClaimOutboundJobsAsync(org, account, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetOutboundDispatch_ReturnsThreadBodyAndAttachment_ScopedToOrganization()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("dispatch-a").ConfigureAwait(true);
        (OrganizationId otherOrg, _) = await this.SeedAccountAsync("dispatch-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _store!.ApplyInboundMessageAsync(org, NewInbound(account, "thread-9", "u", "m1", "hi")).ConfigureAwait(true);
        AppendOutboundResult? reply = await _store.AppendOutboundMessageAsync(
            org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null).ConfigureAwait(true);
        Guid jobId = reply!.Value.JobId!.Value;

        OutboundDispatch? dispatch = await _store.GetOutboundDispatchAsync(org, jobId).ConfigureAwait(true);

        Assert.NotNull(dispatch);
        Assert.Equal("thread-9", dispatch.ProviderThreadId);
        Assert.Equal("trả lời", dispatch.Body);
        Assert.Equal(account, dispatch.ChannelAccountId);
        Assert.Equal(reply.Value.MessageId, dispatch.MessageId);
        Assert.Null(dispatch.AttachmentObjectId);
        Assert.Null(await _store.GetOutboundDispatchAsync(otherOrg, jobId).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimInboundEvents_TwoConcurrentClaimers_GetDisjointRows()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("claim-a").ConfigureAwait(true);
        for (int i = 0; i < 20; i++)
        {
            Assert.True(await _store!.TryEnqueueInboundEventAsync(org, account, $"k{i}", "{}").ConfigureAwait(true));
        }

        Task<IReadOnlyList<InboundEventRecord>> a = _store!.ClaimInboundEventsAsync(org, 10);
        Task<IReadOnlyList<InboundEventRecord>> b = _store.ClaimInboundEventsAsync(org, 10);
        IReadOnlyList<InboundEventRecord>[] results = await Task.WhenAll(a, b).ConfigureAwait(true);

        HashSet<Guid> idsA = [.. results[0].Select(static e => e.Id)];
        HashSet<Guid> idsB = [.. results[1].Select(static e => e.Id)];
        Assert.Equal(10, idsA.Count);
        Assert.Equal(10, idsB.Count);
        Assert.Empty(idsA.Intersect(idsB));
        Assert.All(results[0], static e => Assert.Equal(1, e.Attempts));

        await _store.MarkInboundEventProcessedAsync(org, results[0][0].Id).ConfigureAwait(true);
        await _store.MarkInboundEventFailedAsync(org, results[1][0].Id, "boom").ConfigureAwait(true);
        IReadOnlyList<InboundEventRecord> retry = await _store.ClaimInboundEventsAsync(org, 50).ConfigureAwait(true);
        InboundEventRecord retried = Assert.Single(retry);
        Assert.Equal(results[1][0].Id, retried.Id);
        Assert.Equal(2, retried.Attempts);
    }

    [Fact]
    public async Task OrgB_CannotReadOrgA_Conversations_Messages_Accounts_Commands()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("iso-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("iso-b").ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();

        ApplyInboundResult inbound = await _store!.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "bí mật")).ConfigureAwait(true);
        _ = await _store.AppendOutboundMessageAsync(orgA, inbound.ConversationId, Guid.CreateVersion7(), agent, "out", null).ConfigureAwait(true);
        Assert.True(await _store.TryEnqueueInboundEventAsync(orgA, accountA, "e1", "{}").ConfigureAwait(true));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _ = await _store.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = orgA,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.StartQrLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = agent,
            ExpiresAt = now.AddMinutes(5),
        }).ConfigureAwait(true);

        foreach (string table in s_tenantTables)
        {
            Assert.True(await this.CountAsRuntimeAsync(orgA, orgA, table).ConfigureAwait(true) > 0, $"{table} should have org A rows");
            Assert.Equal(0, await this.CountAsRuntimeAsync(orgB, orgA, table).ConfigureAwait(true));
        }

        Assert.Null(await _store.GetConversationAsync(orgB, inbound.ConversationId).ConfigureAwait(true));
        Assert.Null(await _store.GetChannelAccountAsync(orgB, accountA).ConfigureAwait(true));
        Assert.Empty(await _store.ListConversationsAsync(orgB, 50).ConfigureAwait(true));
        Assert.Empty(await _store.GetConversationMessagesAsync(orgB, inbound.ConversationId, 0, 50).ConfigureAwait(true));
        Assert.Empty(await _store.ClaimConnectorCommandsAsync(orgB, ChannelKind.ZaloPersonal, 10).ConfigureAwait(true));

        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM omni_message;", conn);
            _ = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteScalarAsync).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Registry_ListsAccountsAcrossOrgs_WithoutPii()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("reg-a").ConfigureAwait(true);
        (OrganizationId orgB, Guid accountB) = await this.SeedAccountAsync("reg-b").ConfigureAwait(true);

        IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> registered =
            await _store!.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal).ConfigureAwait(true);

        Assert.Contains(registered, e => e.OrganizationId == orgA && e.ChannelAccountId == accountA);
        Assert.Contains(registered, e => e.OrganizationId == orgB && e.ChannelAccountId == accountB);
        Assert.Contains(orgA, await _store.ListOrganizationIdsAsync().ConfigureAwait(true));

        string columns = await this.ScalarAsync<string>(
            "SELECT string_agg(column_name, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'omni_channel_account_registry';")
            .ConfigureAwait(true);
        Assert.Equal("channel_account_id,channel_kind,created_at,organization_id", columns);
    }

    [Fact]
    public async Task Notify_IsSentOnInboundInsert_WithIdsOnlyPayload()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("notify-a").ConfigureAwait(true);

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            TaskCompletionSource<string> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
            listener.Notification += (_, e) => _ = received.TrySetResult($"{e.Channel}|{e.Payload}");
            using (NpgsqlCommand listen = new("LISTEN nx_omni_inbound;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Assert.True(await _store!.TryEnqueueInboundEventAsync(org, account, "n1", /*lang=json,strict*/ "{\"secret\":\"text\"}").ConfigureAwait(true));
            using System.Threading.CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            while (!received.Task.IsCompleted)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            string[] parts = (await received.Task.ConfigureAwait(true)).Split('|');
            Assert.Equal("nx_omni_inbound", parts[0]);
            string[] ids = parts[1].Split(':');
            Assert.Equal(2, ids.Length);
            Assert.Equal(org.Value, Guid.Parse(ids[0]));
            Assert.True(Guid.TryParse(ids[1], out _));
            Assert.DoesNotContain("secret", parts[1], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Migration0004_ForcesRlsOnReadTable_AndReappliesIdempotently()
    {
        Assembly infra = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = infra.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0004_omnichannel_realtime.sql")
            ?? throw new InvalidOperationException("Missing 0004 migration resource.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        string sql = await reader.ReadToEndAsync().ConfigureAwait(true);

        for (int i = 0; i < 2; i++)
        {
            await this.ExecAsync(sql).ConfigureAwait(true);
        }

        Assert.True(await this.ScalarAsync<bool>("SELECT relforcerowsecurity FROM pg_class WHERE relname = 'omni_conversation_read';").ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE tgname = 'trg_omni_channel_account_notify';").ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>("SELECT count(*) FROM pg_trigger WHERE tgname = 'trg_omni_message_delivery_notify';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ListConversationsForMember_ReportsUnreadPreviewAndPerMemberReadPosition()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("inbox-a").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        MemberId bob = MemberId.NewVersion7();
        ApplyInboundResult first = await _store!.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "một")).ConfigureAwait(true);
        _ = await _store.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m2", new string('x', 200))).ConfigureAwait(true);
        _ = await _store.AppendInternalNoteAsync(org, first.ConversationId, Guid.CreateVersion7(), alice, "ghi chú không hiện trong preview").ConfigureAwait(true);

        long? aliceRead = await _store.MarkConversationReadAsync(org, first.ConversationId, alice, 1).ConfigureAwait(true);
        IReadOnlyList<OmniConversationSummary> forAlice = await _store.ListConversationsForMemberAsync(org, alice, 10).ConfigureAwait(true);
        IReadOnlyList<OmniConversationSummary> forBob = await _store.ListConversationsForMemberAsync(org, bob, 10).ConfigureAwait(true);

        Assert.Equal(1L, aliceRead);
        OmniConversationSummary a = Assert.Single(forAlice);
        Assert.Equal(1, a.LastReadSeq);
        Assert.Equal(1, a.UnreadCount);
        Assert.Equal(3, a.Conversation.LastSeq);
        Assert.Equal(120, a.LastMessagePreview.Length);
        Assert.Equal("Nguyễn Văn A", a.ContactDisplayName);
        OmniConversationSummary b = Assert.Single(forBob);
        Assert.Equal(0, b.LastReadSeq);
        Assert.Equal(2, b.UnreadCount);

        OmniConversationSummary? single = await _store.GetConversationSummaryAsync(org, alice, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(1, single!.UnreadCount);
    }

    [Fact]
    public async Task MarkConversationRead_IsMonotonicClampedAndOrganizationScoped()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("read-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("read-b").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        ApplyInboundResult first = await _store!.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "a")).ConfigureAwait(true);
        _ = await _store.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(2L, await _store.MarkConversationReadAsync(orgA, first.ConversationId, alice, 2).ConfigureAwait(true));
        Assert.Equal(2L, await _store.MarkConversationReadAsync(orgA, first.ConversationId, alice, 1).ConfigureAwait(true));
        Assert.Equal(2L, await _store.MarkConversationReadAsync(orgA, first.ConversationId, alice, 99).ConfigureAwait(true));
        Assert.Null(await _store.MarkConversationReadAsync(orgB, first.ConversationId, alice, 1).ConfigureAwait(true));
        Assert.Null(await _store.MarkConversationReadAsync(orgA, Guid.CreateVersion7(), alice, 1).ConfigureAwait(true));

        Assert.Equal(0, await this.CountAsRuntimeAsync(orgB, orgA, "omni_conversation_read").ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsRuntimeAsync(orgA, orgA, "omni_conversation_read").ConfigureAwait(true));
        Assert.Empty(await _store.ListConversationsForMemberAsync(orgB, alice, 10).ConfigureAwait(true));
        Assert.Null(await _store.GetConversationSummaryAsync(orgB, alice, first.ConversationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetAssigneesAndState_UpdateOwnOrganizationOnly()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("assign-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("assign-b").ConfigureAwait(true);
        ApplyInboundResult first = await _store!.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "a")).ConfigureAwait(true);
        Guid assignee = Guid.CreateVersion7();

        Assert.False(await _store.SetConversationAssigneesAsync(orgB, first.ConversationId, [assignee]).ConfigureAwait(true));
        Assert.False(await _store.SetConversationStateAsync(orgB, first.ConversationId, ConversationState.Resolved).ConfigureAwait(true));
        OmniConversationRecord? untouched = await _store.GetConversationAsync(orgA, first.ConversationId).ConfigureAwait(true);
        Assert.Empty(untouched!.AssigneeMemberIds);
        Assert.Equal(ConversationState.Open, untouched.State);

        Assert.True(await _store.SetConversationAssigneesAsync(orgA, first.ConversationId, [assignee]).ConfigureAwait(true));
        Assert.True(await _store.SetConversationStateAsync(orgA, first.ConversationId, ConversationState.Pending).ConfigureAwait(true));
        Assert.False(await _store.SetConversationStateAsync(orgA, Guid.CreateVersion7(), ConversationState.Pending).ConfigureAwait(true));

        OmniConversationRecord? updated = await _store.GetConversationAsync(orgA, first.ConversationId).ConfigureAwait(true);
        Assert.Equal([assignee], updated!.AssigneeMemberIds);
        Assert.Equal(ConversationState.Pending, updated.State);

        Assert.True(await _store.SetConversationAssigneesAsync(orgA, first.ConversationId, []).ConfigureAwait(true));
        OmniConversationRecord? cleared = await _store.GetConversationAsync(orgA, first.ConversationId).ConfigureAwait(true);
        Assert.Empty(cleared!.AssigneeMemberIds);
    }

    [Fact]
    public async Task GetMessageBySeq_ReturnsMessage_ScopedToOrganization()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("seq-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("seq-b").ConfigureAwait(true);
        ApplyInboundResult first = await _store!.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "nội dung")).ConfigureAwait(true);

        OmniMessageRecord? own = await _store.GetMessageBySeqAsync(orgA, first.ConversationId, first.Seq).ConfigureAwait(true);
        OmniMessageRecord? foreign = await _store.GetMessageBySeqAsync(orgB, first.ConversationId, first.Seq).ConfigureAwait(true);
        OmniMessageRecord? missing = await _store.GetMessageBySeqAsync(orgA, first.ConversationId, 99).ConfigureAwait(true);

        Assert.Equal(first.MessageId, own!.Id);
        Assert.Null(foreign);
        Assert.Null(missing);
    }

    [Fact]
    public async Task Notify_AccountStateAndDeliveryState_CarryIdsOnly()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("notify-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _store!.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        AppendOutboundResult? reply = await _store.AppendOutboundMessageAsync(org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "nội dung bí mật", null).ConfigureAwait(true);

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            List<string> received = [];
            listener.Notification += (_, e) =>
            {
                lock (received)
                {
                    received.Add($"{e.Channel}|{e.Payload}");
                }
            };
            using (NpgsqlCommand listen = new("LISTEN nx_omni_account; LISTEN nx_omni_delivery;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            await _store.SetChannelAccountStateAsync(org, account, ChannelAccountState.Degraded, "listener_down").ConfigureAwait(true);
            await this.ExecAsync($"UPDATE omni_message SET delivery_state = 2 WHERE organization_id = '{org.Value}' AND id = '{reply!.Value.MessageId}';").ConfigureAwait(true);

            using System.Threading.CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            while (true)
            {
                lock (received)
                {
                    if (received.Count >= 2)
                    {
                        break;
                    }
                }

                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            string accountPayload = received.Single(static r => r.StartsWith("nx_omni_account|", StringComparison.Ordinal));
            string deliveryPayload = received.Single(static r => r.StartsWith("nx_omni_delivery|", StringComparison.Ordinal));
            Assert.Equal($"nx_omni_account|{org.Value}:{account}", accountPayload);
            Assert.Equal($"nx_omni_delivery|{org.Value}:{inbound.ConversationId}:{reply.Value.Seq}", deliveryPayload);
            Assert.DoesNotContain("bí mật", deliveryPayload, StringComparison.Ordinal);
            Assert.DoesNotContain("listener_down", accountPayload, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ClaimInboundEvents_AfterFiveFailedAttempts_IsNoLongerClaimed()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("attempts-a").ConfigureAwait(true);
        Assert.True(await _store!.TryEnqueueInboundEventAsync(org, account, "poison", /*lang=json,strict*/ "{\"v\":99}").ConfigureAwait(true));

        for (int attempt = 1; attempt <= 5; attempt++)
        {
            IReadOnlyList<InboundEventRecord> claimed = await _store.ClaimInboundEventsAsync(org, 10).ConfigureAwait(true);
            InboundEventRecord one = Assert.Single(claimed);
            Assert.Equal(attempt, one.Attempts);
            await _store.MarkInboundEventFailedAsync(org, one.Id, "unsupported_payload_version").ConfigureAwait(true);
        }

        Assert.Empty(await _store.ClaimInboundEventsAsync(org, 10).ConfigureAwait(true));
        Assert.Equal(
            "unsupported_payload_version",
            await this.ScalarAsync<string>($"SELECT last_error FROM omni_inbound_event WHERE organization_id = '{org.Value}';").ConfigureAwait(true));
    }

    private static InboundMessageInput NewInbound(Guid account, string thread, string user, string providerMessageId, string body)
        => new()
        {
            ChannelAccountId = account,
            ProviderThreadId = thread,
            ProviderUserId = user,
            DisplayName = "Nguyễn Văn A",
            ProviderMessageId = providerMessageId,
            Body = body,
            SentAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
        };

    private static string ReadMigration0002()
    {
        Assembly infra = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = infra.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0002_omnichannel.sql")
            ?? throw new InvalidOperationException("Missing 0002 migration resource.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private async Task<(OrganizationId Org, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);")
            .ConfigureAwait(false);

        Guid accountId = Guid.CreateVersion7();
        ChannelAccountRecord saved = await _store!.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        Assert.Equal(accountId, saved.Id);
        return (org, accountId);
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            object? value = await cmd.ExecuteScalarAsync().ConfigureAwait(false);
            return (T)value!;
        }
    }

    private async Task<long> CountAsRuntimeAsync(OrganizationId sessionOrg, OrganizationId rowsOfOrg, string table)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, sessionOrg).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new($"SELECT count(*) FROM {table} WHERE organization_id = '{rowsOfOrg.Value}';", session.Connection, session.Transaction);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }
}
