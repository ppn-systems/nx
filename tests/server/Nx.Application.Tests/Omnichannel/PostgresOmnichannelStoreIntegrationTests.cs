// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Push;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Omnichannel.Routing;
using Nx.Domain.Storage;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel;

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

    private readonly PostgresTestDatabase _postgres = new();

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
    public async Task InboundEvent_SameProviderKey_InsertedOnce()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("evt-a").ConfigureAwait(true);

        bool first = await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "evt-1", /*lang=json,strict*/ "{\"k\":1}").ConfigureAwait(true);
        bool second = await _stores.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "evt-1", /*lang=json,strict*/ "{\"k\":2}").ConfigureAwait(true);

        Assert.True(first);
        Assert.False(second);
        long rows = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_inbound_event WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        Assert.Equal(1, rows);
    }

    [Fact]
    public async Task ApplyInboundMessage_Replay_CreatesOneMessage_AndReturnsCreatedFalse()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("replay-a").ConfigureAwait(true);
        InboundMessageInput input = NewInbound(account, "thread-1", "user-1", "msg-1", "Xin chào");

        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, input).ConfigureAwait(true);
        ApplyInboundResult second = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, input).ConfigureAwait(true);

        Assert.True(first.Created);
        Assert.False(second.Created);
        Assert.Equal(first.ConversationId, second.ConversationId);
        Assert.Equal(first.Seq, second.Seq);
        Assert.Equal(first.MessageId, second.MessageId);
        Assert.Equal(1, first.Seq);

        long rows = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true);
        Assert.Equal(1, rows);
        ConversationRecord? conversation = await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true);
        Assert.NotNull(conversation);
        Assert.Equal(1, conversation.LastSeq);

        ApplyInboundResult next = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "thread-1", "user-1", "msg-2", "Tiếp")).ConfigureAwait(true);
        Assert.True(next.Created);
        Assert.Equal(2, next.Seq);
    }

    [Fact]
    public async Task GroupInbound_StoresKindSenderAndMemberCount_AndNeverTouchesTheGroupContactNameOrPhone()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("group-a").ConfigureAwait(true);
        InboundMessageInput first = NewGroupInbound(account, "g-1", "msg-1", "u-7", "Lan", "gọi em 0912345678 nhé", 42);
        InboundMessageInput second = NewGroupInbound(account, "g-1", "msg-2", "u-8", "Mai", "ok", 43);

        ApplyInboundResult one = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, first).ConfigureAwait(true);
        ApplyInboundResult two = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, second).ConfigureAwait(true);

        Assert.Equal(ChannelConversationKind.Group, one.Kind);
        Assert.False(one.ContactChanged);
        Assert.Equal(one.ConversationId, two.ConversationId);
        ConversationRecord conversation = (await _stores.Conversations.GetConversationAsync(organization, one.ConversationId).ConfigureAwait(true))!;
        Assert.Equal(ChannelConversationKind.Group, conversation.Kind);
        Assert.Equal(43, conversation.GroupMemberCount);
        Assert.Equal(2, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}' AND sender_provider_user_id IN ('u-7', 'u-8');").ConfigureAwait(true));
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_contact WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal("Nhóm bán hàng", await this.ScalarAsync<string>($"SELECT display_name FROM omni_contact WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
        Assert.Equal(string.Empty, await this.ScalarAsync<string>($"SELECT phone_digits FROM omni_contact WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task GroupInboundOnADirectThread_ThrowsConversationKindMismatch()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("group-mismatch-a").ConfigureAwait(true);
        _ = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "same-id", "same-id", "msg-1", "xin chào")).ConfigureAwait(true);

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewGroupInbound(account, "same-id", "msg-2", "u-7", "Lan", "nhóm", 5))).ConfigureAwait(true);

        Assert.Equal("conversation_kind_mismatch", error.Message);
        Assert.Equal(1, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_message WHERE organization_id = '{organization.Value}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task GroupConversation_IsNotListedByTheRoutingQueue()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("group-queue-a").ConfigureAwait(true);
        ApplyInboundResult group = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewGroupInbound(account, "g-1", "msg-1", "u-7", "Lan", "nhóm", 5)).ConfigureAwait(true);
        ApplyInboundResult direct = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "thread-1", "user-1", "msg-2", "xin chào")).ConfigureAwait(true);
        PostgresRoutingQueueStore queue = new(_runtimeDataSource!);

        IReadOnlyList<QueuedConversation> queued = await queue.ListQueuedConversationsAsync(organization, account, 10).ConfigureAwait(true);

        QueuedConversation only = Assert.Single(queued);
        Assert.Equal(direct.ConversationId, only.ConversationId);
        Assert.NotEqual(group.ConversationId, only.ConversationId);
    }

    [Fact]
    public async Task DirectConversationRow_IsKindZero_AfterMigration()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("direct-kind-a").ConfigureAwait(true);
        ApplyInboundResult direct = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "thread-1", "user-1", "msg-1", "xin chào")).ConfigureAwait(true);

        Assert.Equal(ChannelConversationKind.Direct, direct.Kind);
        Assert.Equal(0, await this.ScalarAsync<short>($"SELECT kind FROM omni_conversation WHERE organization_id = '{organization.Value}' AND id = '{direct.ConversationId}';").ConfigureAwait(true));
        Assert.Equal(0, await this.ScalarAsync<int>($"SELECT group_member_count FROM omni_conversation WHERE organization_id = '{organization.Value}' AND id = '{direct.ConversationId}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyInboundMessage_ResolvedConversation_Reopens()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("reopen-a").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_conversation SET state = 3 WHERE organization_id = '{organization.Value}' AND id = '{first.ConversationId}';").ConfigureAwait(true);
        ConversationRecord? resolved = await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Resolved, resolved!.State);

        ApplyInboundResult second = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(first.ConversationId, second.ConversationId);
        ConversationRecord? reopened = await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Open, reopened!.State);
    }

    [Fact]
    public async Task ApplyInboundMessage_PendingConversation_Reopens()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("pending-a").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_conversation SET state = 2 WHERE organization_id = '{organization.Value}' AND id = '{first.ConversationId}';").ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);

        ConversationRecord? after = await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Open, after!.State);
    }

    [Fact]
    public async Task ApplyInboundMessage_PendingAssignedConversation_KeepsAssigneesAndReopens()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("pending-assigned").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(true);
        Guid assignee = Guid.CreateVersion7();
        Assert.NotNull(await _stores.Conversations.SetConversationAssigneesAsync(organization, first.ConversationId, [assignee], MemberId.NewVersion7()).ConfigureAwait(true));
        await this.ExecAsync($"UPDATE omni_conversation SET state = 2 WHERE organization_id = '{organization.Value}' AND id = '{first.ConversationId}';").ConfigureAwait(true);

        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);

        ConversationRecord? after = await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(ConversationState.Open, after!.State);
        Assert.Equal([assignee], after.AssigneeMemberIds);
    }

    [Fact]
    public async Task ApplyInboundMessage_ResolvedAndPendingReopenRowsAreOrganizationScoped()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("scope-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("scope-b").ConfigureAwait(true);
        ApplyInboundResult a = await _stores!.InboundMessages.ApplyInboundMessageAsync(organizationA, NewInbound(accountA, "t", "u", "m1", "a")).ConfigureAwait(true);
        ApplyInboundResult b = await _stores.InboundMessages.ApplyInboundMessageAsync(organizationB, NewInbound(accountB, "t", "u", "m1", "a")).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = 2 WHERE organization_id = '{organizationA.Value}' AND id = '{a.ConversationId}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = 2 WHERE organization_id = '{organizationB.Value}' AND id = '{b.ConversationId}';").ConfigureAwait(true);

        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organizationA, NewInbound(accountA, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(ConversationState.Open, (await _stores.Conversations.GetConversationAsync(organizationA, a.ConversationId).ConfigureAwait(true))!.State);
        Assert.Equal(ConversationState.Pending, (await _stores.Conversations.GetConversationAsync(organizationB, b.ConversationId).ConfigureAwait(true))!.State);
    }

    [Fact]
    public async Task ReplyDeadline_MovesWithACustomerMessage_NotWithAnAgentReplyOrAnEcho()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("window-a").ConfigureAwait(true);
        ChannelCapabilities facebook = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);
        InboundMessageInput first = NewInbound(account, "t", "u", "m1", "a");
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, first).ConfigureAwait(true);

        async Task<DateTimeOffset?> DeadlineAsync()
            => ReplyWindowPolicy.Deadline(facebook, (await _stores!.Conversations.GetConversationAsync(organization, inbound.ConversationId).ConfigureAwait(false))!.LastInboundAt);

        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, null, false, []).ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "echo", "từ điện thoại") with { IsSelf = true, SentAt = first.SentAt.AddHours(2) }).ConfigureAwait(true);
        Assert.Equal(first.SentAt.AddHours(24), await DeadlineAsync().ConfigureAwait(true));

        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m2", "b") with { SentAt = first.SentAt.AddHours(3) }).ConfigureAwait(true);
        Assert.Equal(first.SentAt.AddHours(27), await DeadlineAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyInboundMessage_IsSelf_StoredAsOutboundSent()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("self-a").ConfigureAwait(true);
        InboundMessageInput input = NewInbound(account, "t", "u", "self-1", "tôi gửi") with { IsSelf = true };

        ApplyInboundResult result = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, input).ConfigureAwait(true);

        ChannelMessageRecord? message = await _stores.Messages.GetMessageAsync(organization, result.MessageId).ConfigureAwait(true);
        Assert.NotNull(message);
        Assert.Equal(MessageDirection.Outbound, message.Direction);
        Assert.Equal(DeliveryState.Sent, message.DeliveryState);
        ConversationRecord? conversation = await _stores.Conversations.GetConversationAsync(organization, result.ConversationId).ConfigureAwait(true);
        Assert.Null(conversation!.LastInboundAt);
        Assert.True(result.FromAccount);
        ApplyInboundResult replay = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, input).ConfigureAwait(true);
        Assert.True(replay.FromAccount);
        ApplyInboundResult older = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, input with { ProviderMessageId = "self-0", SentAt = input.SentAt.AddHours(-1) }).ConfigureAwait(true);
        Assert.Equal(InboundPlacement.Prepended, older.Placement);
        Assert.True(older.FromAccount);
        ApplyInboundResult customer = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "hi") with { SentAt = input.SentAt.AddHours(1) }).ConfigureAwait(true);
        Assert.False(customer.FromAccount);
    }

    [Fact]
    public async Task InternalNote_HasNoOutboundJob_AndDirectInsertOfJobForNoteFails()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("note-a").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();

        AppendOutboundResult? note = await _stores.OutboundMessages.AppendInternalNoteAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), agent, "ghi chú nội bộ").ConfigureAwait(true);
        AppendOutboundResult? reply = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), agent, "trả lời", null, null, false, []).ConfigureAwait(true);

        _ = Assert.NotNull(note);
        _ = Assert.NotNull(reply);
        Assert.Null(note.Value.JobId);
        _ = Assert.NotNull(reply.Value.JobId);
        long jobs = await this.ScalarAsync<long>($"SELECT count(*) FROM omni_outbound_job WHERE organization_id = '{organization.Value}' AND message_id = '{note.Value.MessageId}';").ConfigureAwait(true);
        Assert.Equal(0, jobs);

        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new(
                $"""
                INSERT INTO omni_outbound_job (organization_id, id, channel_account_id, conversation_id, message_id, state)
                VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', '{account}', '{inbound.ConversationId}', '{note.Value.MessageId}', 1);
                """,
                conn);
            PostgresException ex = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("23514", ex.SqlState);
        }
    }

    [Fact]
    public async Task AppendOutbound_SameClientMessageId_DedupesAndCompleteMarksSent()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("out-a").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();
        Guid clientId = Guid.CreateVersion7();

        AppendOutboundResult? first = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, clientId, agent, "a", null, null, false, []).ConfigureAwait(true);
        AppendOutboundResult? second = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, clientId, agent, "a", null, null, false, []).ConfigureAwait(true);

        Assert.True(first!.Value.Created);
        Assert.False(second!.Value.Created);
        Assert.Equal(first.Value.MessageId, second.Value.MessageId);
        Assert.Equal(first.Value.JobId, second.Value.JobId);
        Assert.Equal(second.Value with { JobId = null }, await _stores.OutboundMessages.FindByClientMessageIdAsync(organization, inbound.ConversationId, clientId).ConfigureAwait(true));
        Assert.Null(await _stores.OutboundMessages.FindByClientMessageIdAsync(OrganizationId.NewVersion7(), inbound.ConversationId, clientId).ConfigureAwait(true));

        IReadOnlyList<OutboundJobRecord> claimed = await _stores.OutboundJobs.ClaimOutboundJobsAsync(organization, account, 10).ConfigureAwait(true);
        OutboundJobRecord job = Assert.Single(claimed);
        await _stores.OutboundJobs.CompleteOutboundJobAsync(organization, job.Id, "zalo-msg-9").ConfigureAwait(true);

        ChannelMessageRecord? sent = await _stores.Messages.GetMessageAsync(organization, first.Value.MessageId).ConfigureAwait(true);
        Assert.Equal(DeliveryState.Sent, sent!.DeliveryState);
        Assert.Equal("zalo-msg-9", sent.ProviderMessageId);
        Assert.Empty(await _stores.OutboundJobs.ClaimOutboundJobsAsync(organization, account, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task FindChannelAccountByExternalUid_SameUidInTwoOrganizations_ReturnsOnlyTheCallersRow()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("uid-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("uid-b").ConfigureAwait(true);
        const string Uid = "zalo-uid-shared";
        await this.SetExternalUidAsync(organizationA, accountA, Uid).ConfigureAwait(true);
        await this.SetExternalUidAsync(organizationB, accountB, Uid).ConfigureAwait(true);

        ChannelAccountRecord? foundA = await _stores!.Accounts.FindChannelAccountByExternalUidAsync(organizationA, ChannelKind.ZaloPersonal, Uid).ConfigureAwait(true);
        ChannelAccountRecord? foundB = await _stores.Accounts.FindChannelAccountByExternalUidAsync(organizationB, ChannelKind.ZaloPersonal, Uid).ConfigureAwait(true);

        Assert.NotNull(foundA);
        Assert.NotNull(foundB);
        Assert.Equal(accountA, foundA.Id);
        Assert.Equal(accountB, foundB.Id);
        Assert.Null(await _stores.Accounts.FindChannelAccountByExternalUidAsync(organizationA, ChannelKind.ZaloPersonal, "other-uid").ConfigureAwait(true));
        Assert.Null(await _stores.Accounts.FindChannelAccountByExternalUidAsync(organizationA, ChannelKind.FacebookPage, Uid).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimOutboundJobs_ForAnotherAccountOfTheSameOrganization_ClaimsNothing()
    {
        (OrganizationId organization, Guid accountA) = await this.SeedAccountAsync("claim-ab").ConfigureAwait(true);
        Guid accountB = await this.SeedSecondAccountAsync(organization).ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(accountA, "t", "u", "m1", "hi")).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "reply", null, null, false, []).ConfigureAwait(true);

        Assert.Empty(await _stores.OutboundJobs.ClaimOutboundJobsAsync(organization, accountB, 20).ConfigureAwait(true));
        OutboundJobRecord job = Assert.Single(await _stores.OutboundJobs.ClaimOutboundJobsAsync(organization, accountA, 20).ConfigureAwait(true));
        Assert.Equal(accountA, job.ChannelAccountId);
    }

    [Fact]
    public async Task AppendOutboundMessage_JobCarriesTheConversationsChannelAccount()
    {
        (OrganizationId organization, Guid accountA) = await this.SeedAccountAsync("job-acct").ConfigureAwait(true);
        _ = await this.SeedSecondAccountAsync(organization).ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(accountA, "t", "u", "m1", "hi")).ConfigureAwait(true);
        ConversationRecord? conversation = await _stores.Conversations.GetConversationAsync(organization, inbound.ConversationId).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "reply", null, null, false, []).ConfigureAwait(true);

        OutboundJobRecord job = Assert.Single(await _stores.OutboundJobs.ClaimOutboundJobsAsync(organization, accountA, 20).ConfigureAwait(true));
        Assert.NotNull(conversation);
        Assert.Equal(conversation.ChannelAccountId, job.ChannelAccountId);
    }

    [Fact]
    public async Task GetOutboundDispatch_ReturnsThreadBodyAndAttachment_ScopedToOrganization()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("dispatch-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("dispatch-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "thread-9", "u", "m1", "hi")).ConfigureAwait(true);
        AppendOutboundResult? reply = await _stores.OutboundMessages.AppendOutboundMessageAsync(
            organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "trả lời", null, null, false, []).ConfigureAwait(true);
        Guid jobId = reply!.Value.JobId!.Value;

        OutboundDispatch? dispatch = await _stores.OutboundJobs.GetOutboundDispatchAsync(organization, jobId).ConfigureAwait(true);

        Assert.NotNull(dispatch);
        Assert.Equal("thread-9", dispatch.ProviderThreadId);
        Assert.Equal("trả lời", dispatch.Body);
        Assert.Equal(account, dispatch.ChannelAccountId);
        Assert.Equal(reply.Value.MessageId, dispatch.MessageId);
        Assert.Null(dispatch.AttachmentObjectId);
        Assert.Null(await _stores.OutboundJobs.GetOutboundDispatchAsync(otherOrganization, jobId).ConfigureAwait(true));
    }

    [Fact]
    public async Task ClaimInboundEvents_TwoConcurrentClaimers_GetDisjointRows()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("claim-a").ConfigureAwait(true);
        for (int i = 0; i < 20; i++)
        {
            Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, $"k{i}", "{}").ConfigureAwait(true));
        }

        Task<IReadOnlyList<InboundEventRecord>> a = _stores!.InboundEvents.ClaimInboundEventsAsync(organization, 10);
        Task<IReadOnlyList<InboundEventRecord>> b = _stores.InboundEvents.ClaimInboundEventsAsync(organization, 10);
        IReadOnlyList<InboundEventRecord>[] results = await Task.WhenAll(a, b).ConfigureAwait(true);

        HashSet<Guid> idsA = [.. results[0].Select(static e => e.Id)];
        HashSet<Guid> idsB = [.. results[1].Select(static e => e.Id)];
        Assert.Equal(10, idsA.Count);
        Assert.Equal(10, idsB.Count);
        Assert.Empty(idsA.Intersect(idsB));
        Assert.All(results[0], static e => Assert.Equal(1, e.Attempts));

        await _stores.InboundEvents.MarkInboundEventProcessedAsync(organization, results[0][0].Id).ConfigureAwait(true);
        await _stores.InboundEvents.ReleaseInboundEventAsync(organization, results[1][0].Id, "boom", TimeSpan.Zero).ConfigureAwait(true);
        IReadOnlyList<InboundEventRecord> retry = await _stores.InboundEvents.ClaimInboundEventsAsync(organization, 50).ConfigureAwait(true);
        InboundEventRecord retried = Assert.Single(retry);
        Assert.Equal(results[1][0].Id, retried.Id);
        Assert.Equal(2, retried.Attempts);
    }

    [Fact]
    public async Task ReleasedConnectorCommand_IsClaimedAgain_ButNeverAFinishedOneOrByAnotherOrganization()
    {
        (OrganizationId organizationA, _) = await this.SeedAccountAsync("release-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("release-b").ConfigureAwait(true);
        ConnectorCommandRecord command = await _stores!.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = organizationA,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.BeginLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = MemberId.NewVersion7(),
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        }).ConfigureAwait(true);
        _ = await _stores.Commands.ClaimConnectorCommandsAsync(organizationA, ChannelKind.ZaloPersonal, 10, TimeSpan.FromSeconds(60)).ConfigureAwait(true);

        await _stores.Commands.ReleaseConnectorCommandAsync(organizationB, command.Id).ConfigureAwait(true);
        Assert.Equal(ConnectorCommandState.Running, (await _stores.Commands.GetConnectorCommandAsync(organizationA, command.Id).ConfigureAwait(true))!.State);

        await _stores.Commands.ReleaseConnectorCommandAsync(organizationA, command.Id).ConfigureAwait(true);
        ConnectorCommandClaim again = await _stores.Commands.ClaimConnectorCommandsAsync(organizationA, ChannelKind.ZaloPersonal, 10, TimeSpan.FromSeconds(60)).ConfigureAwait(true);
        Assert.Equal(command.Id, Assert.Single(again.Commands).Id);

        await _stores.Commands.UpdateConnectorCommandAsync(organizationA, command.Id, ConnectorCommandState.Succeeded, "{}").ConfigureAwait(true);
        await _stores.Commands.ReleaseConnectorCommandAsync(organizationA, command.Id).ConfigureAwait(true);
        Assert.Equal(ConnectorCommandState.Succeeded, (await _stores.Commands.GetConnectorCommandAsync(organizationA, command.Id).ConfigureAwait(true))!.State);
    }

    [Fact]
    public async Task OrganizationB_CannotReadOrganizationA_Conversations_Messages_Accounts_Commands()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("iso-b").ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();

        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organizationA, NewInbound(accountA, "t", "u", "m1", "bí mật")).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(organizationA, inbound.ConversationId, Guid.CreateVersion7(), agent, "out", null, null, false, []).ConfigureAwait(true);
        Assert.True(await _stores.InboundEvents.TryEnqueueInboundEventAsync(organizationA, accountA, "e1", "{}").ConfigureAwait(true));
        DateTimeOffset now = DateTimeOffset.UtcNow;
        _ = await _stores.Commands.CreateConnectorCommandAsync(new ConnectorCommandRecord
        {
            OrganizationId = organizationA,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            Kind = ConnectorCommandKind.BeginLogin,
            State = ConnectorCommandState.Pending,
            RequestedByMemberId = agent,
            ExpiresAt = now.AddMinutes(5),
        }).ConfigureAwait(true);

        foreach (string table in s_tenantTables)
        {
            Assert.True(await this.CountAsRuntimeAsync(organizationA, organizationA, table).ConfigureAwait(true) > 0, $"{table} should have organization A rows");
            Assert.Equal(0, await this.CountAsRuntimeAsync(organizationB, organizationA, table).ConfigureAwait(true));
        }

        Assert.Null(await _stores.Conversations.GetConversationAsync(organizationB, inbound.ConversationId).ConfigureAwait(true));
        Assert.Null(await _stores.Accounts.GetChannelAccountAsync(organizationB, accountA).ConfigureAwait(true));
        Assert.Empty(await _stores.Messages.GetOlderMessagesAsync(organizationB, inbound.ConversationId, long.MaxValue, 50, default).ConfigureAwait(true));
        Assert.Empty((await _stores.Commands.ClaimConnectorCommandsAsync(organizationB, ChannelKind.ZaloPersonal, 10, TimeSpan.FromSeconds(60)).ConfigureAwait(true)).Commands);

        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT count(*) FROM omni_message;", conn);
            _ = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteScalarAsync).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Registry_ListsAccountsAcrossOrganizations_WithoutPii()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("reg-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("reg-b").ConfigureAwait(true);

        IReadOnlyList<(OrganizationId OrganizationId, Guid ChannelAccountId)> registered =
            await _stores!.Registry.ListRegisteredChannelAccountsAsync(ChannelKind.ZaloPersonal).ConfigureAwait(true);

        Assert.Contains(registered, e => e.OrganizationId == organizationA && e.ChannelAccountId == accountA);
        Assert.Contains(registered, e => e.OrganizationId == organizationB && e.ChannelAccountId == accountB);
        Assert.Contains(organizationA, await new PostgresOrganizationDirectory(_runtimeDataSource!).ListOrganizationIdsAsync().ConfigureAwait(true));

        string columns = await this.ScalarAsync<string>(
            "SELECT string_agg(column_name, ',' ORDER BY column_name) FROM information_schema.columns WHERE table_name = 'omni_channel_account_registry';")
            .ConfigureAwait(true);
        Assert.Equal("channel_account_id,channel_kind,created_at,external_account_uid,organization_id", columns);
    }

    [Fact]
    public async Task Notify_IsSentOnInboundInsert_WithIdsOnlyPayload()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("notify-a").ConfigureAwait(true);

        NpgsqlConnection listener = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (listener.ConfigureAwait(true))
        {
            TaskCompletionSource<string> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
            listener.Notification += (_, e) => _ = received.TrySetResult($"{e.Channel}|{e.Payload}");
            using (NpgsqlCommand listen = new("LISTEN nx_omni_inbound;", listener))
            {
                _ = await listen.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            Assert.True(await _stores!.InboundEvents.TryEnqueueInboundEventAsync(organization, account, "n1", /*lang=json,strict*/ "{\"secret\":\"text\"}").ConfigureAwait(true));
            using System.Threading.CancellationTokenSource timeout = new(TimeSpan.FromSeconds(15));
            while (!received.Task.IsCompleted)
            {
                await listener.WaitAsync(timeout.Token).ConfigureAwait(true);
            }

            string[] parts = (await received.Task.ConfigureAwait(true)).Split('|');
            Assert.Equal("nx_omni_inbound", parts[0]);
            string[] ids = parts[1].Split(':');
            Assert.Equal(2, ids.Length);
            Assert.Equal(organization.Value, Guid.Parse(ids[0]));
            Assert.True(Guid.TryParse(ids[1], out _));
            Assert.DoesNotContain("secret", parts[1], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ListConversationsForMember_ReportsUnreadPreviewAndPerMemberReadPosition()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("inbox-a").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        MemberId bob = MemberId.NewVersion7();
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "một")).ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m2", new string('x', 200))).ConfigureAwait(true);
        _ = await _stores.OutboundMessages.AppendInternalNoteAsync(organization, first.ConversationId, Guid.CreateVersion7(), alice, "ghi chú không hiện trong preview").ConfigureAwait(true);

        long? aliceRead = await _stores.Conversations.MarkConversationReadAsync(organization, first.ConversationId, alice, 1).ConfigureAwait(true);
        IReadOnlyList<ConversationSummary> forAlice = await _stores.Conversations.ListConversationsForMemberAsync(organization, alice, 10).ConfigureAwait(true);
        IReadOnlyList<ConversationSummary> forBob = await _stores.Conversations.ListConversationsForMemberAsync(organization, bob, 10).ConfigureAwait(true);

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

        ConversationSummary? single = await _stores.Conversations.GetConversationSummaryAsync(organization, alice, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(1, single!.UnreadCount);
    }

    [Fact]
    public async Task MarkConversationRead_IsMonotonicClampedAndOrganizationScoped()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("read-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("read-b").ConfigureAwait(true);
        MemberId alice = MemberId.NewVersion7();
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organizationA, NewInbound(accountA, "t", "u", "m1", "a")).ConfigureAwait(true);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organizationA, NewInbound(accountA, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(2L, await _stores.Conversations.MarkConversationReadAsync(organizationA, first.ConversationId, alice, 2).ConfigureAwait(true));
        Assert.Equal(2L, await _stores.Conversations.MarkConversationReadAsync(organizationA, first.ConversationId, alice, 1).ConfigureAwait(true));
        Assert.Equal(2L, await _stores.Conversations.MarkConversationReadAsync(organizationA, first.ConversationId, alice, 99).ConfigureAwait(true));
        Assert.Null(await _stores.Conversations.MarkConversationReadAsync(organizationB, first.ConversationId, alice, 1).ConfigureAwait(true));
        Assert.Null(await _stores.Conversations.MarkConversationReadAsync(organizationA, Guid.CreateVersion7(), alice, 1).ConfigureAwait(true));

        Assert.Equal(0, await this.CountAsRuntimeAsync(organizationB, organizationA, "omni_conversation_read").ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsRuntimeAsync(organizationA, organizationA, "omni_conversation_read").ConfigureAwait(true));
        Assert.Empty(await _stores.Conversations.ListConversationsForMemberAsync(organizationB, alice, 10).ConfigureAwait(true));
        Assert.Null(await _stores.Conversations.GetConversationSummaryAsync(organizationB, alice, first.ConversationId).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetAssignees_UpdateOwnOrganizationOnly()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("assign-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("assign-b").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organizationA, NewInbound(accountA, "t", "u", "m1", "a")).ConfigureAwait(true);
        Guid assignee = Guid.CreateVersion7();

        Assert.Null(await _stores.Conversations.SetConversationAssigneesAsync(organizationB, first.ConversationId, [assignee], MemberId.NewVersion7()).ConfigureAwait(true));
        ConversationRecord? untouched = await _stores.Conversations.GetConversationAsync(organizationA, first.ConversationId).ConfigureAwait(true);
        Assert.Empty(untouched!.AssigneeMemberIds);
        Assert.Equal(ConversationState.Open, untouched.State);

        Assert.NotNull(await _stores.Conversations.SetConversationAssigneesAsync(organizationA, first.ConversationId, [assignee], MemberId.NewVersion7()).ConfigureAwait(true));

        ConversationRecord? updated = await _stores.Conversations.GetConversationAsync(organizationA, first.ConversationId).ConfigureAwait(true);
        Assert.Equal([assignee], updated!.AssigneeMemberIds);
        Assert.Equal(ConversationState.Open, updated.State);

        Assert.NotNull(await _stores.Conversations.SetConversationAssigneesAsync(organizationA, first.ConversationId, [], MemberId.NewVersion7()).ConfigureAwait(true));
        ConversationRecord? cleared = await _stores.Conversations.GetConversationAsync(organizationA, first.ConversationId).ConfigureAwait(true);
        Assert.Empty(cleared!.AssigneeMemberIds);
    }

    [Fact]
    public async Task SetAssignees_ReportsTheAssigneesOfTheLockedRow_NotTheOnesReadBeforeTheLock()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("replaced-lock").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(true);
        Guid before = Guid.CreateVersion7();
        Guid meanwhile = Guid.CreateVersion7();
        Guid mine = Guid.CreateVersion7();
        Assert.Empty((await _stores.Conversations.SetConversationAssigneesAsync(organization, first.ConversationId, [before], MemberId.NewVersion7()).ConfigureAwait(true))!);

        NpgsqlConnection holder = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (holder.ConfigureAwait(true))
        {
            NpgsqlTransaction transaction = await holder.BeginTransactionAsync().ConfigureAwait(true);
            await using (transaction.ConfigureAwait(true))
            {
                using NpgsqlCommand change = new(
                    $"UPDATE omni_conversation SET assignee_member_ids = ARRAY['{meanwhile}'::uuid] WHERE organization_id = '{organization.Value}' AND id = '{first.ConversationId}';",
                    holder,
                    transaction);
                _ = await change.ExecuteNonQueryAsync().ConfigureAwait(true);

                Task<IReadOnlyList<Guid>?> second = _stores.Conversations.SetConversationAssigneesAsync(organization, first.ConversationId, [mine], MemberId.NewVersion7());
                await this.WaitUntilARowLockIsAwaitedAsync().ConfigureAwait(true);
                await transaction.CommitAsync().ConfigureAwait(true);

                Assert.Equal([meanwhile], await second.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
            }
        }
    }

    [Theory]
    [InlineData(RoutingMode.RoundRobin, ConversationState.Resolved, true)]
    [InlineData(RoutingMode.LoadBalanced, ConversationState.Resolved, true)]
    [InlineData(RoutingMode.Manual, ConversationState.Resolved, false)]
    [InlineData(RoutingMode.RoundRobin, ConversationState.Pending, false)]
    public async Task ApplyInboundMessage_ReportsTheAssigneesAReopeningCleared(RoutingMode mode, ConversationState state, bool clears)
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cleared-a").ConfigureAwait(true);
        (OrganizationId other, Guid otherAccount) = await this.SeedAccountAsync("cleared-b").ConfigureAwait(true);
        Guid assignee = Guid.CreateVersion7();
        ApplyInboundResult first = await this.SeedAssignedAsync(organization, account, mode, state, assignee).ConfigureAwait(true);
        ApplyInboundResult foreign = await this.SeedAssignedAsync(other, otherAccount, mode, state, assignee).ConfigureAwait(true);

        ApplyInboundResult second = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);
        ApplyInboundResult third = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m3", "c")).ConfigureAwait(true);

        if (clears)
        {
            Assert.Equal([assignee], second.ClearedAssignees);
        }
        else
        {
            Assert.Null(second.ClearedAssignees);
        }

        Assert.Null(third.ClearedAssignees);
        Assert.Equal([assignee], (await _stores.Conversations.GetConversationAsync(other, foreign.ConversationId).ConfigureAwait(true))!.AssigneeMemberIds);
        Assert.NotEqual(first.ConversationId, foreign.ConversationId);
    }

    [Fact]
    public async Task ApplyInboundMessage_ResolvedWithoutAssignees_ClearsNobody()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cleared-none").ConfigureAwait(true);
        ApplyInboundResult first = await this.SeedAssignedAsync(organization, account, RoutingMode.RoundRobin, ConversationState.Resolved, null).ConfigureAwait(true);

        ApplyInboundResult second = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m2", "b")).ConfigureAwait(true);

        Assert.Equal(first.ConversationId, second.ConversationId);
        Assert.Null(second.ClearedAssignees);
    }

    private async Task<ApplyInboundResult> SeedAssignedAsync(OrganizationId organization, Guid account, RoutingMode mode, ConversationState state, Guid? assignee)
    {
        await this.ExecAsync(
            $"INSERT INTO omni_routing_settings (organization_id, channel_account_id, mode) VALUES ('{organization.Value}', '{account}', {(int)mode});")
            .ConfigureAwait(false);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "a")).ConfigureAwait(false);
        if (assignee is Guid id)
        {
            _ = await _stores.Conversations.SetConversationAssigneesAsync(organization, first.ConversationId, [id], MemberId.NewVersion7()).ConfigureAwait(false);
        }

        await this.ExecAsync($"UPDATE omni_conversation SET state = {(int)state} WHERE organization_id = '{organization.Value}' AND id = '{first.ConversationId}';").ConfigureAwait(false);
        return first;
    }

    /// <summary>Returns once another backend of this database waits for a lock.</summary>
    private async Task WaitUntilARowLockIsAwaitedAsync()
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        while (await this.ScalarAsync<long>("SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock';").ConfigureAwait(false) == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), timeout.Token).ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task GetMessageBySeq_ReturnsMessage_ScopedToOrganization()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("seq-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("seq-b").ConfigureAwait(true);
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organizationA, NewInbound(accountA, "t", "u", "m1", "nội dung")).ConfigureAwait(true);

        ChannelMessageRecord? own = await _stores.Messages.GetMessageBySeqAsync(organizationA, first.ConversationId, first.Seq).ConfigureAwait(true);
        ChannelMessageRecord? foreign = await _stores.Messages.GetMessageBySeqAsync(organizationB, first.ConversationId, first.Seq).ConfigureAwait(true);
        ChannelMessageRecord? missing = await _stores.Messages.GetMessageBySeqAsync(organizationA, first.ConversationId, 99).ConfigureAwait(true);

        Assert.Equal(first.MessageId, own!.Id);
        Assert.Null(foreign);
        Assert.Null(missing);
    }

    [Fact]
    public async Task Notify_AccountStateAndDeliveryState_CarryIdsOnly()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("notify-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "t", "u", "m1", "hi")).ConfigureAwait(true);
        AppendOutboundResult? reply = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "nội dung bí mật", null, null, false, []).ConfigureAwait(true);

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

            await _stores.Accounts.SetChannelAccountStateAsync(organization, account, ChannelAccountState.Degraded, "listener_down").ConfigureAwait(true);
            await this.ExecAsync($"UPDATE omni_message SET delivery_state = 2 WHERE organization_id = '{organization.Value}' AND id = '{reply!.Value.MessageId}';").ConfigureAwait(true);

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
            Assert.Equal($"nx_omni_account|{organization.Value}:{account}", accountPayload);
            Assert.Equal($"nx_omni_delivery|{organization.Value}:{inbound.ConversationId}:{reply.Value.Seq}", deliveryPayload);
            Assert.DoesNotContain("bí mật", deliveryPayload, StringComparison.Ordinal);
            Assert.DoesNotContain("listener_down", accountPayload, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OmniMedia_HasNoUploader_IsReadBackAndIsolatedPerOrganization()
    {
        (OrganizationId organization, _) = await this.SeedAccountAsync("media-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("media-b").ConfigureAwait(true);
        StorageObjectId id = StorageObjectId.NewVersion7();
        StorageObjectRecord record = NewMedia(organization, id, StorageObjectPurpose.OmniMedia, "image/png");

        await _stores!.Media.InsertOmniMediaObjectAsync(organization, record).ConfigureAwait(true);
        await _stores.Media.InsertOmniMediaObjectAsync(organization, record).ConfigureAwait(true);

        StorageObjectRecord? read = await _stores.Media.GetMediaObjectAsync(organization, id.Value).ConfigureAwait(true);
        Assert.NotNull(read);
        Assert.Equal(StorageObjectPurpose.OmniMedia, read.Purpose);
        Assert.Equal(StorageObjectStatus.Committed, read.Status);
        Assert.Equal("image/png", read.ContentType);
        Assert.Equal(record.ObjectKey, read.ObjectKey);
        Assert.Null(read.RoomId);
        Assert.Null(await _stores.Media.GetMediaObjectAsync(otherOrganization, id.Value).ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND uploader_id IS NULL;").ConfigureAwait(true));
    }

    [Fact]
    public async Task StorageObject_NullUploader_IsAllowedOnlyForOmniMedia()
    {
        (OrganizationId organization, _) = await this.SeedAccountAsync("check-a").ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(() => this.ExecAsync(
            $"INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status) VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', NULL, 4, 'k', 'f', 'image/png', 1, 2);")).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetMediaObject_ReturnsChatAttachmentWithUploader_AndHidesOtherPurposesAndPendingRows()
    {
        (OrganizationId organization, _) = await this.SeedAccountAsync("purpose-a").ConfigureAwait(true);
        Guid uploader = Guid.CreateVersion7();
        Guid attachment = Guid.CreateVersion7();
        Guid avatar = Guid.CreateVersion7();
        Guid pending = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{organization.Value}', '{uploader}', 'Agent', 1, 1);
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status) VALUES
                ('{organization.Value}', '{attachment}', '{uploader}', 4, 'k1', 'a.png', 'image/png', 5, 2),
                ('{organization.Value}', '{avatar}', '{uploader}', 1, 'k2', 'b.png', 'image/png', 5, 2),
                ('{organization.Value}', '{pending}', '{uploader}', 4, 'k3', 'c.png', 'image/png', 5, 1);
            """).ConfigureAwait(true);

        StorageObjectRecord? found = await _stores!.Media.GetMediaObjectAsync(organization, attachment).ConfigureAwait(true);

        Assert.NotNull(found);
        Assert.Equal(StorageObjectPurpose.ChatAttachment, found.Purpose);
        Assert.Equal(uploader, found.UploaderId.Value);
        Assert.Null(await _stores.Media.GetMediaObjectAsync(organization, avatar).ConfigureAwait(true));
        Assert.Null(await _stores.Media.GetMediaObjectAsync(organization, pending).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetContactAvatar_PointsAtOmniMediaOnly_AndStoresTheHash()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("avatar-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("avatar-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "thread-av", "user-av", "m1", "hi")).ConfigureAwait(true);
        ConversationRecord conversation = (await _stores.Conversations.GetConversationAsync(organization, inbound.ConversationId).ConfigureAwait(true))!;
        StorageObjectId media = StorageObjectId.NewVersion7();
        await _stores.Media.InsertOmniMediaObjectAsync(organization, NewMedia(organization, media, StorageObjectPurpose.OmniMedia, "image/jpeg")).ConfigureAwait(true);

        ContactAvatarState? before = await _stores.ContactAvatars.GetContactAvatarStateAsync(organization, account, "user-av").ConfigureAwait(true);
        Assert.NotNull(before);
        Assert.Null(before.SourceHash);
        Assert.Equal(conversation.ContactId, before.ContactId);
        Assert.Null(await _stores.ContactAvatars.GetContactAvatarStateAsync(organization, account, "unknown").ConfigureAwait(true));
        Assert.Null(await _stores.ContactAvatars.GetContactAvatarStateAsync(otherOrganization, account, "user-av").ConfigureAwait(true));

        Assert.False(await _stores.ContactAvatars.SetContactAvatarAsync(organization, before.ContactId, Guid.CreateVersion7(), "h0").ConfigureAwait(true));
        Assert.False(await _stores.ContactAvatars.SetContactAvatarAsync(otherOrganization, before.ContactId, media.Value, "h0").ConfigureAwait(true));
        Assert.True(await _stores.ContactAvatars.SetContactAvatarAsync(organization, before.ContactId, media.Value, "h1").ConfigureAwait(true));

        ContactAvatarState? after = await _stores.ContactAvatars.GetContactAvatarStateAsync(organization, account, "user-av").ConfigureAwait(true);
        Assert.Equal("h1", after!.SourceHash);
        Assert.Equal(media.Value, await this.ScalarAsync<Guid>($"SELECT avatar_object_id FROM omni_contact WHERE organization_id = '{organization.Value}' AND id = '{before.ContactId}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ReplacedContactAvatar_IsQueued_UnlessAContactOrAMessageStillUsesIt()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("avrep-a").ConfigureAwait(true);
        StorageObjectId[] media = [.. Enumerable.Range(0, 4).Select(static _ => StorageObjectId.NewVersion7())];
        foreach (StorageObjectId id in media)
        {
            await _stores!.Media.InsertOmniMediaObjectAsync(organization, NewMedia(organization, id, StorageObjectPurpose.OmniMedia, "image/jpeg")).ConfigureAwait(true);
        }

        (StorageObjectId unused, StorageObjectId usedByContact, StorageObjectId usedByMessage, StorageObjectId last) = (media[0], media[1], media[2], media[3]);
        _ = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "thread-1", "user-1", "m1", "hi")).ConfigureAwait(true);
        InboundMessageInput withPhoto = NewInbound(account, "thread-2", "user-2", "m2", string.Empty) with
        {
            AttachmentObjectId = usedByMessage.Value,
            AttachmentFileName = "p.jpg",
            AttachmentContentType = "image/jpeg",
            AttachmentSizeBytes = 10,
        };
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, withPhoto).ConfigureAwait(true);
        Guid contact = (await _stores.ContactAvatars.GetContactAvatarStateAsync(organization, account, "user-1").ConfigureAwait(true))!.ContactId;
        Guid merged = (await _stores.ContactAvatars.GetContactAvatarStateAsync(organization, account, "user-2").ConfigureAwait(true))!.ContactId;
        Assert.True(await _stores.ContactAvatars.SetContactAvatarAsync(organization, merged, usedByContact.Value, "m").ConfigureAwait(true));
        await this.ExecAsync($"UPDATE omni_contact SET merged_into_id = '{contact}' WHERE organization_id = '{organization.Value}' AND id = '{merged}';").ConfigureAwait(true);

        foreach (StorageObjectId next in new[] { unused, usedByContact, usedByMessage, last })
        {
            Assert.True(await _stores.ContactAvatars.SetContactAvatarAsync(organization, contact, next.Value, "h").ConfigureAwait(true));
        }

        Assert.Equal((short)3, await this.StatusOfAsync(unused).ConfigureAwait(true));
        Assert.Equal((short)2, await this.StatusOfAsync(usedByContact).ConfigureAwait(true));
        Assert.Equal((short)2, await this.StatusOfAsync(usedByMessage).ConfigureAwait(true));
        Assert.Equal((short)2, await this.StatusOfAsync(last).ConfigureAwait(true));
    }

    private Task<short> StatusOfAsync(StorageObjectId id)
        => this.ScalarAsync<short>($"SELECT status FROM storage_object WHERE id = '{id.Value}';");

    [Fact]
    public async Task GroupContactAvatar_IsStoredByTheGroupIdentityKey_AndIsOrganizationScoped()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("gavatar-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("gavatar-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewGroupInbound(account, "g-av", "m1", "u-1", "Lan", "hi", 5)).ConfigureAwait(true);
        StorageObjectId media = StorageObjectId.NewVersion7();
        await _stores.Media.InsertOmniMediaObjectAsync(organization, NewMedia(organization, media, StorageObjectPurpose.OmniMedia, "image/jpeg")).ConfigureAwait(true);

        ContactAvatarState? state = await _stores.ContactAvatars.GetContactAvatarStateAsync(organization, account, GroupIdentityKey.For("g-av")).ConfigureAwait(true);
        Assert.NotNull(state);
        Assert.Null(state.SourceHash);
        Assert.Null(await _stores.ContactAvatars.GetContactAvatarStateAsync(organization, account, "g-av").ConfigureAwait(true));

        Assert.False(await _stores.ContactAvatars.SetContactAvatarAsync(otherOrganization, state.ContactId, media.Value, "h0").ConfigureAwait(true));
        Assert.True(await _stores.ContactAvatars.SetContactAvatarAsync(organization, state.ContactId, media.Value, "h1").ConfigureAwait(true));

        MediaReference reference = Assert.Single(await _stores.Media.ListMediaReferencesAsync(organization, media.Value).ConfigureAwait(true));
        Assert.Equal(account, reference.ChannelAccountId);
        Assert.Empty(await _stores.Media.ListMediaReferencesAsync(otherOrganization, media.Value).ConfigureAwait(true));
        Assert.NotEqual(Guid.Empty, inbound.ConversationId);
    }

    [Fact]
    public async Task GetOutboundAttachment_ReturnsTheStoredObject_ScopedToOrganization()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("outatt-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("outatt-b").ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "thread-1", "u", "m1", "hi")).ConfigureAwait(true);
        StorageObjectId media = StorageObjectId.NewVersion7();
        StorageObjectRecord record = NewMedia(organization, media, StorageObjectPurpose.OmniMedia, "image/png");
        await _stores.Media.InsertOmniMediaObjectAsync(organization, record).ConfigureAwait(true);

        AppendOutboundResult? textOnly = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "text", null, null, false, []).ConfigureAwait(true);
        AppendOutboundResult? withImage = await _stores.OutboundMessages.AppendOutboundMessageAsync(
            organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), string.Empty, new ChannelAttachment(media.Value, "a.png", "image/png", 5), null, false, []).ConfigureAwait(true);

        Assert.Null(await _stores.Media.GetOutboundAttachmentAsync(organization, textOnly!.Value.JobId!.Value).ConfigureAwait(true));
        OutboundAttachment? attachment = await _stores.Media.GetOutboundAttachmentAsync(organization, withImage!.Value.JobId!.Value).ConfigureAwait(true);
        Assert.NotNull(attachment);
        Assert.Equal(record.ObjectKey, attachment.ObjectKey);
        Assert.Equal("image/png", attachment.ContentType);
        Assert.Null(await _stores.Media.GetOutboundAttachmentAsync(otherOrganization, withImage.Value.JobId.Value).ConfigureAwait(true));
        OutboundDispatch? dispatch = await _stores.OutboundJobs.GetOutboundDispatchAsync(organization, withImage.Value.JobId.Value).ConfigureAwait(true);
        Assert.Equal(media.Value, dispatch!.AttachmentObjectId);
    }

    [Fact]
    public async Task ListMediaReferences_FindsMessageAttachmentsAndContactAvatars()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("refs-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("refs-b").ConfigureAwait(true);
        StorageObjectId photo = StorageObjectId.NewVersion7();
        StorageObjectId avatar = StorageObjectId.NewVersion7();
        await _stores!.Media.InsertOmniMediaObjectAsync(organization, NewMedia(organization, photo, StorageObjectPurpose.OmniMedia, "image/png")).ConfigureAwait(true);
        await _stores.Media.InsertOmniMediaObjectAsync(organization, NewMedia(organization, avatar, StorageObjectPurpose.OmniMedia, "image/jpeg")).ConfigureAwait(true);
        InboundMessageInput withPhoto = NewInbound(account, "thread-1", "user-1", "m1", string.Empty) with
        {
            AttachmentObjectId = photo.Value,
            AttachmentFileName = "p.png",
            AttachmentContentType = "image/png",
            AttachmentSizeBytes = 10,
        };
        ApplyInboundResult inbound = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, withPhoto).ConfigureAwait(true);
        ContactAvatarState state = (await _stores.ContactAvatars.GetContactAvatarStateAsync(organization, account, "user-1").ConfigureAwait(true))!;
        _ = await _stores.ContactAvatars.SetContactAvatarAsync(organization, state.ContactId, avatar.Value, "h").ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();
        Assert.NotNull(await _stores.Conversations.SetConversationAssigneesAsync(organization, inbound.ConversationId, [agent.Value], MemberId.NewVersion7()).ConfigureAwait(true));

        IReadOnlyList<MediaReference> byMessage = await _stores.Media.ListMediaReferencesAsync(organization, photo.Value).ConfigureAwait(true);
        IReadOnlyList<MediaReference> byAvatar = await _stores.Media.ListMediaReferencesAsync(organization, avatar.Value).ConfigureAwait(true);

        MediaReference message = Assert.Single(byMessage);
        Assert.Equal(account, message.ChannelAccountId);
        Assert.Equal([agent.Value], message.AssigneeMemberIds);
        _ = Assert.Single(byAvatar);
        Assert.Empty(await _stores.Media.ListMediaReferencesAsync(organization, Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Empty(await _stores.Media.ListMediaReferencesAsync(otherOrganization, photo.Value).ConfigureAwait(true));
    }

    private static StorageObjectRecord NewMedia(OrganizationId organization, StorageObjectId id, StorageObjectPurpose purpose, string contentType)
        => new()
        {
            OrganizationId = organization,
            Id = id,
            UploaderId = default,
            Purpose = purpose,
            ObjectKey = StorageDomainPolicy.BuildObjectKey(organization, purpose, id),
            OriginalFileName = "file.bin",
            ContentType = contentType,
            SizeBytes = 5,
            ImageWidth = 3,
            ImageHeight = 2,
            Status = StorageObjectStatus.Committed,
            CreatedAt = new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero),
        };

    // The shop answered from the provider's own inbox while the customer's photo waited for its file.
    [Fact]
    public async Task ApplyInboundMessage_CustomerMessageOlderThanTheEcho_OpensTheReplyWindow_AndTouchesNothingElse()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("window-a").ConfigureAwait(true);
        InboundMessageInput photo = NewInbound(account, "t", "u", "photo", "ảnh");
        ApplyInboundResult echo = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, photo with { ProviderMessageId = "echo", IsSelf = true, SentAt = photo.SentAt.AddMinutes(5) }).ConfigureAwait(true);
        ApplyInboundResult typed = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, photo with { ProviderMessageId = "own-first", IsSelf = true, SentAt = photo.SentAt.AddMinutes(2) }).ConfigureAwait(true);
        ConversationRecord before = (await _stores.Conversations.GetConversationAsync(organization, echo.ConversationId).ConfigureAwait(true))!;
        Assert.Equal(InboundPlacement.Prepended, typed.Placement);
        Assert.Null(before.LastInboundAt);

        ApplyInboundResult applied = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, photo).ConfigureAwait(true);

        ConversationRecord after = (await _stores.Conversations.GetConversationAsync(organization, echo.ConversationId).ConfigureAwait(true))!;
        Assert.Equal(InboundPlacement.Prepended, applied.Placement);
        Assert.Equal(photo.SentAt, after.LastInboundAt);
        ChannelCapabilities page = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);
        Assert.True(ReplyWindowPolicy.AllowsReply(page, after.LastInboundAt, photo.SentAt.AddHours(24).AddSeconds(-1)));
        Assert.False(ReplyWindowPolicy.AllowsReply(page, after.LastInboundAt, photo.SentAt.AddHours(24)));
        Assert.Equal(0, (await _stores.Conversations.GetConversationSummaryAsync(organization, MemberId.Empty, echo.ConversationId).ConfigureAwait(true))!.UnreadCount);
        Assert.Null(after.WaitingSince);
        Assert.Equal(before.LastSeq, after.LastSeq);
        Assert.Equal(before.LastMessageAt, after.LastMessageAt);
        Assert.Equal(before.State, after.State);
        Assert.Empty(after.AssigneeMemberIds);

        ApplyInboundResult own = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, photo with { ProviderMessageId = "own-older", IsSelf = true, SentAt = photo.SentAt.AddMinutes(-5) }).ConfigureAwait(true);
        ConversationRecord unchanged = (await _stores.Conversations.GetConversationAsync(organization, echo.ConversationId).ConfigureAwait(true))!;
        Assert.Equal(InboundPlacement.Prepended, own.Placement);
        Assert.Equal(photo.SentAt, unchanged.LastInboundAt);
        Assert.Equal(after.UpdatedAt, unchanged.UpdatedAt);
    }

    [Fact]
    public async Task ApplyInboundMessage_OlderCustomerMessage_NeverLowersTheLastInboundTime()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("window-b").ConfigureAwait(true);
        InboundMessageInput latest = NewInbound(account, "t", "u", "new", "mới");
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, latest).ConfigureAwait(true);

        ApplyInboundResult older = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, latest with { ProviderMessageId = "old", SentAt = latest.SentAt.AddHours(-1) }).ConfigureAwait(true);

        ConversationRecord after = (await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true))!;
        Assert.Equal(InboundPlacement.Prepended, older.Placement);
        Assert.Equal(latest.SentAt, after.LastInboundAt);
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

    private static InboundMessageInput NewGroupInbound(Guid account, string groupId, string providerMessageId, string uidFrom, string senderName, string body, int members)
        => new()
        {
            ChannelAccountId = account,
            ProviderThreadId = groupId,
            ProviderUserId = GroupIdentityKey.For(groupId),
            DisplayName = "Nhóm bán hàng",
            ProviderMessageId = providerMessageId,
            Body = body,
            SentAt = new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero),
            Kind = ChannelConversationKind.Group,
            GroupMemberCount = members,
            SenderProviderUserId = uidFrom,
            SenderDisplayName = senderName,
        };

    [Fact]
    public async Task ContactPicture_IsAnnouncedAtCommit_WithItsOrganization_AndAnotherOrganizationTouchesNothing()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("announce-a").ConfigureAwait(true);
        (OrganizationId otherOrganization, _) = await this.SeedAccountAsync("announce-b").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(organization, account, "user-1", "m1").ConfigureAwait(true);
        Guid picture = await this.SeedPictureAsync(organization).ConfigureAwait(true);
        Guid otherPicture = await this.SeedPictureAsync(otherOrganization).ConfigureAwait(true);
        using ContactNotifications notifications = await ContactNotifications.ListenAsync(_adminDataSource!).ConfigureAwait(true);

        Assert.False(await _stores!.ContactAvatars.SetContactAvatarAsync(otherOrganization, contact, otherPicture, "x").ConfigureAwait(true));
        Assert.False(await _stores.ContactAvatars.SetContactProfileNameAsync(otherOrganization, contact, "Khác").ConfigureAwait(true));
        Assert.True(await _stores.ContactAvatars.SetContactAvatarAsync(organization, contact, picture, "h1").ConfigureAwait(true));

        Assert.Equal([$"{organization.Value}:{contact}"], await notifications.DrainAsync().ConfigureAwait(true));
    }

    // The queueing of the replaced picture runs after the update; its failure rolls the whole write back.
    [Fact]
    public async Task ContactPicture_OfARolledBackWrite_IsNotAnnounced()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("rollback-a").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(organization, account, "user-1", "m1").ConfigureAwait(true);
        Guid first = await this.SeedPictureAsync(organization).ConfigureAwait(true);
        Guid second = await this.SeedPictureAsync(organization).ConfigureAwait(true);
        Assert.True(await _stores!.ContactAvatars.SetContactAvatarAsync(organization, contact, first, "h1").ConfigureAwait(true));
        await this.ExecAsync(
            """
            CREATE FUNCTION test_refuse_purge() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused'; END $$;
            CREATE TRIGGER test_refuse_purge BEFORE UPDATE ON storage_object FOR EACH ROW EXECUTE FUNCTION test_refuse_purge();
            """).ConfigureAwait(true);
        using ContactNotifications notifications = await ContactNotifications.ListenAsync(_adminDataSource!).ConfigureAwait(true);

        _ = await Assert.ThrowsAsync<PostgresException>(() => _stores.ContactAvatars.SetContactAvatarAsync(organization, contact, second, "h2")).ConfigureAwait(true);

        Assert.Empty(await notifications.DrainAsync().ConfigureAwait(true));
        Assert.Equal(first, await this.ScalarAsync<Guid>($"SELECT avatar_object_id FROM omni_contact WHERE organization_id = '{organization.Value}' AND id = '{contact}';").ConfigureAwait(true));
    }

    // A check queued before the erasure writes afterwards.
    [Fact]
    public async Task ErasedContact_GetsNeitherPictureNorNameBack_AndTheDownloadedPictureIsQueuedForDeletion()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("erased-a").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(organization, account, "user-1", "m1", isSelf: true).ConfigureAwait(true);
        Guid picture = await this.SeedPictureAsync(organization).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET display_name = '', provider_display_name = '', erased_at = now() WHERE organization_id = '{organization.Value}' AND id = '{contact}';").ConfigureAwait(true);
        using ContactNotifications notifications = await ContactNotifications.ListenAsync(_adminDataSource!).ConfigureAwait(true);

        Assert.False(await _stores!.ContactAvatars.SetContactAvatarAsync(organization, contact, picture, "h1").ConfigureAwait(true));
        Assert.False(await _stores.ContactAvatars.SetContactProfileNameAsync(organization, contact, "Tên Cũ").ConfigureAwait(true));

        Assert.Empty(await notifications.DrainAsync().ConfigureAwait(true));
        Assert.Equal(1L, await this.ScalarAsync<long>($"SELECT count(*) FROM omni_contact WHERE organization_id = '{organization.Value}' AND id = '{contact}' AND avatar_object_id IS NULL AND display_name = '';").ConfigureAwait(true));
        Assert.Equal((short)StorageObjectStatus.PendingDelete, await this.ScalarAsync<short>($"SELECT status FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{picture}';").ConfigureAwait(true));
    }

    [Fact]
    public async Task ProfileName_ReplacesAThreadId_AndIsAnnouncedOnce()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("name-a").ConfigureAwait(true);
        Guid contact = await this.SeedContactAsync(organization, account, "user-1", "m1", isSelf: true).ConfigureAwait(true);
        Assert.Equal("user-1", await this.ContactNameAsync(organization, contact).ConfigureAwait(true));
        using ContactNotifications notifications = await ContactNotifications.ListenAsync(_adminDataSource!).ConfigureAwait(true);

        Assert.True(await _stores!.ContactAvatars.SetContactProfileNameAsync(organization, contact, "Trần Thị B").ConfigureAwait(true));
        // The name is no thread id any more, so a later profile answer leaves it.
        Assert.False(await _stores.ContactAvatars.SetContactProfileNameAsync(organization, contact, "Tên Khác").ConfigureAwait(true));

        Assert.Equal("Trần Thị B", await this.ContactNameAsync(organization, contact).ConfigureAwait(true));
        Assert.Equal([$"{organization.Value}:{contact}"], await notifications.DrainAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task ProfileName_NeverTouchesACustomersOrAnAgentsName_ButFillsAnEmptyOne()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("name-b").ConfigureAwait(true);
        Guid customer = await this.SeedContactAsync(organization, account, "user-1", "m1").ConfigureAwait(true);
        Guid overridden = await this.SeedContactAsync(organization, account, "user-2", "m2", isSelf: true).ConfigureAwait(true);
        Guid empty = await this.SeedContactAsync(organization, account, "user-3", "m3", isSelf: true).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET display_name_override = 'Anh Ba', display_name = 'Anh Ba' WHERE organization_id = '{organization.Value}' AND id = '{overridden}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_contact SET display_name = '', provider_display_name = '' WHERE organization_id = '{organization.Value}' AND id = '{empty}';").ConfigureAwait(true);

        Assert.False(await _stores!.ContactAvatars.SetContactProfileNameAsync(organization, customer, "Hồ Sơ").ConfigureAwait(true));
        Assert.False(await _stores.ContactAvatars.SetContactProfileNameAsync(organization, overridden, "Hồ Sơ").ConfigureAwait(true));
        Assert.True(await _stores.ContactAvatars.SetContactProfileNameAsync(organization, empty, "Hồ Sơ").ConfigureAwait(true));

        Assert.Equal("Nguyễn Văn A", await this.ContactNameAsync(organization, customer).ConfigureAwait(true));
        Assert.Equal("Anh Ba", await this.ContactNameAsync(organization, overridden).ConfigureAwait(true));
        Assert.Equal("user-2", await this.ScalarAsync<string>($"SELECT provider_display_name FROM omni_contact WHERE organization_id = '{organization.Value}' AND id = '{overridden}';").ConfigureAwait(true));
        Assert.Equal("Hồ Sơ", await this.ContactNameAsync(organization, empty).ConfigureAwait(true));
    }

    // The survivor of a merge can still be named after the thread id of an identity that moved to it.
    [Fact]
    public async Task ProfileName_OfAMergedContact_ReplacesTheThreadIdOfAnyIdentity_AndSkipsTheMergedAwayRow()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("name-c").ConfigureAwait(true);
        Guid survivor = await this.SeedContactAsync(organization, account, "user-1", "m1", isSelf: true).ConfigureAwait(true);
        Guid source = await this.SeedContactAsync(organization, account, "user-2", "m2", isSelf: true).ConfigureAwait(true);
        await this.ExecAsync(
            $"""
            UPDATE omni_channel_identity SET contact_id = '{survivor}' WHERE organization_id = '{organization.Value}' AND contact_id = '{source}';
            UPDATE omni_contact SET merged_into_id = '{survivor}' WHERE organization_id = '{organization.Value}' AND id = '{source}';
            UPDATE omni_contact SET display_name = 'user-2', provider_display_name = 'user-2' WHERE organization_id = '{organization.Value}' AND id = '{survivor}';
            """).ConfigureAwait(true);

        await this.ExecAsync($"UPDATE omni_contact SET display_name = '', provider_display_name = '' WHERE organization_id = '{organization.Value}' AND id = '{source}';").ConfigureAwait(true);

        Assert.False(await _stores!.ContactAvatars.SetContactProfileNameAsync(organization, source, "Hồ Sơ").ConfigureAwait(true));
        Assert.True(await _stores.ContactAvatars.SetContactProfileNameAsync(organization, survivor, "Hồ Sơ").ConfigureAwait(true));

        Assert.Equal("Hồ Sơ", await this.ContactNameAsync(organization, survivor).ConfigureAwait(true));
    }

    [Fact]
    public async Task ApplyInboundMessage_ReportsAChangedName_OnlyInAConversationThatExisted()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("changed-a").ConfigureAwait(true);
        InboundMessageInput input = NewInbound(account, "thread-1", "user-1", "m1", "chào");

        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, input).ConfigureAwait(true);
        ApplyInboundResult same = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, input with { ProviderMessageId = "m2" }).ConfigureAwait(true);
        ApplyInboundResult renamed = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, input with { ProviderMessageId = "m3", DisplayName = "Tên Mới" }).ConfigureAwait(true);
        ApplyInboundResult group = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewGroupInbound(account, "g-1", "g1", "u1", "An", "a", 3)).ConfigureAwait(true);
        ApplyInboundResult retitled = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewGroupInbound(account, "g-1", "g2", "u1", "An", "b", 3) with { DisplayName = "Nhóm kho" }).ConfigureAwait(true);

        // A message that carries a phone already known must not take back the report of the new name.
        InboundMessageInput withPhone = input with { Body = "gọi 0900 000 000" };
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, withPhone with { ProviderMessageId = "m4", DisplayName = "Tên Mới" }).ConfigureAwait(true);
        ApplyInboundResult both = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, withPhone with { ProviderMessageId = "m5", DisplayName = "Tên Ba" }).ConfigureAwait(true);

        Assert.Equal(
            [false, false, true, false, true, true],
            [first.ContactChanged, same.ContactChanged, renamed.ContactChanged, group.ContactChanged, retitled.ContactChanged, both.ContactChanged]);
    }

    // A contact can exist before its conversation does; the conversation's first message publishes the contact with it.
    [Fact]
    public async Task ApplyInboundMessage_FirstMessageOfAConversation_ReportsNoNameChange()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("changed-b").ConfigureAwait(true);
        Guid contact = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO omni_contact (organization_id, id, display_name, provider_display_name) VALUES ('{organization.Value}', '{contact}', 'Cũ', 'Cũ');
            INSERT INTO omni_channel_identity (organization_id, id, contact_id, channel_account_id, provider_user_id, display_name)
            VALUES ('{organization.Value}', '{Guid.CreateVersion7()}', '{contact}', '{account}', 'user-1', 'Cũ');
            """).ConfigureAwait(true);

        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "user-1", "user-1", "m1", "chào")).ConfigureAwait(true);

        Assert.Equal("Nguyễn Văn A", await this.ContactNameAsync(organization, contact).ConfigureAwait(true));
        Assert.False(first.ContactChanged);
    }

    private async Task<Guid> SeedContactAsync(OrganizationId organization, Guid account, string user, string messageId, bool isSelf = false)
    {
        InboundMessageInput input = NewInbound(account, user, user, messageId, "hi");
        ApplyInboundResult applied = await _stores!.InboundMessages
            .ApplyInboundMessageAsync(organization, isSelf ? input with { IsSelf = true, DisplayName = string.Empty } : input)
            .ConfigureAwait(false);
        return (await _stores.Conversations.GetConversationAsync(organization, applied.ConversationId).ConfigureAwait(false))!.ContactId;
    }

    private async Task<Guid> SeedPictureAsync(OrganizationId organization)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _stores!.Media.InsertOmniMediaObjectAsync(organization, NewMedia(organization, id, StorageObjectPurpose.OmniMedia, "image/jpeg")).ConfigureAwait(false);
        return id.Value;
    }

    private Task<string> ContactNameAsync(OrganizationId organization, Guid contact)
        => this.ScalarAsync<string>($"SELECT display_name FROM omni_contact WHERE organization_id = '{organization.Value}' AND id = '{contact}';");

    /// <summary>A second connection that hears <c>nx_omni_contact</c>.</summary>
    private sealed class ContactNotifications : IDisposable
    {
        private readonly NpgsqlConnection _connection;
        private readonly List<string> _payloads = [];

        private ContactNotifications(NpgsqlConnection connection)
        {
            _connection = connection;
            _connection.Notification += (_, e) => _payloads.Add(e.Payload);
        }

        public static async Task<ContactNotifications> ListenAsync(NpgsqlDataSource dataSource)
        {
            ContactNotifications notifications = new(await dataSource.OpenConnectionAsync().ConfigureAwait(false));
            await notifications.ExecAsync("LISTEN nx_omni_contact;").ConfigureAwait(false);
            return notifications;
        }

        // Everything committed before this call, in commit order: a marker sent now arrives last.
        public async Task<IReadOnlyList<string>> DrainAsync()
        {
            await this.ExecAsync("SELECT pg_notify('nx_omni_contact', 'end');").ConfigureAwait(false);
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
            while (!_payloads.Contains("end"))
            {
                await _connection.WaitAsync(limit.Token).ConfigureAwait(false);
            }

            return [.. _payloads.TakeWhile(static p => p != "end")];
        }

        public void Dispose() => _connection.Dispose();

        private async Task ExecAsync(string sql)
        {
            using NpgsqlCommand cmd = new(sql, _connection);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }

    private async Task<(OrganizationId Organization, Guid AccountId)> SeedAccountAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        await this.ExecAsync(
            $"INSERT INTO organization (id, slug, name, status) VALUES ('{organization.Value}', '{slug}-{organization.Value:N}', 'Organization {slug}', 1);")
            .ConfigureAwait(false);

        Guid accountId = Guid.CreateVersion7();
        ChannelAccountRecord saved = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo CSKH",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        Assert.Equal(accountId, saved.Id);
        return (organization, accountId);
    }

    private async Task<Guid> SeedSecondAccountAsync(OrganizationId organization)
    {
        Guid accountId = Guid.CreateVersion7();
        _ = await _stores!.Accounts.UpsertChannelAccountAsync(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = accountId,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Zalo second",
            State = ChannelAccountState.Active,
            CreatedByMemberId = MemberId.NewVersion7(),
        }).ConfigureAwait(false);
        return accountId;
    }

    private Task SetExternalUidAsync(OrganizationId organization, Guid accountId, string uid) =>
        this.ExecAsync($"UPDATE omni_channel_account SET external_account_uid = '{uid}' WHERE organization_id = '{organization.Value}' AND id = '{accountId}';");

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

    private async Task<long> CountAsRuntimeAsync(OrganizationId sessionOrganization, OrganizationId rowsOfOrganization, string table)
    {
        OrganizationDbSession session = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, sessionOrganization).ConfigureAwait(false);
        await using (session.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new($"SELECT count(*) FROM {table} WHERE organization_id = '{rowsOfOrganization.Value}';", session.Connection, session.Transaction);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }
}
