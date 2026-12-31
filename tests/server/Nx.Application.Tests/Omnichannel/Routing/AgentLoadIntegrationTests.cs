// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Routing;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Routing;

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
    public async Task GetLoads_CountsUnreplied_ForAgentsWithAndWithoutConversations()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads-basic").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        _ = await this.AssignedAsync(organization, account, "unanswered", a).ConfigureAwait(true);
        Guid answered = await this.AssignedAsync(organization, account, "answered", a).ConfigureAwait(true);
        await this.ReplyAsync(organization, answered).ConfigureAwait(true);

        IReadOnlyList<AgentLoad> loads = await _availability!.GetLoadsAsync(organization, [a, b]).ConfigureAwait(true);

        Assert.Equal(new AgentLoad(a, 1), loads.Single(l => l.MemberId == a));
        Assert.Equal(new AgentLoad(b, 0), loads.Single(l => l.MemberId == b));
    }

    [Fact]
    public async Task GetLoads_NoteAndReaction_DoNotAnswer()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads-note").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "note", "u", "m1", "hi")).ConfigureAwait(true);
        _ = await _stores.Conversations.SetConversationAssigneesAsync(organization, inbound.ConversationId, [a], MemberId.NewVersion7()).ConfigureAwait(true);
        Assert.Equal(1, await this.UnrepliedAsync(organization, a).ConfigureAwait(true));

        _ = await _stores.OutboundMessages.AppendInternalNoteAsync(organization, inbound.ConversationId, Guid.CreateVersion7(), MemberId.NewVersion7(), "note").ConfigureAwait(true);
        Assert.Equal(1, await this.UnrepliedAsync(organization, a).ConfigureAwait(true));

        _ = await _stores.MessageActions.EnqueueReactionAsync(organization, inbound.ConversationId, inbound.MessageId, MemberId.NewVersion7(), Reaction.Heart, At(1)).ConfigureAwait(true);
        Assert.Equal(1, await this.UnrepliedAsync(organization, a).ConfigureAwait(true));

        await this.ReplyAsync(organization, inbound.ConversationId).ConfigureAwait(true);
        Assert.Equal(0, await this.UnrepliedAsync(organization, a).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetLoads_PhoneReply_DropsTheUnrepliedCount()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads-phone").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "phone", "u", "m1", "hi", sentAt: At(0))).ConfigureAwait(true);
        _ = await _stores.Conversations.SetConversationAssigneesAsync(organization, inbound.ConversationId, [a], MemberId.NewVersion7()).ConfigureAwait(true);
        Assert.Equal(1, await this.UnrepliedAsync(organization, a).ConfigureAwait(true));

        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "phone", "u", "self-1", "from phone", sentAt: At(2)) with { IsSelf = true }).ConfigureAwait(true);

        Assert.Equal(0, await this.UnrepliedAsync(organization, a).ConfigureAwait(true));
    }

    [Fact]
    public async Task GetLoads_AnswerByAnotherAgent_DropsTheCountForEveryAssignee()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads-other").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        Guid conversation = await this.AssignedAsync(organization, account, "shared", a, b).ConfigureAwait(true);
        Assert.All(await _availability!.GetLoadsAsync(organization, [a, b]).ConfigureAwait(true), l => Assert.Equal(1, l.Unreplied));

        _ = await _stores!.OutboundMessages.AppendOutboundMessageAsync(organization, conversation, Guid.CreateVersion7(), MemberId.NewVersion7(), "reply", null, null, false, []).ConfigureAwait(true);

        Assert.All(await _availability.GetLoadsAsync(organization, [a, b]).ConfigureAwait(true), l => Assert.Equal(0, l.Unreplied));
    }

    [Fact]
    public async Task LoadBalancedPick_RanksByUnrepliedNotOpenCount()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("pick-open").ConfigureAwait(true);
        (Guid a, Guid b) = await this.TwoAgentsAsync(organization, account, RoutingMode.LoadBalanced).ConfigureAwait(true);
        await this.ReplyAsync(organization, await this.AssignedAsync(organization, account, "a1", a).ConfigureAwait(true)).ConfigureAwait(true);
        await this.ReplyAsync(organization, await this.AssignedAsync(organization, account, "a2", a).ConfigureAwait(true)).ConfigureAwait(true);
        _ = await this.AssignedAsync(organization, account, "b1", b).ConfigureAwait(true);
        Guid queued = await this.NewConversationAsync(organization, account, "queued").ConfigureAwait(true);

        AutoAssignResult result = await _autoAssign!.TryAutoAssignAsync(organization, queued, new AutoAssignRequest { Mode = RoutingMode.LoadBalanced, Candidates = [a, b] }).ConfigureAwait(true);

        Assert.Equal(a, result.AssignedMemberId);
    }

    [Fact]
    public async Task GetLoads_LegacyResolvedAndPendingRowsWithWaitingSince_CountAsUnreplied()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads-legacy").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid resolved = await this.AssignedAsync(organization, account, "resolved", a).ConfigureAwait(true);
        Guid pending = await this.AssignedAsync(organization, account, "pending", a).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = {(short)ConversationState.Resolved} WHERE organization_id = '{organization.Value}' AND id = '{resolved}';").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = {(short)ConversationState.Pending} WHERE organization_id = '{organization.Value}' AND id = '{pending}';").ConfigureAwait(true);

        AgentLoad load = Assert.Single(await _availability!.GetLoadsAsync(organization, [a]).ConfigureAwait(true));

        Assert.Equal(2, load.Unreplied);
    }

    [Fact]
    public async Task GetLoads_AnsweredOpenConversations_NeverAccumulate()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads-accumulate").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        for (int i = 0; i < 10; i++)
        {
            await this.ReplyAsync(organization, await this.AssignedAsync(organization, account, "t" + i, a).ConfigureAwait(true)).ConfigureAwait(true);
        }

        Assert.Equal(new AgentLoad(a, 0), Assert.Single(await _availability!.GetLoadsAsync(organization, [a]).ConfigureAwait(true)));
    }

    [Fact]
    public async Task LoadBalancedPick_AfterTheAgentAnswers_TheyBecomeTheLeastLoadedAgain()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("pick-answer").ConfigureAwait(true);
        (Guid a, Guid b) = await this.TwoAgentsAsync(organization, account, RoutingMode.LoadBalanced).ConfigureAwait(true);
        Guid unanswered = await this.AssignedAsync(organization, account, "a1", a).ConfigureAwait(true);
        AutoAssignRequest request = new() { Mode = RoutingMode.LoadBalanced, Candidates = [a, b] };

        Guid first = await this.NewConversationAsync(organization, account, "q1").ConfigureAwait(true);
        Assert.Equal(b, (await _autoAssign!.TryAutoAssignAsync(organization, first, request).ConfigureAwait(true)).AssignedMemberId);

        await this.ReplyAsync(organization, unanswered).ConfigureAwait(true);

        Guid second = await this.NewConversationAsync(organization, account, "q2").ConfigureAwait(true);
        Assert.Equal(a, (await _autoAssign.TryAutoAssignAsync(organization, second, request).ConfigureAwait(true)).AssignedMemberId);
    }

    [Fact]
    public async Task MaxUnrepliedCap_UsesTheSameCount_AndAnsweringFreesTheAgent()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cap").ConfigureAwait(true);
        (Guid a, _) = await this.TwoAgentsAsync(organization, account, RoutingMode.RoundRobin).ConfigureAwait(true);
        Guid unanswered = await this.AssignedAsync(organization, account, "a1", a).ConfigureAwait(true);
        AutoAssignRequest request = new() { Mode = RoutingMode.RoundRobin, Candidates = [a], MaxUnrepliedPerAgent = 1 };

        Guid first = await this.NewConversationAsync(organization, account, "q1").ConfigureAwait(true);
        Assert.Null((await _autoAssign!.TryAutoAssignAsync(organization, first, request).ConfigureAwait(true)).AssignedMemberId);

        await this.ReplyAsync(organization, unanswered).ConfigureAwait(true);

        Assert.Equal(a, (await _autoAssign.TryAutoAssignAsync(organization, first, request).ConfigureAwait(true)).AssignedMemberId);
    }

    [Fact]
    public async Task RoundRobinPick_IgnoresLoad()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("pick-rr").ConfigureAwait(true);
        (Guid a, Guid b) = await this.TwoAgentsAsync(organization, account, RoutingMode.RoundRobin).ConfigureAwait(true);
        await this.ReplyAsync(organization, await this.AssignedAsync(organization, account, "a1", a).ConfigureAwait(true)).ConfigureAwait(true);
        await this.ReplyAsync(organization, await this.AssignedAsync(organization, account, "a2", a).ConfigureAwait(true)).ConfigureAwait(true);
        _ = await this.AssignedAsync(organization, account, "b1", b).ConfigureAwait(true);
        Guid queued = await this.NewConversationAsync(organization, account, "queued").ConfigureAwait(true);

        AutoAssignResult result = await _autoAssign!.TryAutoAssignAsync(organization, queued, new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [a, b], MaxUnrepliedPerAgent = 0 }).ConfigureAwait(true);

        Assert.Equal(a, result.AssignedMemberId);
    }

    [Fact]
    public async Task GetLoads_IsolatedByOrganization()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("iso-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedAccountAsync("iso-b").ConfigureAwait(true);
        Guid member = Guid.CreateVersion7();
        _ = await this.AssignedAsync(organizationA, accountA, "iso", member).ConfigureAwait(true);

        Assert.Equal(new AgentLoad(member, 1), Assert.Single(await _availability!.GetLoadsAsync(organizationA, [member]).ConfigureAwait(true)));
        Assert.Equal(new AgentLoad(member, 0), Assert.Single(await _availability.GetLoadsAsync(organizationB, [member]).ConfigureAwait(true)));
    }

    [Fact]
    public async Task GetLoads_WaitingGroups_DoNotCount_AndAnAgentWithOnlyGroupsKeepsARow()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads-groups").ConfigureAwait(true);
        Guid mixed = Guid.CreateVersion7();
        Guid groupsOnly = Guid.CreateVersion7();
        for (int i = 0; i < 3; i++)
        {
            _ = await this.AssignedGroupAsync(organization, account, "g" + i, mixed, groupsOnly).ConfigureAwait(true);
        }

        _ = await this.AssignedAsync(organization, account, "direct", mixed).ConfigureAwait(true);

        IReadOnlyList<AgentLoad> loads = await _availability!.GetLoadsAsync(organization, [mixed, groupsOnly]).ConfigureAwait(true);

        Assert.Equal(2, loads.Count);
        Assert.Equal(new AgentLoad(mixed, 1), loads.Single(l => l.MemberId == mixed));
        Assert.Equal(new AgentLoad(groupsOnly, 0), loads.Single(l => l.MemberId == groupsOnly));
    }

    [Fact]
    public async Task MaxUnrepliedCap_WaitingGroups_DoNotKeepACustomerAway()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("cap-groups").ConfigureAwait(true);
        (Guid a, _) = await this.TwoAgentsAsync(organization, account, RoutingMode.RoundRobin).ConfigureAwait(true);
        _ = await this.AssignedGroupAsync(organization, account, "g1", a).ConfigureAwait(true);
        _ = await this.AssignedGroupAsync(organization, account, "g2", a).ConfigureAwait(true);
        Guid queued = await this.NewConversationAsync(organization, account, "queued").ConfigureAwait(true);

        AutoAssignResult result = await _autoAssign!.TryAutoAssignAsync(organization, queued, new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [a], MaxUnrepliedPerAgent = 1 }).ConfigureAwait(true);

        Assert.Equal(a, result.AssignedMemberId);
    }

    [Fact]
    public async Task LoadBalancedPick_WaitingGroups_WeighLessThanOneWaitingCustomer()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("pick-groups").ConfigureAwait(true);
        (Guid a, Guid b) = await this.TwoAgentsAsync(organization, account, RoutingMode.LoadBalanced).ConfigureAwait(true);
        _ = await this.AssignedAsync(organization, account, "a1", a).ConfigureAwait(true);
        _ = await this.AssignedGroupAsync(organization, account, "g1", b).ConfigureAwait(true);
        _ = await this.AssignedGroupAsync(organization, account, "g2", b).ConfigureAwait(true);
        Guid queued = await this.NewConversationAsync(organization, account, "queued").ConfigureAwait(true);

        AutoAssignResult result = await _autoAssign!.TryAutoAssignAsync(organization, queued, new AutoAssignRequest { Mode = RoutingMode.LoadBalanced, Candidates = [a, b] }).ConfigureAwait(true);

        Assert.Equal(b, result.AssignedMemberId);
    }

    [Fact]
    public async Task GetLoads_ADuplicateId_AskedOrStored_DoesNotDoubleACount()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads-duplicate").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid conversation = await this.AssignedAsync(organization, account, "twice", a).ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET assignee_member_ids = ARRAY['{a}', '{a}']::uuid[] WHERE organization_id = '{organization.Value}' AND id = '{conversation}';").ConfigureAwait(true);

        IReadOnlyList<AgentLoad> loads = await _availability!.GetLoadsAsync(organization, [a, a]).ConfigureAwait(true);

        Assert.Equal([new AgentLoad(a, 1)], loads);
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

    private async Task<(Guid A, Guid B)> TwoAgentsAsync(OrganizationId organization, Guid account, RoutingMode mode)
    {
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        _ = await _routingSettings!.SaveSettingsAsync(
            organization,
            new RoutingSettings { ChannelAccountId = account, Mode = mode },
            [new RoutingAgent(a, 1, 0), new RoutingAgent(b, 1, 1)],
            resetCycle: true,
            MemberId.NewVersion7()).ConfigureAwait(false);
        return (a, b);
    }

    private async Task<int> UnrepliedAsync(OrganizationId organization, Guid member)
        => (await _availability!.GetLoadsAsync(organization, [member]).ConfigureAwait(false)).Single().Unreplied;

    private async Task ReplyAsync(OrganizationId organization, Guid conversation)
        => _ = await _stores!.OutboundMessages.AppendOutboundMessageAsync(organization, conversation, Guid.CreateVersion7(), MemberId.NewVersion7(), "reply", null, null, false, []).ConfigureAwait(false);

    private async Task<Guid> AssignedAsync(OrganizationId organization, Guid account, string thread, params Guid[] assignees)
    {
        Guid conversation = await this.NewConversationAsync(organization, account, thread).ConfigureAwait(false);
        _ = await _stores!.Conversations.SetConversationAssigneesAsync(organization, conversation, assignees, MemberId.NewVersion7()).ConfigureAwait(false);
        return conversation;
    }

    private async Task<Guid> AssignedGroupAsync(OrganizationId organization, Guid account, string thread, params Guid[] assignees)
    {
        ApplyInboundResult result = await _stores!.InboundMessages.ApplyInboundMessageAsync(
            organization,
            NewInbound(account, thread, "user-" + thread, "msg-" + thread, "xin chào") with { Kind = ChannelConversationKind.Group }).ConfigureAwait(false);
        Assert.Equal(ChannelConversationKind.Group, result.Kind);
        _ = await _stores.Conversations.SetConversationAssigneesAsync(organization, result.ConversationId, assignees, MemberId.NewVersion7()).ConfigureAwait(false);
        return result.ConversationId;
    }

    private async Task<Guid> NewConversationAsync(OrganizationId organization, Guid account, string thread)
    {
        ApplyInboundResult result = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, thread, "user-" + thread, "msg-" + thread, "xin chào")).ConfigureAwait(false);
        return result.ConversationId;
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
