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
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>Moving between the two sections of conversations: what comes back, in which order, and what is left alone.</summary>
public sealed class SectionSwitchTests
{
    private static Guid Internal(int number) => SectionScene.InternalId(number);

    private static Guid Customer(int number) => SectionScene.CustomerId(number);

    private static async Task<SectionScene> StartAsync(int internalRooms = 3, int customerRooms = 3, Action<SectionScene>? arrange = null)
    {
        SectionScene scene = new(internalRooms, customerRooms, 3, new SynchronousUIDispatcher());
        arrange?.Invoke(scene);
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        return scene;
    }

    private static Task SwitchAsync(SectionScene scene, WorkspaceSection section)
        => scene.Workspace.SwitchSectionCommand.ExecuteAsync(section);

    private static Task ToCustomersAsync(SectionScene scene) => SwitchAsync(scene, WorkspaceSection.Omnichannel);

    private static Task ToInternalAsync(SectionScene scene) => SwitchAsync(scene, WorkspaceSection.InternalChat);

    // Set before the workspace reads its list.
    private static void Hold(SectionScene scene, Guid roomId, Func<ConversationRoomItem, ConversationRoomItem> change)
    {
        int at = scene.Rooms.FindIndex(r => r.RoomId == roomId);
        scene.Rooms[at] = change(scene.Rooms[at]);
    }

    private static void Sync(SectionScene scene)
        => scene.Session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(new List<ConversationRoomItem>(scene.Rooms));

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
            scene.Session.RoomRemoved += Raise.Event<Action<Guid, bool>>(gone.RoomId, false);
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
        SectionScene scene = new(3, 3, 3, new SynchronousUIDispatcher());
        AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), startInWorkspace: false);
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
            scene.Session.RoomRemoved += Raise.Event<Action<Guid, bool>>(Internal(2), false);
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
            _ = scene.Session.IsChannelAccountManager(Arg.Any<Guid>()).Returns(true);
            TaskCompletionSource<(OpStatus, string)> contact = new();
            _ = scene.Session.LoadOmnichannelContactAsync(Customer(0), Arg.Any<CancellationToken>()).Returns(contact.Task);
            Task switching = ToCustomersAsync(scene);

            await ToInternalAsync(scene).ConfigureAwait(true);
            contact.SetResult((OpStatus.Ok, string.Empty));
            await switching.ConfigureAwait(true);

            _ = await scene.Session.DidNotReceive().SetOmnichannelManualUnreadAsync(Customer(0), false, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }
}
