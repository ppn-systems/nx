// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Exact round-trip counts of the routing sweep: settings, pool, availability and member statuses are read once per pass.</summary>
public sealed class RoutingSweepSnapshotTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000e901"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000e900"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000e921");
    private static readonly WorkingDay[] s_mondayOnly = [new WorkingDay(1, 9 * 60, 17 * 60)];

    [Fact]
    public async Task Drain_TenAvailableAgents_HundredQueued_ReadsEverythingOnce()
    {
        Env env = await Env.CreateAsync(10).ConfigureAwait(true);
        env.SeedQueued(100);

        Assert.Equal(100, await env.Engine.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal(1, env.Settings.GetSettingsCalls);
        Assert.Equal(1, env.Settings.GetAgentsCalls);
        Assert.Equal(1, env.Availability.ListAvailabilityCalls);
        Assert.Equal(1, env.Members.StatusBatchCalls);
        Assert.Equal(0, env.Members.GetMemberCalls);
        Assert.Equal(0, env.Availability.GetLoadsCalls);
        Assert.Equal(100, env.Conversations.GetConversationCalls);
    }

    [Fact]
    public async Task Drain_CapTwo_ThreeAgents_TwentyQueued_ReadsLoadsPerConversation()
    {
        Env env = await Env.CreateAsync(3, settings => settings with { MaxUnrepliedPerAgent = 2 }).ConfigureAwait(true);
        env.SeedQueued(20);

        Assert.Equal(6, await env.Engine.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal(20, env.Availability.GetLoadsCalls);
        Assert.Equal(1, env.Members.StatusBatchCalls);
        Assert.Equal(1, env.Settings.GetSettingsCalls);
        Assert.Equal(1, env.Settings.GetAgentsCalls);
    }

    [Fact]
    public async Task Drain_OnlineOnly_NobodyOnline_FiftyQueued_ReadsOnceAndSkipsTheRest()
    {
        Env env = await Env.CreateAsync(3, settings => settings with { OnlinePolicy = OnlinePolicy.OnlineOnly }).ConfigureAwait(true);
        env.SeedQueued(50);

        Assert.Equal(0, await env.Engine.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal(1, env.Settings.GetSettingsCalls);
        Assert.Equal(1, env.Settings.GetAgentsCalls);
        Assert.Equal(1, env.Availability.ListAvailabilityCalls);
        Assert.Equal(1, env.Members.StatusBatchCalls);
        Assert.Equal(0, env.Availability.GetLoadsCalls);
        Assert.Equal(0, env.Members.GetMemberCalls);

        env.Presence.SetOnline(env.Agents[1]);
        Assert.Equal(50, await env.Engine.DrainQueueAsync(s_organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Drain_AllAgentsAway_WithoutReturningCustomerKeeping_ReadsNoMemberStatus()
    {
        Env env = await Env.CreateAsync(3, settings => settings with { KeepReturningCustomerAgent = false }).ConfigureAwait(true);
        foreach (MemberId agent in env.Agents)
        {
            await env.Routing.SetAvailabilityAsync(s_organization, agent, AgentAvailability.Away, s_admin).ConfigureAwait(true);
        }

        env.SeedQueued(10);

        Assert.Equal(0, await env.Engine.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal(0, env.Members.StatusBatchCalls);
        Assert.Equal(0, env.Members.GetMemberCalls);
    }

    [Fact]
    public async Task Drain_ReturningCustomer_StaysWithAnAwayButActiveAgent_AfterOneStatusBatch()
    {
        Env env = await Env.CreateAsync(2).ConfigureAwait(true);
        foreach (MemberId agent in env.Agents)
        {
            await env.Routing.SetAvailabilityAsync(s_organization, agent, AgentAvailability.Away, s_admin).ConfigureAwait(true);
        }

        Guid returning = env.SeedConversation([env.Agents[0].Value]);
        env.SeedQueued(5);

        Assert.Equal(1, await env.Engine.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([env.Agents[0].Value], (await env.Store.GetConversationAsync(s_organization, returning).ConfigureAwait(true))!.AssigneeMemberIds);
        Assert.Equal(1, env.Members.StatusBatchCalls);
    }

    [Fact]
    public async Task Drain_OffHoursQueuePolicy_ReadsNoStatusesAndNoAvailability()
    {
        Env env = await Env.CreateAsync(
            3,
            settings => settings with { UseWorkingHours = true, WorkingDays = s_mondayOnly, OffHoursPolicy = OffHoursPolicy.Queue }).ConfigureAwait(true);
        env.SeedQueued(10);

        Assert.Equal(0, await env.Engine.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal(0, env.Members.StatusBatchCalls);
        Assert.Equal(0, env.Availability.ListAvailabilityCalls);
        Assert.Equal(1, env.Settings.GetSettingsCalls);
        Assert.Equal(1, env.Settings.GetAgentsCalls);
    }

    [Fact]
    public async Task Escalate_TenCandidatesOnOneAccount_ReadsAccountDataOnce()
    {
        Env env = await Env.CreateAsync(
            10,
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        for (int i = 0; i < 10; i++)
        {
            _ = env.SeedConversation([], assignee: env.Agents[0], waitingSince: env.Time.GetUtcNow().AddMinutes(-30 - i));
        }

        Assert.Equal(10, await env.Engine.EscalateAsync(s_organization).ConfigureAwait(true));

        Assert.Equal(1, env.Settings.GetSettingsCalls);
        Assert.Equal(1, env.Settings.GetAgentsCalls);
        Assert.Equal(1, env.Availability.ListAvailabilityCalls);
        Assert.Equal(1, env.Members.StatusBatchCalls);
    }

    [Fact]
    public async Task Escalate_TenCandidatesOnOneAccount_ReadsNoConversationPerCandidate()
    {
        Env env = await Env.CreateAsync(
            10,
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        for (int i = 0; i < 10; i++)
        {
            _ = env.SeedConversation([], assignee: env.Agents[0], waitingSince: env.Time.GetUtcNow().AddMinutes(-30 - i));
        }

        Assert.Equal(10, await env.Engine.EscalateAsync(s_organization).ConfigureAwait(true));

        Assert.Equal(0, env.Conversations.GetConversationCalls);
    }

    [Fact]
    public async Task Escalate_AssigneeAlreadyOnCandidate_IsNeverChosenAgain()
    {
        Env env = await Env.CreateAsync(
            3,
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        Guid conversation = env.SeedConversation([], assignee: env.Agents[0], waitingSince: env.Time.GetUtcNow().AddMinutes(-30));

        Assert.Equal(1, await env.Engine.EscalateAsync(s_organization).ConfigureAwait(true));

        ConversationRecord? updated = await env.Store.GetConversationAsync(s_organization, conversation).ConfigureAwait(true);
        Assert.NotNull(updated);
        Assert.Equal(2, updated.AssigneeMemberIds.Count);
        Assert.Equal(env.Agents[0].Value, updated.AssigneeMemberIds[0]);
        Assert.Contains(updated.AssigneeMemberIds[1], new[] { env.Agents[1].Value, env.Agents[2].Value });

        (Guid callConversation, Guid[] callCandidates) = Assert.Single(env.AutoAssign.EscalateCalls);
        Assert.Equal(conversation, callConversation);
        Assert.DoesNotContain(env.Agents[0].Value, callCandidates);
        Assert.Equal(Sorted(env.Agents[1].Value, env.Agents[2].Value), (Guid[])[.. callCandidates.OrderBy(static g => g)]);
    }

    [Fact]
    public async Task Escalate_TwoAssigneesOnCandidate_BothExcludedFromCandidates()
    {
        Env env = await Env.CreateAsync(
            3,
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        Guid conversation = env.SeedConversation(
            [],
            waitingSince: env.Time.GetUtcNow().AddMinutes(-30),
            assignees: [env.Agents[0].Value, env.Agents[1].Value]);

        Assert.Equal(1, await env.Engine.EscalateAsync(s_organization).ConfigureAwait(true));

        (Guid callConversation, Guid[] callCandidates) = Assert.Single(env.AutoAssign.EscalateCalls);
        Assert.Equal(conversation, callConversation);
        Assert.Equal((Guid[])[env.Agents[2].Value], callCandidates);
        ConversationRecord? updated = await env.Store.GetConversationAsync(s_organization, conversation).ConfigureAwait(true);
        Assert.NotNull(updated);
        Assert.Equal([env.Agents[0].Value, env.Agents[1].Value, env.Agents[2].Value], updated.AssigneeMemberIds);
    }

    [Fact]
    public async Task Escalate_OnlyEligibleAgentIsTheAssignee_NeverCallsTheStore()
    {
        Env env = await Env.CreateAsync(
            1,
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        Guid conversation = env.SeedConversation([], assignee: env.Agents[0], waitingSince: env.Time.GetUtcNow().AddMinutes(-30));

        Assert.Equal(0, await env.Engine.EscalateAsync(s_organization).ConfigureAwait(true));

        Assert.Empty(env.AutoAssign.EscalateCalls);
        ConversationRecord? updated = await env.Store.GetConversationAsync(s_organization, conversation).ConfigureAwait(true);
        Assert.NotNull(updated);
        Assert.Equal([env.Agents[0].Value], updated.AssigneeMemberIds);
    }

    [Fact]
    public async Task Escalate_AssigneeIsExcludedBeforeTheLoadCapIsRead()
    {
        Env env = await Env.CreateAsync(
            3,
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1, MaxUnrepliedPerAgent = 2 }).ConfigureAwait(true);
        _ = env.SeedConversation([], assignee: env.Agents[0], waitingSince: env.Time.GetUtcNow().AddMinutes(-30));

        _ = await env.Engine.EscalateAsync(s_organization).ConfigureAwait(true);

        Assert.Equal(1, env.Availability.GetLoadsCalls);
        Assert.Equal(Sorted(env.Agents[1].Value, env.Agents[2].Value), (Guid[])[.. env.Availability.LastLoadMemberIds.OrderBy(static g => g)]);
        (Guid callConversation, Guid[] callCandidates) = Assert.Single(env.AutoAssign.EscalateCalls);
        Assert.Equal(Sorted(env.Agents[1].Value, env.Agents[2].Value), (Guid[])[.. callCandidates.OrderBy(static g => g)]);
    }

    [Fact]
    public async Task RouteConversation_One_ReadsAccountDataOnceWithoutPerAgentMemberReads()
    {
        Env env = await Env.CreateAsync(5).ConfigureAwait(true);
        Guid conversation = env.SeedConversation([]);

        _ = Assert.NotNull(await env.Engine.RouteConversationAsync(s_organization, conversation).ConfigureAwait(true));

        Assert.Equal(1, env.Settings.GetSettingsCalls);
        Assert.Equal(1, env.Settings.GetAgentsCalls);
        Assert.Equal(1, env.Availability.ListAvailabilityCalls);
        Assert.Equal(1, env.Members.StatusBatchCalls);
        Assert.Equal(0, env.Members.GetMemberCalls);
    }

    [Fact]
    public async Task ListAvailability_FiveAccounts_ReadsAllPoolsInOneStatement_ZeroAccounts_ReadsNone()
    {
        Env env = await Env.CreateAsync(4).ConfigureAwait(true);
        Guid[] more = [Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7()];
        foreach (Guid account in more)
        {
            env.SeedAccount(account);
        }

        // Pools: account 1 = agents 0,1; account 2 = empty; account 3 = agents 1,2; account 4 = agent 3; account 5 = empty.
        await env.SavePoolAsync(s_account, [env.Agents[0], env.Agents[1]]).ConfigureAwait(true);
        await env.SavePoolAsync(more[0], []).ConfigureAwait(true);
        await env.SavePoolAsync(more[1], [env.Agents[1], env.Agents[2]]).ConfigureAwait(true);
        await env.SavePoolAsync(more[2], [env.Agents[3]]).ConfigureAwait(true);
        await env.SavePoolAsync(more[3], []).ConfigureAwait(true);
        await env.Routing.SetAvailabilityAsync(s_organization, env.Agents[0], AgentAvailability.Away, s_admin).ConfigureAwait(true);

        AgentAvailabilityResult result = await env.Service.ListAvailabilityAsync(Env.AdminCtx).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(0, env.Settings.GetAgentsCalls);
        Assert.Equal(1, env.Settings.PoolMemberIdCalls);
        List<Guid> expectedIds = [.. new[] { s_admin.Value, env.Agents[0].Value, env.Agents[1].Value, env.Agents[2].Value, env.Agents[3].Value }.OrderBy(static g => g)];
        List<Guid> actualIds = [.. result.Agents.Select(static a => a.MemberId)];
        Assert.Equal(expectedIds, actualIds);
        Assert.Equal(AgentAvailability.Away, result.Agents.Single(a => a.MemberId == env.Agents[0].Value).Availability);

        Env empty = await Env.CreateAsync(0, seedAccount: false).ConfigureAwait(true);
        AgentAvailabilityResult none = await empty.Service.ListAvailabilityAsync(Env.AdminCtx).ConfigureAwait(true);
        Assert.Equal(0, empty.Settings.PoolMemberIdCalls);
        Assert.Equal([new AgentAvailabilityRow(s_admin.Value, AgentAvailability.Available, false, 0)], none.Agents);
    }

    private static Guid[] Sorted(params Guid[] ids) => [.. ids.OrderBy(static g => g)];

    private sealed class Env
    {
        private readonly InMemoryIdentityStore _identity = new();
        private int _tick;

        private Env()
        {
            this.Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
            this.Store = new InMemoryOmnichannelStore();
            this.Routing = new InMemoryRoutingStore(this.Store, this.Time);
            this.Settings = new CountingRoutingSettings(this.Routing);
            this.Availability = new CountingAvailability(this.Routing);
            this.Members = new CountingMemberDirectory(_identity);
            this.Presence = new FakePresence();
            ILogger<RoutingService> logger = NullLogger<RoutingService>.Instance;
            RecordingOmnichannelRealtimeNotifier realtime = new();
            RoutingEventPublisher events = new(this.Store, realtime, realtime, logger);
            this.Conversations = new CountingConversations(this.Store);
            this.AutoAssign = new RecordingAutoAssign(this.Routing);
            this.Engine = new RoutingEngine(this.Conversations, this.Settings, this.Availability, this.AutoAssign, this.Routing, this.Members, this.Presence, events, this.Time, logger);
            this.Service = new AgentAvailabilityService(this.Store, this.Settings, this.Availability, this.Members, this.Presence, this.Engine, new RoutingAccessGuard(this.Members), events);
        }

        public static RequestContext AdminCtx
            => new()
            {
                OrganizationId = s_organization,
                MemberId = s_admin,
                ConnectionKey = 1,
                Permissions = EffectivePermissionSet.FromDefinitions(
                [
                    new OrganizationRoleDefinition
                    {
                        OrganizationId = s_organization,
                        Id = RoleId.NewVersion7(),
                        Slug = "test",
                        DisplayName = "Test",
                        Priority = 10,
                        AuthorityTier = PermissionLevel.USER,
                        IsSystem = false,
                        Permissions = [Permissions.OmnichannelConversationRead],
                        Inherits = [],
                        CreatedAt = DateTimeOffset.UnixEpoch,
                    },
                ]),
            };

        public FakeTimeProvider Time { get; }

        public InMemoryOmnichannelStore Store { get; }

        public InMemoryRoutingStore Routing { get; }

        public CountingConversations Conversations { get; }

        public CountingRoutingSettings Settings { get; }

        public CountingAvailability Availability { get; }

        public CountingMemberDirectory Members { get; }

        public FakePresence Presence { get; }

        public RecordingAutoAssign AutoAssign { get; }

        public RoutingEngine Engine { get; }

        public AgentAvailabilityService Service { get; }

        public List<MemberId> Agents { get; } = [];

        public static async Task<Env> CreateAsync(int agents, Func<RoutingSettings, RoutingSettings>? customize = null, bool seedAccount = true)
        {
            Env env = new();
            await env.SeedMemberAsync(s_admin).ConfigureAwait(false);
            for (int i = 0; i < agents; i++)
            {
                MemberId id = MemberId.NewVersion7();
                await env.SeedMemberAsync(id).ConfigureAwait(false);
                env.Agents.Add(id);
            }

            if (seedAccount)
            {
                env.SeedAccount(s_account);
                RoutingSettings settings = new() { ChannelAccountId = s_account, Mode = RoutingMode.RoundRobin, OnlinePolicy = OnlinePolicy.IgnoreOnline };
                _ = await env.Routing.SaveSettingsAsync(
                    s_organization,
                    customize is null ? settings : customize(settings),
                    [.. env.Agents.Select(static (m, i) => new RoutingAgent(m.Value, 1, i))],
                    resetCycle: true,
                    s_admin).ConfigureAwait(false);
            }

            return env;
        }

        public async Task SavePoolAsync(Guid account, IReadOnlyList<MemberId> members)
            => _ = await this.Routing.SaveSettingsAsync(
                s_organization,
                new RoutingSettings { ChannelAccountId = account, Mode = RoutingMode.Manual },
                [.. members.Select(static (m, i) => new RoutingAgent(m.Value, 1, i))],
                resetCycle: true,
                s_admin).ConfigureAwait(false);

        public void SeedQueued(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _ = this.SeedConversation([]);
            }
        }

        public Guid SeedConversation(IReadOnlyList<Guid> previous, MemberId? assignee = null, DateTimeOffset? waitingSince = null, IReadOnlyList<Guid>? assignees = null)
        {
            Guid id = Guid.CreateVersion7();
            _tick++;
            DateTimeOffset waiting = waitingSince ?? this.Time.GetUtcNow().AddHours(-1).AddSeconds(_tick);
            this.Store.SeedConversation(
                new ConversationRecord
                {
                    OrganizationId = s_organization,
                    Id = id,
                    ChannelAccountId = s_account,
                    ContactId = Guid.CreateVersion7(),
                    ProviderThreadId = "thread-" + id.ToString("N"),
                    State = ConversationState.Open,
                    AssigneeMemberIds = assignees ?? (assignee is { } a ? [a.Value] : []),
                    PreviousAssigneeMemberIds = previous,
                    WaitingSince = waiting,
                    CreatedAt = this.Time.GetUtcNow(),
                    UpdatedAt = this.Time.GetUtcNow(),
                },
                "Khách");
            _ = this.Store.SeedInboundMessage(s_organization, id, "hello", waiting);
            return id;
        }

        public void SeedAccount(Guid account)
            => this.Store.SeedAccount(new ChannelAccountRecord
            {
                OrganizationId = s_organization,
                Id = account,
                Kind = ChannelKind.ZaloPersonal,
                DisplayName = "Shop",
                State = ChannelAccountState.Active,
                CreatedByMemberId = s_admin,
                CreatedAt = this.Time.GetUtcNow(),
                UpdatedAt = this.Time.GetUtcNow(),
            });

        private Task SeedMemberAsync(MemberId member)
            => _identity.CreateProvisionedMemberAsync(
                s_organization,
                new MemberRecord
                {
                    OrganizationId = s_organization,
                    Id = member,
                    DisplayName = "Member",
                    EmailNormalized = $"{member.Value:N}@example.test",
                    PasswordHash = "unused",
                    Role = OrganizationRole.Member,
                    Status = MemberStatus.Active,
                    CreatedAt = this.Time.GetUtcNow(),
                },
                [],
                new AuditLogEntry
                {
                    OrganizationId = s_organization,
                    Id = Guid.CreateVersion7(),
                    ActorMemberId = member,
                    TargetMemberId = member,
                    Action = AuditAction.MemberProvisioned,
                    CreatedAt = this.Time.GetUtcNow(),
                });
    }

    private sealed class CountingConversations : IConversationStore
    {
        private readonly InMemoryOmnichannelStore _inner;

        public CountingConversations(InMemoryOmnichannelStore inner) => _inner = inner;

        public int GetConversationCalls { get; private set; }

        public Task<ConversationRecord?> GetConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
        {
            this.GetConversationCalls++;
            return _inner.GetConversationAsync(organizationId, conversationId, ct);
        }

        public Task<RoutedConversation?> GetRoutedConversationAsync(OrganizationId organizationId, Guid conversationId, CancellationToken ct = default)
            => _inner.GetRoutedConversationAsync(organizationId, conversationId, ct);

        public Task<IReadOnlyList<ConversationSummary>> ListConversationsForMemberAsync(OrganizationId organizationId, MemberId memberId, int limit, bool applyVisibility = false, CancellationToken ct = default)
            => _inner.ListConversationsForMemberAsync(organizationId, memberId, limit, applyVisibility, ct);

        public Task<ConversationSummary?> GetConversationSummaryAsync(OrganizationId organizationId, MemberId memberId, Guid conversationId, CancellationToken ct = default)
            => _inner.GetConversationSummaryAsync(organizationId, memberId, conversationId, ct);

        public Task<long?> MarkConversationReadAsync(OrganizationId organizationId, Guid conversationId, MemberId memberId, long upToSeq, CancellationToken ct = default)
            => _inner.MarkConversationReadAsync(organizationId, conversationId, memberId, upToSeq, ct);

        public Task<IReadOnlyList<Guid>?> SetConversationAssigneesAsync(OrganizationId organizationId, Guid conversationId, IReadOnlyList<Guid> assigneeMemberIds, MemberId actingMemberId, CancellationToken ct = default)
            => _inner.SetConversationAssigneesAsync(organizationId, conversationId, assigneeMemberIds, actingMemberId, ct);
    }

    private sealed class CountingRoutingSettings : IRoutingSettingsStore
    {
        private readonly InMemoryRoutingStore _inner;

        public CountingRoutingSettings(InMemoryRoutingStore inner) => _inner = inner;

        public int GetSettingsCalls { get; private set; }

        public int GetAgentsCalls { get; private set; }

        public int PoolMemberIdCalls { get; private set; }

        public Task<RoutingSettings> GetSettingsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
        {
            this.GetSettingsCalls++;
            return _inner.GetSettingsAsync(organizationId, channelAccountId, ct);
        }

        public Task<IReadOnlyList<RoutingAgent>> GetAgentsAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
        {
            this.GetAgentsCalls++;
            return _inner.GetAgentsAsync(organizationId, channelAccountId, ct);
        }

        public Task<IReadOnlyList<Guid>> ListPoolMemberIdsAsync(OrganizationId organizationId, IReadOnlyList<Guid> channelAccountIds, CancellationToken ct = default)
        {
            this.PoolMemberIdCalls++;
            return _inner.ListPoolMemberIdsAsync(organizationId, channelAccountIds, ct);
        }

        public Task<RoutingSettings?> SaveSettingsAsync(
            OrganizationId organizationId,
            RoutingSettings settings,
            IReadOnlyList<RoutingAgent> agents,
            bool resetCycle,
            MemberId updatedBy,
            CancellationToken ct = default)
            => _inner.SaveSettingsAsync(organizationId, settings, agents, resetCycle, updatedBy, ct);

        public Task ResetCycleAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct = default)
            => _inner.ResetCycleAsync(organizationId, channelAccountId, ct);
    }

    private sealed class CountingAvailability : IAgentAvailabilityStore
    {
        private readonly InMemoryRoutingStore _inner;

        public CountingAvailability(InMemoryRoutingStore inner) => _inner = inner;

        public int ListAvailabilityCalls { get; private set; }

        public int GetLoadsCalls { get; private set; }

        public Guid[] LastLoadMemberIds { get; private set; } = [];

        public Task<AgentAvailability> GetAvailabilityAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
            => _inner.GetAvailabilityAsync(organizationId, memberId, ct);

        public Task SetAvailabilityAsync(OrganizationId organizationId, MemberId memberId, AgentAvailability availability, MemberId updatedBy, AuditLogEntry? audit = null, CancellationToken ct = default)
            => _inner.SetAvailabilityAsync(organizationId, memberId, availability, updatedBy, audit, ct);

        public Task<IReadOnlyList<AgentStatus>> ListAvailabilityAsync(OrganizationId organizationId, CancellationToken ct = default)
        {
            this.ListAvailabilityCalls++;
            return _inner.ListAvailabilityAsync(organizationId, ct);
        }

        public Task<IReadOnlyList<AgentLoad>> GetLoadsAsync(OrganizationId organizationId, IReadOnlyList<Guid> memberIds, CancellationToken ct = default)
        {
            this.GetLoadsCalls++;
            this.LastLoadMemberIds = [.. memberIds];
            return _inner.GetLoadsAsync(organizationId, memberIds, ct);
        }
    }

    private sealed class RecordingAutoAssign : IAutoAssignStore
    {
        private readonly InMemoryRoutingStore _inner;

        public RecordingAutoAssign(InMemoryRoutingStore inner) => _inner = inner;

        public List<(Guid ConversationId, Guid[] Candidates)> EscalateCalls { get; } = [];

        public Task<AutoAssignResult> TryAutoAssignAsync(OrganizationId organizationId, Guid conversationId, AutoAssignRequest request, CancellationToken ct = default)
            => _inner.TryAutoAssignAsync(organizationId, conversationId, request, ct);

        public Task<AutoAssignResult> TryEscalateAsync(OrganizationId organizationId, Guid conversationId, AutoAssignRequest request, CancellationToken ct = default)
        {
            this.EscalateCalls.Add((conversationId, [.. request.Candidates]));
            return _inner.TryEscalateAsync(organizationId, conversationId, request, ct);
        }
    }

    private sealed class CountingMemberDirectory : IMemberDirectoryReader
    {
        private readonly IMemberDirectoryReader _inner;

        public CountingMemberDirectory(IMemberDirectoryReader inner) => _inner = inner;

        public int GetMemberCalls { get; private set; }

        public int StatusBatchCalls { get; private set; }

        public Task<MemberRecord?> FindMemberByEmailAsync(OrganizationId organizationId, string normalizedEmail, CancellationToken ct = default)
            => _inner.FindMemberByEmailAsync(organizationId, normalizedEmail, ct);

        public Task<MemberRecord?> GetMemberAsync(OrganizationId organizationId, MemberId memberId, CancellationToken ct = default)
        {
            // The caller gate of the facade reads one member; the engine itself must read none (asserted via the sweep counts).
            this.GetMemberCalls++;
            return _inner.GetMemberAsync(organizationId, memberId, ct);
        }

        public Task<IReadOnlyDictionary<MemberId, MemberStatus>> GetMemberStatusesAsync(OrganizationId organizationId, IReadOnlyList<MemberId> memberIds, CancellationToken ct = default)
        {
            this.StatusBatchCalls++;
            return _inner.GetMemberStatusesAsync(organizationId, memberIds, ct);
        }

        public Task<IReadOnlyList<AdminMemberRow>> ListMembersForAdminAsync(OrganizationId organizationId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => _inner.ListMembersForAdminAsync(organizationId, nowUtc, ct);

        public Task<IReadOnlyList<MemberSearchRow>> SearchActiveMembersAsync(OrganizationId organizationId, string text, MemberSearchCursor? after, int limit, CancellationToken ct = default)
            => _inner.SearchActiveMembersAsync(organizationId, text, after, limit, ct);

    }

    private sealed class FakePresence : IAgentPresence
    {
        private readonly HashSet<MemberId> _online = [];

        public void SetOnline(MemberId member) => _ = _online.Add(member);

        public bool IsOnline(OrganizationId organizationId, MemberId memberId) => _online.Contains(memberId);
    }
}
