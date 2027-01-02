// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Notices;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

// The switches below name the actions they serve; the discard arm is the last of them.
#pragma warning disable IDE0072

namespace Nx.UI.Tests.Workspace;

/// <summary>
/// Contacts, the message menu, merge, the customer editor, assignment, pins and oversee: an action that is refused or
/// not answered says which, and an answer touches only what it was asked for.
/// </summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RefusedElsewhereTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000b701");
    private static readonly Guid s_otherRoom = Guid.Parse("01930000-0000-7000-8000-00000000b702");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000b703");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000b704");
    private static readonly Guid s_item = Guid.Parse("01930000-0000-7000-8000-00000000b705");

    /// <summary>The actions that have no dialog of their own: their failure is told in the workspace banner.</summary>
    public enum Act
    {
        RemoveFriend,
        AcceptRequest,
        RejectRequest,
        CancelRequest,
        AcceptInvitation,
        RejectInvitation,
        Pin,
        DeleteForMe,
        OverseeOpen,
        OverseeLoadMore,
    }

    public static TheoryData<Act, bool> Cases()
    {
        TheoryData<Act, bool> cases = [];
        foreach (Act act in Enum.GetValues<Act>())
        {
            cases.Add(act, false);
            cases.Add(act, true);
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Action_RefusedOrUnanswered_SaysWhichAndChangesNothing(Act act, bool timesOut)
    {
        IWorkspaceSession session = Session(Chat(s_room), Chat(s_otherRoom));
        Task<OpStatus> Answer() => Failing(timesOut);
        _ = session.Contacts.RemoveFriendAsync(default).ReturnsForAnyArgs(_ => Answer());
        _ = session.Contacts.RespondFriendRequestAsync(default, default).ReturnsForAnyArgs(_ => Answer());
        _ = session.Contacts.CancelFriendRequestAsync(default).ReturnsForAnyArgs(_ => Answer());
        _ = session.Contacts.RespondRoomInvitationAsync(default, default).ReturnsForAnyArgs(_ => Answer());
        _ = session.MessageActions.SetMessagePinnedAsync(default, default, default).ReturnsForAnyArgs(_ => Answer());
        _ = session.MessageActions.HideMessageForMeAsync(default, default).ReturnsForAnyArgs(_ => Answer());
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(Contacts()));
        ServerAccountDescriptor account = session.Account with { EffectivePermissions = new HashSet<string> { PermissionNames.ComplianceOverseeRead } };
        _ = session.Account.Returns(account);
        bool listed = false;
        _ = session.Oversee.ListRoomsAsync(default, default, default).ReturnsForAnyArgs(async call =>
        {
            if (act == Act.OverseeLoadMore && !listed)
            {
                listed = true;
                return (OpStatus.Ok, true, [Chat(Guid.CreateVersion7())]);
            }

            return (await Answer().ConfigureAwait(true), false, []);
        });
        WorkspaceViewModel vm = await OpenAsync(session, s_room).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        await vm.Contacts.RefreshAsync().ConfigureAwait(true);
        if (act == Act.OverseeLoadMore)
        {
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
        }

        int overseen = vm.Oversee.Rooms.Count;

        await (act switch
        {
            Act.RemoveFriend => vm.Contacts.Friends.FriendGroups.Single().Items.Single().RemoveFriendCommand.ExecuteAsync(null),
            Act.AcceptRequest => vm.Contacts.Requests.IncomingRequests.Single().AcceptCommand.ExecuteAsync(null),
            Act.RejectRequest => vm.Contacts.Requests.IncomingRequests.Single().RejectCommand.ExecuteAsync(null),
            Act.CancelRequest => vm.Contacts.Requests.OutgoingRequests.Single().CancelCommand.ExecuteAsync(null),
            Act.AcceptInvitation => vm.Contacts.Requests.GroupInvitations.Single().AcceptCommand.ExecuteAsync(null),
            Act.RejectInvitation => vm.Contacts.Requests.GroupInvitations.Single().RejectCommand.ExecuteAsync(null),
            Act.Pin => PinAsync(vm),
            Act.DeleteForMe => Run(Row(vm).DeleteForMeCommand),
            Act.OverseeOpen => vm.Oversee.ToggleCommand.ExecuteAsync(null),
            _ => vm.Oversee.LoadMoreCommand.ExecuteAsync(null),
        }).ConfigureAwait(true);

        LocalizationService loc = new();
        string refused = act is Act.OverseeOpen or Act.OverseeLoadMore ? loc.OverseeAccessDenied : loc.OmnichannelErrorNoPermission;
        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : refused, vm.ActionBanner.Text);
        Assert.False(vm.Room.HasPinnedBanner);
        _ = Row(vm);
        Assert.Equal(overseen, vm.Oversee.Rooms.Count);
        _ = Assert.Single(vm.Contacts.Friends.FriendGroups.Single().Items);
    }

    [Fact]
    public async Task Pin_AnsweredAfterAnotherRoomWasOpened_LeavesThatHeaderAlone()
    {
        IWorkspaceSession session = Session(Chat(s_room), Chat(s_otherRoom));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.MessageActions.SetMessagePinnedAsync(default, default, default).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session, s_room).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Task pin = PinAsync(vm);

        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        answer.SetResult(OpStatus.Ok);
        await pin.ConfigureAwait(true);

        Assert.False(vm.Room.HasPinnedBanner);
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        Assert.Equal(s_message, vm.Room.PinnedBannerMessageId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task EditOrRecall_RefusedOrUnanswered_KeepsTheDialogAndSaysWhich(bool channel, bool timesOut)
    {
        ConversationRoomItem room = channel ? Customer(s_room, Guid.CreateVersion7(), "Lan") : Chat(s_room);
        IWorkspaceSession session = Session(room);
        _ = session.MessageActions.EditMessageAsync(default, default, default!).ReturnsForAnyArgs(_ => Failing(timesOut));
        _ = session.MessageActions.RecallMessageAsync(default, default).ReturnsForAnyArgs(_ => Failing(timesOut));
        _ = session.ChannelRecall.RecallChannelMessageAsync(default, default).ReturnsForAnyArgs(
            async _ => new ChannelRecallResult(await Failing(timesOut).ConfigureAwait(true), Task.FromResult(false)));
        WorkspaceViewModel vm = await OpenAsync(session, s_room).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        MessageActionsViewModel actions = vm.MessageTimeline.MessageActions;
        string expected = timesOut ? new LocalizationService().ActionUnconfirmedNotice : new LocalizationService().OmnichannelErrorNoPermission;

        actions.BeginRecall(s_message);
        await actions.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(actions.IsRecallOpen);
        Assert.Equal(expected, actions.Error);
        actions.CancelCommand.Execute(null);

        actions.BeginEdit(Message(s_room));
        actions.EditDraft = "new";
        await actions.SaveEditCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.True(actions.IsEditOpen);
        Assert.Equal(expected, actions.Error);
        Assert.False(vm.ActionBanner.HasText);
    }

    [Theory]
    [InlineData(false, OpStatus.Ok)]
    [InlineData(false, OpStatus.Forbidden)]
    [InlineData(true, OpStatus.Ok)]
    [InlineData(true, OpStatus.Forbidden)]
    public async Task EditOrRecall_AnsweredForAnEarlierDialog_LeavesTheOpenOne(bool recall, OpStatus status)
    {
        IWorkspaceSession session = Session(Chat(s_room));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.MessageActions.EditMessageAsync(default, default, default!).ReturnsForAnyArgs(answer.Task);
        _ = session.MessageActions.RecallMessageAsync(default, default).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session, s_room).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        MessageActionsViewModel actions = vm.MessageTimeline.MessageActions;
        actions.BeginEdit(Message(s_room));
        actions.EditDraft = "new";
        if (recall)
        {
            actions.CancelCommand.Execute(null);
            actions.BeginRecall(s_message);
        }

        Task sent = recall ? actions.ConfirmRecallCommand.ExecuteAsync(null) : actions.SaveEditCommand.ExecuteAsync(null);
        actions.CancelCommand.Execute(null);
        actions.BeginEdit(Message(s_room) with { MessageId = Guid.CreateVersion7() });

        answer.SetResult(status);
        await sent.ConfigureAwait(true);

        Assert.True(actions.IsEditOpen);
        Assert.Empty(actions.Error);
        Assert.Equal(status == OpStatus.Ok ? string.Empty : new LocalizationService().OmnichannelErrorNoPermission, vm.ActionBanner.Text);
    }

    [Fact]
    public async Task Edit_RefusedAfterAnotherRoomWasOpened_ClosesItsDialogAndSaysSoInTheBanner()
    {
        IWorkspaceSession session = Session(Chat(s_room), Chat(s_otherRoom));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.MessageActions.EditMessageAsync(default, default, default!).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session, s_room).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        MessageActionsViewModel actions = vm.MessageTimeline.MessageActions;
        actions.BeginEdit(Message(s_room));
        actions.EditDraft = "new";
        Task sent = actions.SaveEditCommand.ExecuteAsync(null);

        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        answer.SetResult(OpStatus.Forbidden);
        await sent.ConfigureAwait(true);

        Assert.False(actions.IsEditOpen);
        Assert.Empty(actions.Error);
        Assert.Equal(new LocalizationService().OmnichannelErrorNoPermission, vm.ActionBanner.Text);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Merge_RefusedOrUnanswered_SaysWhereTheMemberIs(bool timesOut, bool movedOn)
    {
        IWorkspaceSession session = Session(Customer(s_room, Guid.CreateVersion7(), "Lan"), Customer(s_otherRoom, Guid.CreateVersion7(), "Hoa"));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.CustomerContacts.MergeOmnichannelCustomersAsync(default, default!).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenInboxAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        Nx.UI.ViewModels.Workspace.Omnichannel.Contacts.OmnichannelMergeViewModel merge = vm.CustomerInfo.OmnichannelMerge;
        merge.OpenMergeCustomerCommand.Execute(null);
        merge.ToggleMergeCandidateCommand.Execute(merge.MergeCandidates.Single());
        await merge.ConfirmMergeCustomersCommand.ExecuteAsync(null).ConfigureAwait(true);
        Task sent = merge.ConfirmMergeCustomersCommand.ExecuteAsync(null);

        if (movedOn)
        {
            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        }

        Settle(answer, timesOut);
        await sent.ConfigureAwait(true);

        LocalizationService loc = new();
        string expected = timesOut ? loc.ActionUnconfirmedNotice : loc.OmnichannelMergeErrorForbidden;
        Assert.False(merge.IsConfirming);
        Assert.Equal(!movedOn, merge.IsOpen);
        Assert.Equal(movedOn ? string.Empty : expected, merge.ErrorText);
        Assert.Equal(movedOn ? expected : string.Empty, vm.ActionBanner.Text);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CustomerInfo_RefusedOrUnanswered_PutsBackWhatWasShown(bool timesOut, bool movedOn)
    {
        IWorkspaceSession session = Session(Customer(s_room, Guid.CreateVersion7(), "Lan"), Customer(s_otherRoom, Guid.CreateVersion7(), "Hoa"));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(default, default!, default!).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenInboxAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
        vm.CustomerInfo.EditCustomerNameInput = "Draft";
        vm.CustomerInfo.EditCustomerPhoneInput = "0900000002";
        Task sent = vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);

        if (movedOn)
        {
            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        }

        Settle(answer, timesOut);
        await sent.ConfigureAwait(true);

        LocalizationService loc = new();
        string expected = timesOut ? loc.ActionUnconfirmedNotice : loc.OmnichannelErrorNoPermission;
        Assert.Equal(movedOn ? "Hoa" : "Lan", vm.Room.ActiveRoomTitle);
        Assert.Equal("Lan", vm.ConversationList.Conversations.Single(c => c.RoomId == s_room).Title);
        Assert.Equal(movedOn ? string.Empty : expected, vm.CustomerInfo.ContactErrorText);
        Assert.Equal(movedOn ? expected : string.Empty, vm.ActionBanner.Text);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CustomerInfo_FailedAfterAPush_EndsOnWhatTheServerSent(bool timesOut, bool pushedTheSavedValues)
    {
        Guid contact = Guid.CreateVersion7();
        IWorkspaceSession session = Session(Customer(s_room, contact, "Lan"));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(default, default!, default!).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenInboxAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
        vm.CustomerInfo.EditCustomerNameInput = "Draft";
        vm.CustomerInfo.EditCustomerPhoneInput = "0900000002";
        Task sent = vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);
        string name = pushedTheSavedValues ? "Draft" : "Server";
        string handle = pushedTheSavedValues ? "0900000002" : "0900000003";

        session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(
            Customer(s_room, contact, name) with { CustomerHandle = handle });
        Settle(answer, timesOut);
        await sent.ConfigureAwait(true);

        Assert.Equal(name, vm.ConversationList.Conversations.Single(c => c.RoomId == s_room).Title);
        Assert.Equal(name, vm.Room.ActiveRoomTitle);
        Assert.Equal(handle, vm.CustomerInfo.CustomerPhone);
    }

    [Fact]
    public async Task CustomerHeader_FollowsAChangedName_WhileItIsSaved_AndWhenTheSaveIsRefused()
    {
        IWorkspaceSession session = Session(Customer(s_room, Guid.CreateVersion7(), "Lan"));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(default, default!, default!).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenInboxAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
        vm.CustomerInfo.EditCustomerNameInput = "Trần Văn Bình";
        vm.CustomerInfo.EditCustomerPhoneInput = "0900000002";

        Task sent = vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);
        AssertHeader(vm, "Trần Văn Bình");

        Settle(answer, timesOut: false);
        await sent.ConfigureAwait(true);
        AssertHeader(vm, "Lan");
    }

    // The same customer renamed while nothing is edited, and another customer put in their place while the editor is
    // open: each is said by a different part of the workspace.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomerHeader_FollowsAPushedName(bool anotherCustomerWhileEditing)
    {
        Guid contact = Guid.CreateVersion7();
        IWorkspaceSession session = Session(Customer(s_room, contact, "Lan"));
        WorkspaceViewModel vm = await OpenInboxAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        if (anotherCustomerWhileEditing)
        {
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
        }

        session.CustomerConversations.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(
            Customer(s_room, anotherCustomerWhileEditing ? Guid.CreateVersion7() : contact, "Trần Văn Bình"));

        AssertHeader(vm, "Trần Văn Bình");
    }

    private static void AssertHeader(WorkspaceViewModel vm, string name)
    {
        Assert.Equal(name, vm.Room.ActiveRoomTitle);
        Assert.Equal(VietnameseTextFolder.ExtractInitials(name), vm.Room.ActiveRoomInitials);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CustomerInfo_FailedAfterThePhoneWasLoadedAgain_KeepsTheLoadedPhone(bool timesOut)
    {
        IWorkspaceSession session = Session(Customer(s_room, Guid.CreateVersion7(), "Lan"), Customer(s_otherRoom, Guid.CreateVersion7(), "Hoa"));
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(default, default!, default!).ReturnsForAnyArgs(answer.Task);
        WorkspaceViewModel vm = await OpenInboxAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
        vm.CustomerInfo.EditCustomerNameInput = "Draft";
        vm.CustomerInfo.EditCustomerPhoneInput = "0900000002";
        Task sent = vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);

        // The server applied the save; only its answer is still missing.
        _ = session.CustomerContacts.LoadCustomerPhoneAsync(s_room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, string)>((OpStatus.Ok, "0900000002")));
        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        Settle(answer, timesOut);
        await sent.ConfigureAwait(true);

        Assert.Equal("0900000002", vm.CustomerInfo.CustomerPhone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AssigningAndPinningAConversation_RefusedOrUnanswered_SaySo(bool timesOut)
    {
        IWorkspaceSession session = Session(Customer(s_room, Guid.CreateVersion7(), "Lan"));
        _ = session.ChannelAccounts.IsChannelAccountManager(Arg.Any<Guid>()).Returns(true);
        _ = session.CustomerConversations.SetOmnichannelAssigneesAsync(default, default!).ReturnsForAnyArgs(
            async _ => (await Failing(timesOut).ConfigureAwait(true), (IReadOnlyList<Guid>)[], string.Empty));
        _ = session.SetRoomPreferenceAsync(default, default, default, default).ReturnsForAnyArgs(_ => Failing(timesOut));
        WorkspaceViewModel vm = await OpenInboxAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        LocalizationService loc = new();

        await vm.CustomerInfo.OmnichannelAssignment.AssignToMeCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : loc.OmnichannelErrorNoPermission, vm.CustomerInfo.OmnichannelErrorText);
        vm.CustomerInfo.DismissOmnichannelErrorCommand.Execute(null);

        await vm.ConversationList.ToggleConversationPinCommand.ExecuteAsync(s_room).ConfigureAwait(true);

        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : string.Empty, vm.ConversationList.Notice.Text);
        Assert.Equal(timesOut ? string.Empty : loc.OmnichannelErrorNoPermission, vm.CustomerInfo.OmnichannelErrorText);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CustomerTags_RefusedOrUnanswered_ArePutBackAndSayWhich(bool timesOut, bool movedOn)
    {
        IWorkspaceSession session = Session(Customer(s_room, Guid.CreateVersion7(), "Lan"), Customer(s_otherRoom, Guid.CreateVersion7(), "Hoa"));
        _ = session.Tags.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(
            [new ConversationLabelItem { LabelId = s_item, Name = "VIP", ColorIndex = 1, RoomIds = [] }]));
        TaskCompletionSource<OpStatus> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = session.Tags.SetRoomLabelsAsync(default, default!).ReturnsForAnyArgs(_ => answer.Task);
        WorkspaceViewModel vm = await OpenInboxAsync(session).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        LocalizationService loc = new();

        Task toggle = vm.Room.QuickLabels.Items.Single().ToggleCommand.ExecuteAsync(null);
        if (movedOn)
        {
            await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        }

        Settle(answer, timesOut);
        await toggle.ConfigureAwait(true);

        Assert.False(vm.Room.QuickLabels.Items.Single().IsAssigned);
        Assert.Equal(timesOut && !movedOn ? loc.ActionUnconfirmedNotice : string.Empty, vm.Room.QuickLabels.Notice.Text);
        Assert.Equal(timesOut && movedOn ? loc.ActionUnconfirmedNotice : string.Empty, vm.ActionBanner.Text);
        if (timesOut)
        {
            Assert.Empty(vm.CustomerInfo.OmnichannelErrorText);
        }
        else
        {
            // The inbox strip also tells a refusal that arrives in another conversation.
            Assert.Contains(loc.OmnichannelErrorNoPermission, vm.CustomerInfo.OmnichannelErrorText, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Reaction_RefusedOrUnanswered_KeepsTheChipsAndSaysWhich(bool timesOut, bool inPhotoViewer)
    {
        IWorkspaceSession session = Session(Chat(s_room));
        ReactionSummaryItem[] held = [new ReactionSummaryItem("👍", 2, false)];
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Photo(s_room) with { Reactions = held }]));
        _ = session.Reactions.ToggleReactionAsync(default, default, default!).ReturnsForAnyArgs(_ => Reacting(timesOut));
        WorkspaceViewModel vm = await OpenAsync(session, s_room).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);
        LocalizationService loc = new();

        if (inPhotoViewer)
        {
            vm.MessageTimeline.OpenPhotoViewer(s_message);
            await vm.MessageTimeline.PhotoViewer.ToggleLikeCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(2, vm.MessageTimeline.PhotoViewer.SelectedPhoto!.LikeCount);
            Assert.False(vm.MessageTimeline.PhotoViewer.SelectedPhoto.LikedByMe);
        }
        else
        {
            await ((IAsyncRelayCommand)Row(vm).QuickReactCommand).ExecuteAsync("👍").ConfigureAwait(true);
        }

        // The viewer, which can be a window of its own, tells what failed in it.
        ActionNotice told = inPhotoViewer ? vm.MessageTimeline.PhotoViewer.Notice : vm.ActionBanner;
        Assert.Equal(timesOut ? loc.ActionUnconfirmedNotice : loc.OmnichannelErrorNoPermission, told.Text);
        Assert.Equal(2, Assert.Single(Row(vm).Reactions).Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reaction_AnsweredAfterAnotherRoomWasOpened_ChangesOnlyItsOwnMessage(bool inPhotoViewer)
    {
        IWorkspaceSession session = Session(Chat(s_room), Chat(s_otherRoom));
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Photo(s_room)]));
        _ = session.LoadMessagesAsync(s_otherRoom, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Photo(s_otherRoom)]));
        TaskCompletionSource<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = session.Reactions.ToggleReactionAsync(default, default, default!).ReturnsForAnyArgs(_ => answer.Task);
        WorkspaceViewModel vm = await OpenAsync(session, s_room).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = vm.ConfigureAwait(true);

        Task react;
        if (inPhotoViewer)
        {
            vm.MessageTimeline.OpenPhotoViewer(s_message);
            react = vm.MessageTimeline.PhotoViewer.ToggleLikeCommand.ExecuteAsync(null);
        }
        else
        {
            react = ((IAsyncRelayCommand)Row(vm).QuickReactCommand).ExecuteAsync("👍");
        }

        await vm.SelectRoomAsync(s_otherRoom).ConfigureAwait(true);
        answer.SetResult((OpStatus.Ok, [new ReactionSummaryItem("👍", 1, true)]));
        await react.ConfigureAwait(true);

        Assert.Empty(Row(vm).Reactions);
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        Assert.Equal(1, Assert.Single(Row(vm).Reactions).Count);
    }

    private static Task<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)> Reacting(bool timesOut)
        => timesOut
            ? Task.FromException<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>(new TimeoutException())
            : Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Forbidden, []));

    private static ChatMessageItem Photo(Guid roomId) => Message(roomId) with
    {
        Attachment = new ChatAttachmentPreview { ObjectId = s_item, FileName = "a.png", FileSizeLabel = "1 KB", PreviewTitle = "a", PreviewSummary = "a" },
    };

    private static Task<OpStatus> Failing(bool timesOut)
        => timesOut ? Task.FromException<OpStatus>(new TimeoutException()) : Task.FromResult(OpStatus.Forbidden);

    private static void Settle(TaskCompletionSource<OpStatus> answer, bool timesOut)
    {
        if (timesOut)
        {
            answer.SetException(new TimeoutException());
        }
        else
        {
            answer.SetResult(OpStatus.Forbidden);
        }
    }

    private static Task Run(System.Windows.Input.ICommand command)
    {
        command.Execute(null);
        return Task.CompletedTask;
    }

    private static Task PinAsync(WorkspaceViewModel vm) => ((IAsyncRelayCommand)Row(vm).TogglePinCommand).ExecuteAsync(null);

    private static MessageEntryViewModel Row(WorkspaceViewModel vm)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == s_message);

    private static ConversationRoomItem Chat(Guid roomId) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.PrivateChannel,
        Title = "Team",
        LastSeq = 1,
    };

    private static ConversationRoomItem Customer(Guid roomId, Guid contact, string title) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.Omnichannel,
        Kind = ConversationKind.ExternalCustomer,
        ExternalChannel = ChannelKind.ZaloPersonal,
        Title = title,
        CustomerHandle = "0900000001",
        ChannelContactId = contact,
        LastSeq = 1,
    };

    private static ChatMessageItem Message(Guid roomId) => new()
    {
        MessageId = s_message,
        RoomId = roomId,
        RoomSeq = 1,
        SenderId = s_peer,
        SenderName = "Anna",
        Body = "Hello",
        CreatedAtUtc = DateTimeOffset.UnixEpoch,
    };

    private static ContactsSnapshot Contacts() => new()
    {
        Friends = [new FriendContactItem { MemberId = s_peer, DisplayName = "Anna", Email = "a@example.test" }],
        IncomingRequests = [Request(Guid.CreateVersion7())],
        OutgoingRequests = [Request(Guid.CreateVersion7())],
        RoomInvitations = [new RoomInvitationItem { InvitationId = s_item, RoomId = Guid.CreateVersion7(), RoomName = "Group", InviterDisplayName = "Anna" }],
    };

    private static FriendRequestItem Request(Guid requestId)
        => new() { RequestId = requestId, PeerMemberId = Guid.CreateVersion7(), PeerDisplayName = "Binh" };

    private static IWorkspaceSession Session(params ConversationRoomItem[] rooms)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadMessagesAsync(rooms[0].RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message(rooms[0].RoomId)]));
        return session;
    }

    private static async Task<WorkspaceViewModel> OpenAsync(IWorkspaceSession session, Guid roomId)
    {
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(), static () => { });
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SelectRoomAsync(roomId).ConfigureAwait(true);
        return vm;
    }

    private static async Task<WorkspaceViewModel> OpenInboxAsync(IWorkspaceSession session)
    {
        WorkspaceViewModel vm = await OpenAsync(session, s_room).ConfigureAwait(true);
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
        return vm;
    }
}
