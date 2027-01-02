// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>Clearing a history, leaving and dissolving a group ask first, through the commands their buttons are bound to.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class DangerConfirmationTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d627");
    private static readonly Guid s_other = Guid.Parse("01930000-0000-7000-8000-00000000d628");
    private static readonly Guid s_colleague = Guid.Parse("01930000-0000-7000-8000-00000000d629");
    private static readonly Guid s_third = Guid.Parse("01930000-0000-7000-8000-00000000d62a");

    /// <summary>The four buttons that ask.</summary>
    public enum Ask
    {
        Clear,
        Leave,
        Dissolve,
        LeaveFromContacts,
    }

    private static ConversationRoomItem Room(Guid? id = null) => new()
    {
        RoomId = id ?? s_room,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = id == s_other ? "Other" : id == s_third ? "Third" : "Team",
        MyRole = RoomMemberRole.Owner,
        LastSeq = 5,
    };

    private sealed class Scene : IAsyncDisposable
    {
        public required IWorkspaceSession Session { get; init; }

        public required WorkspaceViewModel Vm { get; init; }

        /// <summary>The opening of the room, which runs on while its reads have no answer.</summary>
        public required Task Opening { get; init; }

        public IReadOnlyList<string> Bodies =>
            [.. this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(static m => m.Message.Body)];

        public DangerConfirmViewModel Question => this.Vm.Room.RoomActions.Confirmation;

        public ICommand Command(Ask ask) => ask switch
        {
            Ask.Clear => this.Vm.Room.RoomActions.ClearHistoryCommand,
            Ask.Leave => this.Vm.Room.RoomActions.LeaveCommand,
            Ask.Dissolve => this.Vm.Room.RoomActions.DeleteCommand,
            Ask.LeaveFromContacts or _ => this.Vm.Contacts.Groups.JoinedGroups.Single(g => g.RoomId == s_room).LeaveGroupCommand,
        };

        public void AssertNothingSent()
        {
            _ = this.Session.RoomPreferences.DidNotReceiveWithAnyArgs().ClearRoomHistoryAsync(default, default);
            _ = this.Session.RoomPreferences.DidNotReceiveWithAnyArgs().LeaveRoomAsync(default);
            _ = this.Session.RoomManagement.DidNotReceiveWithAnyArgs().DeleteRoomAsync(default);
        }

        public int Sent(Ask ask) => this.Session.RoomPreferences.ReceivedCalls().Concat(this.Session.RoomManagement.ReceivedCalls()).Count(call => call.GetMethodInfo().Name == ask switch
        {
            Ask.Clear => nameof(IRoomPreferenceWorkspaceSession.ClearRoomHistoryAsync),
            Ask.Dissolve => nameof(IRoomManagementWorkspaceSession.DeleteRoomAsync),
            Ask.Leave or Ask.LeaveFromContacts or _ => nameof(IRoomPreferenceWorkspaceSession.LeaveRoomAsync),
        });

        public Task ConfirmAsync()
        {
            this.Question.IsAcknowledged = this.Question.NeedsAcknowledgement;
            return this.Question.ConfirmCommand.ExecuteAsync(null);
        }

        public ValueTask DisposeAsync() => this.Vm.DisposeAsync();
    }

    private static async Task<Scene> OpenAsync(
        ConversationRoomItem? room = null,
        IReadOnlyList<ConversationMemberItem>? members = null,
        bool organizationAdmin = false,
        Action<IWorkspaceSession>? arrange = null,
        bool awaitRoom = true)
    {
        ConversationRoomItem[] rooms = [room ?? Room(), Room(s_other), Room(s_third)];
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        if (organizationAdmin)
        {
            ServerAccountDescriptor admin = session.Account with { IsOrganizationAdmin = true };
            _ = session.Account.Returns(admin);
        }

        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members ?? []));
        _ = session.RoomPreferences.ClearRoomHistoryAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = session.RoomPreferences.ClearRoomHistoryForEveryoneAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = session.RoomPreferences.LeaveRoomAsync(default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        _ = session.RoomManagement.DeleteRoomAsync(default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));
        arrange?.Invoke(session);
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });
        // Starting the workspace opens the first room, so it waits for that room's reads too.
        Task opening = OpenRoomAsync(vm);
        if (awaitRoom)
        {
            await opening.ConfigureAwait(true);
        }

        return new() { Session = session, Vm = vm, Opening = opening };
    }

    private static async Task OpenRoomAsync(WorkspaceViewModel vm)
    {
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(Ask.Clear)]
    [InlineData(Ask.Leave)]
    [InlineData(Ask.Dissolve)]
    [InlineData(Ask.LeaveFromContacts)]
    public async Task TheButton_Asks_AndSendsNothing_UntilConfirmed(Ask ask)
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        scene.Command(ask).Execute(null);

        Assert.True(scene.Question.IsOpen);
        Assert.Contains("Team", scene.Question.Message, StringComparison.Ordinal);
        scene.AssertNothingSent();

        await scene.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal(1, scene.Sent(ask));
        Assert.False(scene.Question.IsOpen);
    }

    [Theory]
    [InlineData(Ask.Clear)]
    [InlineData(Ask.Leave)]
    [InlineData(Ask.Dissolve)]
    [InlineData(Ask.LeaveFromContacts)]
    public async Task Cancel_SendsNothing_AlsoWhenConfirmIsRunAfterwards(Ask ask)
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Command(ask).Execute(null);

        scene.Question.CloseCommand.Execute(null);
        await scene.ConfirmAsync().ConfigureAwait(true);

        Assert.False(scene.Question.IsOpen);
        scene.AssertNothingSent();
    }

    [Theory]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Owner, false, false, true)]
    [InlineData(ConversationKind.PublicChannel, RoomMemberRole.Owner, false, false, true)]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Member, true, false, true)]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Member, false, false, false)]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Moderator, false, false, false)]
    [InlineData(ConversationKind.PrivateChannel, RoomMemberRole.Owner, true, true, false)]
    [InlineData(ConversationKind.Direct, RoomMemberRole.Member, false, false, true)]
    public async Task TheSecondChoice_IsOfferedOnlyToThoseTheServerAllows(
        ConversationKind kind, RoomMemberRole role, bool organizationAdmin, bool closed, bool offered)
    {
        ConversationRoomItem room = Room() with { Kind = kind, MyRole = role, IsClosed = closed, PeerMemberId = s_colleague };
        Scene scene = await OpenAsync(room, organizationAdmin: organizationAdmin).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        scene.Command(Ask.Clear).Execute(null);

        Assert.Equal(offered, scene.Question.OffersEveryone);
    }

    [Fact]
    public async Task AChatWithOneself_OffersOnlyMe()
    {
        Scene scene = await OpenAsync(Room() with { Kind = ConversationKind.Direct, PeerMemberId = ChannelSessionFixture.Me }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        Assert.Equal(ChannelSessionFixture.Me, scene.Session.Account.MemberId);

        scene.Command(Ask.Clear).Execute(null);

        Assert.True(scene.Question.IsOpen);
        Assert.False(scene.Question.OffersEveryone);
    }

    [Fact]
    public async Task OnlyMe_IsChosenEachTime_AndSendsTheOldRequest()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        LocalizationService loc = new();
        scene.Command(Ask.Clear).Execute(null);
        scene.Question.ForEveryone = true;
        scene.Question.IsAcknowledged = true;
        scene.Question.CloseCommand.Execute(null);

        scene.Command(Ask.Clear).Execute(null);

        Assert.True(scene.Question.OnlyForMe);
        Assert.False(scene.Question.NeedsAcknowledgement);
        Assert.Equal(loc.Format("DangerClearMessageFormat", "Team"), scene.Question.Message);
        await scene.Question.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        _ = scene.Session.RoomPreferences.Received(1).ClearRoomHistoryAsync(s_room, 5);
        _ = scene.Session.RoomPreferences.DidNotReceiveWithAnyArgs().ClearRoomHistoryForEveryoneAsync(default, default);
    }

    [Theory]
    [InlineData(ConversationKind.PrivateChannel, "DangerClearEveryoneMessageFormat")]
    [InlineData(ConversationKind.Direct, "DangerClearBothMessageFormat")]
    public async Task Everyone_SaysWhatTheOthersLose_NeedsTheTick_AndSendsTheNewRequest(ConversationKind kind, string message)
    {
        Scene scene = await OpenAsync(Room() with { Kind = kind, PeerMemberId = s_colleague }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        LocalizationService loc = new();
        scene.Command(Ask.Clear).Execute(null);

        scene.Question.ForEveryone = true;

        Assert.Equal(loc.Format(message, "Team"), scene.Question.Message);
        Assert.Equal(kind == ConversationKind.Direct ? loc.DangerClearBothChoice : loc.DangerClearEveryoneChoice, scene.Question.EveryoneChoiceText);
        Assert.False(scene.Question.ConfirmCommand.CanExecute(null));
        await scene.ConfirmAsync().ConfigureAwait(true);
        _ = scene.Session.RoomPreferences.Received(1).ClearRoomHistoryForEveryoneAsync(s_room, 5);
        _ = scene.Session.RoomPreferences.DidNotReceiveWithAnyArgs().ClearRoomHistoryAsync(default, default);
        Assert.False(scene.Question.IsOpen);
    }

    [Fact]
    public async Task ATickForOneChoice_DoesNotStandForTheNext_AndARefusalStaysInTheDialog()
    {
        Scene scene = await OpenAsync(
            arrange: s => _ = s.RoomPreferences.ClearRoomHistoryForEveryoneAsync(default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Forbidden))).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Command(Ask.Clear).Execute(null);
        scene.Question.ForEveryone = true;
        scene.Question.IsAcknowledged = true;

        scene.Question.OnlyForMe = true;
        scene.Question.ForEveryone = true;

        Assert.False(scene.Question.IsAcknowledged);
        await scene.ConfirmAsync().ConfigureAwait(true);
        Assert.True(scene.Question.IsOpen);
        Assert.True(scene.Question.Notice.HasText);
    }

    [Fact]
    public async Task Dissolve_NeedsTheTick()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.DeleteCommand.Execute(null);

        Assert.True(scene.Question.NeedsAcknowledgement);
        Assert.False(scene.Question.ConfirmCommand.CanExecute(null));
        await scene.Question.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        scene.AssertNothingSent();

        scene.Question.IsAcknowledged = true;
        Assert.True(scene.Question.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheTick_IsNotKeptForTheNextQuestion_AndOnlyDissolveAsksForIt()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.DeleteCommand.Execute(null);
        scene.Question.IsAcknowledged = true;
        scene.Question.CloseCommand.Execute(null);

        scene.Vm.Room.RoomActions.DeleteCommand.Execute(null);
        Assert.False(scene.Question.IsAcknowledged);
        scene.Question.CloseCommand.Execute(null);

        scene.Vm.Room.RoomActions.LeaveCommand.Execute(null);
        Assert.False(scene.Question.NeedsAcknowledgement);
        Assert.True(scene.Question.ConfirmCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(Ask.Clear)]
    [InlineData(Ask.Leave)]
    [InlineData(Ask.Dissolve)]
    public async Task AnotherRoomOpenedMeanwhile_TheRequestIsStillForTheAskedRoom_AndTheMemberStays(Ask ask)
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Command(ask).Execute(null);

        // Not the first of the list: that one is what is opened when the open room goes away.
        Guid opened = scene.Vm.ConversationList.Conversations.Last(c => c.RoomId != s_room).RoomId;
        await scene.Vm.SelectRoomAsync(opened).ConfigureAwait(true);
        await scene.ConfirmAsync().ConfigureAwait(true);

        object?[] arguments = scene.Session.RoomPreferences.ReceivedCalls().Concat(scene.Session.RoomManagement.ReceivedCalls())
            .Single(call => call.GetMethodInfo().Name is nameof(IRoomPreferenceWorkspaceSession.ClearRoomHistoryAsync)
                or nameof(IRoomPreferenceWorkspaceSession.LeaveRoomAsync) or nameof(IRoomManagementWorkspaceSession.DeleteRoomAsync))
            .GetArguments();
        Assert.Equal(s_room, arguments[0]);
        Assert.Equal(opened, scene.Vm.Room.ActiveRoomId);
        Assert.Equal(ask == Ask.Clear, scene.Vm.ConversationList.Conversations.Any(c => c.RoomId == s_room));
    }

    [Theory]
    [InlineData(Ask.Clear)]
    [InlineData(Ask.Leave)]
    [InlineData(Ask.Dissolve)]
    [InlineData(Ask.LeaveFromContacts)]
    public async Task TheRoomTakenAway_ClosesTheQuestion_AndSendsNothing(Ask ask)
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Command(ask).Execute(null);

        scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_room, false);
        await scene.ConfirmAsync().ConfigureAwait(true);

        Assert.False(scene.Question.IsOpen);
        scene.AssertNothingSent();
    }

    [Fact]
    public async Task AnotherRoomTakenAway_LeavesTheQuestion()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.LeaveCommand.Execute(null);

        scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(s_other, false);

        Assert.True(scene.Question.IsOpen);
    }

    [Fact]
    public async Task TheSessionEnding_ClosesTheQuestion()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.LeaveCommand.Execute(null);

        scene.Session.SessionEnded += Raise.Event<Action>();
        await scene.ConfirmAsync().ConfigureAwait(true);

        Assert.False(scene.Question.IsOpen);
        scene.AssertNothingSent();
    }

    [Fact]
    public async Task TheWorkspaceClosing_ClosesTheQuestion_AndTellsNothingAboutARequestOnItsWay()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        TaskCompletionSource<OpStatus> answer = new();
        _ = scene.Session.RoomPreferences.LeaveRoomAsync(default).ReturnsForAnyArgs(answer.Task);
        scene.Vm.Room.RoomActions.LeaveCommand.Execute(null);
        Task leave = scene.ConfirmAsync();

        await scene.Vm.DisposeAsync().ConfigureAwait(true);
        answer.SetResult(OpStatus.Forbidden);
        await leave.ConfigureAwait(true);

        Assert.False(scene.Question.IsOpen);
        Assert.False(scene.Vm.ActionBanner.HasText);
    }

    [Fact]
    public async Task TheHistory_IsClearedUpToTheLastMessageSeenWhenAsked()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);

        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(new ChatMessageItem
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_room,
            RoomSeq = 6,
            SenderId = s_colleague,
            SenderName = "Anna",
            Body = "meanwhile",
            CreatedAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        });
        Assert.Equal(6, ((IActiveRoomContext)scene.Vm.Room).ActiveRoom!.LastSeq);
        await scene.ConfirmAsync().ConfigureAwait(true);

        _ = await scene.Session.RoomPreferences.Received(1).ClearRoomHistoryAsync(s_room, 5, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(Ask.Clear)]
    [InlineData(Ask.Leave)]
    [InlineData(Ask.Dissolve)]
    [InlineData(Ask.LeaveFromContacts)]
    public async Task WhileTheRequestRuns_TheButtonIsBusy_AndASecondClickDoesNothing(Ask ask)
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<OpStatus> answer = new();
        _ = scene.Session.RoomPreferences.ClearRoomHistoryAsync(default, default).ReturnsForAnyArgs(answer.Task);
        _ = scene.Session.RoomPreferences.LeaveRoomAsync(default).ReturnsForAnyArgs(answer.Task);
        _ = scene.Session.RoomManagement.DeleteRoomAsync(default).ReturnsForAnyArgs(answer.Task);
        scene.Command(ask).Execute(null);

        Task first = scene.ConfirmAsync();

        Assert.True(scene.Question.IsBusy);
        Assert.False(scene.Question.ConfirmCommand.CanExecute(null));
        await scene.Question.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(1, scene.Sent(ask));

        answer.SetResult(OpStatus.Ok);
        await first.ConfigureAwait(true);
        Assert.False(scene.Question.IsOpen);
        Assert.False(scene.Question.IsBusy);
    }

    [Fact]
    public async Task ASecondPressOfTheButtonThatAsked_KeepsTheQuestionAsItIs()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.DeleteCommand.Execute(null);
        scene.Question.IsAcknowledged = true;

        scene.Vm.Room.RoomActions.DeleteCommand.Execute(null);

        Assert.True(scene.Question.IsAcknowledged);
    }

    [Fact]
    public async Task ARequestStillRunningForAClosedQuestion_DoesNotHoldUpOrCloseTheNextOne()
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        TaskCompletionSource<OpStatus> answer = new();
        _ = scene.Session.RoomPreferences.ClearRoomHistoryAsync(default, default).ReturnsForAnyArgs(answer.Task);
        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);
        Task first = scene.ConfirmAsync();
        scene.Question.CloseCommand.Execute(null);

        scene.Vm.Room.RoomActions.LeaveCommand.Execute(null);
        Assert.False(scene.Question.IsBusy);
        Assert.True(scene.Question.ConfirmCommand.CanExecute(null));
        answer.SetResult(OpStatus.Ok);
        await first.ConfigureAwait(true);

        Assert.True(scene.Question.IsOpen);
    }

    [Theory]
    [InlineData(Ask.Clear, false)]
    [InlineData(Ask.Clear, true)]
    [InlineData(Ask.Leave, false)]
    [InlineData(Ask.Leave, true)]
    [InlineData(Ask.Dissolve, false)]
    [InlineData(Ask.Dissolve, true)]
    [InlineData(Ask.LeaveFromContacts, false)]
    [InlineData(Ask.LeaveFromContacts, true)]
    public async Task ARefusalOrNoAnswer_ShowsInTheQuestion_WhichStaysOpenForAnotherTry(Ask ask, bool timesOut)
    {
        Scene scene = await OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        Task<OpStatus> failure = timesOut ? Task.FromException<OpStatus>(new TimeoutException()) : Task.FromResult(OpStatus.Forbidden);
        _ = scene.Session.RoomPreferences.ClearRoomHistoryAsync(default, default).ReturnsForAnyArgs(failure);
        _ = scene.Session.RoomPreferences.LeaveRoomAsync(default).ReturnsForAnyArgs(failure);
        _ = scene.Session.RoomManagement.DeleteRoomAsync(default).ReturnsForAnyArgs(failure);
        scene.Command(ask).Execute(null);

        await scene.ConfirmAsync().ConfigureAwait(true);

        LocalizationService loc = new();
        string refused = ask is Ask.Leave or Ask.LeaveFromContacts ? loc.DangerLeaveRefusedNotice : loc.OmnichannelErrorNoPermission;
        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : refused, scene.Question.Notice.Text);
        Assert.True(scene.Question.IsOpen);
        Assert.True(scene.Question.ConfirmCommand.CanExecute(null));
        Assert.False(scene.Vm.ActionBanner.HasText);
        Assert.Contains(scene.Vm.ConversationList.Conversations, c => c.RoomId == s_room);
    }

    /// <summary>Who holds what in the room, and whether "dissolve" is offered.</summary>
    [Theory]
    [InlineData("owner", true)]
    [InlineData("moderator", false)]
    [InlineData("member", false)]
    [InlineData("organization administrator", true)]
    [InlineData("unit room", false)]
    [InlineData("closed room", false)]
    [InlineData("direct room", false)]
    [InlineData("oversee read", false)]
    public async Task Dissolve_IsOfferedOnlyToThoseTheServerLetsDoIt(string who, bool offered)
    {
        ConversationRoomItem room = who switch
        {
            "owner" => Room(),
            "moderator" => Room() with { MyRole = RoomMemberRole.Moderator },
            "member" or "organization administrator" => Room() with { MyRole = RoomMemberRole.Member },
            "unit room" => Room() with { ManagedUnitKind = OrganizationUnitKind.Class },
            "closed room" => Room() with { IsClosed = true },
            "direct room" => Room() with { Kind = ConversationKind.Direct, PeerMemberId = s_colleague },
            "oversee read" => Room() with { IsOverseeReadOnly = true },
            _ => throw new ArgumentOutOfRangeException(nameof(who)),
        };
        Scene scene = await OpenAsync(room, organizationAdmin: who is "organization administrator" or "unit room" or "closed room" or "direct room")
            .ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        Assert.Equal(offered, scene.Vm.Room.RoomActions.CanDissolve);
        scene.Vm.Room.RoomActions.DeleteCommand.Execute(null);
        Assert.Equal(offered, scene.Question.IsOpen);
    }

    [Fact]
    public async Task Dissolve_FollowsTheAdministratorRight_AndTheRoomShown()
    {
        Scene scene = await OpenAsync(Room() with { MyRole = RoomMemberRole.Member }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        List<string?> raised = [];
        scene.Vm.Room.RoomActions.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        ServerAccountDescriptor admin = scene.Session.Account with { IsOrganizationAdmin = true };
        _ = scene.Session.Account.Returns(admin);

        scene.Session.OrganizationAdminChanged += Raise.Event<Action<bool>>(true);

        Assert.Contains(nameof(RoomActionsViewModel.CanDissolve), raised);
        Assert.True(scene.Vm.Room.RoomActions.CanDissolve);

        raised.Clear();
        await scene.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        Assert.Contains(nameof(RoomActionsViewModel.CanDissolve), raised);
        Assert.Contains(nameof(RoomActionsViewModel.CanLeave), raised);
    }

    [Fact]
    public async Task AUnitRoom_OffersNoLeave()
    {
        Scene scene = await OpenAsync(Room() with { ManagedUnitKind = OrganizationUnitKind.Team }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        Assert.False(scene.Vm.Room.RoomActions.CanLeave);
        Assert.False(scene.Vm.Contacts.Groups.JoinedGroups.Single(g => g.RoomId == s_room).CanLeave);
        Assert.True(scene.Vm.Contacts.Groups.JoinedGroups.Single(g => g.RoomId == s_other).CanLeave);
        scene.Command(Ask.Leave).Execute(null);
        scene.Command(Ask.LeaveFromContacts).Execute(null);
        Assert.False(scene.Question.IsOpen);
    }

    [Theory]
    [InlineData(RoomMemberRole.Owner, false, Ask.Leave, true)]
    [InlineData(RoomMemberRole.Owner, true, Ask.Leave, false)]
    [InlineData(RoomMemberRole.Member, false, Ask.Leave, false)]
    [InlineData(RoomMemberRole.Owner, false, Ask.LeaveFromContacts, true)]
    [InlineData(RoomMemberRole.Owner, true, Ask.LeaveFromContacts, false)]
    public async Task AnOwnerWhoKnowsOfNoOtherOwner_IsTold_AndNotStopped(RoomMemberRole role, bool anotherOwner, Ask ask, bool warned)
    {
        IReadOnlyList<ConversationMemberItem> members =
        [
            new() { MemberId = ChannelSessionFixture.Me, DisplayName = "Tôi", Role = role },
            new() { MemberId = s_colleague, DisplayName = "Anna", Role = anotherOwner ? RoomMemberRole.Owner : RoomMemberRole.Member },
        ];
        Scene scene = await OpenAsync(Room() with { MyRole = role }, members: members).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        scene.Command(ask).Execute(null);

        Assert.Equal(warned ? new LocalizationService().DangerLeaveNoLeaderWarning : string.Empty, scene.Question.Warning);
        Assert.True(scene.Question.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public async Task TheOwnersOfTheOpenRoom_SayNothingAboutAnotherGroupOfTheList()
    {
        IReadOnlyList<ConversationMemberItem> members = [new() { MemberId = s_colleague, DisplayName = "Anna", Role = RoomMemberRole.Owner }];
        Scene scene = await OpenAsync(members: members).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        scene.Vm.Contacts.Groups.JoinedGroups.Single(g => g.RoomId == s_other).LeaveGroupCommand.Execute(null);

        Assert.Equal(new LocalizationService().DangerLeaveNoLeaderWarning, scene.Question.Warning);
    }

    private static ChatMessageItem Message(long seq, Guid? room = null) => new()
    {
        MessageId = Guid.CreateVersion7(),
        RoomId = room ?? s_room,
        RoomSeq = seq,
        SenderId = s_colleague,
        SenderName = "Anna",
        Body = string.Create(CultureInfo.InvariantCulture, $"row {seq}"),
        CreatedAtUtc = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero).AddMinutes(seq),
    };

    private static void Serve(IWorkspaceSession session, Guid room, params ChatMessageItem[] rows)
        => _ = session.LoadMessagesAsync(room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(rows));

    [Fact]
    public async Task AClear_TakesTheRowsSeen_AndKeepsTheLaterMessageAndTheFailedSend()
    {
        ChatMessageItem old = Message(4);
        Scene scene = await OpenAsync(arrange: session =>
        {
            Serve(session, s_room, Message(-2), old, Message(5));
            _ = session.SendMessageAsync(default, default, default!, default, default, default!, default, default!)
                .ReturnsForAnyArgs(call => Task.FromResult(Message(0) with
                {
                    ClientMessageId = call.ArgAt<Guid>(1),
                    Body = call.ArgAt<string>(2),
                    IsMine = true,
                    DeliveryState = MessageDeliveryState.Failed,
                    IsRefusalTransient = true,
                }));
        }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.MessageComposer.ComposerText = "unsent";
        await scene.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.Equal(["row -2", "row 4", "row 5", "unsent"], scene.Bodies);
        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);
        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(6));

        await scene.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal(["row 6", "unsent"], scene.Bodies);

        // A late copy of a cleared message.
        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(old with { ModSeq = 9 });
        Assert.Equal(["row 6", "unsent"], scene.Bodies);
    }

    // With nothing left, a late copy has no newer row to stand beside, so nothing but the clear turns it away.
    [Fact]
    public async Task ALateCopyOfAClearedMessage_StaysAway_WhenNothingIsLeft()
    {
        ChatMessageItem old = Message(4);
        Scene scene = await OpenAsync(arrange: session => Serve(session, s_room, old, Message(5))).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);
        await scene.ConfirmAsync().ConfigureAwait(true);

        scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(old with { ModSeq = 9 });

        Assert.Empty(scene.Bodies);
    }

    [Fact]
    public async Task APageAskedForBeforeTheClear_BringsNothingClearedBack()
    {
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> page = new();
        Scene scene = await OpenAsync(
            arrange: session => _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(page.Task),
            awaitRoom: false).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);
        await scene.ConfirmAsync().ConfigureAwait(true);

        page.SetResult([Message(4), Message(5), Message(6)]);
        await scene.Opening.ConfigureAwait(true);

        Assert.Equal(["row 6"], scene.Bodies);
    }

    [Fact]
    public async Task ACachedPageAskedForBeforeTheClear_ShowsNothingCleared()
    {
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> cached = new();
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> page = new();
        Scene scene = await OpenAsync(
            arrange: session =>
            {
                _ = session.LoadCachedMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(cached.Task);
                _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(page.Task);
            },
            awaitRoom: false).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);
        await scene.ConfirmAsync().ConfigureAwait(true);

        cached.SetResult([Message(4), Message(5), Message(6)]);
        for (int i = 0; i < 3000 && scene.Bodies.Count == 0; i++)
        {
            await Task.Delay(10).ConfigureAwait(true);
        }

        // The server has not answered: this is what the disk read put on screen.
        Assert.Equal(["row 6"], scene.Bodies);

        page.SetResult([]);
        await scene.Opening.ConfigureAwait(true);
    }

    [Fact]
    public async Task AClearConfirmedWhileTheCachedMembersAreRead_ShowsNothingCleared()
    {
        TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> cachedMembers = new();
        Scene scene = await OpenAsync(
            arrange: session =>
            {
                _ = session.LoadCachedMessagesAsync(s_room, Arg.Any<CancellationToken>())
                    .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message(4), Message(5)]));
                _ = session.LoadCachedMembersAsync(s_room, Arg.Any<CancellationToken>()).Returns(cachedMembers.Task);
                Serve(session, s_room);
            },
            awaitRoom: false).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);
        await scene.ConfirmAsync().ConfigureAwait(true);

        cachedMembers.SetResult([]);
        await scene.Opening.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        Assert.Empty(scene.Bodies);
    }

    [Fact]
    public async Task TheQuestionAboutADirectChat_NamesTheOtherPerson()
    {
        ConversationRoomItem direct = Room() with { Kind = ConversationKind.Direct, PeerMemberId = s_colleague, Title = "stand-in" };
        Scene scene = await OpenAsync(direct, arrange: static session => _ = session
            .WithMemberName(Arg.Any<ConversationRoomItem>())
            .Returns(static call => call.Arg<ConversationRoomItem>() is { Kind: ConversationKind.Direct } room
                ? room with { Title = "Anna Trần" }
                : call.Arg<ConversationRoomItem>())).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);

        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);

        Assert.Contains("Anna Trần", scene.Question.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClearConfirmedWithAnotherRoomOnScreen_LeavesThatRoomAlone()
    {
        Scene scene = await OpenAsync(arrange: session =>
        {
            Serve(session, s_room, Message(4), Message(5));
            Serve(session, s_other, Message(1, s_other), Message(2, s_other));
        }).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Vm.Room.RoomActions.ClearHistoryCommand.Execute(null);
        await scene.Vm.SelectRoomAsync(s_other).ConfigureAwait(true);
        object[] shown = [.. scene.Vm.MessageTimeline.TimelineEntries];

        await scene.ConfirmAsync().ConfigureAwait(true);

        Assert.Equal(shown, scene.Vm.MessageTimeline.TimelineEntries);
        Assert.Equal(["row 1", "row 2"], scene.Bodies);

        await scene.Vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        Assert.Empty(scene.Bodies);
    }
}
