// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>
/// Characterization of the routing sweep (queue drain, escalation, availability list): assignment sequences, round-robin cursor,
/// load-balanced tie-breaks, sticky agent, cap-before-presence order and off-hours policy. Written before the per-pass snapshot
/// change and kept unchanged across it.
/// </summary>
public sealed class RoutingSweepCharacterizationTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"));
    private static readonly OrganizationId s_otherOrganization = new(Guid.Parse("01930000-0000-7000-8000-00000000d002"));
    private static readonly MemberId s_admin = new(Guid.Parse("01930000-0000-7000-8000-00000000d100"));
    private static readonly MemberId s_a1 = new(Guid.Parse("01930000-0000-7000-8000-00000000d101"));
    private static readonly MemberId s_a2 = new(Guid.Parse("01930000-0000-7000-8000-00000000d102"));
    private static readonly MemberId s_a3 = new(Guid.Parse("01930000-0000-7000-8000-00000000d103"));
    private static readonly MemberId s_disabled = new(Guid.Parse("01930000-0000-7000-8000-00000000d104"));
    private static readonly MemberId s_a4 = new(Guid.Parse("01930000-0000-7000-8000-00000000d105"));
    private static readonly MemberId s_foreign = new(Guid.Parse("01930000-0000-7000-8000-00000000d201"));
    private static readonly Guid s_accountA = Guid.Parse("01930000-0000-7000-8000-00000000d301");
    private static readonly Guid s_accountB = Guid.Parse("01930000-0000-7000-8000-00000000d302");
    private static readonly Guid s_accountC = Guid.Parse("01930000-0000-7000-8000-00000000d303");
    private static readonly Guid s_accountD = Guid.Parse("01930000-0000-7000-8000-00000000d304");
    private static readonly Guid s_accountE = Guid.Parse("01930000-0000-7000-8000-00000000d305");
    private static readonly Guid s_foreignAccount = Guid.Parse("01930000-0000-7000-8000-00000000d3f1");
    private static readonly WorkingDay[] s_mondayOnly = [new WorkingDay(1, 9 * 60, 17 * 60)];

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identity = new();
    private readonly InMemoryOmnichannelStore _store = new();
    private readonly InMemoryRoutingStore _routing;
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly FakePresence _presence = new();
    private readonly RoutingService _service;
    private int _tick;

    public RoutingSweepCharacterizationTests()
    {
        _routing = new InMemoryRoutingStore(_store, _time);
        this.SeedMember(s_organization, s_admin, MemberStatus.Active);
        this.SeedMember(s_organization, s_a1, MemberStatus.Active);
        this.SeedMember(s_organization, s_a2, MemberStatus.Active);
        this.SeedMember(s_organization, s_a3, MemberStatus.Active);
        this.SeedMember(s_organization, s_a4, MemberStatus.Active);
        this.SeedMember(s_organization, s_disabled, MemberStatus.Disabled);
        this.SeedMember(s_otherOrganization, s_foreign, MemberStatus.Active);
        foreach (Guid account in new[] { s_accountA, s_accountB, s_accountC, s_accountD, s_accountE })
        {
            this.SeedAccount(s_organization, account);
        }

        this.SeedAccount(s_otherOrganization, s_foreignAccount);
        _service = RoutingServiceComposer.Create(_store, _routing, _identity, _realtime, _presence, _time);
    }

    private static RequestContext AdminCtx => Ctx(s_admin, Permissions.OmnichannelChannelAccountManage, Permissions.OmnichannelConversationRead, Permissions.OmnichannelConversationAssign);

    [Fact]
    public async Task RoundRobin_Weights321_DrainOfSix_ThenSecondDrainOfSix_ContinuesTheCycle()
    {
        await this.ConfigureAsync(s_accountA, RoutingMode.RoundRobin, [(s_a1, 3), (s_a2, 2), (s_a3, 1)]).ConfigureAwait(true);
        List<Guid> first = this.SeedQueued(s_accountA, 6);

        Assert.Equal(6, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a1.Value, s_a1.Value, s_a1.Value, s_a2.Value, s_a2.Value, s_a3.Value], await this.OwnersAsync(first).ConfigureAwait(true));
        Assert.Equal(first, this.PublishedConversationIds());
        Assert.Equal([(s_a1.Value, 0, 0), (s_a2.Value, 1, 0), (s_a3.Value, 2, 0)], await this.CycleAsync(s_accountA).ConfigureAwait(true));

        List<Guid> second = this.SeedQueued(s_accountA, 6);
        Assert.Equal(6, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a1.Value, s_a1.Value, s_a1.Value, s_a2.Value, s_a2.Value, s_a3.Value], await this.OwnersAsync(second).ConfigureAwait(true));

        // The third drain starts a fresh cycle and leaves the cursor mid-cycle.
        List<Guid> third = this.SeedQueued(s_accountA, 2);
        Assert.Equal(2, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a1.Value, s_a1.Value], await this.OwnersAsync(third).ConfigureAwait(true));
        Assert.Equal([(s_a1.Value, 0, 1), (s_a2.Value, 1, 2), (s_a3.Value, 2, 1)], await this.CycleAsync(s_accountA).ConfigureAwait(true));
    }

    [Fact]
    public async Task RoundRobin_AwayLockedAndDisabledAgents_AreSkipped()
    {
        await this.SaveRawPoolAsync(s_accountA, RoutingMode.RoundRobin, [s_a1, s_a2, s_disabled, s_a3, s_a4]).ConfigureAwait(true);
        _ = await _service.SetAvailabilityAsync(AgentCtx(s_a1), Guid.Empty, AgentAvailability.Away).ConfigureAwait(true);
        _ = await _service.SetAvailabilityAsync(AdminCtx, s_a2.Value, AgentAvailability.Locked).ConfigureAwait(true);
        List<Guid> queued = this.SeedQueued(s_accountA, 4);

        Assert.Equal(4, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([s_a3.Value, s_a4.Value, s_a3.Value, s_a4.Value], await this.OwnersAsync(queued).ConfigureAwait(true));
        Assert.Equal(
            [(s_a1.Value, 0, 1), (s_a2.Value, 1, 1), (s_disabled.Value, 2, 1), (s_a3.Value, 3, 0), (s_a4.Value, 4, 0)],
            await this.CycleAsync(s_accountA).ConfigureAwait(true));
    }

    [Fact]
    public async Task LoadBalanced_SeededLoads_DrainOfFour_UsesLoadThenLastAssignedThenOrder()
    {
        await this.ConfigureAsync(s_accountA, RoutingMode.LoadBalanced, [(s_a1, 1), (s_a2, 1), (s_a3, 1)]).ConfigureAwait(true);
        _ = this.SeedAssigned(s_accountB, s_a1);
        _ = this.SeedAssigned(s_accountB, s_a1);
        _ = this.SeedAssigned(s_accountB, s_a2);
        _ = this.SeedAssigned(s_accountB, s_a3);
        List<Guid> queued = this.SeedQueued(s_accountA, 4);

        Assert.Equal(4, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        // Loads 2/1/1 -> tie between a2 and a3 resolved by candidate order (a2); then a3 (1); then all at 2 with a1 never assigned
        // (earliest last-assigned) -> a1; then a2 and a3 tie on load and last-assigned -> candidate order (a2).
        Assert.Equal([s_a2.Value, s_a3.Value, s_a1.Value, s_a2.Value], await this.OwnersAsync(queued).ConfigureAwait(true));
        Assert.Empty(await _routing.GetCycleAsync(s_organization, s_accountA).ConfigureAwait(true));
    }

    [Fact]
    public async Task MaxUnreplied_CapIsReachedDuringTheDrain()
    {
        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1), (s_a3, 1)],
            settings => settings with { MaxUnrepliedPerAgent = 1 }).ConfigureAwait(true);
        List<Guid> queued = this.SeedQueued(s_accountA, 6);

        Assert.Equal(3, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([s_a1.Value, s_a2.Value, s_a3.Value, null, null, null], await this.OwnersAsync(queued).ConfigureAwait(true));
        Assert.Equal(3, _realtime.Conversations.Count);
    }

    [Fact]
    public async Task PreferOnline_OnlineAgentFirst_ThenFallsBackToOffline_AfterPresenceCleared()
    {
        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1), (s_a3, 1)],
            settings => settings with { OnlinePolicy = OnlinePolicy.PreferOnline }).ConfigureAwait(true);
        _presence.SetOnline(s_a2);
        List<Guid> online = this.SeedQueued(s_accountA, 3);

        Assert.Equal(3, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a2.Value, s_a2.Value, s_a2.Value], await this.OwnersAsync(online).ConfigureAwait(true));

        _presence.Clear();
        List<Guid> offline = this.SeedQueued(s_accountA, 3);
        Assert.Equal(3, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a1.Value, s_a3.Value, s_a1.Value], await this.OwnersAsync(offline).ConfigureAwait(true));
    }

    [Fact]
    public async Task OnlineOnly_NobodyOnline_AssignsNothing_ThenEveryQueuedGoesToTheOnlineAgent()
    {
        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1)],
            settings => settings with { OnlinePolicy = OnlinePolicy.OnlineOnly }).ConfigureAwait(true);
        List<Guid> queued = this.SeedQueued(s_accountA, 3);

        Assert.Equal(0, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([null, null, null], await this.OwnersAsync(queued).ConfigureAwait(true));
        Assert.Empty(_realtime.Conversations);

        _presence.SetOnline(s_a2);
        Assert.Equal(3, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a2.Value, s_a2.Value, s_a2.Value], await this.OwnersAsync(queued).ConfigureAwait(true));
    }

    [Fact]
    public async Task OffHours_Queue_AssignAnyway_OnlineOnly()
    {
        // 2026-12-18 03:00 UTC is Friday 10:00 in UTC+7; the only working day is Monday.
        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1)],
            settings => settings with { UseWorkingHours = true, WorkingDays = s_mondayOnly, OffHoursPolicy = OffHoursPolicy.Queue }).ConfigureAwait(true);
        List<Guid> queued = this.SeedQueued(s_accountA, 2);

        Assert.Equal(0, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([null, null], await this.OwnersAsync(queued).ConfigureAwait(true));

        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1)],
            settings => settings with { UseWorkingHours = true, WorkingDays = s_mondayOnly, OffHoursPolicy = OffHoursPolicy.OnlineOnly }).ConfigureAwait(true);
        Assert.Equal(0, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([null, null], await this.OwnersAsync(queued).ConfigureAwait(true));

        _presence.SetOnline(s_a2);
        Assert.Equal(2, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a2.Value, s_a2.Value], await this.OwnersAsync(queued).ConfigureAwait(true));

        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1)],
            settings => settings with { UseWorkingHours = true, WorkingDays = s_mondayOnly, OffHoursPolicy = OffHoursPolicy.AssignAnyway }).ConfigureAwait(true);
        List<Guid> anyway = this.SeedQueued(s_accountA, 2);
        Assert.Equal(2, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a1.Value, s_a2.Value], await this.OwnersAsync(anyway).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sticky_ReturningCustomer_StaysWithAnAwayButActiveAgent_EvenWithNoOtherCandidate()
    {
        await this.ConfigureAsync(s_accountA, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        _ = await _service.SetAvailabilityAsync(AgentCtx(s_a1), Guid.Empty, AgentAvailability.Away).ConfigureAwait(true);
        _ = await _service.SetAvailabilityAsync(AgentCtx(s_a2), Guid.Empty, AgentAvailability.Away).ConfigureAwait(true);
        Guid returning = this.SeedConversation(s_accountA, [], [s_a3.Value, s_a1.Value]);
        Guid stranger = this.SeedConversation(s_accountA, [], []);
        Guid returningToSecond = this.SeedConversation(s_accountA, [], [s_a2.Value]);

        Assert.Equal(2, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([s_a1.Value, null, s_a2.Value], await this.OwnersAsync([returning, stranger, returningToSecond]).ConfigureAwait(true));
        Assert.Empty(await _routing.GetCycleAsync(s_organization, s_accountA).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sticky_LockedDisabledOrNonPoolPreviousAgent_IsNotKept()
    {
        await this.SaveRawPoolAsync(s_accountA, RoutingMode.RoundRobin, [s_a1, s_disabled, s_a2, s_a3]).ConfigureAwait(true);
        _ = await _service.SetAvailabilityAsync(AdminCtx, s_a1.Value, AgentAvailability.Locked).ConfigureAwait(true);
        Guid lockedPrevious = this.SeedConversation(s_accountA, [], [s_a1.Value]);
        Guid disabledPrevious = this.SeedConversation(s_accountA, [], [s_disabled.Value]);
        Guid nonPoolPrevious = this.SeedConversation(s_accountA, [], [s_a4.Value]);

        Assert.Equal(3, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([s_a2.Value, s_a3.Value, s_a2.Value], await this.OwnersAsync([lockedPrevious, disabledPrevious, nonPoolPrevious]).ConfigureAwait(true));
        Assert.Equal(
            [(s_a1.Value, 0, 1), (s_disabled.Value, 1, 1), (s_a2.Value, 2, 0), (s_a3.Value, 3, 1)],
            await this.CycleAsync(s_accountA).ConfigureAwait(true));
    }

    [Fact]
    public async Task KeepReturningOff_IgnoresPreviousAssignees()
    {
        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1), (s_a3, 1)],
            settings => settings with { KeepReturningCustomerAgent = false }).ConfigureAwait(true);
        Guid first = this.SeedConversation(s_accountA, [], [s_a3.Value]);
        Guid second = this.SeedConversation(s_accountA, [], [s_a3.Value]);
        Guid third = this.SeedConversation(s_accountA, [], [s_a1.Value]);

        Assert.Equal(3, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([s_a1.Value, s_a2.Value, s_a3.Value], await this.OwnersAsync([first, second, third]).ConfigureAwait(true));
    }

    [Fact]
    public async Task PoolEmpty_ModeManual_AndAssignedConversations_AreNeverRouted()
    {
        await this.ConfigureAsync(s_accountA, RoutingMode.RoundRobin, []).ConfigureAwait(true);
        await this.ConfigureAsync(s_accountB, RoutingMode.Manual, [(s_a1, 1)]).ConfigureAwait(true);
        await this.ConfigureAsync(s_accountC, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        Guid emptyPool = this.SeedConversation(s_accountA, [], []);
        Guid manual = this.SeedConversation(s_accountB, [], []);
        Guid assigned = this.SeedAssigned(s_accountC, s_a2);

        Assert.Equal(0, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([null, null, s_a2.Value], await this.OwnersAsync([emptyPool, manual, assigned]).ConfigureAwait(true));
        Assert.Empty(_realtime.Conversations);
        Assert.Empty(await _routing.GetCycleAsync(s_organization, s_accountC).ConfigureAwait(true));
    }

    [Fact]
    public async Task TwoAccounts_OneOrganization_HaveIndependentCyclesAndPools()
    {
        await this.ConfigureAsync(s_accountA, RoutingMode.RoundRobin, [(s_a1, 1), (s_a2, 1)]).ConfigureAwait(true);
        await this.ConfigureAsync(s_accountB, RoutingMode.RoundRobin, [(s_a3, 1), (s_a4, 1)]).ConfigureAwait(true);
        List<Guid> onA = this.SeedQueued(s_accountA, 3);
        List<Guid> onB = this.SeedQueued(s_accountB, 3);

        Assert.Equal(6, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([s_a1.Value, s_a2.Value, s_a1.Value], await this.OwnersAsync(onA).ConfigureAwait(true));
        Assert.Equal([s_a3.Value, s_a4.Value, s_a3.Value], await this.OwnersAsync(onB).ConfigureAwait(true));
        Assert.Equal([(s_a1.Value, 0, 0), (s_a2.Value, 1, 1)], await this.CycleAsync(s_accountA).ConfigureAwait(true));
        Assert.Equal([(s_a3.Value, 0, 0), (s_a4.Value, 1, 1)], await this.CycleAsync(s_accountB).ConfigureAwait(true));
        Assert.Equal([.. onA, .. onB], this.PublishedConversationIds());
    }

    [Fact]
    public async Task OtherOrganization_QueueIsUntouched()
    {
        await this.ConfigureAsync(s_accountA, RoutingMode.RoundRobin, [(s_a1, 1)]).ConfigureAwait(true);
        _ = await _routing.SaveSettingsAsync(
            s_otherOrganization,
            new RoutingSettings { ChannelAccountId = s_foreignAccount, Mode = RoutingMode.RoundRobin, OnlinePolicy = OnlinePolicy.IgnoreOnline },
            [new RoutingAgent(s_foreign.Value, 1, 0)],
            resetCycle: true,
            s_foreign).ConfigureAwait(true);
        Guid mine = this.SeedConversation(s_accountA, [], []);
        Guid theirs = this.SeedConversation(s_foreignAccount, [], [], s_otherOrganization);

        Assert.Equal(1, await _service.DrainQueueAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a1.Value], await this.OwnersAsync([mine]).ConfigureAwait(true));
        Assert.Equal([null], await this.OwnersAsync([theirs], s_otherOrganization).ConfigureAwait(true));

        Assert.Equal(1, await _service.DrainQueueAsync(s_otherOrganization).ConfigureAwait(true));
        Assert.Equal([s_foreign.Value], await this.OwnersAsync([theirs], s_otherOrganization).ConfigureAwait(true));
    }

    [Fact]
    public async Task Escalation_TwoCandidatesOnTwoAccounts_ExcludesTheCurrentAssignees_RespectsMaxExtraAndLoadCap()
    {
        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.RoundRobin,
            [(s_a1, 1), (s_a2, 1)],
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        await this.ConfigureAsync(
            s_accountB,
            RoutingMode.RoundRobin,
            [(s_a3, 1), (s_a4, 1)],
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1, MaxUnrepliedPerAgent = 1 }).ConfigureAwait(true);
        Guid onA = this.SeedAssigned(s_accountA, s_a1, _time.GetUtcNow().AddMinutes(-30));
        Guid onB = this.SeedAssigned(s_accountB, s_a3, _time.GetUtcNow().AddMinutes(-20));
        _ = this.SeedAssigned(s_accountC, s_a4, _time.GetUtcNow().AddMinutes(-2));

        // a4 already has one unreplied conversation: the cap of account B hides them, so only account A escalates.
        Assert.Equal(1, await _service.EscalateAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a1.Value, s_a2.Value], await this.AssigneesAsync(onA).ConfigureAwait(true));
        Assert.Equal([s_a3.Value], await this.AssigneesAsync(onB).ConfigureAwait(true));
        Assert.Equal(0, await _service.EscalateAsync(s_organization).ConfigureAwait(true));

        await this.ConfigureAsync(
            s_accountB,
            RoutingMode.RoundRobin,
            [(s_a3, 1), (s_a4, 1)],
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        Assert.Equal(1, await _service.EscalateAsync(s_organization).ConfigureAwait(true));
        Assert.Equal([s_a3.Value, s_a4.Value], await this.AssigneesAsync(onB).ConfigureAwait(true));
        Assert.Equal(0, await _service.EscalateAsync(s_organization).ConfigureAwait(true));
        Assert.Equal(2, _realtime.Conversations.Count);
    }

    [Fact]
    public async Task Escalation_ManualModeAccount_StillEscalates()
    {
        await this.ConfigureAsync(
            s_accountA,
            RoutingMode.Manual,
            [(s_a1, 1), (s_a2, 1)],
            settings => settings with { EscalateUnreadAfterMinutes = 10, EscalationMaxExtraAgents = 1 }).ConfigureAwait(true);
        Guid conversation = this.SeedAssigned(s_accountA, s_a1, _time.GetUtcNow().AddMinutes(-30));

        Assert.Equal(1, await _service.EscalateAsync(s_organization).ConfigureAwait(true));

        Assert.Equal([s_a1.Value, s_a2.Value], await this.AssigneesAsync(conversation).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListAvailability_UnionOfCallerPoolsAndStatuses_OrderedByMemberId_AcrossFiveAccounts()
    {
        await this.SaveRawPoolAsync(s_accountA, RoutingMode.Manual, [s_a1, s_a2]).ConfigureAwait(true);
        await this.SaveRawPoolAsync(s_accountB, RoutingMode.Manual, []).ConfigureAwait(true);
        await this.SaveRawPoolAsync(s_accountC, RoutingMode.Manual, [s_a2, s_a3]).ConfigureAwait(true);
        await this.SaveRawPoolAsync(s_accountD, RoutingMode.Manual, [s_a4]).ConfigureAwait(true);
        await this.SaveRawPoolAsync(s_accountE, RoutingMode.Manual, []).ConfigureAwait(true);
        await _routing.SetAvailabilityAsync(s_organization, s_a1, AgentAvailability.Away, s_admin).ConfigureAwait(true);
        await _routing.SetAvailabilityAsync(s_organization, s_a3, AgentAvailability.Locked, s_admin).ConfigureAwait(true);
        await _routing.SetAvailabilityAsync(s_organization, s_disabled, AgentAvailability.Away, s_admin).ConfigureAwait(true);
        _ = this.SeedAssigned(s_accountA, s_a2);
        _ = this.SeedAssigned(s_accountC, s_a2);
        _presence.SetOnline(s_a2);

        AgentAvailabilityResult result = await _service.ListAvailabilityAsync(AdminCtx).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, result.Status);
        Assert.Equal(
            [
                new AgentAvailabilityRow(s_admin.Value, AgentAvailability.Available, false, 0),
                new AgentAvailabilityRow(s_a1.Value, AgentAvailability.Away, false, 0),
                new AgentAvailabilityRow(s_a2.Value, AgentAvailability.Available, true, 2),
                new AgentAvailabilityRow(s_a3.Value, AgentAvailability.Locked, false, 0),
                new AgentAvailabilityRow(s_disabled.Value, AgentAvailability.Away, false, 0),
                new AgentAvailabilityRow(s_a4.Value, AgentAvailability.Available, false, 0),
            ],
            result.Agents);
    }

    private List<Guid> PublishedConversationIds() => [.. _realtime.Conversations.Select(static c => c.Conversation.Conversation.Id)];

    private static RequestContext AgentCtx(MemberId member) => Ctx(member, Permissions.OmnichannelConversationRead);

    private static RequestContext Ctx(MemberId member, params string[] permissions)
        => new()
        {
            OrganizationId = s_organization,
            MemberId = member,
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
                    Permissions = [.. permissions],
                    Inherits = [],
                    CreatedAt = DateTimeOffset.UnixEpoch,
                },
            ]),
        };

    private async Task ConfigureAsync(
        Guid account,
        RoutingMode mode,
        IReadOnlyList<(MemberId Member, int Weight)> agents,
        Func<RoutingSettings, RoutingSettings>? customize = null)
    {
        List<RoutingAgent> pool = [];
        for (int i = 0; i < agents.Count; i++)
        {
            pool.Add(new RoutingAgent(agents[i].Member.Value, agents[i].Weight, i));
        }

        RoutingSettings settings = new() { ChannelAccountId = account, Mode = mode, OnlinePolicy = OnlinePolicy.IgnoreOnline };
        OpStatus status = await _service
            .SetSettingsAsync(AdminCtx, new SetRoutingSettingsCommand(customize is null ? settings : customize(settings), pool, ApplyNewWeightsNow: true))
            .ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, status);
    }

    // Writes the pool straight to the store so a disabled member can sit in it (the service rejects that).
    private async Task SaveRawPoolAsync(Guid account, RoutingMode mode, IReadOnlyList<MemberId> members)
    {
        List<RoutingAgent> pool = [];
        for (int i = 0; i < members.Count; i++)
        {
            pool.Add(new RoutingAgent(members[i].Value, 1, i));
        }

        _ = await _routing.SaveSettingsAsync(
            s_organization,
            new RoutingSettings { ChannelAccountId = account, Mode = mode, OnlinePolicy = OnlinePolicy.IgnoreOnline },
            pool,
            resetCycle: true,
            s_admin).ConfigureAwait(false);
    }

    private async Task<List<Guid?>> OwnersAsync(IReadOnlyList<Guid> conversations, OrganizationId? organization = null)
    {
        List<Guid?> owners = [];
        for (int i = 0; i < conversations.Count; i++)
        {
            ConversationRecord conversation = (await _store.GetConversationAsync(organization ?? s_organization, conversations[i]).ConfigureAwait(false))!;
            owners.Add(conversation.AssigneeMemberIds.Count == 0 ? null : conversation.AssigneeMemberIds[0]);
        }

        return owners;
    }

    private async Task<IReadOnlyList<Guid>> AssigneesAsync(Guid conversation)
        => (await _store.GetConversationAsync(s_organization, conversation).ConfigureAwait(false))!.AssigneeMemberIds;

    private async Task<List<(Guid Member, int Position, int Remaining)>> CycleAsync(Guid account)
    {
        IReadOnlyList<CycleSlot> cycle = await _routing.GetCycleAsync(s_organization, account).ConfigureAwait(false);
        return [.. cycle.Select(static s => (s.MemberId, s.Position, s.Remaining))];
    }

    private List<Guid> SeedQueued(Guid account, int count)
    {
        List<Guid> ids = [];
        for (int i = 0; i < count; i++)
        {
            ids.Add(this.SeedConversation(account, [], []));
        }

        return ids;
    }

    private Guid SeedAssigned(Guid account, MemberId member, DateTimeOffset? waitingSince = null)
        => this.SeedConversation(account, [member.Value], [], s_organization, waitingSince);

    private Guid SeedConversation(
        Guid account,
        IReadOnlyList<Guid> assignees,
        IReadOnlyList<Guid> previous,
        OrganizationId? targetOrganization = null,
        DateTimeOffset? waitingSince = null)
    {
        OrganizationId organization = targetOrganization ?? s_organization;
        Guid id = Guid.CreateVersion7();
        _tick++;
        DateTimeOffset waiting = waitingSince ?? _time.GetUtcNow().AddHours(-1).AddSeconds(_tick);
        _store.SeedConversation(
            new ConversationRecord
            {
                OrganizationId = organization,
                Id = id,
                ChannelAccountId = account,
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread-" + id.ToString("N"),
                State = ConversationState.Open,
                AssigneeMemberIds = assignees,
                PreviousAssigneeMemberIds = previous,
                WaitingSince = waiting,
                CreatedAt = _time.GetUtcNow(),
                UpdatedAt = _time.GetUtcNow(),
            },
            "Khách");
        _ = _store.SeedInboundMessage(organization, id, "hello", waiting);
        return id;
    }

    private void SeedAccount(OrganizationId organization, Guid account)
        => _store.SeedAccount(new ChannelAccountRecord
        {
            OrganizationId = organization,
            Id = account,
            Kind = ChannelKind.ZaloPersonal,
            DisplayName = "Shop",
            State = ChannelAccountState.Active,
            CreatedByMemberId = organization == s_organization ? s_admin : s_foreign,
            CreatedAt = _time.GetUtcNow(),
            UpdatedAt = _time.GetUtcNow(),
        });

    private void SeedMember(OrganizationId organization, MemberId member, MemberStatus status)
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
            }).GetAwaiter().GetResult();

    private sealed class FakePresence : IAgentPresence
    {
        private readonly HashSet<MemberId> _online = [];

        public void SetOnline(MemberId member) => _ = _online.Add(member);

        public void Clear() => _online.Clear();

        public bool IsOnline(OrganizationId organizationId, MemberId memberId) => _online.Contains(memberId);
    }
}
