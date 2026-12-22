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
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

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
        _ = session.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.IsChannelAccountManager(Arg.Any<Guid>()).Returns(call => isManager(call.Arg<Guid>()));
        _ = session.SetOmnichannelAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult((OpStatus.Ok, call.Arg<IReadOnlyList<Guid>>(), "Tôi")));
        return session;
    }

    [Fact]
    public async Task CanAssignActiveRoom_AssignHolder_IsTrueForEveryAccount()
    {
        IWorkspaceSession session = CreateSession(Perms(OmnichannelPermissions.Read, OmnichannelPermissions.Assign), _ => false);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.CustomerInfo.OmnichannelAssignment.CanAssignActiveRoom);
            Assert.True(vm.CustomerInfo.OmnichannelAssignment.CanAssignToSelf);
        }
    }

    [Fact]
    public async Task CanAssignActiveRoom_AgentWithoutAssign_IsFalse()
    {
        IWorkspaceSession session = CreateSession(Perms(OmnichannelPermissions.Read, OmnichannelPermissions.Handle), _ => false);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.OmnichannelAssignment.CanAssignActiveRoom);
            Assert.False(vm.CustomerInfo.OmnichannelAssignment.CanAssignToSelf);
        }
    }

    [Fact]
    public async Task CanAssignActiveRoom_ManagerOfTheRoomsAccount_IsTrue()
    {
        IWorkspaceSession session = CreateSession(Perms(OmnichannelPermissions.Read), id => id == s_account);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.True(vm.CustomerInfo.OmnichannelAssignment.CanAssignActiveRoom);
            Assert.True(vm.CustomerInfo.OmnichannelAssignment.CanAssignToSelf);
        }
    }

    [Fact]
    public async Task CanAssignActiveRoom_ManagerOfAnotherAccount_IsFalse()
    {
        IWorkspaceSession session = CreateSession(Perms(OmnichannelPermissions.Read), id => id == s_otherAccount);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(vm.CustomerInfo.OmnichannelAssignment.CanAssignActiveRoom);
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
            session.ChannelAccountNoticesChanged += Raise.Event<Action<IReadOnlyList<ChannelAccountNoticeItem>>>(none);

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

            _ = await session.DidNotReceive().SetOmnichannelAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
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

            _ = await session.Received(1).SetOmnichannelAssigneesAsync(
                ChannelVmFixture.Room,
                Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1 && ids[0] == ChannelSessionFixture.Me),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task IsChannelAccountManager_UsesManagerFromListAndPush()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        Action<ChannelAccountSnapshot>? push = null;
        _ = socket.Messages.SubscribeRoomTimeline(Arg.Any<Action<ChatTimelinePush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Rooms.SubscribeRoomListChanges(Arg.Any<Action<ChatRoomListPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Labels.SubscribeConversationLabelsChanged(Arg.Any<Action<IReadOnlyList<ConversationLabelSnapshot>>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Contacts.SubscribeContactsChanged(Arg.Any<Action<ContactsChangedPush>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelMessages.SubscribeChannelMessages(Arg.Any<Action<ChannelMessageSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.Conversations.SubscribeConversationChanges(Arg.Any<Action<ConversationSnapshot>>()).Returns(Substitute.For<IDisposable>());
        _ = socket.ChannelAccounts.SubscribeChannelAccountStatusChanges(Arg.Do<Action<ChannelAccountSnapshot>>(cb => push = cb)).Returns(Substitute.For<IDisposable>());
        _ = socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus Status, IReadOnlyList<Nx.Socket.Identity.OrganizationMemberSnapshot> Members)>((OpStatus.Ok, [])));
        _ = socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>()).Returns(new SyncRoomsOutcome(OpStatus.Ok, []));
        _ = socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(new SyncConversationsOutcome(OpStatus.Ok, []));
        ChannelAccountSnapshot managed = new(s_account, ChannelKind.ZaloPersonal, "A", ChannelAccountState.Active, string.Empty, 0, ChannelSessionFixture.Me);
        ChannelAccountSnapshot other = new(s_otherAccount, ChannelKind.ZaloPersonal, "B", ChannelAccountState.Active, string.Empty, 0, Guid.CreateVersion7());
        _ = socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(new ListChannelAccountsOutcome(OpStatus.Ok, [managed, other], false));

        SocketWorkspaceSession session = new(
            new ServerAccountDescriptor
            {
                ScopeKey = "0123456789abcdef",
                Server = new PinnedServerEndpoint
                {
                    HostKey = "chat.example.test:443",
                    WebSocketUrl = "wss://chat.example.test/ws/",
                    ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
                },
                OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
                OrganizationName = "Organization",
                OrganizationSlug = "organization",
                MemberId = ChannelSessionFixture.Me,
                DisplayName = "Tôi",
                EffectivePermissions = new HashSet<string>(),
            },
            socket,
            localStore: new InMemoryLocalWorkspaceStore("0123456789abcdef"));
        await using (session.ConfigureAwait(true))
        {
            _ = await session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.True(session.IsChannelAccountManager(s_account));
            Assert.False(session.IsChannelAccountManager(s_otherAccount));
            Assert.False(session.IsChannelAccountManager(Guid.CreateVersion7()));
            Assert.False(session.IsChannelAccountManager(Guid.Empty));

            push!(managed with { ManagerMemberId = Guid.Empty });
            Assert.False(session.IsChannelAccountManager(s_account));

            push(other with { ManagerMemberId = ChannelSessionFixture.Me });
            Assert.True(session.IsChannelAccountManager(s_otherAccount));
        }
    }
}
