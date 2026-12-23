// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class OmnichannelAssignmentViewModelTests
{
    private static readonly Guid s_self = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly Guid s_third = Guid.Parse("01930000-0000-7000-8000-00000000c003");
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-00000000c0ff");
    private static readonly Guid s_account = Guid.Parse("01930000-0000-7000-8000-00000000c0aa");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = Substitute.For<IWorkspaceSession>();

        public FakeActiveRoomContext Context { get; } = new();

        public bool CanAssign { get; set; } = true;

        public List<ConversationRoomItem> Applied { get; } = [];

        public OmnichannelAssignmentViewModel Vm { get; }

        public Harness(IReadOnlyList<Guid>? assigned = null, bool omnichannel = true, bool selfInDirectory = false)
        {
            ConversationRoomItem room = new()
            {
                RoomId = s_roomId,
                Section = omnichannel ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat,
                Kind = ConversationKind.ExternalCustomer,
                Title = "Lan",
                ChannelAccountId = s_account,
                AssigneeMemberIds = assigned ?? [s_other],
                AssigneeName = "Tùng",
            };
            this.Context.ActiveRoomId = s_roomId;
            this.Context.ActiveRoom = room;
            this.Context.IsOmnichannelRoom = omnichannel;
            List<ConversationMemberItem> directory =
            [
                new ConversationMemberItem { MemberId = s_other, DisplayName = "Nguyễn Văn Tùng", RoleLabel = "Agent", IsOnline = true },
                new ConversationMemberItem { MemberId = s_third, DisplayName = "Lê Hoa", RoleLabel = "Agent" },
            ];
            if (selfInDirectory)
            {
                directory.Add(new ConversationMemberItem { MemberId = s_self, DisplayName = "Tôi", RoleLabel = "Agent" });
            }

            DirectoryStub.Answers(this.Session, directory);
            this.Vm = new OmnichannelAssignmentViewModel(
                this.Session,
                new LocalizationService(),
                this.Context,
                () => new ServerAccountDescriptor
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
                    MemberId = s_self,
                    DisplayName = "Tôi",
                },
                () => true,
                () => this.CanAssign,
                updated =>
                {
                    this.Applied.Add(updated);
                    this.Context.ActiveRoom = updated;
                },
                _ => { },
                (_, _) => { },
                time: this.Time);
        }

        public FakeTimeProvider Time { get; } = new();

        public async Task ShowAsync()
        {
            this.Vm.Show(this.Context.ActiveRoom!);
            await this.Vm.NamesResolved.ConfigureAwait(true);
            await this.Vm.OpenPickerCommand.ExecuteAsync(null).ConfigureAwait(true);
        }
    }

    [Fact]
    public void CanAssignActiveRoom_WhenNotOmnichannelRoom_IsFalse()
    {
        Harness h = new(omnichannel: false);
        Assert.False(h.Vm.CanAssignActiveRoom);
        Assert.False(h.Vm.CanAssignToSelf);
    }

    [Fact]
    public void CanAssignActiveRoom_WithAssignPermission_IsTrue()
    {
        Harness h = new();
        Assert.True(h.Vm.CanAssignActiveRoom);
    }

    [Fact]
    public void CanAssignActiveRoom_WithoutPermissionButManagerOfRoomAccount_IsTrue()
    {
        Harness h = new() { CanAssign = false };
        Assert.False(h.Vm.CanAssignActiveRoom);
        _ = h.Session.IsChannelAccountManager(s_account).Returns(true);
        Assert.True(h.Vm.CanAssignActiveRoom);
    }

    [Fact]
    public void CanAssignToSelf_WhenSelfAlreadyAssigned_IsFalse()
    {
        Harness h = new(assigned: [s_self]);
        Assert.True(h.Vm.CanAssignActiveRoom);
        Assert.False(h.Vm.CanAssignToSelf);
    }

    [Fact]
    public async Task AssignToMe_WhenNotAllowed_SendsNothing()
    {
        Harness h = new() { CanAssign = false };
        await h.Vm.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.DidNotReceiveWithAnyArgs().SetOmnichannelAssigneesAsync(default, default!, default).ConfigureAwait(true);
        Assert.Empty(h.Applied);
    }

    [Fact]
    public async Task AssignToMe_WhenAllowed_SendsExistingPlusSelfAndAppliesResolvedRoom()
    {
        Harness h = new();
        _ = h.Session.SetOmnichannelAssigneesAsync(s_roomId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<Guid>, string)>((OpStatus.Ok, [s_other, s_self], "Tùng, Tôi")));
        await h.ShowAsync().ConfigureAwait(true);

        await h.Vm.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SetOmnichannelAssigneesAsync(
            s_roomId,
            Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { s_other, s_self })),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        ConversationRoomItem applied = Assert.Single(h.Applied);
        Assert.Equal([s_other, s_self], applied.AssigneeMemberIds);
        Assert.Equal("Tùng, Tôi", applied.AssigneeName);
        Assert.Equal(2, h.Vm.AssignedAgents.Count);
        Assert.Equal("Tùng, Tôi", h.Vm.Summary);
        Assert.False(h.Vm.CanAssignToSelf);
    }

    [Fact]
    public async Task AssignToMe_WhenSessionFails_AppliesNothing()
    {
        Harness h = new();
        _ = h.Session.SetOmnichannelAssigneesAsync(s_roomId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<Guid>, string)>((OpStatus.Forbidden, [], string.Empty)));
        await h.ShowAsync().ConfigureAwait(true);

        await h.Vm.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Empty(h.Applied);
        _ = Assert.Single(h.Vm.AssignedAgents);
    }

    [Fact]
    public async Task UnassignAll_SendsEmptyAssigneeList()
    {
        Harness h = new();
        _ = h.Session.SetOmnichannelAssigneesAsync(s_roomId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<Guid>, string)>((OpStatus.Ok, [], string.Empty)));
        await h.ShowAsync().ConfigureAwait(true);

        await h.Vm.UnassignAllCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SetOmnichannelAssigneesAsync(
            s_roomId,
            Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == 0),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(h.Vm.AssignedAgents);
        Assert.False(h.Vm.HasAssignee);
    }

    [Fact]
    public async Task SearchQuery_FiltersCandidatesIgnoringDiacritics()
    {
        Harness h = new(selfInDirectory: true);
        await h.ShowAsync().ConfigureAwait(true);
        Assert.Equal(3, h.Vm.Candidates.Count);

        h.Vm.SearchQuery = "tung";
        h.Time.Advance(MemberSearch.Debounce);
        await h.Vm.Search.Settled.ConfigureAwait(true);

        OmnichannelAssigneeOptionViewModel match = Assert.Single(h.Vm.Candidates);
        Assert.Equal(s_other, match.MemberId);
    }

    [Fact]
    public async Task Show_WhenSelfMissingFromDirectory_AddsSelfCandidateFirst()
    {
        Harness h = new();
        await h.ShowAsync().ConfigureAwait(true);

        Assert.Equal(3, h.Vm.Candidates.Count);
        Assert.Equal(s_self, h.Vm.Candidates[0].MemberId);
        Assert.True(h.Vm.Candidates[0].IsSelf);
        Assert.True(h.Vm.Candidates.Single(c => c.MemberId == s_other).IsSelected);
    }

    [Fact]
    public async Task CandidateSelect_TogglesMemberOnAndOff()
    {
        Harness h = new();
        _ = h.Session.SetOmnichannelAssigneesAsync(s_roomId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<(OpStatus, IReadOnlyList<Guid>, string)>((OpStatus.Ok, call.ArgAt<IReadOnlyList<Guid>>(1), "x")));
        await h.ShowAsync().ConfigureAwait(true);

        await h.Vm.Candidates.Single(c => c.MemberId == s_third).SelectCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal([s_other, s_third], h.Applied[^1].AssigneeMemberIds);

        await h.Vm.Candidates.Single(c => c.MemberId == s_third).SelectCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal([s_other], h.Applied[^1].AssigneeMemberIds);
    }

    [Fact]
    public async Task AssignedAgentRemove_SendsListWithoutThatMember()
    {
        Harness h = new(assigned: [s_other, s_third]);
        _ = h.Session.SetOmnichannelAssigneesAsync(s_roomId, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<(OpStatus, IReadOnlyList<Guid>, string)>((OpStatus.Ok, call.ArgAt<IReadOnlyList<Guid>>(1), "x")));
        await h.ShowAsync().ConfigureAwait(true);

        await h.Vm.AssignedAgents.Single(a => a.MemberId == s_other).RemoveCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = await h.Session.Received(1).SetOmnichannelAssigneesAsync(
            s_roomId,
            Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { s_third })),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Reset_ClearsListsAndRaisesHasAssigneeThenAssignRights()
    {
        Harness h = new();
        await h.ShowAsync().ConfigureAwait(true);
        List<string?> names = [];
        h.Vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        h.Vm.Reset();

        Assert.Empty(h.Vm.AssignedAgents);
        Assert.Empty(h.Vm.Candidates);
        Assert.Equal(
            [nameof(OmnichannelAssignmentViewModel.HasAssignee), nameof(OmnichannelAssignmentViewModel.CanAssignActiveRoom), nameof(OmnichannelAssignmentViewModel.CanAssignToSelf)],
            names);
    }

    [Fact]
    public void NotifyActiveRoomKindChanged_RaisesOnlyCanAssignToSelf()
    {
        Harness h = new();
        List<string?> names = [];
        h.Vm.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        h.Vm.NotifyActiveRoomKindChanged();

        Assert.Equal([nameof(OmnichannelAssignmentViewModel.CanAssignToSelf)], names);
    }
}
