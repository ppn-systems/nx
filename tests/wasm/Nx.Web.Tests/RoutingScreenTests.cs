// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

public sealed class RoutingScreenTests
{
    private static readonly Guid s_account = Guid.CreateVersion7();
    private static readonly Guid s_m1 = Guid.CreateVersion7();
    private static readonly Guid s_m2 = Guid.CreateVersion7();
    private static readonly Guid s_gone = Guid.CreateVersion7();

    private static readonly RoutingSettingsSnapshot s_loaded = new()
    {
        ChannelAccountId = s_account,
        Mode = RoutingMode.RoundRobin,
        OnlinePolicy = OnlinePolicy.PreferOnline,
        Visibility = VisibilityMode.AssignedOnly,
        ShuffleEachCycle = false,
        AutoAssignFirstReplier = true,
        MaxUnrepliedPerAgent = 5,
        KeepReturningCustomerAgent = false,
        EscalateUnreadAfterMinutes = 17,
        EscalationMaxExtraAgents = 3,
        UseWorkingHours = true,
        UtcOffsetMinutes = 420,
        WorkingDays = [new WorkingDaySnapshot(2, 480, 1020)],
        OffHoursPolicy = OffHoursPolicy.Queue,
        Agents = [new RoutingAgentSnapshot(s_m1, 2, 0), new RoutingAgentSnapshot(s_gone, 4, 1)],
    };

