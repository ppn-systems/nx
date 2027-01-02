// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell.Notifications;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Omnichannel.CustomerCare;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Workspace.Layout;

/// <summary>Moving between the two sections of conversations: what comes back, in which order, and what is left alone.</summary>
public sealed class SectionSwitchTests
{
    private static Guid Internal(int number) => SectionScene.InternalId(number);

    private static Guid Customer(int number) => SectionScene.CustomerId(number);

    private static async Task<SectionScene> StartAsync(int internalRooms = 3, int customerRooms = 3, Action<SectionScene>? arrange = null)
    {
        SectionScene scene = new(internalRooms, customerRooms, 3, new FakeSynchronousUIDispatcher());
        arrange?.Invoke(scene);
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        return scene;
    }

    private static Task SwitchAsync(SectionScene scene, WorkspaceSection section)
        => scene.Workspace.SwitchSectionCommand.ExecuteAsync(section);

    private static Task ToCustomersAsync(SectionScene scene) => SwitchAsync(scene, WorkspaceSection.Omnichannel);

    private static Task ToInternalAsync(SectionScene scene) => SwitchAsync(scene, WorkspaceSection.InternalChat);

    private const string Handle = "khach-handle-rieng";

    private static void FillCustomerCard(SectionScene scene)
    {
        Guid contact = Guid.CreateVersion7();
        Hold(scene, Customer(0), r => r with
        {
            CustomerHandle = Handle,
            ContactName = "Khách quen",
            ChannelContactId = contact,
            AssigneeMemberIds = [Guid.CreateVersion7()],
            AssigneeName = "Người phụ trách",
            ReplyDeadlineUtc = SectionScene.Now.AddHours(2),
            IsExternalSendUnavailable = true,
        });
        Hold(scene, Customer(1), r => r with { ChannelContactId = contact });
        Hold(scene, Customer(2), r => r with { IsGroup = true, ExternalChannel = ChannelKind.FacebookPage });
        _ = scene.Session.CustomerContacts.LoadCustomerPhoneAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, string)>((OpStatus.Ok, Handle)));
        _ = scene.Session.Tags.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>(
            [new ConversationLabelItem { LabelId = Guid.CreateVersion7(), Name = "thẻ", RoomIds = [] }]));
    }

    private static void TakeAway(SectionScene scene, Guid roomId)
    {
        _ = scene.Rooms.RemoveAll(r => r.RoomId == roomId);
        scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(roomId, true);
    }

    [Fact]
    public async Task ACustomerConversationTakenAway_LeavesNothingOfItBehind()
    {
        SectionScene scene = await StartAsync(arrange: FillCustomerCard).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await ToCustomersAsync(scene).ConfigureAwait(true);
            WorkspaceViewModel vm = scene.Workspace;
            CustomerInfoViewModel customer = vm.CustomerInfo;
            customer.BeginEditCustomerInfoCommand.Execute(null);
            customer.EditCustomerNameInput = "tên đang gõ";
            customer.EditCustomerPhoneInput = "số đang gõ";
            customer.IsCustomerPhoneCopied = true;
            Assert.Equal(Handle, customer.CustomerPhone);
            Assert.NotEmpty(customer.CustomerChannels.Rows);
            Assert.NotEmpty(customer.OmnichannelAssignment.AssignedAgents);
            Assert.NotEmpty(vm.Room.QuickLabels.Items);
            Assert.True(vm.Room.ReplyWindow.HasTimeLeft);
            Assert.True(vm.Room.IsExternalSendUnavailable);
            Assert.True(vm.Room.ShowsUnofficialChannelBadge);
            Assert.NotEmpty(vm.Room.ActiveRoomChannelBadge);

            TakeAway(scene, Customer(0));

            AssertShowsNoRoom(scene);
            Assert.False(vm.Room.IsOmnichannelRoom);
            Assert.Empty(vm.Room.ActiveRoomChannelBadge);
            Assert.False(vm.Room.ShowsUnofficialChannelBadge);
            Assert.False(vm.Room.IsExternalSendUnavailable);
            Assert.False(vm.Room.ReplyWindow.HasTimeLeft);
            Assert.Empty(vm.Room.QuickLabels.Items);
            Assert.Empty(customer.CustomerPhone);
            Assert.False(customer.IsEditingCustomerInfo);
            Assert.False(customer.IsCustomerPhoneCopied);
            Assert.Empty(customer.EditCustomerNameInput);
            Assert.Empty(customer.EditCustomerPhoneInput);
            Assert.Empty(customer.OmnichannelAssignment.AssignedAgents);
            Assert.Empty(customer.CustomerChannels.Rows);
        }
    }

    [Fact]
    public async Task AConversationThatRefusesSending_LeavesNoRefusalBehind()
    {
        SectionScene scene = await StartAsync(arrange: FillCustomerCard).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await ToCustomersAsync(scene).ConfigureAwait(true);
            await scene.Workspace.SelectRoomAsync(Customer(2)).ConfigureAwait(true);
            Assert.True(scene.Workspace.Room.ActiveRoomRefusesSend);

            TakeAway(scene, Customer(2));

            Assert.False(scene.Workspace.Room.ActiveRoomRefusesSend);
        }
    }

    [Fact]
    public async Task AGroupTakenAway_LeavesNoBoardBehind()
    {
        SectionScene scene = await StartAsync(arrange: static s =>
            _ = s.Session.RoomBoard.LoadRoomBoardItemsAsync(Internal(0), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RoomBoardEntryItem>>(
                [new RoomBoardEntryItem { ItemId = Guid.CreateVersion7(), RoomId = Internal(0), AuthorId = Guid.CreateVersion7(), AuthorName = "Đồng nghiệp", Title = "ghi chú", Content = "nội dung", UpdatedAtUtc = SectionScene.Now }]))).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            Assert.NotEmpty(scene.Workspace.Room.Board.Items);

            TakeAway(scene, Internal(0));

            Assert.Empty(scene.Workspace.Room.Board.Items);
        }
    }

    [Fact]
    public async Task MembersReadLate_ForAConversationLeft_DoNotEnterTheNextOne()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = scene.Workspace;
            await vm.SelectRoomAsync(Internal(1)).ConfigureAwait(true);
            TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> late = new();
            _ = scene.Session.LoadCachedMembersAsync(Internal(0), Arg.Any<CancellationToken>()).Returns(late.Task);
            Task opening = vm.SelectRoomAsync(Internal(0));
            await vm.SelectRoomAsync(Internal(1)).ConfigureAwait(true);

            late.SetResult([new ConversationMemberItem { MemberId = Guid.CreateVersion7(), DisplayName = "Người của phòng trước" }]);
            await opening.ConfigureAwait(true);

            AssertShows(scene, Internal(1));
            // Who may be mentioned is read from the members held for the open conversation.
            vm.MessageComposer.ComposerText = "@";
            Assert.NotEmpty(vm.MessageComposer.Autocomplete.Suggestions);
            Assert.DoesNotContain(vm.MessageComposer.Autocomplete.Suggestions, static s => s.Title.Contains("phòng trước", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task AContactAnsweredLate_DoesNotFillSharedMediaWithTheConversationLeft()
    {
        TaskCompletionSource<(OpStatus, string)> late = new();
        SectionScene scene = await StartAsync(arrange: s =>
        {
            List<ChatMessageItem> page = [.. s.PageOf(Customer(2))];
            page[^1] = page[^1] with { Body = "https://example.test/cua-khach" };
            _ = s.Session.LoadCachedMessagesAsync(Customer(2), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(page));
            _ = s.Session.LoadMessagesAsync(Customer(2), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(page));
            _ = s.Session.CustomerContacts.LoadCustomerPhoneAsync(Customer(2), Arg.Any<CancellationToken>()).Returns(late.Task);
        }).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await ToCustomersAsync(scene).ConfigureAwait(true);
            await scene.Workspace.SelectRoomAsync(Customer(1)).ConfigureAwait(true);
            Task opening = scene.Workspace.SelectRoomAsync(Customer(2));
            await scene.Workspace.SelectRoomAsync(Customer(1)).ConfigureAwait(true);

            late.SetResult((OpStatus.Ok, Handle));
            await opening.ConfigureAwait(true);

            Assert.Empty(scene.Workspace.MessageTimeline.SharedMedia.Links);
        }
    }

    // The picture of a row that did not load is asked for again when the row comes back on screen.
    [Fact]
    public async Task APictureThatDidNotLoad_IsAskedForAgainWhenItsRowReturns()
    {
        bool readable = false;
        byte[] picture = [1, 2, 3];
        TaskCompletionSource failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        SectionScene scene = new(3, 3, 3, new FakeSynchronousUIDispatcher(), picture);
        await using (scene.ConfigureAwait(true))
        {
            Guid unread = scene.Rooms[0].AvatarObjectId;
            _ = scene.Session.Objects.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(Volatile.Read(ref readable) ? picture : null));
            _ = scene.Session.Objects.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                if (call.Arg<Guid>() == unread)
                {
                    _ = failed.TrySetResult();
                }

                return Task.FromResult<byte[]?>(null);
            });
            await scene.Workspace.InitializeAsync().ConfigureAwait(true);
            ConversationListItemViewModel row = scene.Workspace.ConversationList.Conversations[0];
            using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
            await failed.Task.WaitAsync(limit.Token).ConfigureAwait(true);
            Assert.Null(row.AvatarBytes);
            Volatile.Write(ref readable, true);

            // Pictures are read off this thread, and the first read may not have been put away yet: the row returns
            // until the picture is there.
            while (row.AvatarBytes is null)
            {
                await ToCustomersAsync(scene).ConfigureAwait(true);
                await ToInternalAsync(scene).ConfigureAwait(true);
                await Task.Delay(20, limit.Token).ConfigureAwait(true);
            }

            Assert.Same(row, scene.Workspace.ConversationList.Conversations[0]);
            Assert.Equal(picture, row.AvatarBytes);
        }
    }

    // A control drops its selection when its rows are replaced: it is told which row is chosen again.
    [Fact]
    public async Task AReplacedList_SaysAgainWhichRowIsChosen()
    {
        SectionScene scene = await StartAsync(internalRooms: 40).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            ConversationListViewModel list = scene.Workspace.ConversationList;
            await scene.Workspace.SelectRoomAsync(Internal(30)).ConfigureAwait(true);
            int said = 0;
            list.PropertyChanged += (_, e) => said += e.PropertyName == nameof(list.SelectedConversation) ? 1 : 0;

            list.SearchQuery = "nội bộ 3";

            Assert.NotEqual(0, said);
            Assert.Equal(Internal(30), list.SelectedConversation?.RoomId);
        }
    }

    // Set before the workspace reads its list.
    private static void Hold(SectionScene scene, Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> change)
    {
        int at = scene.Rooms.FindIndex(r => r.RoomId == roomId);
        scene.Rooms[at] = change(scene.Rooms[at]);
    }

    private static void Sync(SectionScene scene)
        => scene.Session.RoomPreferences.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(new List<ConversationRoomItem>(scene.Rooms));

    private static void Change(SectionScene scene, Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> change)
    {
        int at = scene.Rooms.FindIndex(r => r.RoomId == roomId);
        scene.Rooms[at] = change(scene.Rooms[at]);
        Sync(scene);
    }

    // Every switch waits here for the frame of its list until the test lets it go.
    private static List<TaskCompletionSource> HoldFrames(SectionScene scene)
    {
        List<TaskCompletionSource> frames = [];
        scene.Workspace.Navigation.NextFrame = () =>
        {
            TaskCompletionSource frame = new();
            frames.Add(frame);
            return frame.Task;
        };
        return frames;
    }

    private static void AssertShows(SectionScene scene, Guid roomId)
    {
        WorkspaceViewModel vm = scene.Workspace;
        ConversationRoomItem room = scene.Rooms.Single(r => r.RoomId == roomId);
        Assert.Equal(roomId, vm.Room.ActiveRoomId);
        Assert.Equal(room.Title, vm.Room.ActiveRoomTitle);
        Assert.Equal(roomId, vm.ConversationList.SelectedConversation?.RoomId);
        Assert.Equal(
            scene.PageOf(roomId).Select(static m => m.MessageId),
            vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(static m => m.MessageId));
    }

    private static void AssertShowsNoRoom(SectionScene scene)
    {
        Assert.Equal(Guid.Empty, scene.Workspace.Room.ActiveRoomId);
        Assert.Equal(string.Empty, scene.Workspace.Room.ActiveRoomTitle);
        Assert.False(scene.Workspace.Room.HasSelectedRoom);
        Assert.False(scene.Workspace.MessageComposer.IsComposerVisible);
        Assert.Equal(string.Empty, scene.Workspace.MessageComposer.ComposerText);
    }

    [Fact]
    public async Task AFirstVisit_OpensTheFirstConversationOfTheSection()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await ToCustomersAsync(scene).ConfigureAwait(true);

            AssertShows(scene, Customer(0));
        }
    }

    [Fact]
    public async Task ASection_ComesBackWithTheConversationItWasLeftWith()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await scene.Workspace.SelectRoomAsync(Internal(2)).ConfigureAwait(true);
            await ToCustomersAsync(scene).ConfigureAwait(true);
            await scene.Workspace.SelectRoomAsync(Customer(1)).ConfigureAwait(true);

            await ToInternalAsync(scene).ConfigureAwait(true);
            AssertShows(scene, Internal(2));

            await ToCustomersAsync(scene).ConfigureAwait(true);
            AssertShows(scene, Customer(1));
        }
    }

    [Fact]
    public async Task ASection_ComesBackWithItsFilterTab()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            ConversationListViewModel list = scene.Workspace.ConversationList;
            list.ActiveFilter = ConversationFilterKind.Unread;

            await ToCustomersAsync(scene).ConfigureAwait(true);
            Assert.Equal(ConversationFilterKind.All, list.ActiveFilter);

            await ToInternalAsync(scene).ConfigureAwait(true);
            Assert.Equal(ConversationFilterKind.Unread, list.ActiveFilter);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARememberedConversationThatWasClosedOrHidden_GivesWayToTheFirst(bool closed)
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await scene.Workspace.SelectRoomAsync(Internal(2)).ConfigureAwait(true);
            await ToCustomersAsync(scene).ConfigureAwait(true);
            Change(scene, Internal(2), r => closed ? r with { IsClosed = true } : r with { IsHidden = true });

            await ToInternalAsync(scene).ConfigureAwait(true);

            AssertShows(scene, Internal(0));
        }
    }

    [Fact]
    public async Task ARoomTakenAway_IsNotBroughtBack_AlsoWhenItReturnsToTheList()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await scene.Workspace.SelectRoomAsync(Internal(2)).ConfigureAwait(true);
            await ToCustomersAsync(scene).ConfigureAwait(true);

            ConversationRoomItem gone = scene.Rooms.Single(r => r.RoomId == Internal(2));
            _ = scene.Rooms.Remove(gone);
            scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(gone.RoomId, false);
            scene.Rooms.Add(gone);
            Sync(scene);
            await ToInternalAsync(scene).ConfigureAwait(true);

            AssertShows(scene, Internal(0));
        }
    }

    [Fact]
    public async Task ASectionWithNoConversation_ShowsNothingOfTheOneLeft()
    {
        SectionScene scene = await StartAsync(customerRooms: 0).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await ToCustomersAsync(scene).ConfigureAwait(true);

            AssertShowsNoRoom(scene);
            Assert.Empty(scene.Workspace.MessageTimeline.TimelineEntries);
        }
    }

    [Fact]
    public async Task TheList_IsThereAtOnce_AndTheConversationOnlyAfterItsFrame()
    {
        SectionScene scene = await StartAsync(arrange: static s => Hold(s, Customer(0), static r => r with { LastSeq = 3, LastReadSeq = 2, UnreadCount = 1 }))
            .ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            List<TaskCompletionSource> frames = HoldFrames(scene);
            scene.Session.ClearReceivedCalls();

            Task switching = ToCustomersAsync(scene);

            Assert.Equal([Customer(0), Customer(1), Customer(2)], scene.Workspace.ConversationList.Conversations.Select(static c => c.RoomId));
            Assert.Equal(Customer(0), scene.Workspace.ConversationList.SelectedConversation?.RoomId);
            AssertShowsNoRoom(scene);
            // Held, unseen: the next rows take their place at once, which costs far less than taking these out first.
            Assert.NotEmpty(scene.Workspace.MessageTimeline.TimelineEntries);
            _ = await scene.Session.DidNotReceive().LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await scene.Session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            frames[0].SetResult();
            await switching.ConfigureAwait(true);

            AssertShows(scene, Customer(0));
            _ = await scene.Session.Received(1).MarkReadAsync(Customer(0), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ComingBack_MarksTheConversationRead()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await ToCustomersAsync(scene).ConfigureAwait(true);
            ChatMessageItem pushed = scene.PageOf(Internal(0))[^1] with { MessageId = Guid.CreateVersion7(), RoomSeq = 9, ModSeq = 9 };
            scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(pushed);
            scene.Session.ClearReceivedCalls();

            await ToInternalAsync(scene).ConfigureAwait(true);

            _ = await scene.Session.Received(1).MarkReadAsync(Internal(0), 9, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task AConversationHeldAlready_IsShownWithoutWaitingForItsMembers()
    {
        SectionScene scene = await StartAsync(arrange: static s => Hold(s, Internal(0), static r => r with { HighlightAdminMessages = true }))
            .ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await ToCustomersAsync(scene).ConfigureAwait(true);
            _ = scene.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(new TaskCompletionSource<IReadOnlyList<ConversationMemberItem>>().Task);
            TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> held = new();
            _ = scene.Session.LoadCachedMembersAsync(Internal(0), Arg.Any<CancellationToken>()).Returns(held.Task);

            Task switching = ToInternalAsync(scene);

            AssertShows(scene, Internal(0));
            Assert.DoesNotContain(scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), static m => m.ShowAdminKeyBadge);

            // What the device holds about the members follows: here, that the writer owns the room.
            held.SetResult([new ConversationMemberItem { MemberId = scene.PageOf(Internal(0))[0].SenderId, DisplayName = "Đồng nghiệp", Role = RoomMemberRole.Owner }]);

            Assert.Contains(scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), static m => m.ShowAdminKeyBadge);
            Assert.False(switching.IsCompleted);
        }
    }

    [Fact]
    public async Task AConversationStillToBeRead_ShowsNoRowOfTheOneLeft()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _ = scene.Session.LoadCachedMessagesAsync(Customer(0), Arg.Any<CancellationToken>())
                .Returns(new TaskCompletionSource<IReadOnlyList<ChatMessageItem>>().Task);

            _ = ToCustomersAsync(scene);

            Assert.Equal(Customer(0), scene.Workspace.Room.ActiveRoomId);
            Assert.Empty(scene.Workspace.MessageTimeline.TimelineEntries);
        }
    }

    // The push goes through the shell, as a tapped notification does: with the conversation, or with its list only
    // while the list does not have it yet.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATappedPush_GoesBeforeTheRememberedConversation(bool listOnly)
    {
        SectionScene scene = new(3, 3, 3, new FakeSynchronousUIDispatcher());
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
        await using (scene.ConfigureAwait(true))
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(scene.Session).ConfigureAwait(true);
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            List<TaskCompletionSource> frames = [];
            vm.Navigation.NextFrame = () =>
            {
                frames.Add(new TaskCompletionSource());
                return frames[^1].Task;
            };
            Task switching = vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel);

            await shell.OpenPushTargetAsync(new ConversationPushTarget(scene.Session.Account.OrganizationId, listOnly ? Guid.CreateVersion7() : Customer(2)))
                .ConfigureAwait(true);
            frames[0].SetResult();
            await switching.ConfigureAwait(true);

            Assert.Equal(listOnly ? Guid.Empty : Customer(2), vm.Room.ActiveRoomId);
            Assert.Equal(!listOnly, vm.MessageTimeline.TimelineEntries.Count > 0);
        }
    }

    // A record of the customers section holds the conversation open off screen; a tap on its notification must open
    // it as any other, so that it is read.
    [Fact]
    public async Task ATappedPush_ForTheConversationOfTheOpenRecord_OpensAndReadsIt()
    {
        FakeCustomerCareClient care = new();
        Guid contact = Guid.CreateVersion7();
        care.Customers.Add(new CustomerListEntry(
            "Lan", Customer(2), ChannelKind.ZaloPersonal, [], Deal: null, Task: null, new CustomerListKey(contact, false, 0)));
        SectionScene scene = await StartAsync(arrange: s =>
        {
            _ = s.Session.CustomerCareClient.Returns(care);
            _ = s.Session.ChannelAccounts.IsChannelAccountManager(Arg.Any<Guid>()).Returns(true);
            Hold(s, Customer(2), static r => r with { LastSeq = 3, LastReadSeq = 2, UnreadCount = 1, IsMarkedUnread = true, ChannelContactId = Guid.CreateVersion7() });
        }).ConfigureAwait(true);
        AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
        await using (scene.ConfigureAwait(true))
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(scene.Session).ConfigureAwait(true);
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            vm.Customers.ShowListCommand.Execute(null);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Crm).ConfigureAwait(true);
            vm.Customers.OpenCommand.Execute(Assert.Single(vm.Customers.Rows));
            Assert.Equal(Customer(2), vm.Room.ActiveRoomId);
            _ = await scene.Session.DidNotReceive().MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await scene.Session.CustomerConversations.DidNotReceive().SetOmnichannelManualUnreadAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

            await shell.OpenPushTargetAsync(new ConversationPushTarget(scene.Session.Account.OrganizationId, Customer(2))).ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.Omnichannel, vm.Navigation.ActiveSection);
            _ = await scene.Session.Received().MarkReadAsync(Customer(2), 3, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await scene.Session.CustomerConversations.Received().SetOmnichannelManualUnreadAsync(Customer(2), false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ARowPickedBeforeTheConversationCame_Stays()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            List<TaskCompletionSource> frames = HoldFrames(scene);
            Task switching = ToCustomersAsync(scene);

            await scene.Workspace.SelectRoomAsync(Customer(1)).ConfigureAwait(true);
            frames[0].SetResult();
            await switching.ConfigureAwait(true);

            AssertShows(scene, Customer(1));
            // Opened by the pick, and not a second time by the switch.
            _ = await scene.Session.Received(1).LoadMembersAsync(Customer(1), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GoingElsewhereBeforeTheConversationCame_OpensNothing(bool strangers)
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            // The strangers are a list of the internal section: the switch that is pending is one to that section.
            if (strangers)
            {
                await ToCustomersAsync(scene).ConfigureAwait(true);
            }

            List<TaskCompletionSource> frames = HoldFrames(scene);
            Task switching = strangers ? ToInternalAsync(scene) : ToCustomersAsync(scene);

            if (strangers)
            {
                await scene.Workspace.OpenStrangersFilterCommand.ExecuteAsync(null).ConfigureAwait(true);
            }
            else
            {
                await SwitchAsync(scene, WorkspaceSection.PersonalMe).ConfigureAwait(true);
            }

            frames[0].SetResult();
            await switching.ConfigureAwait(true);

            AssertShowsNoRoom(scene);
            Assert.Empty(scene.Workspace.MessageTimeline.TimelineEntries);
        }
    }

    [Fact]
    public async Task ThePhone_ShowsTheListAlone()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Workspace.SetCompactLayout(true);
            scene.Session.ClearReceivedCalls();

            await ToCustomersAsync(scene).ConfigureAwait(true);

            Assert.False(scene.Workspace.Navigation.IsMobileConversationOpen);
            Assert.Null(scene.Workspace.ConversationList.SelectedConversation);
            _ = await scene.Session.DidNotReceive().LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TheLayoutTurningIntoAPhoneMeanwhile_OpensNothing()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            List<TaskCompletionSource> frames = HoldFrames(scene);
            Task switching = ToCustomersAsync(scene);

            scene.Workspace.SetCompactLayout(true);
            frames[0].SetResult();
            await switching.ConfigureAwait(true);

            AssertShowsNoRoom(scene);
            Assert.Empty(scene.Workspace.MessageTimeline.TimelineEntries);
        }
    }

    [Fact]
    public async Task TenFastSwitches_EndOnTheSectionChosenLast_WithItsOwnConversationAndDraft()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await scene.Workspace.SelectRoomAsync(Internal(1)).ConfigureAwait(true);
            scene.Workspace.MessageComposer.ComposerText = "nội bộ dở dang";
            await ToCustomersAsync(scene).ConfigureAwait(true);
            await scene.Workspace.SelectRoomAsync(Customer(2)).ConfigureAwait(true);
            scene.Workspace.MessageComposer.ComposerText = "khách dở dang";
            List<TaskCompletionSource> frames = HoldFrames(scene);

            List<Task> switching = [];
            for (int i = 0; i < 10; i++)
            {
                Assert.True(scene.Workspace.SwitchSectionCommand.CanExecute(WorkspaceSection.InternalChat));
                switching.Add(i % 2 == 0 ? ToInternalAsync(scene) : ToCustomersAsync(scene));
            }

            frames.ForEach(static f => f.SetResult());
            await Task.WhenAll(switching).ConfigureAwait(true);

            Assert.Equal(WorkspaceSection.Omnichannel, scene.Workspace.Navigation.ActiveSection);
            AssertShows(scene, Customer(2));
            Assert.Equal("khách dở dang", scene.Workspace.MessageComposer.ComposerText);
        }
    }

    [Fact]
    public async Task Drafts_SurviveASwitch_AlsoTheTextAnImeIsStillComposing()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            scene.Workspace.MessageComposer.ComposerText = "xin ch";
            scene.Workspace.MessageComposer.ComposerCaretIndex = 6;
            scene.Workspace.MessageComposer.ComposerSelection = null;
            scene.Workspace.MessageComposer.ComposerPreeditText = "ào";

            await ToCustomersAsync(scene).ConfigureAwait(true);
            Assert.Equal(string.Empty, scene.Workspace.MessageComposer.ComposerText);
            Assert.Equal(string.Empty, scene.Workspace.MessageComposer.ComposerPreeditText);
            await ToInternalAsync(scene).ConfigureAwait(true);

            Assert.Equal("xin chào", scene.Workspace.MessageComposer.ComposerText);
        }
    }

    [Fact]
    public async Task ASecondVisit_MakesNoRowAndReplacesTheListAtOnce_WithWhatChangedMeanwhile()
    {
        SectionScene scene = await StartAsync(20, 20).ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            ConversationListViewModel list = scene.Workspace.ConversationList;
            ConversationListItemViewModel[] before = [.. list.Conversations];
            await ToCustomersAsync(scene).ConfigureAwait(true);
            Change(scene, Internal(3), static r => r with { Title = "đổi tên" });
            List<NotifyCollectionChangedAction> notices = [];
            list.Conversations.CollectionChanged += (_, e) => notices.Add(e.Action);

            await ToInternalAsync(scene).ConfigureAwait(true);

            Assert.Equal([NotifyCollectionChangedAction.Reset], notices);
            Assert.Equal(before.Length, list.Conversations.Count);
            // Only the renamed room has a new row: its title cannot change in place.
            Assert.Equal(before.Length - 1, list.Conversations.Count(before.Contains));
            Assert.Equal("đổi tên", list.Conversations.Single(c => c.RoomId == Internal(3)).Title);
        }
    }

    [Fact]
    public async Task TheRowOfARoomThatIsGone_IsLetGo()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            await ToCustomersAsync(scene).ConfigureAwait(true);
            WeakReference row = await RowLeftOffScreenAsync(scene).ConfigureAwait(true);

            _ = scene.Rooms.RemoveAll(static r => r.RoomId == SectionScene.InternalId(2));
            scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(Internal(2), false);
            for (int i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(row.IsAlive);
        }
    }

    // Apart, so that no local of the test keeps the row.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> RowLeftOffScreenAsync(SectionScene scene)
    {
        await ToInternalAsync(scene).ConfigureAwait(true);
        WeakReference row = new(scene.Workspace.ConversationList.Conversations.Single(static c => c.RoomId == SectionScene.InternalId(2)));
        await ToCustomersAsync(scene).ConfigureAwait(true);
        return row;
    }

    [Fact]
    public async Task OpeningAConversation_ScrollsToItsEndOnce_AndOpeningItAgainChangesNoRow()
    {
        SectionScene scene = await StartAsync().ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            int scrolls = 0;
            scene.Workspace.MessageTimeline.ScrollToBottomRequested += () => scrolls++;

            await ToCustomersAsync(scene).ConfigureAwait(true);
            Assert.Equal(1, scrolls);
            await ToInternalAsync(scene).ConfigureAwait(true);
            Assert.Equal(2, scrolls);

            int changes = 0;
            scene.Workspace.MessageTimeline.TimelineEntries.CollectionChanged += (_, _) => changes++;
            await scene.Workspace.SelectRoomAsync(Internal(0)).ConfigureAwait(true);
            Assert.Equal(0, changes);
        }
    }

    [Fact]
    public async Task AConversationLeftWhileItsDetailsLoad_KeepsItsUnreadMarker()
    {
        SectionScene scene = await StartAsync(arrange: static s => Hold(s, Customer(0), static r => r with { IsMarkedUnread = true, ChannelContactId = Guid.CreateVersion7() }))
            .ConfigureAwait(true);
        await using (scene.ConfigureAwait(true))
        {
            _ = scene.Session.ChannelAccounts.IsChannelAccountManager(Arg.Any<Guid>()).Returns(true);
            TaskCompletionSource<(OpStatus, string)> contact = new();
            _ = scene.Session.CustomerContacts.LoadCustomerPhoneAsync(Customer(0), Arg.Any<CancellationToken>()).Returns(contact.Task);
            Task switching = ToCustomersAsync(scene);

            await ToInternalAsync(scene).ConfigureAwait(true);
            contact.SetResult((OpStatus.Ok, string.Empty));
            await switching.ConfigureAwait(true);

            _ = await scene.Session.CustomerConversations.DidNotReceive().SetOmnichannelManualUnreadAsync(Customer(0), false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }
}
