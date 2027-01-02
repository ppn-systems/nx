// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Routing;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.Omnichannel;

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
        FakeMemberDirectory.Serve(identity, members, membersOk ? OpStatus.Ok : OpStatus.Forbidden);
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
        Assert.Equal(s_loaded.OnlinePolicy, sent.OnlinePolicy);
        Assert.Equal(s_loaded.AutoAssignFirstReplier, sent.AutoAssignFirstReplier);
        Assert.Equal(RoutingMode.LoadBalanced, sent.Mode);
        Assert.Equal(9, sent.MaxUnrepliedPerAgent);
        Assert.Equal(s_loaded.Agents, sent.Agents);
    }

    [Fact]
    public async Task FirstReplier_CountsAsAChangeOnlyWhereItIsShown()
    {
        (RoutingScreen screen, _, _) = Create();
        await screen.LoadAsync();
        screen.AutoAssignFirstReplier = false;
        Assert.False(screen.IsChanged);

        (RoutingScreen claiming, IRoutingSocketClient omni, _) = Create();
        _ = omni.GetRoutingSettingsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GetRoutingSettingsOutcome(OpStatus.Ok, s_loaded with { Mode = RoutingMode.SelfClaim })));
        await claiming.LoadAsync();
        Assert.False(claiming.IsChanged);

        claiming.AutoAssignFirstReplier = !claiming.AutoAssignFirstReplier;

        Assert.True(claiming.IsChanged);
    }

    [Theory]
    [InlineData(RoutingMode.Manual)]
    [InlineData(RoutingMode.SelfClaim)]
    public async Task Save_SendsTheHiddenValuesAsTheyWereLoaded(RoutingMode mode)
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        await screen.LoadAsync();
        screen.OnlinePolicy = OnlinePolicy.OnlineOnly;
        screen.ShuffleEachCycle = true;
        screen.KeepReturningCustomerAgent = true;
        screen.MaxUnrepliedPerAgent = 77;
        screen.ApplyNewWeightsNow = true;
        screen.Agents[0].Weight = 9;
        screen.Mode = mode;

        Assert.True(await screen.SaveAsync());

        RoutingSettingsSnapshot sent = LastSaved(omni);
        Assert.Equal(mode, sent.Mode);
        Assert.Equal(s_loaded.OnlinePolicy, sent.OnlinePolicy);
        Assert.Equal(s_loaded.ShuffleEachCycle, sent.ShuffleEachCycle);
        Assert.Equal(s_loaded.KeepReturningCustomerAgent, sent.KeepReturningCustomerAgent);
        Assert.Equal(s_loaded.MaxUnrepliedPerAgent, sent.MaxUnrepliedPerAgent);
        Assert.Equal(s_loaded.Agents, sent.Agents);
        _ = await omni.Received().SetRoutingSettingsAsync(Arg.Any<RoutingSettingsSnapshot>(), false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangingTheMode_KeepsWhatWasTypedForAnother()
    {
        (RoutingScreen screen, _, _) = Create();
        await screen.LoadAsync();
        screen.Agents[0].Weight = 9;

        screen.Mode = RoutingMode.Manual;
        screen.Mode = RoutingMode.RoundRobin;

        Assert.Equal(9, screen.Agents[0].Weight);
    }

    [Fact]
    public async Task Save_LoadBalanced_KeepsTheLoadedWeights()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        await screen.LoadAsync();
        screen.Agents[0].Weight = 9;
        screen.Mode = RoutingMode.LoadBalanced;

        Assert.True(await screen.SaveAsync());

        Assert.Equal(s_loaded.Agents, LastSaved(omni).Agents);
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

    [Theory]
    [InlineData(OpStatus.Forbidden, false)]
    [InlineData(OpStatus.NotFound, false)]
    [InlineData(OpStatus.Unavailable, true)]
    public async Task ARefusedLoad_OffersARetry_OnlyWhereAskingAgainCanHelp(OpStatus status, bool retry)
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        _ = omni.GetRoutingSettingsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GetRoutingSettingsOutcome(status, s_loaded)));

        await screen.LoadAsync();

        Assert.Equal(retry, screen.CanRetryLoad);
    }

    [Fact]
    public async Task ALoadTheServerRejectsForLackOfTheRight_OffersNoRetry()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        _ = omni.GetRoutingSettingsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<GetRoutingSettingsOutcome>(
                new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x1010, 1, TimeSpan.Zero, 0)));

        await screen.LoadAsync();

        Assert.False(screen.CanRetryLoad);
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
        Assert.Empty(screen.Search.Results);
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

    [Theory]
    [InlineData(false, MemberSearchSnapshot.MaxPageSize + 1, false)]
    [InlineData(false, MemberSearchSnapshot.MaxPageSize, true)]
    [InlineData(true, MemberSearchSnapshot.MaxPageSize + 1, true)]
    [InlineData(true, MemberReading.AdminListLimit, false)]
    public async Task Availability_AgentMissingFromTheMemberList_IsInactiveOnlyWhenTheListIsWhole(bool admin, int size, bool gone)
    {
        (_, IRoutingSocketClient omni, _) = Create();
        Availability(omni, new(s_m1, AgentAvailability.Available, true, 0), new(s_gone, AgentAvailability.Available, true, 0));
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        Guid[] ids = [.. Enumerable.Range(0, size).Select(static _ => Guid.CreateVersion7())];
        IReadOnlyList<OrganizationMemberSnapshot> basic = [.. ids.Select(static id => new OrganizationMemberSnapshot(id, "A", "a@example.test"))];
        IReadOnlyList<AdminMemberSnapshot> all = [.. ids.Select(static id => new AdminMemberSnapshot(id, "A", "a@example.test", MemberStatus.Active, false, [], 0, 0, 0))];
        FakeMemberDirectory.Serve(identity, basic);
        _ = identity.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, all)));
        using RoutingScreen screen = new(() => omni, () => identity, s_account, can: _ => admin);

        await screen.LoadAsync();

        Assert.Equal(gone ? AgentBlocker.Inactive : AgentBlocker.None, screen.BlockerOf(s_gone));
        Assert.Equal(gone, screen.IsGone(s_gone));
        Assert.Equal(!gone, screen.SomeNamesMissing);
        Assert.Equal(gone, screen.PoolCannotReceive);
    }

    [Fact]
    public async Task Availability_AdminListNamesAnInactiveMember_AndLeavesThemOutOfThePicker()
    {
        (_, IRoutingSocketClient omni, _) = Create();
        Availability(omni, new AgentAvailabilitySnapshot(s_m1, AgentAvailability.Available, true, 0));
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        IReadOnlyList<AdminMemberSnapshot> all =
        [
            new(s_m1, "Mai", "mai@example.test", MemberStatus.Disabled, false, [], 0, 0, 0),
            new(s_m2, "Nam", "nam@example.test", MemberStatus.Active, false, [], 0, 0, 0),
        ];
        _ = identity.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, all)));
        FakeMemberDirectory.Serve(identity, [new(s_m2, "Nam", "nam@example.test")]);
        using RoutingScreen screen = new(() => omni, () => identity, s_account, can: static _ => true);

        await screen.LoadAsync();

        Assert.Equal("Mai", screen.DisplayNameOf(s_m1));
        Assert.Equal(AgentBlocker.Inactive, screen.BlockerOf(s_m1));
        await screen.Search.OpenAsync();
        Assert.Equal([s_m2], screen.Search.Results.Select(static m => m.MemberId));
    }

    [Fact]
    public async Task Availability_IsReadAgainEveryMinute_AndNotAfterThePageIsLeftOrWhileOffline()
    {
        (_, IRoutingSocketClient omni, _) = Create();
        Availability(omni, new AgentAvailabilitySnapshot(s_m1, AgentAvailability.Available, false, 0));
        FakeTimeProvider time = new();
        using RoutingScreen screen = new(() => omni, () => null, s_account, time);
        await screen.LoadAsync();

        Availability(omni, new AgentAvailabilitySnapshot(s_m1, AgentAvailability.Away, true, 0));
        time.Advance(TimeSpan.FromSeconds(60));
        Assert.Equal(AgentBlocker.Away, screen.BlockerOf(s_m1));

        screen.SetOffline(true);
        Assert.Null(screen.BlockerOf(s_m1));
        time.Advance(TimeSpan.FromSeconds(60));
        _ = await omni.Received(2).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());

        screen.SetOffline(false);
        Assert.Equal(AgentBlocker.Away, screen.BlockerOf(s_m1));

        screen.Dispose();
        time.Advance(TimeSpan.FromSeconds(60));
        _ = await omni.Received(3).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Availability_FailedReRead_RemovesTheMarks_AndARefusalIsRemembered()
    {
        (RoutingScreen screen, IRoutingSocketClient omni, _) = Create();
        Availability(omni, new AgentAvailabilitySnapshot(s_m1, AgentAvailability.Away, true, 0));
        await screen.LoadAsync();
        _ = omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ListAgentAvailabilityOutcome>(new TimeoutException()));

        await screen.LoadAvailabilityAsync();

        Assert.Null(screen.BlockerOf(s_m1));
        _ = omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Forbidden, [])));
        await screen.LoadAvailabilityAsync();
        Assert.True(screen.AvailabilityForbidden);
    }

    [Theory]
    [InlineData("mode")]
    [InlineData("online")]
    [InlineData("shuffle")]
    [InlineData("keepReturning")]
    [InlineData("maxUnreplied")]
    [InlineData("applyNow")]
    [InlineData("weight")]
    [InlineData("add")]
    [InlineData("remove")]
    [InlineData("order")]
    public async Task IsChanged_FollowsEachEdit_AndGoesWhenItIsTakenBack(string edit)
    {
        (RoutingScreen screen, _, _) = Create();
        Assert.False(screen.IsChanged);
        await screen.LoadAsync();
        Assert.False(screen.IsChanged);

        Action back;
        switch (edit)
        {
            case "mode":
                screen.Mode = RoutingMode.Manual;
                back = () => screen.Mode = s_loaded.Mode;
                break;
            case "online":
                screen.OnlinePolicy = OnlinePolicy.OnlineOnly;
                back = () => screen.OnlinePolicy = s_loaded.OnlinePolicy;
                break;
            case "shuffle":
                screen.ShuffleEachCycle = true;
                back = () => screen.ShuffleEachCycle = false;
                break;
            case "keepReturning":
                screen.KeepReturningCustomerAgent = true;
                back = () => screen.KeepReturningCustomerAgent = false;
                break;
            case "maxUnreplied":
                screen.MaxUnrepliedPerAgent = 6;
                back = () => screen.MaxUnrepliedPerAgent = 5;
                break;
            case "applyNow":
                screen.ApplyNewWeightsNow = true;
                back = () => screen.ApplyNewWeightsNow = false;
                break;
            case "weight":
                screen.Agents[0].Weight = 3;
                back = () => screen.Agents[0].Weight = 2;
                break;
            case "add":
                Assert.True(screen.AddAgent(s_m2));
                back = () => screen.RemoveAgent(2);
                break;
            case "remove":
                screen.RemoveAgent(1);
                back = () =>
                {
                    Assert.True(screen.AddAgent(s_gone));
                    screen.Agents[1].Weight = 4;
                };
                break;
            default:
                screen.MoveUp(1);
                back = () => screen.MoveUp(1);
                break;
        }

        Assert.True(screen.IsChanged);
        back();
        Assert.False(screen.IsChanged);
    }

    [Fact]
    public async Task IsChanged_IsGoneAfterASave()
    {
        (RoutingScreen screen, _, _) = Create();
        await screen.LoadAsync();
        screen.MoveUp(1);
        screen.ApplyNewWeightsNow = true;

        Assert.True(await screen.SaveAsync());

        Assert.False(screen.IsChanged);
    }
}
