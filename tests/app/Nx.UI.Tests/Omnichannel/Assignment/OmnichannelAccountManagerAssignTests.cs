// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Accounts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Assignment;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; view models and sessions are disposed via await using.")]
public sealed class OmnichannelAccountManagerAssignTests
{
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000e601");
    private static readonly Guid s_otherAccount = Guid.Parse("01930000-0000-7000-8000-00000000e602");

    private static OmnichannelPermissionSet Perms(params string[] nodes)
        => OmnichannelPermissionSet.Create(new HashSet<string>(nodes));

    private static IWorkspaceSession CreateSession(OmnichannelPermissionSet permissions, Func<Guid, bool> isManager)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(permissions);
        ConversationRoomItem room = new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Lan",
            ChannelContactId = ChannelVmFixture.Contact,
            ChannelAccountId = s_account,
            LastSeq = 1,
            LastActivityAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.ChannelAccounts.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.ChannelAccounts.IsChannelAccountManager(Arg.Any<Guid>()).Returns(call => isManager(call.Arg<Guid>()));
        _ = session.CustomerConversations.SetOmnichannelAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult((OpStatus.Ok, call.Arg<IReadOnlyList<Guid>>(), "Tôi")));
        return session;
    }

    // managed: the account the member manages (0 none, 1 the room's, 2 another one).
    [Theory]
    [InlineData(OmnichannelPermissions.Assign, 0, true)]
    [InlineData(OmnichannelPermissions.Handle, 0, false)]
    [InlineData(null, 1, true)]
    [InlineData(null, 2, false)]
    public async Task CanAssignActiveRoom_NeedsAssignOrManagingTheRoomsAccount(string? grant, int managed, bool expected)
    {
        string[] grants = grant is null ? [OmnichannelPermissions.Read] : [OmnichannelPermissions.Read, grant];
        IWorkspaceSession session = CreateSession(Perms(grants), id => (managed == 1 && id == s_account) || (managed == 2 && id == s_otherAccount));
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal(expected, vm.CustomerInfo.OmnichannelAssignment.CanAssignActiveRoom);
            Assert.Equal(expected, vm.CustomerInfo.OmnichannelAssignment.CanAssignToSelf);
        }
    }

    [Fact]
    public async Task CanAssignActiveRoom_AfterAccountPushRemovesManager_BecomesFalse()
    {
        bool manager = true;
        IWorkspaceSession session = CreateSession(Perms(OmnichannelPermissions.Read), id => manager && id == s_account);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.CustomerInfo.OmnichannelAssignment.CanAssignActiveRoom);
            List<string?> raised = [];
            vm.CustomerInfo.OmnichannelAssignment.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

            manager = false;
            IReadOnlyList<ChannelAccountNoticeItem> none = [];
            session.ChannelAccounts.ChannelAccountNoticesChanged += Raise.Event<Action<IReadOnlyList<ChannelAccountNoticeItem>>>(none);

            Assert.False(vm.CustomerInfo.OmnichannelAssignment.CanAssignActiveRoom);
            Assert.Contains(nameof(OmnichannelAssignmentViewModel.CanAssignActiveRoom), raised);
            Assert.Contains(nameof(OmnichannelAssignmentViewModel.CanAssignToSelf), raised);
        }
    }

    [Fact]
    public async Task AssignCommands_WhenNotAllowed_SendNothing()
    {
        IWorkspaceSession session = CreateSession(Perms(OmnichannelPermissions.Read, OmnichannelPermissions.Handle), _ => false);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.CustomerInfo.OmnichannelAssignment.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.CustomerInfo.OmnichannelAssignment.UnassignAllCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.CustomerConversations.DidNotReceive().SetOmnichannelAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AssignCommands_ManagerOfRoomsAccount_SendAssignees()
    {
        IWorkspaceSession session = CreateSession(Perms(OmnichannelPermissions.Read), id => id == s_account);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.CustomerInfo.OmnichannelAssignment.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.CustomerConversations.Received(1).SetOmnichannelAssigneesAsync(
                ChannelVmFixture.Room,
                Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1 && ids[0] == ChannelSessionFixture.Me),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task IsChannelAccountManager_UsesManagerFromListAndPush()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            ChannelAccountSnapshot managed = new(s_account, ChannelKind.ZaloPersonal, "A", ChannelAccountState.Active, string.Empty, 0, SessionHarness.Me);
            ChannelAccountSnapshot other = new(s_otherAccount, ChannelKind.ZaloPersonal, "B", ChannelAccountState.Active, string.Empty, 0, Guid.CreateVersion7());
            _ = h.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(new ListChannelAccountsOutcome(OpStatus.Ok, [managed, other], false));
            await h.SeedChannelRoomsAsync().ConfigureAwait(true);

            Assert.True(h.Session.ChannelAccounts.IsChannelAccountManager(s_account));
            Assert.False(h.Session.ChannelAccounts.IsChannelAccountManager(s_otherAccount));
            Assert.False(h.Session.ChannelAccounts.IsChannelAccountManager(Guid.CreateVersion7()));
            Assert.False(h.Session.ChannelAccounts.IsChannelAccountManager(Guid.Empty));

            h.PushChannelAccount(managed with { ManagerMemberId = Guid.Empty });
            Assert.False(h.Session.ChannelAccounts.IsChannelAccountManager(s_account));

            h.PushChannelAccount(other with { ManagerMemberId = SessionHarness.Me });
            Assert.True(h.Session.ChannelAccounts.IsChannelAccountManager(s_otherAccount));
        }
    }
}
