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
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Xunit;

namespace Nx.UI.Tests.Rooms.Members;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class AddRoomMembersDialogViewModelTests
{
    private static readonly Guid s_self = Guid.Parse("01930000-0000-7000-8000-00000000b001");
    private static readonly Guid s_joined = Guid.Parse("01930000-0000-7000-8000-00000000b002");
    private static readonly Guid s_free = Guid.Parse("01930000-0000-7000-8000-00000000b003");
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000b0ff");

    private sealed class Harness
    {
        public IWorkspaceSession Session { get; } = TestSessions.Substitute();

        public bool CanOpen { get; set; } = true;

        public bool MayAdd { get; set; } = true;

        public Guid RoomId { get; set; } = s_room;

        public bool RoomGone { get; set; }

        public int MembersAddedCalls { get; private set; }

        public AddRoomMembersDialogViewModel Vm { get; }

        public FakeTimeProvider Time { get; } = new();

        public Harness()
        {
            DirectoryStub.Answers(this.Session, [
                    new ConversationMemberItem { MemberId = s_self, DisplayName = "Me" },
                    new ConversationMemberItem { MemberId = s_joined, DisplayName = "Joined Person" },
                    new ConversationMemberItem { MemberId = s_free, DisplayName = "Nguyễn Văn Tùng" },
                ], s_self);
            this.Vm = new AddRoomMembersDialogViewModel(
                this.Session,
                new LocalizationService(),
                () => this.CanOpen,
                () => this.RoomId,
                id => this.RoomGone ? null : new ConversationRoomItem { RoomId = id, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PublicChannel, Title = "Team" },
                () => s_self,
                () => [new ConversationMemberItem { MemberId = s_joined, DisplayName = "Joined Person" }],
                _ =>
                {
                    this.MembersAddedCalls++;
                    return Task.CompletedTask;
                },
                this.Time,
                _ => this.MayAdd);
        }

        public async Task OpenAsync() => await this.Vm.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    [Fact]
    public async Task Open_WhenCanOpenIsFalse_DoesNothing()
    {
        Harness h = new() { CanOpen = false };
        await h.OpenAsync();

        Assert.False(h.Vm.IsOpen);
        _ = await h.Session.MemberDirectory.DidNotReceive().SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<MemberSearchCursor?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Open_ListsColleaguesWithoutSelfAndMarksJoinedAsNotSelectable()
    {
        Harness h = new();
        await h.OpenAsync();

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(2, h.Vm.Candidates.Count);
        AddMemberCandidateViewModel joined = h.Vm.Candidates.Single(c => c.MemberId == s_joined);
        AddMemberCandidateViewModel free = h.Vm.Candidates.Single(c => c.MemberId == s_free);
        Assert.True(joined.IsAlreadyJoined);
        Assert.False(joined.CanSelect);
        Assert.False(free.IsAlreadyJoined);
        Assert.True(free.CanSelect);
        Assert.Equal(0, h.Vm.SelectedCount);
    }

    [Fact]
    public async Task SearchQuery_FiltersCandidatesIgnoringDiacritics()
    {
        Harness h = new();
        await h.OpenAsync();

        h.Vm.SearchQuery = "tung";
        h.Time.Advance(MemberSearch.Debounce);
        await h.Vm.Search.Settled.ConfigureAwait(true);

        _ = Assert.Single(h.Vm.Candidates);
        Assert.Equal(s_free, h.Vm.Candidates[0].MemberId);
    }

    [Fact]
    public async Task SelectingCandidate_UpdatesSelectedCountAndCanConfirm()
    {
        Harness h = new();
        await h.OpenAsync();
        Assert.False(h.Vm.CanConfirm);

        h.Vm.Candidates.Single(c => c.MemberId == s_free).IsSelected = true;

        Assert.Equal(1, h.Vm.SelectedCount);
        Assert.True(h.Vm.CanConfirm);
    }

    [Fact]
    public async Task Confirm_WithoutSelection_ClosesWithoutServerCall()
    {
        Harness h = new();
        await h.OpenAsync();

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.False(h.Vm.IsOpen);
        _ = await h.Session.RoomManagement.DidNotReceive().AddRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
        Assert.Equal(0, h.MembersAddedCalls);
    }

    [Fact]
    public async Task Confirm_Success_SendsSelectedIdsThenInvokesOnMembersAdded()
    {
        Harness h = new();
        int callsWhenSessionReturned = -1;
        _ = h.Session.RoomManagement.AddRoomMembersAsync(s_room, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                callsWhenSessionReturned = h.MembersAddedCalls;
                return Task.FromResult(OpStatus.Ok);
            });
        await h.OpenAsync();
        h.Vm.Candidates.Single(c => c.MemberId == s_free).IsSelected = true;

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.Equal(0, callsWhenSessionReturned);
        Assert.Equal(1, h.MembersAddedCalls);
        Assert.False(h.Vm.IsOpen);
        _ = await h.Session.RoomManagement.Received(1).AddRoomMembersAsync(
            s_room,
            Arg.Is<IReadOnlyList<Guid>>(ids => ids.Count == 1 && ids[0] == s_free),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirm_Failure_StaysOpenAndSkipsOnMembersAdded()
    {
        Harness h = new();
        _ = h.Session.RoomManagement.AddRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(OpStatus.Forbidden);
        await h.OpenAsync();
        h.Vm.Candidates.Single(c => c.MemberId == s_free).IsSelected = true;

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.Equal(0, h.MembersAddedCalls);
    }

    [Fact]
    public async Task Confirm_WhenTheRoomLeftTheList_SendsNothingAndSaysSo()
    {
        Harness h = new();
        await h.OpenAsync();
        h.Vm.Candidates.Single(c => c.MemberId == s_free).IsSelected = true;
        h.RoomGone = true;

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(h.Vm.IsOpen);
        Assert.True(h.Vm.Notice.HasText);
        _ = await h.Session.RoomManagement.DidNotReceive().AddRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirm_AfterTheRightWentAway_SendsNothingAndSaysSo()
    {
        Harness h = new();
        await h.OpenAsync();
        h.Vm.Candidates.Single(c => c.MemberId == s_free).IsSelected = true;
        h.MayAdd = false;

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.True(h.Vm.Notice.HasText);
        _ = await h.Session.RoomManagement.DidNotReceive().AddRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirm_WithEmptyRoomId_Closes()
    {
        Harness h = new() { RoomId = Guid.Empty };
        await h.OpenAsync();
        h.Vm.Candidates.Single(c => c.MemberId == s_free).IsSelected = true;

        await h.Vm.ConfirmCommand.ExecuteAsync(null);

        Assert.False(h.Vm.IsOpen);
        _ = await h.Session.RoomManagement.DidNotReceive().AddRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }
}
