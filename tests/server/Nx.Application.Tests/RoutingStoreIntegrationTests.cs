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
using Nx.Contracts.Omnichannel.Routing;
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
public sealed class RoutingStoreIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresOmnichannelTestStores? _stores;
    private PostgresRoutingSettingsStore? _routingSettings;
    private PostgresAgentAvailabilityStore? _availability;
    private PostgresAutoAssignStore? _autoAssign;
    private PostgresRoutingQueueStore? _queue;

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
        _queue = new PostgresRoutingQueueStore(_runtimeDataSource);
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
    public async Task Settings_MissingRowYieldsDefaults_SaveBumpsVersion_AndRoundTripsWorkingDays()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("settings").ConfigureAwait(true);

        RoutingSettings defaults = await _routingSettings!.GetSettingsAsync(organization, account).ConfigureAwait(true);
        Assert.Equal(RoutingMode.Manual, defaults.Mode);
        Assert.Equal(VisibilityMode.All, defaults.Visibility);

        MemberId actor = MemberId.NewVersion7();
        RoutingSettings desired = new()
        {
            ChannelAccountId = account,
            Mode = RoutingMode.RoundRobin,
            Visibility = VisibilityMode.AssignedOnly,
            UseWorkingHours = true,
            UtcOffsetMinutes = 420,
            WorkingDays = [new WorkingDay(1, 540, 1020), new WorkingDay(5, 1320, 360)],
            MaxUnrepliedPerAgent = 3,
        };
        Guid a = Guid.CreateVersion7();
        RoutingSettings? first = await _routingSettings.SaveSettingsAsync(organization, desired, [new RoutingAgent(a, 2, 0)], resetCycle: false, actor).ConfigureAwait(true);
        RoutingSettings? second = await _routingSettings.SaveSettingsAsync(organization, desired, [new RoutingAgent(a, 4, 0)], resetCycle: false, actor).ConfigureAwait(true);

        Assert.Equal(1, first!.Version);
        Assert.Equal(2, second!.Version);
        RoutingSettings read = await _routingSettings.GetSettingsAsync(organization, account).ConfigureAwait(true);
        Assert.Equal(RoutingMode.RoundRobin, read.Mode);
        Assert.Equal(3, read.MaxUnrepliedPerAgent);
        Assert.Equal([new WorkingDay(1, 540, 1020), new WorkingDay(5, 1320, 360)], read.WorkingDays);
        Assert.Equal(4, Assert.Single(await _routingSettings.GetAgentsAsync(organization, account).ConfigureAwait(true)).Weight);

        Assert.Null(await _routingSettings.SaveSettingsAsync(organization, desired with { ChannelAccountId = Guid.CreateVersion7() }, [], false, actor).ConfigureAwait(true));
    }

    [Fact]
    public async Task TryAutoAssign_TwoConcurrentAttemptsOnOneConversation_YieldExactlyOneAssignee()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("race").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        await this.ConfigureAsync(organization, account, a, b).ConfigureAwait(true);
        Guid conversation = await this.NewConversationAsync(organization, account, "race-thread").ConfigureAwait(true);

        AutoAssignRequest request = new() { Mode = RoutingMode.RoundRobin, Candidates = [a, b] };
        AutoAssignResult[] results = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(_ => _autoAssign!.TryAutoAssignAsync(organization, conversation, request))).ConfigureAwait(true);

        _ = Assert.Single(results, r => r.AssignedMemberId is not null);
        ConversationRecord? stored = await _stores!.Conversations.GetConversationAsync(organization, conversation).ConfigureAwait(true);
        _ = Assert.Single(stored!.AssigneeMemberIds);
        Assert.Equal(results.Single(r => r.AssignedMemberId is not null).AssignedMemberId, stored.AssigneeMemberIds[0]);
        Assert.Equal(stored.AssigneeMemberIds, stored.PreviousAssigneeMemberIds);
    }

    [Fact]
    public async Task TryAutoAssign_FiftyConcurrentConversationsWithEqualWeights_SplitTwentyFiveTwentyFive()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("fifty").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        await this.ConfigureAsync(organization, account, a, b).ConfigureAwait(true);

        List<Guid> conversations = [];
        for (int i = 0; i < 50; i++)
        {
            conversations.Add(await this.NewConversationAsync(organization, account, $"fifty-{i}").ConfigureAwait(true));
        }

        AutoAssignRequest request = new() { Mode = RoutingMode.RoundRobin, Candidates = [a, b] };
        AutoAssignResult[] results = await Task.WhenAll(conversations.Select(c => _autoAssign!.TryAutoAssignAsync(organization, c, request))).ConfigureAwait(true);

        Assert.All(results, r => Assert.NotNull(r.AssignedMemberId));
        Assert.Equal(25, results.Count(r => r.AssignedMemberId == a));
        Assert.Equal(25, results.Count(r => r.AssignedMemberId == b));
    }

    [Fact]
    public async Task Cycle_IsPersisted_SoANewStoreInstanceContinuesTheSameCycle()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("persist").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        MemberId actor = MemberId.NewVersion7();
        _ = await _routingSettings!.SaveSettingsAsync(organization, new RoutingSettings { ChannelAccountId = account, Mode = RoutingMode.RoundRobin }, [new RoutingAgent(a, 2, 0), new RoutingAgent(b, 1, 1)], true, actor).ConfigureAwait(true);
        AutoAssignRequest request = new() { Mode = RoutingMode.RoundRobin, Candidates = [a, b] };

        Assert.Equal(a, (await _autoAssign!.TryAutoAssignAsync(organization, await this.NewConversationAsync(organization, account, "p1").ConfigureAwait(true), request).ConfigureAwait(true)).AssignedMemberId);

        PostgresAutoAssignStore restarted = new(_runtimeDataSource!);
        PostgresRoutingSettingsStore restartedSettings = new(_runtimeDataSource!);
        Assert.Equal(a, (await restarted.TryAutoAssignAsync(organization, await this.NewConversationAsync(organization, account, "p2").ConfigureAwait(true), request).ConfigureAwait(true)).AssignedMemberId);
        Assert.Equal(b, (await restarted.TryAutoAssignAsync(organization, await this.NewConversationAsync(organization, account, "p3").ConfigureAwait(true), request).ConfigureAwait(true)).AssignedMemberId);

        await restartedSettings.ResetCycleAsync(organization, account).ConfigureAwait(true);
        Assert.Empty(await TenantScopedReader.QueryAsync(_runtimeDataSource!, organization, "SELECT member_id FROM omni_routing_cycle WHERE channel_account_id = $1;", static r => r.GetGuid(0), account).ConfigureAwait(true));
    }

    [Fact]
    public async Task WaitingSince_SetByInbound_ClearedByReply_UntouchedByNotes_ClearedByPhoneReply()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("waiting").ConfigureAwait(true);
        MemberId agent = MemberId.NewVersion7();
        ApplyInboundResult first = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "w", "u", "m1", "hi", sentAt: At(0))).ConfigureAwait(true);

        ConversationRecord? afterInbound = await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true);
        Assert.Equal(At(0), afterInbound!.WaitingSince);

        // A second customer message keeps the original waiting time.
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "w", "u", "m2", "hi again", sentAt: At(5))).ConfigureAwait(true);
        Assert.Equal(At(0), (await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true))!.WaitingSince);

        // Notes never change it.
        _ = await _stores.OutboundMessages.AppendInternalNoteAsync(organization, first.ConversationId, Guid.CreateVersion7(), agent, "note").ConfigureAwait(true);
        Assert.Equal(At(0), (await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true))!.WaitingSince);

        // An agent reply clears it.
        _ = await _stores.OutboundMessages.AppendOutboundMessageAsync(organization, first.ConversationId, Guid.CreateVersion7(), agent, "reply", null, null, false, []).ConfigureAwait(true);
        Assert.Null((await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true))!.WaitingSince);

        // A new customer message starts waiting again; a reply sent from the phone (is_self) clears it.
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "w", "u", "m3", "again", sentAt: At(10))).ConfigureAwait(true);
        Assert.Equal(At(10), (await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true))!.WaitingSince);
        _ = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "w", "u", "self-1", "from phone", sentAt: At(12)) with { IsSelf = true }).ConfigureAwait(true);
        Assert.Null((await _stores.Conversations.GetConversationAsync(organization, first.ConversationId).ConfigureAwait(true))!.WaitingSince);
    }

    [Fact]
    public async Task Reopen_UnderAutomaticRouting_RemembersTheAgentAndBecomesUnassigned()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("reopen").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        await this.ConfigureAsync(organization, account, a).ConfigureAwait(true);
        Guid conversation = await this.NewConversationAsync(organization, account, "reopen-thread").ConfigureAwait(true);
        Assert.Equal(a, (await _autoAssign!.TryAutoAssignAsync(organization, conversation, new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [a] }).ConfigureAwait(true)).AssignedMemberId);

        await this.ExecAsync($"UPDATE omni_conversation SET state = {(short)ConversationState.Resolved} WHERE organization_id = '{organization.Value}' AND id = '{conversation}';").ConfigureAwait(true);
        _ = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "reopen-thread", "u", "reopen-2", "tôi quay lại", sentAt: At(30))).ConfigureAwait(true);

        ConversationRecord? reopened = await _stores.Conversations.GetConversationAsync(organization, conversation).ConfigureAwait(true);
        Assert.Equal(ConversationState.Open, reopened!.State);
        Assert.Empty(reopened.AssigneeMemberIds);
        Assert.Equal([a], reopened.PreviousAssigneeMemberIds);
        Assert.Contains(await _queue!.ListQueuedConversationsAsync(organization, account, 10).ConfigureAwait(true), q => q.ConversationId == conversation);

        // The sticky agent takes the conversation back even when the cap is exhausted.
        AutoAssignResult sticky = await _autoAssign.TryAutoAssignAsync(
            organization,
            conversation,
            new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [], StickyMemberId = a, MaxUnrepliedPerAgent = 1 }).ConfigureAwait(true);
        Assert.Equal(a, sticky.AssignedMemberId);
    }

    [Fact]
    public async Task PendingUnassigned_AfterCustomerMessage_IsQueuedAssignedAndCountedInLoad()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("pending-queue").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        await this.ConfigureAsync(organization, account, a).ConfigureAwait(true);
        Guid conversation = await this.NewConversationAsync(organization, account, "pending-thread").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET state = {(short)ConversationState.Pending} WHERE organization_id = '{organization.Value}' AND id = '{conversation}';").ConfigureAwait(true);
        Assert.DoesNotContain(await _queue!.ListQueuedConversationsAsync(organization, account, 10).ConfigureAwait(true), q => q.ConversationId == conversation);

        _ = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "pending-thread", "user-pending-thread", "pending-2", "tôi vẫn cần hỗ trợ", sentAt: At(30))).ConfigureAwait(true);

        Assert.Contains(await _queue.ListQueuedConversationsAsync(organization, account, 10).ConfigureAwait(true), q => q.ConversationId == conversation);
        AutoAssignResult assigned = await _autoAssign!.TryAutoAssignAsync(organization, conversation, new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [a] }).ConfigureAwait(true);
        Assert.Equal(a, assigned.AssignedMemberId);
        IReadOnlyList<AgentLoad> loads = await _availability!.GetLoadsAsync(organization, [a]).ConfigureAwait(true);
        Assert.Equal(1, loads.Single().Unreplied);
    }

    [Fact]
    public async Task ListQueuedConversations_GroupConversation_IsExcluded()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("group-queue").ConfigureAwait(true);
        await this.ConfigureAsync(organization, account, Guid.CreateVersion7()).ConfigureAwait(true);
        Guid direct = await this.NewConversationAsync(organization, account, "direct-thread").ConfigureAwait(true);
        Guid group = await this.NewConversationAsync(organization, account, "group-thread").ConfigureAwait(true);
        await this.ExecAsync($"UPDATE omni_conversation SET kind = 1 WHERE organization_id = '{organization.Value}' AND id = '{group}';").ConfigureAwait(true);

        IReadOnlyList<QueuedConversation> queued = await _queue!.ListQueuedConversationsAsync(organization, account, 10).ConfigureAwait(true);

        Assert.Contains(queued, q => q.ConversationId == direct);
        Assert.DoesNotContain(queued, q => q.ConversationId == group);
    }

    [Fact]
    public async Task LoadsCapAndVisibility_AreEnforcedInSql()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("loads").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        await this.ConfigureAsync(organization, account, a, b).ConfigureAwait(true);
        Guid first = await this.NewConversationAsync(organization, account, "l1").ConfigureAwait(true);
        Guid second = await this.NewConversationAsync(organization, account, "l2").ConfigureAwait(true);
        Guid third = await this.NewConversationAsync(organization, account, "l3").ConfigureAwait(true);
        _ = await _stores!.Conversations.SetConversationAssigneesAsync(organization, first, [a], MemberId.NewVersion7()).ConfigureAwait(true);
        _ = await _stores.Conversations.SetConversationAssigneesAsync(organization, second, [b], MemberId.NewVersion7()).ConfigureAwait(true);

        // a has one unreplied conversation: a cap of 1 makes only b eligible for the next pick.
        AutoAssignResult capped = await _autoAssign!.TryAutoAssignAsync(organization, third, new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [a], MaxUnrepliedPerAgent = 1 }).ConfigureAwait(true);
        Assert.Null(capped.AssignedMemberId);
        IReadOnlyList<AgentLoad> loads = await _availability!.GetLoadsAsync(organization, [a, b]).ConfigureAwait(true);
        Assert.All(loads, l => Assert.Equal(1, l.Unreplied));

        // Visibility modes apply per channel account.
        _ = await _routingSettings!.SaveSettingsAsync(organization, new RoutingSettings { ChannelAccountId = account, Mode = RoutingMode.Manual, Visibility = VisibilityMode.AssignedAndUnassigned }, [], false, MemberId.NewVersion7()).ConfigureAwait(true);
        IReadOnlyList<ConversationSummary> forA = await _stores.Conversations.ListConversationsForMemberAsync(organization, new MemberId(a), 10, applyVisibility: true).ConfigureAwait(true);
        Assert.Equal(new HashSet<Guid> { first, third }, [.. forA.Select(static c => c.Conversation.Id)]);

        _ = await _routingSettings.SaveSettingsAsync(organization, new RoutingSettings { ChannelAccountId = account, Mode = RoutingMode.Manual, Visibility = VisibilityMode.AssignedOnly }, [], false, MemberId.NewVersion7()).ConfigureAwait(true);
        IReadOnlyList<ConversationSummary> onlyA = await _stores.Conversations.ListConversationsForMemberAsync(organization, new MemberId(a), 10, applyVisibility: true).ConfigureAwait(true);
        Assert.Equal([first], onlyA.Select(static c => c.Conversation.Id));
        Assert.Equal(3, (await _stores.Conversations.ListConversationsForMemberAsync(organization, new MemberId(a), 10).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task Escalation_AddsAnExtraAssignee_KeepsTheOriginal_AndOnlyListsUnreadWaitingConversations()
    {
        (OrganizationId organization, Guid account) = await this.SeedAccountAsync("escalate").ConfigureAwait(true);
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        MemberId actor = MemberId.NewVersion7();
        _ = await _routingSettings!.SaveSettingsAsync(
            organization,
            new RoutingSettings { ChannelAccountId = account, Mode = RoutingMode.RoundRobin, EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 },
            [new RoutingAgent(a, 1, 0), new RoutingAgent(b, 1, 1)],
            true,
            actor).ConfigureAwait(true);
        ApplyInboundResult inbound = await _stores!.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "esc", "u", "e1", "hi", sentAt: At(0))).ConfigureAwait(true);
        _ = await _stores.Conversations.SetConversationAssigneesAsync(organization, inbound.ConversationId, [a], MemberId.NewVersion7()).ConfigureAwait(true);

        Assert.Empty(await _queue!.ListEscalationCandidatesAsync(organization, At(5), 10).ConfigureAwait(true));
        EscalationCandidate candidate = Assert.Single(await _queue.ListEscalationCandidatesAsync(organization, At(15), 10).ConfigureAwait(true));
        Assert.Equal(inbound.ConversationId, candidate.ConversationId);

        AutoAssignResult extra = await _autoAssign!.TryEscalateAsync(organization, inbound.ConversationId, new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [a, b] }).ConfigureAwait(true);
        Assert.Equal(b, extra.AssignedMemberId);
        ConversationRecord? stored = await _stores.Conversations.GetConversationAsync(organization, inbound.ConversationId).ConfigureAwait(true);
        Assert.Equal([a, b], stored!.AssigneeMemberIds);
        Assert.Equal(1, stored.EscalationCount);
        Assert.Empty(await _queue.ListEscalationCandidatesAsync(organization, At(60), 10).ConfigureAwait(true));

        // A read by an assignee also removes a conversation from the candidate list.
        ApplyInboundResult second = await _stores.InboundMessages.ApplyInboundMessageAsync(organization, NewInbound(account, "esc2", "u2", "e2", "hi", sentAt: At(0))).ConfigureAwait(true);
        _ = await _stores.Conversations.SetConversationAssigneesAsync(organization, second.ConversationId, [a], MemberId.NewVersion7()).ConfigureAwait(true);
        _ = await _stores.Conversations.MarkConversationReadAsync(organization, second.ConversationId, new MemberId(a), second.Seq).ConfigureAwait(true);
        Assert.DoesNotContain(await _queue.ListEscalationCandidatesAsync(organization, At(60), 10).ConfigureAwait(true), c => c.ConversationId == second.ConversationId);
    }

    [Fact]
    public async Task Availability_DefaultsToAvailable_AndPersists()
    {
        (OrganizationId organization, _) = await this.SeedAccountAsync("avail").ConfigureAwait(true);
        MemberId member = MemberId.NewVersion7();

        Assert.Equal(AgentAvailability.Available, await _availability!.GetAvailabilityAsync(organization, member).ConfigureAwait(true));
        await _availability.SetAvailabilityAsync(organization, member, AgentAvailability.Away, member).ConfigureAwait(true);
        await _availability.SetAvailabilityAsync(organization, member, AgentAvailability.Locked, MemberId.NewVersion7()).ConfigureAwait(true);

        Assert.Equal(AgentAvailability.Locked, await _availability.GetAvailabilityAsync(organization, member).ConfigureAwait(true));
        Assert.Equal(new AgentStatus(member.Value, AgentAvailability.Locked), Assert.Single(await _availability.ListAvailabilityAsync(organization).ConfigureAwait(true)));
    }

    [Fact]
    public async Task Rls_OrganizationBCannotReadOrganizationARoutingRows()
    {
        (OrganizationId organizationA, Guid accountA) = await this.SeedAccountAsync("rls-a").ConfigureAwait(true);
        (OrganizationId organizationB, Guid accountB) = await this.SeedAccountAsync("rls-b").ConfigureAwait(true);
        Guid agent = Guid.CreateVersion7();
        await this.ConfigureAsync(organizationA, accountA, agent).ConfigureAwait(true);
        await _availability!.SetAvailabilityAsync(organizationA, new MemberId(agent), AgentAvailability.Away, new MemberId(agent)).ConfigureAwait(true);
        _ = await _autoAssign!.TryAutoAssignAsync(organizationA, await this.NewConversationAsync(organizationA, accountA, "rls").ConfigureAwait(true), new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [agent] }).ConfigureAwait(true);

        foreach (string table in new[] { "omni_routing_settings", "omni_routing_agent", "omni_routing_cycle", "omni_agent_status" })
        {
            Assert.True(await this.CountAsRuntimeAsync(organizationA, organizationA, table).ConfigureAwait(true) > 0, table);
            Assert.Equal(0, await this.CountAsRuntimeAsync(organizationB, organizationA, table).ConfigureAwait(true));
        }

        // Organization B reads defaults and an empty pool for organization A's account.
        Assert.Equal(RoutingMode.Manual, (await _routingSettings!.GetSettingsAsync(organizationB, accountA).ConfigureAwait(true)).Mode);
        Assert.Empty(await _routingSettings.GetAgentsAsync(organizationB, accountA).ConfigureAwait(true));
        Assert.Empty(await _queue!.ListQueuedConversationsAsync(organizationB, accountB, 10).ConfigureAwait(true));
        Assert.Null((await _autoAssign.TryAutoAssignAsync(organizationB, Guid.CreateVersion7(), new AutoAssignRequest { Mode = RoutingMode.RoundRobin, Candidates = [agent] }).ConfigureAwait(true)).AssignedMemberId);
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

    private async Task ConfigureAsync(OrganizationId organization, Guid account, params Guid[] agents)
    {
        List<RoutingAgent> pool = [];
        for (int i = 0; i < agents.Length; i++)
        {
            pool.Add(new RoutingAgent(agents[i], 1, i));
        }

        _ = await _routingSettings!.SaveSettingsAsync(
            organization,
            new RoutingSettings { ChannelAccountId = account, Mode = RoutingMode.RoundRobin },
            pool,
            resetCycle: true,
            MemberId.NewVersion7()).ConfigureAwait(false);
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