    private static (RoutingScreen Screen, IRoutingSocketClient Client, Func<Action<Guid>?> Remote) Create(bool membersOk = true)
    {
        IRoutingSocketClient omni = Substitute.For<IRoutingSocketClient>();
        Action<Guid>? remote = null;
        _ = omni.GetRoutingSettingsAsync(s_account, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GetRoutingSettingsOutcome(OpStatus.Ok, s_loaded)));
        _ = omni.SetRoutingSettingsAsync(Arg.Any<RoutingSettingsSnapshot>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        _ = omni.SubscribeRoutingSettingsChanged(Arg.Do<Action<Guid>>(cb => remote = cb)).Returns(Substitute.For<IDisposable>());
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        IReadOnlyList<OrganizationMemberSnapshot> members =
        [
            new OrganizationMemberSnapshot(s_m1, "Mai", "mai@example.test"),
            new OrganizationMemberSnapshot(s_m2, "Nam", "nam@example.test"),
        ];
        (OpStatus, IReadOnlyList<OrganizationMemberSnapshot>) reply = membersOk ? (OpStatus.Ok, members) : (OpStatus.Forbidden, []);
        _ = identity.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(reply));
        return (new RoutingScreen(() => omni, () => identity, s_account), omni, () => remote);
    }

    private static RoutingSettingsSnapshot LastSaved(IRoutingSocketClient omni)
        => (RoutingSettingsSnapshot)omni.ReceivedCalls()
            .Last(c => c.GetMethodInfo().Name == nameof(IRoutingSocketClient.SetRoutingSettingsAsync)).GetArguments()[0]!;

    [Fact]
    public async Task Save_SendsLoadedSnapshotWithOnlyEditedFieldsChanged()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        await screen.LoadAsync();
        screen.Mode = RoutingMode.LoadBalanced;
        screen.MaxUnrepliedPerAgent = 9;

        bool ok = await screen.SaveAsync();

        Assert.True(ok);
        RoutingSettingsSnapshot sent = LastSaved(omni);
        Assert.Equal(s_loaded.Visibility, sent.Visibility);
        Assert.Equal(s_loaded.WorkingDays, sent.WorkingDays);
        Assert.Equal(s_loaded.UseWorkingHours, sent.UseWorkingHours);
        Assert.Equal(s_loaded.UtcOffsetMinutes, sent.UtcOffsetMinutes);
        Assert.Equal(s_loaded.OffHoursPolicy, sent.OffHoursPolicy);
        Assert.Equal(s_loaded.EscalateUnreadAfterMinutes, sent.EscalateUnreadAfterMinutes);
        Assert.Equal(s_loaded.EscalationMaxExtraAgents, sent.EscalationMaxExtraAgents);
        Assert.Equal(s_loaded.OnlinePolicy, sent.OnlinePolicy);
        Assert.Equal(s_loaded.AutoAssignFirstReplier, sent.AutoAssignFirstReplier);
        Assert.Equal(RoutingMode.LoadBalanced, sent.Mode);
        Assert.Equal(9, sent.MaxUnrepliedPerAgent);
        Assert.Equal(s_loaded.Agents, sent.Agents);
    }

    [Fact]
    public async Task Save_WeightOutOfRange_DoesNotSend()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        await screen.LoadAsync();
        screen.Agents[0].Weight = 101;

        Assert.False(await screen.SaveAsync());
        Assert.Equal("Routing_Error_Weight", screen.ErrorKey);
        screen.Agents[0].Weight = 0;
        Assert.False(await screen.SaveAsync());
        screen.Agents[0].Weight = 5;
        screen.MaxUnrepliedPerAgent = 10_001;
        Assert.False(await screen.SaveAsync());
        Assert.Equal("Routing_Error_MaxUnreplied", screen.ErrorKey);
        _ = await omni.DidNotReceive().SetRoutingSettingsAsync(Arg.Any<RoutingSettingsSnapshot>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_DuplicateAgent_DoesNotSend()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        await screen.LoadAsync();
        Assert.False(screen.AddAgent(s_m1));
        screen.Agents.Add(new RoutingAgentRow(s_m1, 1));

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Routing_Error_Duplicate", screen.ErrorKey);
        _ = await omni.DidNotReceive().SetRoutingSettingsAsync(Arg.Any<RoutingSettingsSnapshot>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Save_Invalid_ShowsRoutingInvalid()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        await screen.LoadAsync();
        _ = omni.SetRoutingSettingsAsync(Arg.Any<RoutingSettingsSnapshot>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Invalid));

        Assert.False(await screen.SaveAsync());
        Assert.Equal("Routing_Error_Invalid", screen.ErrorKey);

        _ = omni.SetRoutingSettingsAsync(Arg.Any<RoutingSettingsSnapshot>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.NotFound));
        Assert.False(await screen.SaveAsync());
        Assert.Equal("Routing_Error_AccountGone", screen.ErrorKey);
    }

    [Fact]
    public async Task MoveUp_RewritesSortOrderOnSave()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        await screen.LoadAsync();
        Assert.True(screen.AddAgent(s_m2));

        screen.MoveUp(2);
        screen.MoveUp(1);
        Assert.True(await screen.SaveAsync());

        RoutingAgentSnapshot[] sent = [.. LastSaved(omni).Agents];
        Assert.Equal([s_m2, s_m1, s_gone], sent.Select(a => a.MemberId));
        Assert.Equal([0, 1, 2], sent.Select(a => a.SortOrder));
    }

    [Fact]
    public async Task RemoteChange_SetsFlagAndKeepsEditedForm()
    {
        (RoutingScreen screen, _, Func<Action<Guid>?> remote) = Create();
        await screen.LoadAsync();
        screen.Mode = RoutingMode.SelfClaim;

        remote()!(Guid.CreateVersion7());
        Assert.False(screen.HasRemoteChange);
        remote()!(s_account);

        Assert.True(screen.HasRemoteChange);
        Assert.Equal(RoutingMode.SelfClaim, screen.Mode);
    }

    [Fact]
    public async Task UnknownPoolMember_IsKeptOnSave()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        await screen.LoadAsync();

        Assert.Null(screen.DisplayNameOf(s_gone));
        Assert.Equal("Mai", screen.DisplayNameOf(s_m1));
        Assert.True(await screen.SaveAsync());

        Assert.Contains(LastSaved(omni).Agents, a => a.MemberId == s_gone && a.Weight == 4);
    }

    [Fact]
    public async Task MembersRefused_PoolStillShownAndAddUnavailable()
    {
        (RoutingScreen screen, _, _) = Create(membersOk: false);

        await screen.LoadAsync();

        Assert.True(screen.MembersUnavailable);
        Assert.Equal(2, screen.Agents.Count);
        Assert.Empty(screen.AvailableMembers);
    }

    [Fact]
    public async Task EmptyPool_WithRoundRobin_ShowsWarningButStillSaves()
    {
        (RoutingScreen screen, _, _) = Create();
        await screen.LoadAsync();
        screen.RemoveAgent(1);
        screen.RemoveAgent(0);

        Assert.True(screen.ShowEmptyPoolWarning);
        screen.Mode = RoutingMode.Manual;
        Assert.False(screen.ShowEmptyPoolWarning);
        screen.Mode = RoutingMode.LoadBalanced;
        Assert.True(await screen.SaveAsync());
    }

    private static void Availability(IRoutingSocketClient omni, params AgentAvailabilitySnapshot[] agents)
        => omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Ok, agents)));

    [Fact]
    public async Task Availability_MarksWhoCannotReceive_AndWarnsWhenTheWholePoolCannot()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        Availability(omni, new(s_m1, AgentAvailability.Away, true, 0), new(s_gone, AgentAvailability.Available, true, 0));

        await screen.LoadAsync();

        Assert.Equal(AgentBlocker.Away, screen.BlockerOf(s_m1));
        Assert.Equal(AgentBlocker.Inactive, screen.BlockerOf(s_gone));
        Assert.Null(screen.BlockerOf(s_m2));
        Assert.True(screen.PoolCannotReceive);

        Availability(omni, new(s_m1, AgentAvailability.Available, false, 4), new(s_gone, AgentAvailability.Available, true, 0));
        await screen.LoadAvailabilityAsync();

        // The saved list prefers online agents and allows five unanswered, so an offline agent with four still receives.
        Assert.Equal(AgentBlocker.None, screen.BlockerOf(s_m1));
        Assert.False(screen.PoolCannotReceive);
    }

    [Fact]
    public async Task Availability_Refused_ShowsNothing_AndAFailureOffersARetry()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        _ = omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Forbidden, [])));

        await screen.LoadAsync();

        Assert.False(screen.AvailabilityFailed);
        Assert.False(screen.PoolCannotReceive);
        Assert.Null(screen.ErrorKey);

        _ = omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ListAgentAvailabilityOutcome>(new TimeoutException()));
        await screen.LoadAvailabilityAsync();

        Assert.True(screen.AvailabilityFailed);
        Assert.False(screen.PoolCannotReceive);
    }
}
