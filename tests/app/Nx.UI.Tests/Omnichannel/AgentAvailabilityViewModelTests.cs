// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class AgentAvailabilityViewModelTests
{
    private static readonly Guid s_lan = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_minh = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly Guid s_stranger = Guid.Parse("01930000-0000-7000-8000-00000000c003");

    private sealed class QueuedDispatcher : IUIDispatcher
    {
        public List<Action> Queue { get; } = [];

        public void Post(Action action) => this.Queue.Add(action);

        public void RunAll()
        {
            Action[] items = [.. this.Queue];
            this.Queue.Clear();
            foreach (Action a in items)
            {
                a();
            }
        }
    }

    private sealed class SyncDispatcher : IUIDispatcher
    {
        public void Post(Action action) => action();
    }

    private sealed class Subscription(FakeClient owner) : IDisposable
    {
        public void Dispose() => owner.Unsubscribed++;
    }

    private sealed class FakeClient : IAgentAvailabilityClient
    {
        public List<AgentAvailabilityItem> Rows { get; } = [];

        public OpStatus ListStatus { get; set; } = OpStatus.Ok;

        public bool Gated { get; set; }

        public List<TaskCompletionSource<(OpStatus, IReadOnlyList<AgentAvailabilityItem>)>> Pending { get; } = [];

        public int ListCalls { get; private set; }

        public List<AgentAvailability> SetCalls { get; } = [];

        public TaskCompletionSource<OpStatus>? SetGate { get; set; }

        public OpStatus SetResult { get; set; } = OpStatus.Ok;

        public Action<AgentAvailabilityItem>? Callback { get; private set; }

        public int Unsubscribed { get; set; }

        public Task<(OpStatus Status, IReadOnlyList<AgentAvailabilityItem> Agents)> ListAsync(CancellationToken ct = default)
        {
            this.ListCalls++;
            if (this.Gated)
            {
                TaskCompletionSource<(OpStatus, IReadOnlyList<AgentAvailabilityItem>)> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                this.Pending.Add(tcs);
                return tcs.Task;
            }

            return Task.FromResult<(OpStatus, IReadOnlyList<AgentAvailabilityItem>)>((this.ListStatus, [.. this.Rows]));
        }

        public Task<OpStatus> SetOwnAsync(AgentAvailability availability, CancellationToken ct = default)
        {
            this.SetCalls.Add(availability);
            return this.SetGate?.Task ?? Task.FromResult(this.SetResult);
        }

        public IDisposable Subscribe(Action<AgentAvailabilityItem> onChanged)
        {
            this.Callback = onChanged;
            return new Subscription(this);
        }
    }

    private sealed class Harness
    {
        public Harness(IUIDispatcher? dispatcher = null, bool withClient = true, bool connection = false, params string[] permissions)
        {
            this.Session = connection
                ? Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>()
                : Substitute.For<IWorkspaceSession>();
            this.Permissions = OmnichannelPermissionSet.Create(permissions);
            _ = this.Session.Account.Returns(SessionHarness.NewAccount());
            _ = this.Session.OmnichannelPermissions.Returns(_ => this.Permissions);
            _ = this.Session.AgentAvailabilityClient.Returns(withClient ? this.Client : null);
            _ = this.Session.LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<ConversationMemberItem>>(this.Directory));
            this.Vm = new AgentAvailabilityViewModel(this.Session, dispatcher ?? new SyncDispatcher());
        }

        public IWorkspaceSession Session { get; }

        public FakeClient Client { get; } = new();

        public OmnichannelPermissionSet Permissions { get; set; }

        public List<ConversationMemberItem> Directory { get; } =
        [
            new() { MemberId = SessionHarness.Me, DisplayName = "Tôi" },
            new() { MemberId = s_lan, DisplayName = "Lan" },
            new() { MemberId = s_minh, DisplayName = "Minh" },
        ];

        public AgentAvailabilityViewModel Vm { get; }
    }

    private static AgentAvailabilityItem Row(Guid id, AgentAvailability a, bool online = true, int unreplied = 0) => new(id, a, online, unreplied);

    private static string[] Reader => [OmnichannelPermissions.Read];

    private static string[] Supervisor => [OmnichannelPermissions.Read, OmnichannelPermissions.Assign];

    private static void SeedThree(Harness h)
    {
        h.Client.Rows.AddRange(
        [
            Row(s_minh, AgentAvailability.Locked),
            Row(s_lan, AgentAvailability.Away, online: false),
            Row(SessionHarness.Me, AgentAvailability.Available),
        ]);
    }

    [Fact]
    public async Task Start_WithoutClient_IsNotSupportedAndNeverCalls()
    {
        Harness h = new(withClient: false, permissions: Reader);

        await h.Vm.StartAsync().ConfigureAwait(true);

        Assert.False(h.Vm.IsSupported);
        Assert.False(h.Vm.CanUse);
        Assert.Equal(0, h.Client.ListCalls);
        Assert.Null(h.Client.Callback);
    }

    [Fact]
    public async Task Start_WithoutReadPermission_DoesNothing()
    {
        Harness h = new();

        await h.Vm.StartAsync().ConfigureAwait(true);

        Assert.False(h.Vm.CanUse);
        Assert.Equal(0, h.Client.ListCalls);
        Assert.Null(h.Client.Callback);
    }

    [Fact]
    public async Task Start_LoadsOwnAvailabilityFromTheCallerRow()
    {
        Harness h = new(permissions: Reader);
        h.Client.Rows.Add(Row(SessionHarness.Me, AgentAvailability.Away));

        await h.Vm.StartAsync().ConfigureAwait(true);
        await h.Vm.StartAsync().ConfigureAwait(true);

        Assert.Equal(AgentAvailability.Away, h.Vm.OwnAvailability);
        Assert.True(h.Vm.IsOwnAway);
        Assert.Equal(1, h.Client.ListCalls);
    }

    [Fact]
    public async Task Set_Away_AppliesOptimisticallyThenKeepsOnOk()
    {
        Harness h = new(permissions: Reader);
        await h.Vm.StartAsync().ConfigureAwait(true);
        h.Client.SetGate = new TaskCompletionSource<OpStatus>(TaskCreationOptions.RunContinuationsAsynchronously);

        Task pending = h.Vm.SetAwayCommand.ExecuteAsync(null);

        Assert.Equal(AgentAvailability.Away, h.Vm.OwnAvailability);
        Assert.True(h.Vm.IsBusy);
        h.Client.SetGate.SetResult(OpStatus.Ok);
        await pending.ConfigureAwait(true);
        Assert.Equal(AgentAvailability.Away, h.Vm.OwnAvailability);
        Assert.Equal(AgentAvailabilityFailure.None, h.Vm.LastFailure);
        Assert.False(h.Vm.IsBusy);
        Assert.Equal([AgentAvailability.Away], h.Client.SetCalls);
    }

    [Fact]
    public async Task Set_Forbidden_RevertsAndSetsForbiddenFailure()
    {
        Harness h = new(permissions: Reader);
        await h.Vm.StartAsync().ConfigureAwait(true);
        h.Client.SetResult = OpStatus.Forbidden;

        await h.Vm.SetAwayCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(AgentAvailability.Available, h.Vm.OwnAvailability);
        Assert.Equal(AgentAvailabilityFailure.Forbidden, h.Vm.LastFailure);
        Assert.Equal(2, h.Client.ListCalls);
    }

    [Fact]
    public async Task Set_OtherError_RevertsAndSetsFailedFailure()
    {
        Harness h = new(permissions: Reader);
        await h.Vm.StartAsync().ConfigureAwait(true);
        h.Client.SetResult = OpStatus.Invalid;

        await h.Vm.SetAwayCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(AgentAvailability.Available, h.Vm.OwnAvailability);
        Assert.Equal(AgentAvailabilityFailure.Failed, h.Vm.LastFailure);
        Assert.Equal(1, h.Client.ListCalls);
    }

    [Fact]
    public async Task Set_WhileLocked_IsNotAllowed()
    {
        Harness h = new(permissions: Reader);
        h.Client.Rows.Add(Row(SessionHarness.Me, AgentAvailability.Locked));
        await h.Vm.StartAsync().ConfigureAwait(true);

        Assert.False(h.Vm.CanChangeOwn);
        Assert.False(h.Vm.SetAvailableCommand.CanExecute(null));
        await h.Vm.SetAvailableCommand.ExecuteAsync(null).ConfigureAwait(true);
        await h.Vm.SetAwayCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(h.Client.SetCalls);
        Assert.Equal(AgentAvailability.Locked, h.Vm.OwnAvailability);
    }

    [Fact]
    public async Task Set_SameValue_DoesNotCallServer()
    {
        Harness h = new(permissions: Reader);
        await h.Vm.StartAsync().ConfigureAwait(true);

        await h.Vm.SetAvailableCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(h.Client.SetCalls);
    }

    [Fact]
    public async Task Team_HiddenWithoutAssignPermission()
    {
        Harness h = new(permissions: Reader);
        SeedThree(h);

        await h.Vm.StartAsync().ConfigureAwait(true);

        Assert.False(h.Vm.CanViewTeam);
        Assert.Empty(h.Vm.Team);
        Assert.Equal(AgentAvailability.Available, h.Vm.OwnAvailability);
        _ = await h.Session.DidNotReceive().LoadOrganizationDirectoryAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Team_ShownAndSortedForAssignHolder()
    {
        Harness h = new(permissions: Supervisor);
        SeedThree(h);
        h.Client.Rows.Add(Row(s_stranger, AgentAvailability.Available, online: false));
        h.Directory.Add(new ConversationMemberItem { MemberId = s_stranger, DisplayName = "An" });

        await h.Vm.StartAsync().ConfigureAwait(true);

        Assert.True(h.Vm.CanViewTeam);
        Assert.Equal(
            [SessionHarness.Me, s_stranger, s_lan, s_minh],
            [.. h.Vm.Team.Select(r => r.MemberId)]);
        Assert.Equal(["Tôi", "An", "Lan", "Minh"], [.. h.Vm.Team.Select(r => r.DisplayName)]);
        Assert.True(h.Vm.Team[0].IsSelf);
        Assert.Equal(2, h.Vm.AvailableCount);
        Assert.Equal(1, h.Vm.AwayCount);
        Assert.Equal(1, h.Vm.LockedCount);
    }

    [Fact]
    public async Task Push_UpdatesOwnRowAndTeamInPlace()
    {
        Harness h = new(permissions: Supervisor);
        SeedThree(h);
        await h.Vm.StartAsync().ConfigureAwait(true);
        List<AgentAvailabilityRowViewModel> before = [.. h.Vm.Team];
        int collectionResets = 0;
        h.Vm.Team.CollectionChanged += (_, e) => collectionResets += e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset ? 1 : 0;

        h.Client.Callback!(Row(SessionHarness.Me, AgentAvailability.Away));
        h.Client.Callback!(Row(s_minh, AgentAvailability.Available));

        Assert.Equal(AgentAvailability.Away, h.Vm.OwnAvailability);
        Assert.Equal(3, h.Vm.Team.Count);
        Assert.Equal(0, collectionResets);
        Assert.Equal([s_minh, SessionHarness.Me, s_lan], [.. h.Vm.Team.Select(r => r.MemberId)]);
        Assert.Equal(1, h.Vm.AvailableCount);
        Assert.Equal(2, h.Vm.AwayCount);
        Assert.Equal(0, h.Vm.LockedCount);
        Assert.Equal(3, before.Count);
        Assert.Equal(1, h.Client.ListCalls);
    }

    [Fact]
    public async Task Push_ForUnknownMember_TriggersOneRefresh()
    {
        Harness h = new(permissions: Supervisor);
        SeedThree(h);
        await h.Vm.StartAsync().ConfigureAwait(true);
        h.Client.Gated = true;

        h.Client.Callback!(Row(s_stranger, AgentAvailability.Away));
        h.Client.Callback!(Row(s_stranger, AgentAvailability.Available));

        Assert.Equal(2, h.Client.ListCalls);
        h.Client.Pending[0].SetResult((OpStatus.Ok, []));
    }

    [Fact]
    public async Task Push_BurstForMemberWithoutAName_CausesOneRefreshAndNoRepeat()
    {
        Harness h = new(permissions: Supervisor);
        SeedThree(h);
        await h.Vm.StartAsync().ConfigureAwait(true);
        h.Client.Gated = true;

        h.Client.Callback!(Row(s_stranger, AgentAvailability.Away));
        h.Client.Callback!(Row(s_stranger, AgentAvailability.Available));
        h.Client.Callback!(Row(s_stranger, AgentAvailability.Away));
        Assert.Equal(2, h.Client.ListCalls);
        h.Client.Pending[0].SetResult((OpStatus.Ok, [Row(s_stranger, AgentAvailability.Away)]));
        await Task.Yield();

        h.Client.Callback!(Row(s_stranger, AgentAvailability.Available));

        Assert.Equal(2, h.Client.ListCalls);
    }

    [Fact]
    public async Task LateReadGrant_StartsAndRevokeStops()
    {
        Harness h = new();
        h.Client.Rows.Add(Row(SessionHarness.Me, AgentAvailability.Away));
        await h.Vm.StartAsync().ConfigureAwait(true);
        Assert.Null(h.Client.Callback);
        Assert.Equal(0, h.Client.ListCalls);

        h.Permissions = OmnichannelPermissionSet.Create(Reader);
        h.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(h.Permissions);

        Assert.NotNull(h.Client.Callback);
        Assert.Equal(1, h.Client.ListCalls);
        Assert.Equal(AgentAvailability.Away, h.Vm.OwnAvailability);

        h.Permissions = OmnichannelPermissionSet.Empty;
        h.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(h.Permissions);

        Assert.Equal(1, h.Client.Unsubscribed);
        Assert.False(h.Vm.CanUse);
    }

    [Fact]
    public async Task Refresh_StaleResultIsIgnored()
    {
        Harness h = new(permissions: Reader);
        h.Client.Gated = true;
        Task first = h.Vm.RefreshAsync();
        Task second = h.Vm.RefreshAsync();

        h.Client.Pending[1].SetResult((OpStatus.Ok, [Row(SessionHarness.Me, AgentAvailability.Away)]));
        await second.ConfigureAwait(true);
        h.Client.Pending[0].SetResult((OpStatus.Ok, [Row(SessionHarness.Me, AgentAvailability.Locked)]));
        await first.ConfigureAwait(true);

        Assert.Equal(AgentAvailability.Away, h.Vm.OwnAvailability);
    }

    [Fact]
    public async Task Reconnect_ResyncsAfterConnected()
    {
        Harness h = new(connection: true, permissions: Reader);
        await h.Vm.StartAsync().ConfigureAwait(true);
        h.Client.Rows.Add(Row(SessionHarness.Me, AgentAvailability.Away));
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)h.Session;

        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
        Assert.Equal(1, h.Client.ListCalls);
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

        Assert.Equal(2, h.Client.ListCalls);
        Assert.Equal(AgentAvailability.Away, h.Vm.OwnAvailability);
    }

    [Fact]
    public async Task PermissionRevoked_ClearsTeam()
    {
        Harness h = new(permissions: Supervisor);
        SeedThree(h);
        await h.Vm.StartAsync().ConfigureAwait(true);
        Assert.Equal(3, h.Vm.Team.Count);

        h.Permissions = OmnichannelPermissionSet.Create(Reader);
        h.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(h.Permissions);

        Assert.False(h.Vm.CanViewTeam);
        Assert.Empty(h.Vm.Team);
        Assert.Equal(0, h.Vm.AvailableCount);
    }

    [Fact]
    public async Task Dispose_UnsubscribesAndIgnoresLatePush()
    {
        QueuedDispatcher dispatcher = new();
        Harness h = new(dispatcher, permissions: Supervisor);
        SeedThree(h);
        await h.Vm.StartAsync().ConfigureAwait(true);

        h.Client.Callback!(Row(s_lan, AgentAvailability.Available));
        _ = Assert.Single(dispatcher.Queue);
        h.Vm.Dispose();
        h.Vm.Dispose();
        dispatcher.RunAll();

        Assert.Equal(1, h.Client.Unsubscribed);
        Assert.Equal(AgentAvailability.Away, h.Vm.Team.Single(r => r.MemberId == s_lan).Availability);
        Assert.Equal(1, h.Vm.AwayCount);
    }
}
