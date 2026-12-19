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
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;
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
    private PostgresOmnichannelTestStores? _stores;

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
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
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

        bool first = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(org, account, "evt-1", /*lang=json,strict*/ "{\"k\":1}").ConfigureAwait(true);
        bool second = await _stores.InboundEvents.TryEnqueueInboundEventAsync(org, account, "evt-1", /*lang=json,strict*/ "{\"k\":2}").ConfigureAwait(true);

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

        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, input).ConfigureAwait(true);
        ApplyInboundResult second = await _stores.InboundMessages.ApplyInboundMessageAsync(org, input).ConfigureAwait(true);

        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Equal(first.ConversationId, second.ConversationId);
        Assert.Equal(first.Seq, second.Seq);
        Assert.Equal(first.MessageId, second.MessageId);
        Assert.Equal(1, first.Seq);

        long rows = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{org.Value}';").ConfigureAwait(true);
        Assert.Equal(1, rows);
        ConversationRecord? conversation = await _stores.Conversations.GetConversationAsync(org, first.ConversationId).ConfigureAwait(true);
        Assert.NotNull(conversation);
        Assert.Equal(1, conversation.LastSeq);

        ApplyInboundResult next = await _stores.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "thread-1", "user-1", "msg-2", "Tiếp")).ConfigureAwait(true);
        Assert.True(next.Created);
        Assert.Equal(2, next.Seq);
    }

    [Fact]
    public async Task ApplyInboundMessage_ResolvedConversation_Reopens()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("reopen-a").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_conversation SET state = 3 WHERE organization_id = '{org.Value}' AND id = '{first.ConversationId}';").ConfigureAwait(true);
        ConversationRecord? resolved = await _stores.Conversations.GetConversationAsync(org, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Resolved, resolved!.State);

        ApplyInboundResult second = await _stores.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(first.ConversationId, second.ConversationId);
        ConversationRecord? reopened = await _stores.Conversations.GetConversationAsync(org, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Open, reopened!.State);
    }

    [Fact]
    public async Task ApplyInboundMessage_PendingConversation_Reopens()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("pending-a").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_conversation SET state = 2 WHERE organization_id = '{org.Value}' AND id = '{first.ConversationId}';").ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);

        ConversationRecord? after = await _stores.Conversations.GetConversationAsync(org, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Open, after!.State);
    }

    [Fact]
    public async Task ApplyInboundMessage_PendingAssignedConversation_KeepsAssigneesAndReopens()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("pending-assigned").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(true);
        Guid assignee = Guid.CreateVersion7();
        Assert.True(await _stores.Conversations.SetConversationAssigneesAsync(org, first.ConversationId, [assignee]).ConfigureAwait(true));
        await this.ExecAsync($"UPDATE omni_conversation SET state = 2 WHERE organization_id = '{org.Value}' AND id = '{first.ConversationId}';").ConfigureAwait(true);

        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);

        ConversationRecord? after = await _stores.Conversations.GetConversationAsync(org, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Open, after!.State);
        Assert.Equal([assignee], after.AssigneeMemberIds);
    }

    [Fact]
    public async Task ApplyInboundMessage_ResolvedAndPendingReopenRowsAreOrganizationScoped()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("scope-a").ConfigureAwait(true);
        (OrganizationId orgB, Guid accountB) = await this.SeedAccountAsync("scope-b").ConfigureAwait(true);
        ApplyInboundResult a = await _stores!.InboundMessages.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "a")).ConfigureAwait(true);
        ApplyInboundResult b = await _stores.InboundMessages.ApplyInboundMessageAsync(orgB, NewInbound(accountB, "t", "u", "m1", "a")).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = 2 WHERE organization_id = '{orgA.Value}' AND id = '{a.ConversationId}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = 2 WHERE organization_id = '{orgB.Value}' AND id = '{b.ConversationId}';").ConfigureAwait(true);

        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(ConversationState.Open, (await _stores.Conversations.GetConversationAsync(orgA, a.ConversationId).ConfigureAwait(true))!.State);
        Assert.Equal(ConversationState.Pending, (await _stores.Conversations.GetConversationAsync(orgB, b.ConversationId).ConfigureAwait(true))!.State);
    }

    [Fact]
    public async Task ApplyInboundMessage_IsSelf_StoredAsOutboundSent()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("self-a").ConfigureAwait(true);
        InboundMessageInput input = NewInbound(account, "t", "u", "self-1", "tôi gửi") with { IsSelf = true };

        ApplyInboundResult result = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, input).ConfigureAwait(true);

        ChannelMessageRecord? message = await _stores.Messages.GetMessageAsync(org, result.MessageId).ConfigureAwait(true);
        Assert.NotNull(message);
        Assert.Equal(MessageDirection.Outbound, message.Direction);
        Assert.Equal(DeliveryState.Sent, message.DeliveryState);
        ConversationRecord? conversation = await _stores.Conversations.GetConversationAsync(org, result.ConversationId).ConfigureAwait(true);
        Assert.Null(conversation!.LastInboundAt);
    }

    [Fact]
    public async Task InternalNote_HasNoOutboundJob_AndDirectInsertOfJobForNoteFails()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("note-a").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();

        AppendOutboundResult? note = await _stores.OutboundMessages.AppendInternalNoteAsync(org, inbound.ConversationId, Guid.CreateVersion7(), agent, "ghi chú nội bộ").ConfigureAwait(true);
        AppendOutboundResult? reply = await _stores.OutboundMessages.AppendOutboundMessageAsync(org, inbound.ConversationId, Guid.CreateVersion7(), agent, "trả lời", null).ConfigureAwait(true);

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
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();
        Guid clientId = Guid.CreateVersion7();

        AppendOutboundResult? first = await _stores.OutboundMessages.AppendOutboundMessageAsync(org, inbound.ConversationId, clientId, agent, "a", null).ConfigureAwait(true);
        AppendOutboundResult? second = await _stores.OutboundMessages.AppendOutboundMessageAsync(org, inbound.ConversationId, clientId, agent, "a", null).ConfigureAwait(true);

        Assert.True(first!.Value.Created);
        Assert.False(second!.Value.Created);
        Assert.Equal(first.Value.MessageId, second.Value.MessageId);
        Assert.Equal(first.Value.JobId, second.Value.JobId);

        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(org, account, 10).ConfigureAwait(true);
        OutboundJobRecord job = Assert.Single(claimed);
        await _stores.OutboundJobs.CompleteOutboundJobAsync(org, job.Id, "zalo-msg-9").ConfigureAwait(true);

        ChannelMessageRecord? sent = await _stores.Messages.GetMessageAsync(org, first.Value.MessageId).ConfigureAwait(true);
        Assert.Equal(DeliveryState.Sent, sent!.DeliveryState);
        Assert.Equal("zalo-msg-9", sent.ProviderMessageId);
        Assert.Empty(await _stores.OutboundJobs.ClaimOutboundJobsAsync(org, account, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task FindChannelAccountByExternalUid_SameUidInTwoOrganizations_ReturnsOnlyTheCallersRow()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("uid-a").ConfigureAwait(true);
        (OrganizationId orgB, Guid accountB) = await this.SeedAccountAsync("uid-b").ConfigureAwait(true);
        const string Uid = "zalo-uid-shared";
        await this.SetExternalUidAsync(orgA, accountA, Uid).ConfigureAwait(true);
        await this.SetExternalUidAsync(orgB, accountB, Uid).ConfigureAwait(true);

        ChannelAccountRecord? foundA = await _stores!.Accounts.FindChannelAccountByExternalUidAsync(orgA, ChannelKind.ZaloPersonal, Uid).ConfigureAwait(true);
        ChannelAccountRecord? foundB = await _stores.Accounts.FindChannelAccountByExternalUidAsync(orgB, ChannelKind.ZaloPersonal, Uid).ConfigureAwait(true);

        Assert.NotNull(foundA);
        Assert.NotNull(foundB);
        Assert.Equal(accountA, foundA.Id);
        Assert.Equal(accountB, foundB.Id);
        Assert.Null(await _stores.Accounts.FindChannelAccountByExternalUidAsync(orgA, ChannelKind.ZaloPersonal, "other-uid").ConfigureAwait(true));
        Assert.Null(await _stores.Accounts.FindChannelAccountByExternalUidAsync(orgA, ChannelKind.FacebookPage, Uid).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimOutboundJobs_ForAnotherAccountOfTheSameOrganization_ClaimsNothing()
    {
        (OrganizationId org, Guid accountA) = await this.SeedAccountAsync("claim-ab").ConfigureAwait(true);
        Guid accountB = await this.SeedSecondAccountAsync(org).ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(accountA, "t", "u", "m1", "hi")).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "reply", null).ConfigureAwait(true);

        Assert.Empty(await _stores.OutboundJobs.ClaimOutboundJobsAsync(org, accountB, 20).ConfigureAwait(true));
        OutboundJobRecord job = Assert.Single(await _stores.OutboundJobs.ClaimOutboundJobsAsync(org, accountA, 20).ConfigureAwait(true));
        Assert.Equal(accountA, job.ChannelAccountId);
    }

    [Fact]
    public async Task AppendOutboundMessage_JobCarriesTheConversationsChannelAccount()
    {
        (OrganizationId org, Guid accountA) = await this.SeedAccountAsync("job-acct").ConfigureAwait(true);
        _ = await this.SeedSecondAccountAsync(org).ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(accountA, "t", "u", "m1", "hi")).ConfigureAwait(true);
        ConversationRecord? conversation = await _stores.Conversations.GetConversationAsync(org, inbound.ConversationId).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "reply", null).ConfigureAwait(true);

        OutboundJobRecord job = Assert.Single(await _stores.OutboundJobs.ClaimOutboundJobsAsync(org, accountA, 20).ConfigureAwait(true));
        Assert.NotNull(conversation);
        Assert.Equal(conversation.ChannelAccountId, job.ChannelAccountId);
    }

    [Fact]
    public async Task GetOutboundDispatch_ReturnsThreadBodyAndAttachment_ScopedToOrganization()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("dispatch-a").ConfigureAwait(true);
        (OrganizationId otherOrg, _) = await this.SeedAccountAsync("dispatch-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "thread-9", "u", "m1", "hi")).ConfigureAwait(true);
        AppendOutboundResult? reply = await _stores.OutboundMessages.AppendOutboundMessageAsync(
            org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null).ConfigureAwait(true);
        Guid jobId = reply!.Value.JobId!.Value;

        OutboundDispatch? dispatch = await _stores.OutboundJobs.GetOutboundDispatchAsync(org, jobId).ConfigureAwait(true);

        Assert.NotNull(dispatch);
        Assert.Equal("thread-9", dispatch.ProviderThreadId);
        Assert.Equal("trả lời", dispatch.Body);
        Assert.Equal(account, dispatch.ChannelAccountId);
        Assert.Equal(reply.Value.MessageId, dispatch.MessageId);
        Assert.Null(dispatch.AttachmentObjectId);
        Assert.Null(await _stores.OutboundJobs.GetOutboundDispatchAsync(otherOrg, jobId).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimInboundEvents_TwoConcurrentClaimers_GetDisjointRows()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("claim-a").ConfigureAwait(true);
        for (int i = 0; i < 20; i++)
        {
            Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(org, account, $"k{i}", "{}").ConfigureAwait(true));
        }

        Task<IReadOnlyList<InboundEventRecord>> a = _stores!.InboundEvents.ClaimInboundEventsAsync(org, 10);
        Task<IReadOnlyList<InboundEventRecord>> b = _stores.InboundEvents.ClaimInboundEventsAsync(org, 10);
        IReadOnlyList<InboundEventRecord>[] results = await Task.WhenAll(a, b).ConfigureAwait(true);

        HashSet<Guid> idsA = [.. results[0].Select(static e => e.Id)];
        HashSet<Guid> idsB = [.. results[1].Select(static e => e.Id)];
        Assert.Equal(10, idsA.Count);
        Assert.Equal(10, idsB.Count);
        Assert.Empty(idsA.Intersect(idsB));
        Assert.All(results[0], static e => Assert.Equal(1, e.Attempts));

        await _stores.InboundEvents.MarkInboundEventProcessedAsync(org, results[0][0].Id).ConfigureAwait(true);
        await _stores.InboundEvents.ReleaseInboundEventAsync(org, results[1][0].Id, "boom", TimeSpan.Zero).ConfigureAwait(true);
        IReadOnlyList<InboundEventRecord> retry = await _stores.InboundEvents.ClaimInboundEventsAsync(org, 50).ConfigureAwait(true);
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

        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "bí mật")).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(orgA, inbound.ConversationId, Guid.CreateVersion7(), agent, "out", null).ConfigureAwait(true);
        Assert.True(await _stores.InboundEvents.TryEnqueueInboundEventAsync(orgA, accountA, "e1", "{}").ConfigureAwait(true));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _ = await _stores.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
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

        Assert.Null(await _stores.Conversations.GetConversationAsync(orgB, inbound.ConversationId).ConfigureAwait(true));
        Assert.Null(await _stores.Accounts.GetChannelAccountAsync(orgB, accountA).ConfigureAwait(true));
        Assert.Empty(await _stores.Conversations.ListConversationsAsync(orgB, 50).ConfigureAwait(true));
        Assert.Empty(await _stores.Messages.GetConversationMessagesAsync(orgB, inbound.ConversationId, 0, 50).ConfigureAwait(true));
        Assert.Empty(await _stores.Commands.ClaimConnectorCommandsAsync(orgB, ChannelKind.ZaloPersonal, 10).ConfigureAwait(true));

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
            await _stores!.Registry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal).ConfigureAwait(true);

        Assert.Contains(registered, e => e.OrganizationId == orgA && e.ChannelAccountId == accountA);
        Assert.Contains(registered, e => e.OrganizationId == orgB && e.ChannelAccountId == accountB);
        Assert.Contains(orgA, await _stores.Registry.ListOrganizationIdsAsync().ConfigureAwait(true));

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

            Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(org, account, "n1", /*lang=json,strict*/ "{\"secret\":\"text\"}").ConfigureAwait(true));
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
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "một")).ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m2", new string('x', 200))).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendInternalNoteAsync(org, first.ConversationId, Guid.CreateVersion7(), alice, "ghi chú không hiện trong preview").ConfigureAwait(true);

        long? aliceRead = await _stores.Conversations.MarkConversationReadAsync(org, first.ConversationId, alice, 1).ConfigureAwait(true);
        IReadOnlyList<ConversationSummary> forAlice = await _stores.Conversations.ListConversationsForMemberAsync(org, alice, 10).ConfigureAwait(true);
        IReadOnlyList<ConversationSummary> forBob = await _stores.Conversations.ListConversationsForMemberAsync(org, bob, 10).ConfigureAwait(true);

        Assert.Equal(1L, aliceRead);
        ConversationSummary a = Assert.Single(forAlice);
        Assert.Equal(1, a.LastReadSeq);
        Assert.Equal(1, a.UnreadCount);
        Assert.Equal(3, a.Conversation.LastSeq);
        Assert.Equal(120, a.LastMessagePreview.Length);
        Assert.Equal("Nguyễn Văn A", a.ContactDisplayName);
        ConversationSummary b = Assert.Single(forBob);
        Assert.Equal(0, b.LastReadSeq);
        Assert.Equal(2, b.UnreadCount);

        ConversationSummary? single = await _stores.Conversations.GetConversationSummaryAsync(org, alice, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(1, single!.UnreadCount);
    }

    [Fact]
    public async Task MarkConversationRead_IsMonotonicClampedAndOrganizationScoped()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("read-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("read-b").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "a")).ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(2L, await _stores.Conversations.MarkConversationReadAsync(orgA, first.ConversationId, alice, 2).ConfigureAwait(true));
        Assert.Equal(2L, await _stores.Conversations.MarkConversationReadAsync(orgA, first.ConversationId, alice, 1).ConfigureAwait(true));
        Assert.Equal(2L, await _stores.Conversations.MarkConversationReadAsync(orgA, first.ConversationId, alice, 99).ConfigureAwait(true));
        Assert.Null(await _stores.Conversations.MarkConversationReadAsync(orgB, first.ConversationId, alice, 1).ConfigureAwait(true));
        Assert.Null(await _stores.Conversations.MarkConversationReadAsync(orgA, Guid.CreateVersion7(), alice, 1).ConfigureAwait(true));

        Assert.Equal(0, await this.CountAsRuntimeAsync(orgB, orgA, "omni_conversation_read").ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsRuntimeAsync(orgA, orgA, "omni_conversation_read").ConfigureAwait(true));
        Assert.Empty(await _stores.Conversations.ListConversationsForMemberAsync(orgB, alice, 10).ConfigureAwait(true));
        Assert.Null(await _stores.Conversations.GetConversationSummaryAsync(orgB, alice, first.ConversationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetAssignees_UpdateOwnOrganizationOnly()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("assign-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("assign-b").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "a")).ConfigureAwait(true);
        Guid assignee = Guid.CreateVersion7();

        Assert.False(await _stores.Conversations.SetConversationAssigneesAsync(orgB, first.ConversationId, [assignee]).ConfigureAwait(true));
        ConversationRecord? untouched = await _stores.Conversations.GetConversationAsync(orgA, first.ConversationId).ConfigureAwait(true);
        Assert.Empty(untouched!.AssigneeMemberIds);
        Assert.Equal(ConversationState.Open, untouched.State);

        Assert.True(await _stores.Conversations.SetConversationAssigneesAsync(orgA, first.ConversationId, [assignee]).ConfigureAwait(true));

        ConversationRecord? updated = await _stores.Conversations.GetConversationAsync(orgA, first.ConversationId).ConfigureAwait(true);
        Assert.Equal([assignee], updated!.AssigneeMemberIds);
        Assert.Equal(ConversationState.Open, updated.State);

        Assert.True(await _stores.Conversations.SetConversationAssigneesAsync(orgA, first.ConversationId, []).ConfigureAwait(true));
        ConversationRecord? cleared = await _stores.Conversations.GetConversationAsync(orgA, first.ConversationId).ConfigureAwait(true);
        Assert.Empty(cleared!.AssigneeMemberIds);
    }

    [Fact]
    public async Task GetMessageBySeq_ReturnsMessage_ScopedToOrganization()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("seq-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("seq-b").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(orgA, NewInbound(accountA, "t", "u", "m1", "nội dung")).ConfigureAwait(true);

        ChannelMessageRecord? own = await _stores.Messages.GetMessageBySeqAsync(orgA, first.ConversationId, first.Seq).ConfigureAwait(true);
        ChannelMessageRecord? foreign = await _stores.Messages.GetMessageBySeqAsync(orgB, first.ConversationId, first.Seq).ConfigureAwait(true);
        ChannelMessageRecord? missing = await _stores.Messages.GetMessageBySeqAsync(orgA, first.ConversationId, 99).ConfigureAwait(true);

        Assert.Equal(first.MessageId, own!.Id);
        Assert.Null(foreign);
        Assert.Null(missing);
    }

    [Fact]
    public async Task Notify_AccountStateAndDeliveryState_CarryIdsOnly()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("notify-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        AppendOutboundResult? reply = await _stores.OutboundMessages.AppendOutboundMessageAsync(org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "nội dung bí mật", null).ConfigureAwait(true);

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

            await _stores.Accounts.SetChannelAccountStateAsync(org, account, ChannelAccountState.Degraded, "listener_down").ConfigureAwait(true);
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
    public async Task OmniMedia_HasNoUploader_IsReadBackAndIsolatedPerOrganization()
    {
        (OrganizationId org, _) = await this.SeedAccountAsync("media-a").ConfigureAwait(true);
        (OrganizationId otherOrg, _) = await this.SeedAccountAsync("media-b").ConfigureAwait(true);
        StorageObjectId id = StorageObjectId.NewVersion7();
        StorageObjectRecord record = NewMedia(org, id, StorageObjectPurpose.OmniMedia, "image/png");

        await _stores!.Media.InsertOmniMediaObjectAsync(org, record).ConfigureAwait(true);
        await _stores.Media.InsertOmniMediaObjectAsync(org, record).ConfigureAwait(true);

        StorageObjectRecord? read = await _stores.Media.GetMediaObjectAsync(org, id.Value).ConfigureAwait(true);
        Assert.NotNull(read);
        Assert.Equal(StorageObjectPurpose.OmniMedia, read.Purpose);
        Assert.Equal(StorageObjectStatus.Committed, read.Status);
        Assert.Equal("image/png", read.ContentType);
        Assert.Equal(record.ObjectKey, read.ObjectKey);
        Assert.Null(read.RoomId);
        Assert.Null(await _stores.Media.GetMediaObjectAsync(otherOrg, id.Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{org.Value}' AND uploader_id IS NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task StorageObject_NullUploader_IsAllowedOnlyForOmniMedia()
    {
        (OrganizationId org, _) = await this.SeedAccountAsync("check-a").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(
            $"INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status) VALUES ('{org.Value}', '{Guid.CreateVersion7()}', NULL, 4, 'k', 'f', 'image/png', 1, 2);")).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetMediaObject_ReturnsChatAttachmentWithUploader_AndHidesOtherPurposesAndPendingRows()
    {
        (OrganizationId org, _) = await this.SeedAccountAsync("purpose-a").ConfigureAwait(true);
        Guid uploader = Guid.CreateVersion7();
        Guid attachment = Guid.CreateVersion7();
        Guid avatar = Guid.CreateVersion7();
        Guid pending = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{org.Value}', '{uploader}', 'Agent', 1, 1);
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status) VALUES
                ('{org.Value}', '{attachment}', '{uploader}', 4, 'k1', 'a.png', 'image/png', 5, 2),
                ('{org.Value}', '{avatar}', '{uploader}', 1, 'k2', 'b.png', 'image/png', 5, 2),
                ('{org.Value}', '{pending}', '{uploader}', 4, 'k3', 'c.png', 'image/png', 5, 1);
            """).ConfigureAwait(true);

        StorageObjectRecord? found = await _stores!.Media.GetMediaObjectAsync(org, attachment).ConfigureAwait(true);

        Assert.NotNull(found);
        Assert.Equal(StorageObjectPurpose.ChatAttachment, found.Purpose);
        Assert.Equal(uploader, found.UploaderId.Value);
        Assert.Null(await _stores.Media.GetMediaObjectAsync(org, avatar).ConfigureAwait(true));
        Assert.Null(await _stores.Media.GetMediaObjectAsync(org, pending).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetContactAvatar_PointsAtOmniMediaOnly_AndStoresTheHash()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("avatar-a").ConfigureAwait(true);
        (OrganizationId otherOrg, _) = await this.SeedAccountAsync("avatar-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "thread-av", "user-av", "m1", "hi")).ConfigureAwait(true);
        ConversationRecord conversation = (await _stores.Conversations.GetConversationAsync(org, inbound.ConversationId).ConfigureAwait(true))!;
        StorageObjectId media = StorageObjectId.NewVersion7();
        await _stores.Media.InsertOmniMediaObjectAsync(org, NewMedia(org, media, StorageObjectPurpose.OmniMedia, "image/jpeg")).ConfigureAwait(true);

        ContactAvatarState? before = await _stores.ContactAvatars.GetContactAvatarStateAsync(org, account, "user-av").ConfigureAwait(true);
        Assert.NotNull(before);
        Assert.Null(before.SourceHash);
        Assert.Equal(conversation.ContactId, before.ContactId);
        Assert.Null(await _stores.ContactAvatars.GetContactAvatarStateAsync(org, account, "unknown").ConfigureAwait(true));
        Assert.Null(await _stores.ContactAvatars.GetContactAvatarStateAsync(otherOrg, account, "user-av").ConfigureAwait(true));

        Assert.False(await _stores.ContactAvatars.SetContactAvatarAsync(org, before.ContactId, Guid.CreateVersion7(), "h0").ConfigureAwait(true));
        Assert.False(await _stores.ContactAvatars.SetContactAvatarAsync(otherOrg, before.ContactId, media.Value, "h0").ConfigureAwait(true));
        Assert.True(await _stores.ContactAvatars.SetContactAvatarAsync(org, before.ContactId, media.Value, "h1").ConfigureAwait(true));

        ContactAvatarState? after = await _stores.ContactAvatars.GetContactAvatarStateAsync(org, account, "user-av").ConfigureAwait(true);
        Assert.Equal("h1", after!.SourceHash);
        Assert.Equal(media.Value, await this.ScalarAsync<Guid>($"SELECT avatar_object_id FROM omni_contact WHERE organization_id = '{org.Value}' AND id = '{before.ContactId}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task GetOutboundAttachment_ReturnsTheStoredObject_ScopedToOrganization()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("outatt-a").ConfigureAwait(true);
        (OrganizationId otherOrg, _) = await this.SeedAccountAsync("outatt-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "thread-1", "u", "m1", "hi")).ConfigureAwait(true);
        StorageObjectId media = StorageObjectId.NewVersion7();
        StorageObjectRecord record = NewMedia(org, media, StorageObjectPurpose.OmniMedia, "image/png");
        await _stores.Media.InsertOmniMediaObjectAsync(org, record).ConfigureAwait(true);

        AppendOutboundResult? textOnly = await _stores.OutboundMessages.AppendOutboundMessageAsync(org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "text", null).ConfigureAwait(true);
        AppendOutboundResult? withImage = await _stores.OutboundMessages.AppendOutboundMessageAsync(
            org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), string.Empty, new ChannelAttachment(media.Value, "a.png", "image/png", 5)).ConfigureAwait(true);

        Assert.Null(await _stores.Media.GetOutboundAttachmentAsync(org, textOnly!.Value.JobId!.Value).ConfigureAwait(true));
        OutboundAttachment? attachment = await _stores.Media.GetOutboundAttachmentAsync(org, withImage!.Value.JobId!.Value).ConfigureAwait(true);
        Assert.NotNull(attachment);
        Assert.Equal(record.ObjectKey, attachment.ObjectKey);
        Assert.Equal("image/png", attachment.ContentType);
        Assert.Null(await _stores.Media.GetOutboundAttachmentAsync(otherOrg, withImage.Value.JobId.Value).ConfigureAwait(true));
        OutboundDispatch? dispatch = await _stores.OutboundJobs.GetOutboundDispatchAsync(org, withImage.Value.JobId.Value).ConfigureAwait(true);
        Assert.Equal(media.Value, dispatch!.AttachmentObjectId);
    }

    [Fact]
    public async Task ListMediaReferences_FindsMessageAttachmentsAndContactAvatars()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("refs-a").ConfigureAwait(true);
        (OrganizationId otherOrg, _) = await this.SeedAccountAsync("refs-b").ConfigureAwait(true);
        StorageObjectId photo = StorageObjectId.NewVersion7();
        StorageObjectId avatar = StorageObjectId.NewVersion7();
        await _stores!.Media.InsertOmniMediaObjectAsync(org, NewMedia(org, photo, StorageObjectPurpose.OmniMedia, "image/png")).ConfigureAwait(true);
        await _stores.Media.InsertOmniMediaObjectAsync(org, NewMedia(org, avatar, StorageObjectPurpose.OmniMedia, "image/jpeg")).ConfigureAwait(true);
        InboundMessageInput withPhoto = NewInbound(account, "thread-1", "user-1", "m1", string.Empty) with
        {
            AttachmentObjectId = photo.Value,
            AttachmentFileName = "p.png",
            AttachmentContentType = "image/png",
            AttachmentSizeBytes = 10,
        };
        ApplyInboundResult inbound = await _stores.InboundMessages.ApplyInboundMessageAsync(org, withPhoto).ConfigureAwait(true);
        ContactAvatarState state = (await _stores.ContactAvatars.GetContactAvatarStateAsync(org, account, "user-1").ConfigureAwait(true))!;
        _ = await _stores.ContactAvatars.SetContactAvatarAsync(org, state.ContactId, avatar.Value, "h").ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();
        Assert.True(await _stores.Conversations.SetConversationAssigneesAsync(org, inbound.ConversationId, [agent.Value]).ConfigureAwait(true));

        IReadOnlyList<MediaReference> byMessage = await _stores.Media.ListMediaReferencesAsync(org, photo.Value).ConfigureAwait(true);
        IReadOnlyList<MediaReference> byAvatar = await _stores.Media.ListMediaReferencesAsync(org, avatar.Value).ConfigureAwait(true);

        MediaReference message = Assert.Single(byMessage);
        Assert.Equal(account, message.ChannelAccountId);
        Assert.Equal([agent.Value], message.AssigneeMemberIds);
        _ = Assert.Single(byAvatar);
        Assert.Empty(await _stores.Media.ListMediaReferencesAsync(org, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Empty(await _stores.Media.ListMediaReferencesAsync(otherOrg, photo.Value).ConfigureAwait(true));
    }

    [Fact]
    public async Task Migration0008_ReappliesIdempotently_AndAddsTheAvatarHashColumn()
    {
        Assembly infra = typeof(SqlMigrationRunner).Assembly;
        using Stream stream = infra.GetManifestResourceStream("Nx.Infrastructure.Migrations.Scripts.0008_omnichannel_media.sql")
            ?? throw new InvalidOperationException("Missing 0008 migration resource.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        string sql = await reader.ReadToEndAsync().ConfigureAwait(true);

        await this.ExecAsync(sql).ConfigureAwait(true);
        await this.ExecAsync(sql).ConfigureAwait(true);

        Assert.Equal(1L, await this.ScalarAsync<long>("SELECT count(*) FROM information_schema.columns WHERE table_name = 'omni_contact' AND column_name = 'avatar_source_hash';").ConfigureAwait(true));
        Assert.Equal("YES", await this.ScalarAsync<string>("SELECT is_nullable FROM information_schema.columns WHERE table_name = 'storage_object' AND column_name = 'uploader_id';").ConfigureAwait(true));
    }

    private static StorageObjectRecord NewMedia(OrganizationId org, StorageObjectId id, StorageObjectPurpose purpose, string contentType)
        => new()
        {
            OrganizationId = org,
            Id = id,
            UploaderId = default,
            Purpose = purpose,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(org, purpose, id),
            OriginalFileName = "file.bin",
            ContentType = contentType,
            SizeBytes = 5,
            ImageWidth = 3,
            ImageHeight = 2,
            Status = StorageObjectStatus.Committed,
            CreatedAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
        };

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
        ChannelAccountRecord saved = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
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

    private async Task<Guid> SeedSecondAccountAsync(OrganizationId org)
    {
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = org,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo second",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return accountId;
    }

    private Task SetExternalUidAsync(OrganizationId org, Guid accountId, string uid) =>
        this.ExecAsync($"UPDATE omni_channel_account SET external_account_uid = '{uid}' WHERE organization_id = '{org.Value}' AND id = '{accountId}';");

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
