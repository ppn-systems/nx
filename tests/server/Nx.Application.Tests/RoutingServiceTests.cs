// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel;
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

public sealed class RoutingServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000e001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000e100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000e101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000e102"));
    private static readonly MemberId s_a3 = new(Guid.Parse("01930000-0000-7000-8000-00000000e103"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000e104"));
    private static readonly MemberId s_invited = new(Guid.Parse("01930000-0000-7000-8000-00000000e105"));
    private static readonly MemberId s_disabledToo = new(Guid.Parse("01930000-0000-7000-8000-00000000e106"));
    private static readonly MemberId s_foreign = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000e201");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly FakePresence _presence = new();

    private RoutingService? _service;
    private OmnichannelService? _inbox;

    public RoutingServiceTests() => _routing = new InMemoryRoutingStore(_store, _time);

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelChannelAccountManage, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelConversationAssign);

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationHandle, Permissions.OmnichannelNoteWrite);

    [Fact]
    public async Task EveryRequest_WithoutPermissions_IsForbidden()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext none = Ctx(s_a1);
        RequestContext readOnly = Ctx(s_a1, Permissions.OmnichannelConversationRead);
        SetRoutingSettingsCommand command = this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_a1.Value, 1, 0)]);

        Assert.Equal(OpStatus.Forbidden, (await service.GetSettingsAsync(readOnly, s_account).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.SetSettingsAsync(readOnly, command).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.ResetCycleAsync(readOnly, s_account).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, (await service.ListAvailabilityAsync(none).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, await service.SetAvailabilityAsync(none, Guid.Empty, AgentAvailability.Away).ConfigureAwait(true));

        Assert.Empty(_realtime.RoutingSettingsChanges);
        Assert.Empty(_realtime.AvailabilityChanges);
    }

    [Fact]
    public async Task SetSettings_ValidatesAgentsWeightsAndHours()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_a1.Value, 0, 0)])).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_a1.Value, 101, 0)])).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_a1.Value, 1, 0), new RoutingAgent(s_a1.Value, 1, 1)])).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [.. Enumerable.Range(0, 201).Select(i => new RoutingAgent(Guid.CreateVersion7(), 1, i))])).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [], settings => settings with { WorkingDays = [new WorkingDay(7, 0, 60)] })).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [], settings => settings with { WorkingDays = [new WorkingDay(1, 0, 1441)] })).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [], settings => settings with { UtcOffsetMinutes = 841 })).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [], settings => settings with { UtcOffsetMinutes = -721 })).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_disabled.Value, 1, 0)])).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_foreign.Value, 1, 0)])).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_a1.Value, 5, 0)])).ConfigureAwait(true));
        RoutingSettingsResult read = await service.GetSettingsAsync(AdminCtx, s_account).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, read.Status);
        Assert.Equal(RoutingMode.RoundRobin, read.Settings.Mode);
        Assert.Equal(5, Assert.Single(read.Agents).Weight);
        _ = Assert.Single(_realtime.RoutingSettingsChanges);
    }

    [Theory]
    [InlineData(MemberStatus.Disabled)]
    [InlineData(MemberStatus.Invited)]
    public async Task SetSettings_PresentInactiveAgent_IsKeptWithTheSentValuesBesideAnAddition(MemberStatus status)
    {
        MemberId stale = status == MemberStatus.Invited ? s_invited : s_disabled;
        RoutingService service = await this.CreateWithPoolAsync(s_a1, stale).ConfigureAwait(true);
        RoutingAgent[] sent = [new(stale.Value, 7, 0), new(s_a1.Value, 2, 1), new(s_a2.Value, 3, 2)];

        Assert.Equal(OpStatus.Ok, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, sent)).ConfigureAwait(true));

        Assert.Equal(sent, await _routing.GetAgentsAsync(s_organization, s_account).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetSettings_TwoInactiveAgentsWithOneRemoved_KeepsOnlyTheOneSent()
    {
        RoutingService service = await this.CreateWithPoolAsync(s_disabled, s_disabledToo).ConfigureAwait(true);
        RoutingAgent[] sent = [new(s_disabled.Value, 4, 0)];

        Assert.Equal(OpStatus.Ok, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, sent)).ConfigureAwait(true));

        Assert.Equal(sent, await _routing.GetAgentsAsync(s_organization, s_account).ConfigureAwait(true));
    }

    [Fact]
    public async Task SetSettings_OnlyPresentInactiveAgents_AreSaved()
    {
        RoutingService service = await this.CreateWithPoolAsync(s_disabled, s_disabledToo).ConfigureAwait(true);
        RoutingAgent[] sent = [new(s_disabled.Value, 4, 0), new(s_disabledToo.Value, 5, 1)];

        Assert.Equal(OpStatus.Ok, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.LoadBalanced, sent)).ConfigureAwait(true));

        Assert.Equal(sent, await _routing.GetAgentsAsync(s_organization, s_account).ConfigureAwait(true));
        Assert.Equal(RoutingMode.LoadBalanced, (await _routing.GetSettingsAsync(s_organization, s_account).ConfigureAwait(true)).Mode);
    }

    [Fact]
    public async Task SetSettings_BesideAPresentInactiveAgent_StillRefusesEveryOtherTarget()
    {
        RoutingService service = await this.CreateWithPoolAsync(s_disabled).ConfigureAwait(true);
        RoutingSettings elsewhere = RoutingSettings.CreateDefault(Guid.CreateVersion7());
        _ = await _routing.SaveSettingsAsync(s_organization, elsewhere, [new RoutingAgent(s_disabledToo.Value, 1, 0)], false, s_admin).ConfigureAwait(true);
        IReadOnlyList<RoutingAgent> before = await _routing.GetAgentsAsync(s_organization, s_account).ConfigureAwait(true);
        async Task<OpStatus> AddAsync(Guid member) => await service
            .SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_disabled.Value, 9, 0), new RoutingAgent(member, 1, 1)]))
            .ConfigureAwait(true);

        // Present in the pool of another account only, so new to this one.
        Assert.Equal(OpStatus.Invalid, await AddAsync(s_disabledToo.Value).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await AddAsync(Guid.CreateVersion7()).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await AddAsync(s_foreign.Value).ConfigureAwait(true));

        Assert.Equal(before, await _routing.GetAgentsAsync(s_organization, s_account).ConfigureAwait(true));
        Assert.Empty(_realtime.RoutingSettingsChanges);
    }

    private async Task<RoutingService> CreateWithPoolAsync(params MemberId[] members)
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_invited, MemberStatus.Invited).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_disabledToo, MemberStatus.Disabled).ConfigureAwait(false);
        _ = await _routing
            .SaveSettingsAsync(s_organization, RoutingSettings.CreateDefault(s_account), [.. members.Select(static (m, i) => new RoutingAgent(m.Value, 1, i))], false, s_admin)
            .ConfigureAwait(false);
        return service;
    }

    [Fact]
    public async Task Availability_SelfCannotUnlockOrLock_AdminCan()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(AgentCtx(s_a1), Guid.Empty, AgentAvailability.Away).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(AgentCtx(s_a1), s_a1.Value, AgentAvailability.Available).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.SetAvailabilityAsync(AgentCtx(s_a1), Guid.Empty, AgentAvailability.Locked).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.SetAvailabilityAsync(AgentCtx(s_a1), s_a2.Value, AgentAvailability.Away).ConfigureAwait(true));
        Assert.Equal(OpStatus.Invalid, await service.SetAvailabilityAsync(AgentCtx(s_a1), Guid.Empty, (AgentAvailability)42).ConfigureAwait(true));

        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(AdminCtx, s_a1.Value, AgentAvailability.Locked).ConfigureAwait(true));
        Assert.Equal(OpStatus.Forbidden, await service.SetAvailabilityAsync(AgentCtx(s_a1), Guid.Empty, AgentAvailability.Available).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.SetAvailabilityAsync(AdminCtx, s_a1.Value, AgentAvailability.Available).ConfigureAwait(true));
        Assert.Equal(OpStatus.NotFound, await service.SetAvailabilityAsync(AdminCtx, s_foreign.Value, AgentAvailability.Away).ConfigureAwait(true));

        AgentAvailabilityResult list = await service.ListAvailabilityAsync(AgentCtx(s_a1)).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, list.Status);
        Assert.Contains(list.Agents, row => row.MemberId == s_a1.Value && row.Availability == AgentAvailability.Available);
        Assert.NotEmpty(_realtime.AvailabilityChanges);
    }

    [Fact]
    public async Task RoundRobin_AwayAndLockedAgentsAreSkipped()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1), (s_a3, 1)]).ConfigureAwait(true);
        _ = await service.SetAvailabilityAsync(AgentCtx(s_a1), Guid.Empty, AgentAvailability.Away).ConfigureAwait(true);
        _ = await service.SetAvailabilityAsync(AdminCtx, s_a2.Value, AgentAvailability.Locked).ConfigureAwait(true);

        for (int i = 0; i < 3; i++)
        {
            Guid conversation = this.SeedQueued();
            Assert.Equal(s_a3, await service.RouteConversationAsync(s_organization, conversation).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task OnlineOnly_NobodyOnline_StaysQueuedUntilSomeoneComesOnline()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)], settings => settings with { OnlinePolicy = OnlinePolicy.OnlineOnly }).ConfigureAwait(true);
        Guid conversation = this.SeedQueued();

        Assert.Null(await service.RouteConversationAsync(s_organization, conversation).ConfigureAwait(true));
        Assert.Empty((await this.GetAsync(conversation).ConfigureAwait(true)).AssigneeMemberIds);
        Assert.Equal(0, await service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        _presence.SetOnline(s_a2);
        Assert.Equal(1, await service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a2.Value], (await this.GetAsync(conversation).ConfigureAwait(true)).AssigneeMemberIds);
    }

    [Fact]
    public async Task PreferOnline_UsesOnlineAgentsAndFallsBackToOffline()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)], settings => settings with { OnlinePolicy = OnlinePolicy.PreferOnline }).ConfigureAwait(true);
        _presence.SetOnline(s_a2);

        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));

        _presence.Clear();
        MemberId? fallback = await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true);
        Assert.True(fallback.HasValue);
    }

    [Fact]
    public async Task RoundRobin_Weights321_GiveThreeTwoOneOverSixPicks()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 3), (s_a2, 2), (s_a3, 1)]).ConfigureAwait(true);

        List<Guid> picks = [];
        for (int i = 0; i < 6; i++)
        {
            MemberId? member = await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true);
            picks.Add(member!.Value.Value);
        }

        Assert.Equal(3, picks.Count(p => p == s_a1.Value));
        Assert.Equal(2, picks.Count(p => p == s_a2.Value));
        Assert.Equal(1, picks.Count(p => p == s_a3.Value));
    }

    [Fact]
    public async Task ResetCycle_AppliesNewWeightsImmediately_WithoutResetTheOldCycleFinishesFirst()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));

        // Without a reset the old cycle (a2 still has one unit) finishes before the new weights apply.
        Assert.Equal(OpStatus.Ok, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_a1.Value, 1, 0), new RoutingAgent(s_a2.Value, 3, 1)])).ConfigureAwait(true));
        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));

        // With a reset the new weights apply at once: a fresh cycle starts at the first agent.
        Assert.Equal(OpStatus.Ok, await service.SetSettingsAsync(AdminCtx, this.Command(RoutingMode.RoundRobin, [new RoutingAgent(s_a1.Value, 1, 0), new RoutingAgent(s_a2.Value, 3, 1)], applyNow: true)).ConfigureAwait(true));
        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
        Assert.Equal(OpStatus.Ok, await service.ResetCycleAsync(AdminCtx, s_account).ConfigureAwait(true));
        Assert.Empty(_routing.CycleOf(s_organization, s_account));
        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
    }

    [Fact]
    public async Task LoadBalanced_PicksTheAgentWithTheLowestOpenLoad()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.LoadBalanced, [(s_a1, 1), (s_a2, 1), (s_a3, 1)]).ConfigureAwait(true);
        _ = this.SeedAssigned(s_a1);
        _ = this.SeedAssigned(s_a1);
        _ = this.SeedAssigned(s_a2);

        Assert.Equal(s_a3, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
    }

    [Fact]
    public async Task LoadBalanced_IgnoresAnsweredConversations()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.LoadBalanced, [(s_a1, 1), (s_a2, 1), (s_a3, 1)]).ConfigureAwait(true);
        _ = this.SeedAnswered(s_a1);
        _ = this.SeedAnswered(s_a1);
        _ = this.SeedAnswered(s_a1);
        _ = this.SeedAssigned(s_a2);

        // a1 (answered only) and a3 tie at zero unreplied; pool order picks a1, then a3 is the one never assigned. a2 is never picked.
        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
        Assert.Equal(s_a3, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
    }

    [Fact]
    public async Task LoadBalanced_AgentLoadDropsWhenAnswered()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.LoadBalanced, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid unanswered = this.SeedAssigned(s_a1);

        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));

        _ = await _store.AppendOutboundMessageAsync(s_organization, unanswered, Guid.CreateVersion7(), s_a1, "reply", null, null, false, []).ConfigureAwait(true);

        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListAvailability_ReportsUnrepliedWithoutAnsweredConversations()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.LoadBalanced, [(s_a1, 1)]).ConfigureAwait(true);
        _ = this.SeedAnswered(s_a1);
        _ = this.SeedAssigned(s_a1);

        AgentAvailabilityResult list = await service.ListAvailabilityAsync(AdminCtx).ConfigureAwait(true);

        AgentAvailabilityRow row = Assert.Single(list.Agents, r => r.MemberId == s_a1.Value);
        Assert.Equal(1, row.Unreplied);
    }

    [Fact]
    public async Task UnrepliedCap_WaitingGroups_DoNotKeepACustomerAway()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1)], static s => s with { MaxUnrepliedPerAgent = 1 }).ConfigureAwait(true);
        _ = this.SeedGroup(s_a1);
        _ = this.SeedGroup(s_a1);

        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
    }

    [Fact]
    public async Task LoadBalanced_WaitingGroups_WeighLessThanOneWaitingCustomer()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.LoadBalanced, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        _ = this.SeedAssigned(s_a1);
        _ = this.SeedGroup(s_a2);
        _ = this.SeedGroup(s_a2);

        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListAvailability_WaitingGroups_AreNotUnreplied()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.LoadBalanced, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        _ = this.SeedGroup(s_a1);
        _ = this.SeedAssigned(s_a1);
        _ = this.SeedGroup(s_a2);

        AgentAvailabilityResult list = await service.ListAvailabilityAsync(AdminCtx).ConfigureAwait(true);

        Assert.Equal(1, Assert.Single(list.Agents, r => r.MemberId == s_a1.Value).Unreplied);
        Assert.Equal(0, Assert.Single(list.Agents, r => r.MemberId == s_a2.Value).Unreplied);
        IReadOnlyList<AgentLoad> loads = await _routing.GetLoadsAsync(s_organization, [s_a2.Value]).ConfigureAwait(true);
        Assert.Equal([new AgentLoad(s_a2.Value, 0)], loads);
    }

    [Fact]
    public async Task RoundRobin_IgnoresAnswerState_ForOrdering()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1), (s_a3, 1)]).ConfigureAwait(true);
        _ = this.SeedAssigned(s_a1);
        _ = this.SeedAssigned(s_a1);
        _ = this.SeedAssigned(s_a2);

        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
        Assert.Equal(s_a3, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));
    }

    [Fact]
    public async Task MaxUnreplied_SkipsFullAgents_ButAReturningCustomerStaysWithTheirAgent()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)], settings => settings with { MaxUnrepliedPerAgent = 1 }).ConfigureAwait(true);
        _ = this.SeedAssigned(s_a1);

        // a1 already has one unanswered conversation: the cap skips them.
        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));

        // A returning customer goes back to a1 even though the cap is reached.
        Guid returning = this.SeedQueued(previous: [s_a1.Value]);
        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, returning).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReturningCustomer_LockedPreviousAgentIsNotKept()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        _ = await service.SetAvailabilityAsync(AdminCtx, s_a1.Value, AgentAvailability.Locked).ConfigureAwait(true);

        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, this.SeedQueued(previous: [s_a1.Value])).ConfigureAwait(true));
    }

    [Fact]
    public async Task OffHours_QueuePolicy_MakesNoAssignment_AnywayAssigns()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);

        // 2026-12-18 03:00 UTC is Friday 10:00 in UTC+7; the only working day is Monday.
        WorkingDay[] monday = [new WorkingDay(1, 9 * 60, 17 * 60)];
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1)], settings => settings with { UseWorkingHours = true, WorkingDays = monday, OffHoursPolicy = OffHoursPolicy.Queue }).ConfigureAwait(true);
        Guid queued = this.SeedQueued();
        Assert.Null(await service.RouteConversationAsync(s_organization, queued).ConfigureAwait(true));

        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1)], settings => settings with { UseWorkingHours = true, WorkingDays = monday, OffHoursPolicy = OffHoursPolicy.AssignAnyway }).ConfigureAwait(true);
        Assert.Equal(s_a1, await service.RouteConversationAsync(s_organization, queued).ConfigureAwait(true));
    }

    [Fact]
    public async Task OffHours_OnlineOnlyPolicy_RequiresAnOnlineAgent()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        WorkingDay[] monday = [new WorkingDay(1, 9 * 60, 17 * 60)];
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)], settings => settings with { OnlinePolicy = OnlinePolicy.IgnoreOnline, UseWorkingHours = true, WorkingDays = monday, OffHoursPolicy = OffHoursPolicy.OnlineOnly }).ConfigureAwait(true);
        Guid queued = this.SeedQueued();

        Assert.Null(await service.RouteConversationAsync(s_organization, queued).ConfigureAwait(true));
        _presence.SetOnline(s_a2);
        Assert.Equal(s_a2, await service.RouteConversationAsync(s_organization, queued).ConfigureAwait(true));
    }

    [Fact]
    public async Task ManualMode_NeverAutoAssigns_AndAssignedConversationsAreNotRerouted()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.Manual, [(s_a1, 1)]).ConfigureAwait(true);
        Assert.Null(await service.RouteConversationAsync(s_organization, this.SeedQueued()).ConfigureAwait(true));

        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid assigned = this.SeedAssigned(s_a2);
        Assert.Null(await service.RouteConversationAsync(s_organization, assigned).ConfigureAwait(true));
        Assert.Equal([s_a2.Value], (await this.GetAsync(assigned).ConfigureAwait(true)).AssigneeMemberIds);
    }

    [Theory]
    [InlineData(ConversationState.Open)]
    [InlineData(ConversationState.Resolved)]
    public async Task SelfClaim_PassesTheClaimerAsTheActingMember(ConversationState state)
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.SelfClaim, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid conversation = this.Seed([], [], _time.GetUtcNow(), state);

        AppendMessageResult reply = await _inbox!
            .SendChannelMessageAsync(AgentCtx(s_a1), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "hello", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        // An open conversation is claimed through the auto-assign store, any other one through the assignee write.
        Assert.Equal(OpStatus.Ok, reply.Status);
        Assert.Equal(s_a1, state == ConversationState.Open
            ? new MemberId(_routing.LastAutoAssignRequest!.ActingMemberId.GetValueOrDefault())
            : _store.LastAssigningMemberId);
    }

    [Fact]
    public async Task SelfClaim_FirstReplierBecomesTheAssignee()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.SelfClaim, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid conversation = this.SeedQueued();

        AppendMessageResult first = await _inbox!
            .SendChannelMessageAsync(AgentCtx(s_a1), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "hello", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, first.Status);
        Assert.Equal([s_a1.Value], (await this.GetAsync(conversation).ConfigureAwait(true)).AssigneeMemberIds);

        AppendMessageResult second = await _inbox
            .SendChannelMessageAsync(AgentCtx(s_a2), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "me too", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, second.Status);
        Assert.Null((await this.GetAsync(conversation).ConfigureAwait(true)).WaitingSince);
    }

    [Theory]
    [InlineData(ConversationState.Open)]
    [InlineData(ConversationState.Resolved)]
    public async Task SelfClaim_TellsThoseWhoLostTheUnassignedConversation_Once(ConversationState state)
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.SelfClaim, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid conversation = this.Seed([], [], _time.GetUtcNow(), state);

        for (int i = 0; i < 2; i++)
        {
            AppendMessageResult reply = await _inbox!
                .SendChannelMessageAsync(AgentCtx(s_a1), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "hello", Guid.Empty, Guid.Empty, []))
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, reply.Status);
        }

        Assert.Equal(conversation, Assert.Single(_realtime.Removals).ConversationId);
        Assert.Empty(_realtime.Removals[0].Replaced);
    }

    [Fact]
    public async Task AutoAssignment_TellsThoseWhoLostTheUnassignedConversation()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1)]).ConfigureAwait(true);
        Guid conversation = this.SeedQueued();

        Assert.Equal(1, await service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        (OrganizationId organization, Guid removed, IReadOnlyList<Guid> replaced) = Assert.Single(_realtime.Removals);
        Assert.Equal((s_organization, conversation), (organization, removed));
        Assert.Empty(replaced);
    }

    [Fact]
    public async Task AutoAssignment_TheRemovalFails_TheAssignmentStillSucceeds()
    {
        IConversationRealtimeNotifier failing = Substitute.For<IConversationRealtimeNotifier>();
        _ = failing.PublishConversationRemovedAsync(default, default, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("boom"));
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1)]).ConfigureAwait(true);
        Guid conversation = this.SeedQueued();
        RoutingService failingService = RoutingServiceComposer.Create(_store, _routing, _identity, _realtime, _presence, _time, failing);

        Assert.Equal(1, await failingService.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([s_a1.Value], (await this.GetAsync(conversation).ConfigureAwait(true)).AssigneeMemberIds);
        _ = await failing.ReceivedWithAnyArgs(1).PublishConversationRemovedAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(ChannelAccountState.Connecting)]
    [InlineData(ChannelAccountState.Degraded)]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    [InlineData(ChannelAccountState.Disabled)]
    public async Task SelfClaim_FirstReplyWhileAccountNotActive_IsUnavailable_WithoutClaimOrPublish(ChannelAccountState state)
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.SelfClaim, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid conversation = this.SeedQueued();
        await _store.SetChannelAccountStateAsync(s_organization, s_account, state, "session_expired").ConfigureAwait(true);
        DateTimeOffset? waitingBefore = (await this.GetAsync(conversation).ConfigureAwait(true)).WaitingSince;
        int messagesBefore = _realtime.Messages.Count;
        int conversationsBefore = _realtime.Conversations.Count;

        AppendMessageResult reply = await _inbox!
            .SendChannelMessageAsync(AgentCtx(s_a1), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "hello", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Unavailable, reply.Status);
        Assert.Equal(Guid.Empty, reply.MessageId);
        ConversationRecord after = await this.GetAsync(conversation).ConfigureAwait(true);
        Assert.Empty(after.AssigneeMemberIds);
        _ = Assert.NotNull(after.WaitingSince);
        Assert.Equal(waitingBefore, after.WaitingSince);
        Assert.Empty(_store.OutboundJobs);
        Assert.Equal(messagesBefore, _realtime.Messages.Count);
        Assert.Equal(conversationsBefore, _realtime.Conversations.Count);
    }

    [Fact]
    public async Task SelfClaim_FirstReplyWhileAccountMissing_IsNotFound_WithoutClaimOrPublish()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.SelfClaim, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid conversation = Guid.CreateVersion7();
        Guid missingAccount = Guid.CreateVersion7();
        _ = await _routing.SaveSettingsAsync(
            s_organization,
            RoutingSettings.CreateDefault(missingAccount) with { Mode = RoutingMode.SelfClaim },
            [],
            resetCycle: false,
            s_admin).ConfigureAwait(true);
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = conversation,
                ChannelAccountId = missingAccount,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread-" + conversation.ToString("N"),
                State = ConversationState.Open,
                AssigneeMemberIds = [],
                PreviousAssigneeMemberIds = [],
                WaitingSince = _time.GetUtcNow(),
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            },
            "Khách");
        int messagesBefore = _realtime.Messages.Count;
        int conversationsBefore = _realtime.Conversations.Count;

        AppendMessageResult reply = await _inbox!
            .SendChannelMessageAsync(AgentCtx(s_a1), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "hello", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.NotFound, reply.Status);
        Assert.Empty((await this.GetAsync(conversation).ConfigureAwait(true)).AssigneeMemberIds);
        Assert.Empty(_store.OutboundJobs);
        Assert.Equal(messagesBefore, _realtime.Messages.Count);
        Assert.Equal(conversationsBefore, _realtime.Conversations.Count);
    }

    [Fact]
    public async Task SelfClaim_FirstReplyWithActiveAccount_StillClaimsExactlyOnce()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.SelfClaim, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid conversation = this.SeedQueued();
        int messagesBefore = _realtime.Messages.Count;
        int conversationsBefore = _realtime.Conversations.Count;

        AppendMessageResult reply = await _inbox!
            .SendChannelMessageAsync(AgentCtx(s_a1), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "hello", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, reply.Status);
        Assert.Equal([s_a1.Value], (await this.GetAsync(conversation).ConfigureAwait(true)).AssigneeMemberIds);
        _ = Assert.Single(_store.OutboundJobs);
        Assert.Equal(messagesBefore + 1, _realtime.Messages.Count);
        Assert.True(_realtime.Conversations.Count > conversationsBefore);
    }

    [Fact]
    public async Task SelfClaim_ForbiddenReplyWithInactiveAccount_StaysForbidden()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        Guid conversation = this.SeedQueued();
        await _store.SetChannelAccountStateAsync(s_organization, s_account, ChannelAccountState.NeedsRelogin, "session_expired").ConfigureAwait(true);

        AppendMessageResult reply = await _inbox!
            .SendChannelMessageAsync(AgentCtx(s_a1), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "hello", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, reply.Status);
    }

    [Fact]
    public async Task ManualMode_FirstReplyToAnUnassignedConversation_IsStillForbidden()
    {
        _ = await this.CreateAsync().ConfigureAwait(true);
        Guid conversation = this.SeedQueued();

        AppendMessageResult reply = await _inbox!
            .SendChannelMessageAsync(AgentCtx(s_a1), new SendChannelMessageCommand(conversation, Guid.CreateVersion7(), "hello", Guid.Empty, Guid.Empty, []))
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, reply.Status);
        Assert.Empty((await this.GetAsync(conversation).ConfigureAwait(true)).AssigneeMemberIds);
    }

    [Fact]
    public async Task Visibility_AssignedOnly_HidesForeignAndUnassignedConversations()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.Manual, [(s_a1, 1), (s_a2, 1)], settings => settings with { Visibility = VisibilityMode.AssignedOnly }).ConfigureAwait(true);
        Guid mine = this.SeedAssigned(s_a1);
        Guid theirs = this.SeedAssigned(s_a2);
        Guid unassigned = this.SeedQueued();

        await this.AssertVisibleAsync(AgentCtx(s_a1), [mine], hidden: [theirs, unassigned]).ConfigureAwait(true);
        await this.AssertVisibleAsync(AgentCtx(s_a2), [theirs], hidden: [mine, unassigned]).ConfigureAwait(true);
        await this.AssertVisibleAsync(AdminCtx, [mine, theirs, unassigned], hidden: []).ConfigureAwait(true);
    }

    [Fact]
    public async Task Visibility_AssignedAndUnassigned_ShowsOwnAndUnassigned()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.Manual, [(s_a1, 1), (s_a2, 1)], settings => settings with { Visibility = VisibilityMode.AssignedAndUnassigned }).ConfigureAwait(true);
        Guid mine = this.SeedAssigned(s_a1);
        Guid theirs = this.SeedAssigned(s_a2);
        Guid unassigned = this.SeedQueued();

        await this.AssertVisibleAsync(AgentCtx(s_a1), [mine, unassigned], hidden: [theirs]).ConfigureAwait(true);
    }

    [Fact]
    public async Task Visibility_All_ShowsEverything()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.Manual, [(s_a1, 1)], settings => settings with { Visibility = VisibilityMode.All }).ConfigureAwait(true);
        Guid mine = this.SeedAssigned(s_a1);
        Guid theirs = this.SeedAssigned(s_a2);

        await this.AssertVisibleAsync(AgentCtx(s_a1), [mine, theirs], hidden: []).ConfigureAwait(true);
    }

    [Fact]
    public async Task Escalation_AddsAnExtraAgent_AndKeepsTheOriginalAssignee()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(
            service,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1)],
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        Guid conversation = this.SeedAssigned(s_a1, waitingSince: _time.GetUtcNow().AddMinutes(-30));
        Guid fresh = this.SeedAssigned(s_a1, waitingSince: _time.GetUtcNow().AddMinutes(-2));

        Assert.Equal(1, await service.EscalateAsync(s_organization).ConfigureAwait(true));

        ConversationRecord escalated = await this.GetAsync(conversation).ConfigureAwait(true);
        Assert.Equal([s_a1.Value, s_a2.Value], escalated.AssigneeMemberIds);
        Assert.Equal(1, escalated.EscalationCount);
        _ = Assert.Single((await this.GetAsync(fresh).ConfigureAwait(true)).AssigneeMemberIds);

        // The maximum of extra agents is respected on the next pass.
        Assert.Equal(0, await service.EscalateAsync(s_organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Escalation_ReadByAnAssignee_IsNotEscalated()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        await this.ConfigureAsync(service, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)], settings => settings with { EscalateUnreadAfterMinutes = 10 }).ConfigureAwait(true);
        Guid conversation = this.SeedAssigned(s_a1, waitingSince: _time.GetUtcNow().AddMinutes(-30));
        _ = await _store.MarkConversationReadAsync(s_organization, conversation, s_a1, long.MaxValue).ConfigureAwait(true);

        Assert.Equal(0, await service.EscalateAsync(s_organization).ConfigureAwait(true));
    }

    [Fact]
    public async Task OtherOrganization_CannotBeConfiguredOrRouted()
    {
        RoutingService service = await this.CreateAsync().ConfigureAwait(true);
        RequestContext foreignAdmin = Ctx(s_foreign, Permissions.OmnichannelChannelAccountManage, Permissions.OmnichannelConversationRead);

        Assert.Equal(OpStatus.NotFound, (await service.GetSettingsAsync(foreignAdmin, s_account).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.NotFound, await service.ResetCycleAsync(foreignAdmin, s_account).ConfigureAwait(true));
        Assert.Null(await service.RouteConversationAsync(s_otherOrganization, this.SeedQueued()).ConfigureAwait(true));
    }

    private static RequestContext Ctx(MemberId member, params string[] permissions)
    {
        OrganizationId organization = member == s_foreign ? s_otherOrganization : s_organization;
        return new RequestContext
        {
            OrganizationId = organization,
            MemberId = member,
            ConnectionKey = 1,
            Permissions = EffectivePermissionSet.FromDefinitions(
            [
                new OrganizationRoleDefinition
                {
                    OrganizationId = organization,
                    Id = RoleId.NewVersion7(),
                    Slug = "test",
                    DisplayName = "Test",
                    Priority = 10,
                    AuthorityTier = PermissionLevel.USER,
                    IsSystem = false,
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };
    }

    private SetRoutingSettingsCommand Command(
        RoutingMode mode,
        IReadOnlyList<RoutingAgent> agents,
        Func<RoutingSettings, RoutingSettings>? customize = null,
        bool applyNow = false)
    {
        RoutingSettings settings = new() { ChannelAccountId = s_account, Mode = mode, OnlinePolicy = OnlinePolicy.IgnoreOnline };
        return new SetRoutingSettingsCommand(customize is null ? settings : customize(settings), agents, applyNow);
    }

    private async Task ConfigureAsync(
        RoutingService service,
        RoutingMode mode,
        IReadOnlyList<(MemberId Member, int Weight)> agents,
        Func<RoutingSettings, RoutingSettings>? customize = null)
    {
        List<RoutingAgent> pool = [];
        for (int i = 0; i < agents.Count; i++)
        {
            pool.Add(new RoutingAgent(agents[i].Member.Value, agents[i].Weight, i));
        }

        OpStatus status = await service.SetSettingsAsync(AdminCtx, this.Command(mode, pool, customize, applyNow: true)).ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
    }

    private Guid SeedQueued(IReadOnlyList<Guid>? previous = null)
        => this.Seed([], previous ?? [], _time.GetUtcNow());

    private Guid SeedAssigned(MemberId member, DateTimeOffset? waitingSince = null)
        => this.Seed([member.Value], [], waitingSince ?? _time.GetUtcNow());

    private Guid SeedAnswered(MemberId member)
        => this.Seed([member.Value], [], null);

    private Guid SeedGroup(MemberId member)
        => this.Seed([member.Value], [], _time.GetUtcNow(), kind: ChannelConversationKind.Group);

    private Guid Seed(
        IReadOnlyList<Guid> assignees,
        IReadOnlyList<Guid> previous,
        DateTimeOffset? waitingSince,
        ConversationState state = ConversationState.Open,
        ChannelConversationKind kind = ChannelConversationKind.Direct)
    {
        Guid id = Guid.CreateVersion7();
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = id,
                ChannelAccountId = s_account,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread-" + id.ToString("N"),
                State = state,
                Kind = kind,
                AssigneeMemberIds = assignees,
                PreviousAssigneeMemberIds = previous,
                WaitingSince = waitingSince,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            },
            "Khách");
        _ = _store.SeedInboundMessage(s_organization, id, "hello", waitingSince ?? _time.GetUtcNow());
        return id;
    }

    private async Task<ConversationRecord> GetAsync(Guid id)
        => (await _store.GetConversationAsync(s_organization, id).ConfigureAwait(false))!;

    private async Task AssertVisibleAsync(RequestContext caller, IReadOnlyList<Guid> visible, IReadOnlyList<Guid> hidden)
    {
        _ = await this.CreateAsync().ConfigureAwait(false);
        SyncConversationsResult listed = await _inbox!.SyncConversationsAsync(caller, 100).ConfigureAwait(false);
        HashSet<Guid> ids = [.. listed.Conversations.Select(static c => c.Conversation.Id)];
        foreach (Guid id in visible)
        {
            Assert.Contains(id, ids);
            Assert.Equal(OpStatus.Ok, (await _inbox.SyncConversationAsync(caller, id, 0, 10).ConfigureAwait(false)).Status);
        }

        foreach (Guid id in hidden)
        {
            Assert.DoesNotContain(id, ids);
            Assert.Equal(OpStatus.NotFound, (await _inbox.SyncConversationAsync(caller, id, 0, 10).ConfigureAwait(false)).Status);
            Assert.Equal(
                OpStatus.NotFound,
                (await _inbox.SendChannelMessageAsync(caller, new SendChannelMessageCommand(id, Guid.CreateVersion7(), "x", Guid.Empty, Guid.Empty, [])).ConfigureAwait(false)).Status);
            Assert.Equal(OpStatus.NotFound, (await _inbox.AddInternalNoteAsync(caller, id, Guid.CreateVersion7(), "x").ConfigureAwait(false)).Status);
            Assert.Equal(OpStatus.NotFound, await _inbox.MarkReadAsync(caller, id, 1).ConfigureAwait(false));
        }
    }

    private async Task<RoutingService> CreateAsync()
    {
        if (_service is not null)
        {
            return _service;
        }

        await this.SeedMemberAsync(s_organization, s_admin, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_a1, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_a2, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_a3, MemberStatus.Active).ConfigureAwait(false);
        await this.SeedMemberAsync(s_organization, s_disabled, MemberStatus.Disabled).ConfigureAwait(false);
        await this.SeedMemberAsync(s_otherOrganization, s_foreign, MemberStatus.Active).ConfigureAwait(false);

        _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = s_organization,
            Id = s_account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = s_admin,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

        _service = RoutingServiceComposer.Create(_store, _routing, _identity, _realtime, _presence, _time);
        _inbox = OmnichannelServiceComposer.Create(_store, _identity, _realtime, _time, _routing);
        return _service;
    }

    private Task SeedMemberAsync(OrganizationId organization, MemberId member, MemberStatus status)
        => _identity.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{member.Value:N}@example.test",
                PasswordHash = "unused",
                Role = OrganizationRole.Member,
                Status = status,
                CreatedAt = _time.GetUtcNow(),
            },
            [],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = _time.GetUtcNow(),
            });

    private sealed class FakePresence : IAgentPresence
    {
        private readonly HashSet<MemberId> _online = [];

        public void SetOnline(MemberId member) => _ = _online.Add(member);

        public void Clear() => _online.Clear();

        public bool IsOnline(OrganizationId organizationId, MemberId memberId) => _online.Contains(memberId);
    }
}
