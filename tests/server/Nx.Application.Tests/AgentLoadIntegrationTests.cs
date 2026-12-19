// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class AgentLoadIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresRoutingSettingsStore? _routingSettings;
    private PostgresAgentAvailabilityStore? _availability;
    private PostgresAutoAssignStore? _autoAssign;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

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

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
            MaxPoolSize = 100,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _stores = new PostgresOmnichannelTestStores(_runtimeDataSource);
        _routingSettings = new PostgresRoutingSettingsStore(_runtimeDataSource);
        _availability = new PostgresAgentAvailabilityStore(_runtimeDataSource);
        _autoAssign = new PostgresAutoAssignStore(_runtimeDataSource);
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
    public async Task GetLoads_CountsOpenAssignedAndUnreplied_ForAgentsWithAndWithoutConversations()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("loads-basic").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        _ = await this.AssignedAsync(org, account, "unanswered", a).ConfigureAwait(true);
        Guid answered = await this.AssignedAsync(org, account, "answered", a).ConfigureAwait(true);
        await this.ReplyAsync(org, answered).ConfigureAwait(true);

        IReadOnlyList<AgentLoad> loads = await _availability!.GetLoadsAsync(org, [a, b]).ConfigureAwait(true);

        Assert.Equal(new AgentLoad(a, 2, 1), loads.Single(l => l.MemberId == a));
        Assert.Equal(new AgentLoad(b, 0, 0), loads.Single(l => l.MemberId == b));
    }

    [Fact]
    public async Task GetLoads_NoteAndReaction_DoNotAnswer()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("loads-note").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "note", "u", "m1", "hi")).ConfigureAwait(true);
        _ = await _stores.Conversations.SetConversationAssigneesAsync(org, inbound.ConversationId, [a]).ConfigureAwait(true);
        Assert.Equal(1, await this.UnrepliedAsync(org, a).ConfigureAwait(true));

        _ = await _stores.OutboundMessages.AppendInternalNoteAsync(org, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "note").ConfigureAwait(true);
        Assert.Equal(1, await this.UnrepliedAsync(org, a).ConfigureAwait(true));

        _ = await _stores.MessageActions.EnqueueReactionAsync(org, inbound.ConversationId, inbound.MessageId, MemberId.NewVersion7(), Reaction.Heart, At(1)).ConfigureAwait(true);
        Assert.Equal(1, await this.UnrepliedAsync(org, a).ConfigureAwait(true));

        await this.ReplyAsync(org, inbound.ConversationId).ConfigureAwait(true);
        Assert.Equal(0, await this.UnrepliedAsync(org, a).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetLoads_PhoneReply_DropsTheUnrepliedCount()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("loads-phone").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "phone", "u", "m1", "hi", sentAt: At(0))).ConfigureAwait(true);
        _ = await _stores.Conversations.SetConversationAssigneesAsync(org, inbound.ConversationId, [a]).ConfigureAwait(true);
        Assert.Equal(1, await this.UnrepliedAsync(org, a).ConfigureAwait(true));

        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, "phone", "u", "self-1", "from phone", sentAt: At(2)) with { IsSelf = true }).ConfigureAwait(true);

        Assert.Equal(0, await this.UnrepliedAsync(org, a).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetLoads_AnswerByAnotherAgent_DropsTheCountForEveryAssignee()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("loads-other").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        Guid conversation = await this.AssignedAsync(org, account, "shared", a, b).ConfigureAwait(true);
        Assert.All(await _availability!.GetLoadsAsync(org, [a, b]).ConfigureAwait(true), l => Assert.Equal(1, l.Unreplied));

        _ = await _stores!.OutboundMessages.AppendOutboundMessageAsync(org, conversation, Guid.CreateVersion7(), MemberId.NewVersion7(), "reply", null).ConfigureAwait(true);

        Assert.All(await _availability.GetLoadsAsync(org, [a, b]).ConfigureAwait(true), l => Assert.Equal(0, l.Unreplied));
    }

    [Fact]
    public async Task LoadBalancedPick_RanksByUnrepliedNotOpenCount()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("pick-open").ConfigureAwait(true);
        (Guid a, Guid b) = await this.TwoAgentsAsync(org, account, RoutingMode.LoadBalanced).ConfigureAwait(true);
        await this.ReplyAsync(org, await this.AssignedAsync(org, account, "a1", a).ConfigureAwait(true)).ConfigureAwait(true);
        await this.ReplyAsync(org, await this.AssignedAsync(org, account, "a2", a).ConfigureAwait(true)).ConfigureAwait(true);
        _ = await this.AssignedAsync(org, account, "b1", b).ConfigureAwait(true);
        Guid queued = await this.NewConversationAsync(org, account, "queued").ConfigureAwait(true);

        AutoAssignResult result = await _autoAssign!.TryAutoAssignAsync(org, queued, new AutoAssignRequest { Mode = RoutingMode.LoadBalanced, Candidates = [a, b] }).ConfigureAwait(true);

        Assert.Equal(a, result.AssignedMemberId);
    }

    [Fact]
    public async Task GetLoads_LegacyResolvedAndPendingRowsWithWaitingSince_CountAsUnreplied()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("loads-legacy").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid resolved = await this.AssignedAsync(org, account, "resolved", a).ConfigureAwait(true);
        Guid pending = await this.AssignedAsync(org, account, "pending", a).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = {(short)ConversationState.Resolved} WHERE organization_id = '{org.Value}' AND id = '{resolved}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = {(short)ConversationState.Pending} WHERE organization_id = '{org.Value}' AND id = '{pending}';").ConfigureAwait(true);

        AgentLoad load = Assert.Single(await _availability!.GetLoadsAsync(org, [a]).ConfigureAwait(true));

        Assert.Equal(0, load.OpenAssigned);
        Assert.Equal(2, load.Unreplied);
    }

    [Fact]
    public async Task GetLoads_AnsweredOpenConversations_NeverAccumulate()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("loads-accumulate").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        for (int i = 0; i < 10; i++)
        {
            await this.ReplyAsync(org, await this.AssignedAsync(org, account, "t" + i, a).ConfigureAwait(true)).ConfigureAwait(true);
        }

        Assert.Equal(new AgentLoad(a, 10, 0), Assert.Single(await _availability!.GetLoadsAsync(org, [a]).ConfigureAwait(true)));
    }

    [Fact]
    public async Task LoadBalancedPick_AfterTheAgentAnswers_TheyBecomeTheLeastLoadedAgain()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("pick-answer").ConfigureAwait(true);
        (Guid a, Guid b) = await this.TwoAgentsAsync(org, account, RoutingMode.LoadBalanced).ConfigureAwait(true);
        Guid unanswered = await this.AssignedAsync(org, account, "a1", a).ConfigureAwait(true);
        AutoAssignRequest request = new() { Mode = RoutingMode.LoadBalanced, Candidates = [a, b] };

        Guid first = await this.NewConversationAsync(org, account, "q1").ConfigureAwait(true);
        Assert.Equal(b, (await _autoAssign!.TryAutoAssignAsync(org, first, request).ConfigureAwait(true)).AssignedMemberId);

        await this.ReplyAsync(org, unanswered).ConfigureAwait(true);

        Guid second = await this.NewConversationAsync(org, account, "q2").ConfigureAwait(true);
        Assert.Equal(a, (await _autoAssign.TryAutoAssignAsync(org, second, request).ConfigureAwait(true)).AssignedMemberId);
    }

    [Fact]
    public async Task MaxUnrepliedCap_UsesTheSameCount_AndAnsweringFreesTheAgent()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("cap").ConfigureAwait(true);
        (Guid a, _) = await this.TwoAgentsAsync(org, account, RoutingMode.RoundRobin).ConfigureAwait(true);
        Guid unanswered = await this.AssignedAsync(org, account, "a1", a).ConfigureAwait(true);
        AutoAssignRequest request = new() { Mode = RoutingMode.RoundRobin, Candidates = [a], MaxUnrepliedPerAgent = 1 };

        Guid first = await this.NewConversationAsync(org, account, "q1").ConfigureAwait(true);
        Assert.Null((await _autoAssign!.TryAutoAssignAsync(org, first, request).ConfigureAwait(true)).AssignedMemberId);

        await this.ReplyAsync(org, unanswered).ConfigureAwait(true);

        Assert.Equal(a, (await _autoAssign.TryAutoAssignAsync(org, first, request).ConfigureAwait(true)).AssignedMemberId);
    }

    [Fact]
    public async Task RoundRobinPick_IgnoresLoad()
    {
        (OrganizationId org, Guid account) = await this.SeedAccountAsync("pick-rr").ConfigureAwait(true);
        (Guid a, Guid b) = await this.TwoAgentsAsync(org, account, RoutingMode.RoundRobin).ConfigureAwait(true);
        await this.ReplyAsync(org, await this.AssignedAsync(org, account, "a1", a).ConfigureAwait(true)).ConfigureAwait(true);
        await this.ReplyAsync(org, await this.AssignedAsync(org, account, "a2", a).ConfigureAwait(true)).ConfigureAwait(true);
        _ = await this.AssignedAsync(org, account, "b1", b).ConfigureAwait(true);
        Guid queued = await this.NewConversationAsync(org, account, "queued").ConfigureAwait(true);

        AutoAssignResult result = await _autoAssign!.TryAutoAssignAsync(org, queued, new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [a, b], MaxUnrepliedPerAgent = 0 }).ConfigureAwait(true);

        Assert.Equal(a, result.AssignedMemberId);
    }

    [Fact]
    public async Task GetLoads_IsolatedByOrganization()
    {
        (OrganizationId orgA, Guid accountA) = await this.SeedAccountAsync("iso-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedAccountAsync("iso-b").ConfigureAwait(true);
        Guid member = Guid.CreateVersion7();
        _ = await this.AssignedAsync(orgA, accountA, "iso", member).ConfigureAwait(true);

        Assert.Equal(new AgentLoad(member, 1, 1), Assert.Single(await _availability!.GetLoadsAsync(orgA, [member]).ConfigureAwait(true)));
        Assert.Equal(new AgentLoad(member, 0, 0), Assert.Single(await _availability.GetLoadsAsync(orgB, [member]).ConfigureAwait(true)));
    }

    private static DateTimeOffset At(int minutes) => new DateTimeOffset(2026, 12, 18, 8, 0, 0, TimeSpan.Zero).AddMinutes(minutes);

    private static InboundMessageInput NewInbound(Guid account, string thread, string user, string messageId, string body, DateTimeOffset? sentAt = null)
        => new()
        {
            ChannelAccountId = account,
            ProviderThreadId = thread,
            ProviderUserId = user,
            DisplayName = "Nguyễn Văn A",
            ProviderMessageId = messageId,
            Body = body,
            SentAt = sentAt ?? At(0),
        };

    private async Task<(Guid A, Guid B)> TwoAgentsAsync(OrganizationId org, Guid account, RoutingMode mode)
    {
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        _ = await _routingSettings!.SaveSettingsAsync(
            org,
            new RoutingSettings { ChannelAccountId = account, Mode = mode },
            [new RoutingAgent(a, 1, 0), new RoutingAgent(b, 1, 1)],
            resetCycle: true,
            MemberId.NewVersion7()).ConfigureAwait(false);
        return (a, b);
    }

    private async Task<int> UnrepliedAsync(OrganizationId org, Guid member)
        => (await _availability!.GetLoadsAsync(org, [member]).ConfigureAwait(false)).Single().Unreplied;

    private async Task ReplyAsync(OrganizationId org, Guid conversation)
        => _ = await _stores!.OutboundMessages.AppendOutboundMessageAsync(org, conversation, Guid.CreateVersion7(), MemberId.NewVersion7(), "reply", null).ConfigureAwait(false);

    private async Task<Guid> AssignedAsync(OrganizationId org, Guid account, string thread, params Guid[] assignees)
    {
        Guid conversation = await this.NewConversationAsync(org, account, thread).ConfigureAwait(false);
        _ = await _stores!.Conversations.SetConversationAssigneesAsync(org, conversation, assignees).ConfigureAwait(false);
        return conversation;
    }

    private async Task<Guid> NewConversationAsync(OrganizationId org, Guid account, string thread)
    {
        ApplyInboundResult result = await _stores!.InboundMessages.ApplyInboundMessageAsync(org, NewInbound(account, thread, "user-" + thread, "msg-" + thread, "xin chào")).ConfigureAwait(false);
        return result.ConversationId;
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

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
