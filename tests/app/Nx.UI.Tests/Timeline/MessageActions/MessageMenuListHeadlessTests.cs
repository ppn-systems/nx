// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Components.Views.Timeline.Dialogs;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.MessageActions;

/// <summary>The menu beside a bubble and the sheet of a phone show one list of actions, made when one of them opens.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
public sealed class MessageMenuListHeadlessTests
{
    private const string All = "Copy Pin Edit Star Details Recall! Delete!";

    // The expected lines in their order; "!" marks what stands in the danger colour.
    [Theory]
    [InlineData("own", All)]
    [InlineData("another", "Copy Pin Star Details Delete!")]
    [InlineData("recalled", "")]
    [InlineData("removedFile", "Copy Pin Star Details Recall! Delete!")]
    [InlineData("customerRoom", "Copy Pin Star Details Recall! Delete!")]
    [InlineData("privateRoom", "Copy Pin Star Details Recall! Delete!")]
    [InlineData("withoutRights", "Copy Pin Star Details Delete!")]
    public async Task BothMenus_ShowTheSameActions_InTheSameOrder(string scene, string expected)
    {
        bool customer = scene is "customerRoom" or "withoutRights";
        ChatMessageItem message = Message(1, mine: scene is not ("another" or "privateRoom")) with
        {
            IsRecalled = scene == "recalled",
            RemovedFile = scene == "removedFile" ? RemovedFileKind.File : default,
            DeliveryState = MessageDeliveryState.Sent,
        };
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create(
            scene == "withoutRights" ? [OmnichannelPermissions.Read] : [OmnichannelPermissions.Read, OmnichannelPermissions.Handle]));
        ConversationRoomItem Shape(ConversationRoomItem room) => scene switch
        {
            _ when customer => room with
            {
                ExternalChannel = ChannelKind.ZaloPersonal,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.Direct,
            },
            "privateRoom" => room with { Kind = ConversationKind.PrivateChannel, MyRole = RoomMemberRole.Moderator },
            _ => room,
        };

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync([message], compact: false, session: session, shape: Shape), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Border row = host.View.GetVisualDescendants().OfType<Border>()
                .Single(static b => b is IncomingMessageRow or OutgoingMessageRow && b.DataContext is MessageEntryViewModel);
            MessageActionsBar? bar = row.GetVisualDescendants().OfType<PointerPart>()
                .Single(static p => p.Name == "ActionsSlot").Reach() as MessageActionsBar;
            host.Pump();

            Line[] pointer = [];
            if (bar?.ShowBubbleMenu(row, byFinger: false) == true)
            {
                host.Pump();
                Flyout flyout = (Flyout)bar.GetLogicalDescendants().OfType<Button>().Single(static b => b.Name == "MoreButton").Flyout!;
                Control card = (Control)flyout.Content!;
                pointer = Lines(card);
                ViewPictures.Save(host.Window, $"menu-pointer-{scene}");
                ViewPictures.Save(host.Window, $"menu-pointer-card-{scene}", TopLevel.GetTopLevel(card));
                flyout.Hide();
                host.Pump();
            }

            MessageActionSheetView sheet = new() { DataContext = host.Workspace };
            host.Window.Content = null;
            host.Window.Content = new Panel { Children = { host.View, sheet } };
            host.Workspace.Navigation.IsCompactLayout = true;
            host.Window.Width = 390;
            host.Pump();
            Line[] phone = [];
            Border shown = host.View.GetVisualDescendants().OfType<Border>()
                .Single(static b => b is IncomingMessageRow or OutgoingMessageRow && b.DataContext is MessageEntryViewModel);
            if ((shown.GetVisualDescendants().OfType<PointerPart>().Single(static p => p.Name == "ActionsSlot").Reach() as MessageActionsBar)
                    ?.ShowBubbleMenu(shown, byFinger: true) == true)
            {
                host.Pump();
                phone = Lines(sheet);
                ViewPictures.Save(host.Window, $"menu-phone-{scene}");
            }

            Assert.Equal(expected, string.Join(' ', pointer.Select(static l => l.Said)));
            Assert.Equal(pointer, phone);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task ScrollingTheTimeline_BuildsNoList_AndOpeningAMenuBuildsOne()
    {
        ChatMessageItem[] messages = [.. Enumerable.Range(1, 120).Select(static i => Message(i, mine: i % 2 == 0))];

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages, compact: false), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            ScrollViewer scroll = host.Find<ListBox>("TimelineListBox").GetVisualDescendants().OfType<ScrollViewer>().First();
            for (int step = 12; step >= 0; step--)
            {
                scroll.Offset = scroll.Offset.WithY(step * 300);
                host.Pump();
                // The buttons of each row are made on the way, as under a pointer that rests while the wheel turns.
                RowPointer.OverEveryRow(host.Window, host.View);
            }

            MessageEntryViewModel[] rows = [.. host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.Equal(0, rows.Sum(static r => r.MenuListsBuilt));

            Border row = host.View.GetVisualDescendants().OfType<Border>()
                .First(static b => b is IncomingMessageRow or OutgoingMessageRow && b.DataContext is MessageEntryViewModel && b.IsEffectivelyVisible);
            RowPointer.Over(host.Window, row);
            host.Pump();
            MessageActionsBar bar = row.GetVisualDescendants().OfType<MessageActionsBar>().Single();
            Assert.True(bar.ShowBubbleMenu(row, byFinger: false));
            host.Pump();

            Assert.Equal(1, rows.Sum(static r => r.MenuListsBuilt));
            Assert.Equal(1, ((MessageEntryViewModel)row.DataContext!).MenuListsBuilt);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task ARowThatChangesUnderTheOpenSheet_KeepsTheFocusedButton_AndShowsTheNewList()
    {
        ChatMessageItem message = Message(1, mine: true);
        IWorkspaceSession session = TestSessions.Substitute();

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync([message], session: session), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            MessageActionSheetView sheet = new() { DataContext = host.Workspace };
            host.Window.Content = null;
            host.Window.Content = new Panel { Children = { host.View, sheet } };
            host.Pump();
            host.Workspace.MessageTimeline.ActionSheet.Open(
                host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single());
            host.Pump();
            Button pin = sheet.GetVisualDescendants().OfType<MessageMenuItemView>().Single(static b => b.Name == "PinMessageButton");
            Assert.True(pin.Focus(NavigationMethod.Tab));
            string before = ((MessageMenuAction)pin.DataContext!).Label;

            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message with { IsPinned = true, ModSeq = 9 });
            host.Pump();

            Assert.Same(pin, sheet.GetVisualDescendants().OfType<MessageMenuItemView>().Single(static b => b.Name == "PinMessageButton"));
            Assert.True(pin.IsFocused);
            Assert.NotEqual(before, ((MessageMenuAction)pin.DataContext!).Label);
            Assert.Equal(All, string.Join(' ', Lines(sheet).Select(static l => l.Said)));
            return Task.CompletedTask;
        }, width: 390).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnOpenMenuBesideABubble_FollowsTheRowItIsGiven()
    {
        ChatMessageItem[] messages = [Message(1, mine: false), Message(2, mine: true)];

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages, compact: false), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            MessageEntryViewModel[] rows = [.. host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            MessageActionsBar bar = new() { DataContext = rows[0] };
            host.Window.Content = null;
            host.Window.Content = new Panel { Children = { host.View, bar } };
            host.Pump();
            Assert.True(bar.ShowBubbleMenu(bar, byFinger: false));
            host.Pump();
            Flyout flyout = (Flyout)bar.GetLogicalDescendants().OfType<Button>().Single(static b => b.Name == "MoreButton").Flyout!;
            Control menu = (Control)flyout.Content!;
            Assert.Equal("Copy Pin Star Details Delete!", string.Join(' ', Lines(menu).Select(static l => l.Said)));

            // A row control that is reused is given another message.
            bar.DataContext = rows[1];
            host.Pump();

            Assert.True(flyout.IsOpen);
            Assert.Equal(All, string.Join(' ', Lines(menu).Select(static l => l.Said)));
            flyout.Hide();
            host.Pump();
            Assert.Empty(menu.GetLogicalDescendants().OfType<MessageMenuItemView>());
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    // The list itself: the owner's case of messages that arrive under an open menu, and a row given another message at once.
    [Theory]
    [InlineData("menu", "arrive")]
    [InlineData("menu", "replaced")]
    [InlineData("picker", "arrive")]
    [InlineData("picker", "replaced")]
    public async Task InTheList_ARowThatShowsAnotherMessage_HasClosedItsMenu_AndRunsNothing(string opened, string how)
    {
        ChatMessageItem[] messages = [.. Enumerable.Range(1, 60).Select(static i => Message(i, mine: true))];
        IWorkspaceSession session = TestSessions.Substitute();

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages, compact: false, session: session), host =>
        {
            (Border row, Button trigger) = OpenOnTheLastRow(host, opened);
            Flyout flyout = (Flyout)trigger.Flyout!;
            MessageEntryViewModel shown = (MessageEntryViewModel)row.DataContext!;
            MessageTimelineViewModel timeline = host.Workspace.MessageTimeline;

            if (how == "replaced")
            {
                MessageEntryViewModel other = new(
                    shown.Model with { Message = shown.Message with { MessageId = Guid.CreateVersion7() } },
                    null,
                    Substitute.For<IMessageRowActions>());
                timeline.TimelineEntries[timeline.TimelineEntries.IndexOf(shown)] = other;
                host.Pump();
                Assert.Same(other, row.DataContext);
            }
            else
            {
                for (int i = 61; i <= 90; i++)
                {
                    session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(i, mine: false));
                    host.Pump();
                    timeline.ScrollToBottomCommand.Execute(null);
                    host.Pump();
                    // Open on its own message, or not open.
                    Assert.True(!flyout.IsOpen || ReferenceEquals(shown, row.DataContext));
                }

                Assert.NotSame(shown, row.DataContext);
            }

            Assert.False(flyout.IsOpen);
            Assert.False(timeline.MessageActions.IsRecallOpen);
            _ = session.MessageActions.DidNotReceiveWithAnyArgs().HideMessageForMeAsync(default, default);
            _ = session.MessageActions.DidNotReceiveWithAnyArgs().RecallMessageAsync(default, default);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task WhatIsConfirmed_IsTheMessageThatWasChosen()
    {
        ChatMessageItem[] messages = [Message(1, mine: true), Message(2, mine: true)];
        IWorkspaceSession session = TestSessions.Substitute();

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages, compact: false, session: session), async host =>
        {
            (Border row, Button trigger) = OpenOnTheLastRow(host, "menu");
            Guid chosen = ((MessageEntryViewModel)row.DataContext!).MessageId;
            MessageMenuItemView recall = ((Control)((Flyout)trigger.Flyout!).Content!).GetVisualDescendants().OfType<MessageMenuItemView>()
                .Single(static b => b.Name == "RecallMessageButton");
            recall.Command!.Execute(recall.CommandParameter);
            MessageActionsViewModel actions = host.Workspace.MessageTimeline.MessageActions;
            Assert.True(actions.IsRecallOpen);

            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(3, mine: true));
            host.Pump();
            await actions.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = session.MessageActions.Received(1).RecallMessageAsync(PhoneRoom.Room, chosen);
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task ADeviceThatCannotCopy_ListsNoCopy()
    {
        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync([Message(1, mine: false)], canCopy: false), host =>
        {
            MessageEntryViewModel row = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();

            Assert.Equal("Pin Star Details Delete!", Said(row.BuildMenuActions()));
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    // The list itself, also for rows whose menu never opens: "!" marks what takes something away.
    [Theory]
    [InlineData("recalled", "Star Details Delete!")]
    [InlineData("removedFile", "Copy Pin Star Details Recall! Delete!")]
    [InlineData("removedPicture", "Pin Star Details Recall! Delete!")]
    [InlineData("failed", "Copy Pin Star Details Delete!")]
    [InlineData("sending", "Copy Pin Star Details Delete!")]
    [InlineData("oversee", "Copy Star Details")]
    public async Task TheListOfARow_HoldsWhatThatMessageAllows(string scene, string expected)
    {
        // A room that is overseen is read by someone who wrote nothing in it and holds no role there.
        ChatMessageItem message = Message(1, mine: scene != "oversee") with
        {
            IsRecalled = scene == "recalled",
            RemovedFile = scene switch
            {
                "removedFile" => RemovedFileKind.File,
                "removedPicture" => RemovedFileKind.Picture,
                _ => default,
            },
            Body = scene == "removedPicture" ? string.Empty : "Chiều nay họp nhé",
            IsKept = scene is "failed" or "sending",
            DeliveryState = scene switch
            {
                "failed" => MessageDeliveryState.Failed,
                "sending" => MessageDeliveryState.Sending,
                _ => MessageDeliveryState.Sent,
            },
        };

        await ConversationViewHost.RunAsync(
            () => PhoneRoom.OpenAsync([message], shape: room => room with { IsOverseeReadOnly = scene == "oversee" }),
            host =>
            {
                MessageEntryViewModel row = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();

                Assert.Equal(expected, Said(row.BuildMenuActions()));
                return Task.CompletedTask;
            }).ConfigureAwait(true);
    }

    // Every act of a message, on its row, in the media list and in the photo viewer, as a member and as somebody who
    // only oversees the same room (D13). The server gives the overseer no file: only one the device holds can be saved.
    [Theory]
    [InlineData("text", "Reply Share Picker Chip Copy Pin Edit Star Details Recall! Delete!", "Share Copy Star Details")]
    [InlineData("file", "Reply Share Picker Chip Download Copy Pin Star Details Recall! Delete! | list: Forward Save Download Delete BulkDelete", "Download Copy Star Details | list: Save Download", "Copy Star Details | list: ")]
    [InlineData("poll", "Reply Picker Chip Vote ClosePoll Voters Copy Pin Star Details Recall! Delete!", "Copy Star Details")]
    [InlineData("unsent", "SendAgain Remove Copy Pin Star Details Delete!", "Remove Copy Star Details")]
    [InlineData("link", "Reply Share Picker Chip Copy Pin Edit Star Details Recall! Delete! | list: Copy Forward Delete BulkDelete", "Share Copy Star Details | list: Copy Forward")]
    [InlineData("picture", "Reply Share Picker Chip Download Copy Pin Star Details Recall! Delete! | list: Forward Save Download Delete BulkDelete | viewer: Like Forward Copy Save", "Download Copy Star Details | list: Save Download | viewer: Copy Save", "Copy Star Details | list:  | viewer: Copy")]
    public async Task InAnOverseenRoom_AMessageOffersOnlyWhatReadsCopiesOrStaysOnTheDevice(string scene, string asMember, string asOverseer, string? withoutTheFile = null)
    {
        // The overseer may have written here before they left the room, so the message is their own.
        ChatMessageItem message = Message(1, mine: true) with
        {
            CreatedAtUtc = new DateTimeOffset(2026, 12, 23, 7, 55, 0, TimeSpan.Zero),
            Reactions = [new ReactionSummaryItem("👍", 1, false)],
            Attachment = scene switch
            {
                "file" => ChatAttachmentPreview.Create(Guid.CreateVersion7(), "ke-hoach.pdf", "application/pdf", 2048),
                "picture" => ChatAttachmentPreview.Create(Guid.CreateVersion7(), "anh.png", "image/png", 2048),
                _ => null,
            },
            Poll = scene == "poll" ? new PollItem { Options = ["Phở", "Cơm"], Counts = [1, 0], VoterCount = 1, ViewerMask = 0, Version = 1 } : null,
            IsKept = scene == "unsent",
            DeliveryState = scene == "unsent" ? MessageDeliveryState.Failed : MessageDeliveryState.Sent,
            IsRefusalTransient = scene == "unsent",
        };
        if (scene == "link")
        {
            message = message with { Body = "Xem https://example.test/lich-hop" };
        }

        foreach ((bool overseen, bool held, string expected) in new[]
        {
            (false, false, asMember),
            (true, true, asOverseer),
            (true, false, withoutTheFile ?? asOverseer),
        })
        {
            IWorkspaceSession session = TestSessions.Substitute();
            _ = session.Objects.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(held);

            await ConversationViewHost.RunAsync(
                () => PhoneRoom.OpenAsync(
                    [message],
                    session: session,
                    shape: room => room with { IsOverseeReadOnly = overseen },
                    download: overseen && !held ? Task.FromResult<byte[]?>(null) : null),
                host =>
                {
                    MessageEntryViewModel row = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();

                    Assert.Equal(expected, Offered(row) + InTheList(host) + InTheViewer(host, row));
                    return Task.CompletedTask;
                }).ConfigureAwait(true);
        }
    }

    // A tap on the card opens the file, which the server hands to a member only.
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public async Task ATapOnAFileCard_AsksForTheFileOnlyWhereItCanBeHad(bool overseen, bool held, bool asks)
    {
        ChatMessageItem message = Message(1, mine: false) with
        {
            Attachment = ChatAttachmentPreview.Create(Guid.CreateVersion7(), "ke-hoach.pdf", "application/pdf", 2048),
        };
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.Objects.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(held);

        await ConversationViewHost.RunAsync(
            () => PhoneRoom.OpenAsync([message], session: session, shape: room => room with { IsOverseeReadOnly = overseen }),
            async host =>
            {
                MessageEntryViewModel row = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
                session.Objects.ClearReceivedCalls();

                await row.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);
                await (row.OpenAttachmentCommand is IAsyncRelayCommand { ExecutionTask: { } opening } ? opening : Task.CompletedTask).ConfigureAwait(true);

                Assert.Equal(asks, session.Objects.ReceivedCalls().Any(static c => c.GetMethodInfo().Name.Contains("ObjectBytes", StringComparison.Ordinal)));
            }).ConfigureAwait(true);
    }

    private static string InTheList(ConversationViewHost host)
    {
        RoomSharedMediaViewModel media = host.Workspace.MessageTimeline.SharedMedia;
        media.Rebuild(PhoneRoom.Room);
        SharedMediaEntryViewModel[] entries = [.. media.PhotosVideos.Concat(media.Files).Concat(media.Links)];
        if (entries.Length == 0)
        {
            return string.Empty;
        }

        media.EnterSelectionCommand.Execute(null);
        foreach (SharedMediaEntryViewModel entry in entries)
        {
            entry.ToggleSelectionCommand.Execute(null);
        }

        string said = Acts(
            ("Copy", entries[0].CanCopy),
            ("Forward", entries[0].CanForward),
            ("Save", entries[0].CanSaveToDevice),
            ("Download", entries[0].CanDownloadAttachment),
            ("Delete", entries[0].CanDeleteForMe),
            ("BulkDelete", media.CanBulkDeleteForMe));
        media.ClearSelection();
        return " | list: " + said;
    }

    private static string InTheViewer(ConversationViewHost host, MessageEntryViewModel row)
    {
        if (row.OpenImagePreviewCommand is null)
        {
            return string.Empty;
        }

        row.OpenImagePreviewCommand.Execute(null);
        PhotoViewerViewModel viewer = host.Workspace.MessageTimeline.PhotoViewer;
        Assert.True(viewer.IsOpen);
        string said = Acts(
            ("Like", viewer.ToggleLikeCommand.CanExecute(null)),
            ("Forward", viewer.SharePhotoCommand.CanExecute(null)),
            ("Copy", viewer.CopyImageCommand.CanExecute(null)),
            ("Save", viewer.CanSave));
        viewer.IsOpen = false;
        return " | viewer: " + said;
    }

    private static string Acts(params (string Act, bool Offered)[] acts)
        => string.Join(' ', acts.Where(static a => a.Offered).Select(static a => a.Act));

    // The viewer outlives a change of the room: the member leaves it, or an overseer is added to it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnOpenViewer_FollowsWhetherTheRoomIsOnlyOverseen(bool overseenAtFirst)
    {
        ChatMessageItem message = Message(1, mine: false) with
        {
            Attachment = ChatAttachmentPreview.Create(Guid.CreateVersion7(), "anh.png", "image/png", 2048),
        };
        IWorkspaceSession session = TestSessions.Substitute();
        ConversationRoomItem? room = null;

        await ConversationViewHost.RunAsync(
            () => PhoneRoom.OpenAsync([message], session: session, shape: given => room = given with { IsOverseeReadOnly = overseenAtFirst }),
            host =>
            {
                host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single().OpenImagePreviewCommand!.Execute(null);
                PhotoViewerViewModel viewer = host.Workspace.MessageTimeline.PhotoViewer;

                foreach (bool overseen in new[] { !overseenAtFirst, overseenAtFirst })
                {
                    // The room list is read again, as after a push, and answers the same room with the other flag.
                    _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>())
                        .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room! with { IsOverseeReadOnly = overseen }]));
                    session.Contacts.ContactsChanged += Raise.Event<Action>();
                    host.Pump();

                    Assert.True(viewer.IsOpen);
                    Assert.Equal(!overseen, viewer.ToggleLikeCommand.CanExecute(null));
                    Assert.Equal(!overseen, viewer.SharePhotoCommand.CanExecute(null));
                }

                return Task.CompletedTask;
            }).ConfigureAwait(true);
    }

    // What the buttons of a row and of its cards offer, then the lines of its menu. A row held on the device shows no
    // buttons beside its bubble, only its own two under it.
    private static string Offered(MessageEntryViewModel row)
    {
        string buttons = Acts(
            ("Reply", row.HasMessageActions && row.CanReply),
            ("Share", row.HasMessageActions && row.CanShare),
            ("QuickReact", row.ShowQuickReact),
            ("Picker", row.HasReactionPicker),
            ("Chip", row.HasMessageActions && row.Reactions.Any(static c => c.ToggleCommand.CanExecute(null))),
            ("Download", row.HasDownloadAttachmentAction),
            ("Vote", row.Poll?.Options.Any(static o => o.VoteCommand.CanExecute(null)) == true),
            ("ClosePoll", row.Poll?.CanClose == true),
            ("Voters", row.Poll?.CanOpenVoters == true),
            ("SendAgain", row.CanSendAgain),
            ("Remove", row.HasUnsentActions));
        return buttons.Length > 0 ? buttons + " " + Said(row.BuildMenuActions()) : Said(row.BuildMenuActions());
    }

    private static string Said(MessageMenuAction[] menu)
        => string.Join(' ', menu.Select(static a => a.Kind + (a.IsDanger ? "!" : string.Empty)));

    // Brings the buttons of the newest message under the pointer and opens its menu or its picker.
    private static (Border Row, Button Trigger) OpenOnTheLastRow(ConversationViewHost host, string opened)
    {
        PhoneRoom.AddTheme(host.Window);
        host.Pump();
        host.Workspace.MessageTimeline.ScrollToBottomCommand.Execute(null);
        host.Pump();
        Border row = host.View.GetVisualDescendants().OfType<Border>()
            .Where(static b => b is OutgoingMessageRow && b.DataContext is MessageEntryViewModel && b.IsEffectivelyVisible)
            .MaxBy(static b => ((MessageEntryViewModel)b.DataContext!).Message.RoomSeq)!;
        RowPointer.Over(host.Window, row);
        host.Pump();
        Control owner = opened == "menu"
            ? row.GetVisualDescendants().OfType<MessageActionsBar>().Single()
            : row.GetVisualDescendants().OfType<ReactionPickerControl>().Single();
        Button trigger = owner.GetLogicalDescendants().OfType<Button>().Single(static b => b.Name is "MoreButton" or "TriggerButton");
        trigger.Flyout!.ShowAt(trigger);
        host.Pump();
        Assert.True(((Flyout)trigger.Flyout!).IsOpen);
        return (row, trigger);
    }

    // One line as a person meets it: its name, its words, its picture and whether both are in the danger colour.
    private sealed record Line(string Said, string Name, string Label, Geometry? Icon);

    private static Line[] Lines(Control menu)
        => [.. menu.GetVisualDescendants().OfType<MessageMenuItemView>().Where(static b => b.IsEffectivelyVisible).Select(static item =>
        {
            TextBlock text = item.GetVisualDescendants().OfType<TextBlock>().Single();
            PathIcon icon = item.GetVisualDescendants().OfType<PathIcon>().Single();
            Assert.True(item.TryFindResource("Nx.Danger", item.ActualThemeVariant, out object? danger));
            Color red = ((ISolidColorBrush)danger!).Color;
            bool isRed = ((ISolidColorBrush)text.Foreground!).Color == red;
            Assert.Equal(isRed, ((ISolidColorBrush)icon.Foreground!).Color == red);
            MessageMenuAction action = (MessageMenuAction)item.DataContext!;
            Assert.Equal(action.Label, text.Text);
            Assert.NotNull(icon.Data);
            return new Line(action.Kind + (isRed ? "!" : string.Empty), item.Name!, text.Text!, icon.Data);
        })];

    private static ChatMessageItem Message(int seq, bool mine) => new()
    {
        MessageId = Guid.Parse($"01930000-0000-7000-8000-{seq:x12}"),
        ClientMessageId = Guid.CreateVersion7(),
        RoomId = PhoneRoom.Room,
        RoomSeq = seq,
        SenderId = mine ? PhoneRoom.Me : Guid.Parse("01930000-0000-7000-8000-0000000000a3"),
        SenderName = mine ? "Tôi" : "Lan",
        IsMine = mine,
        Body = "Chiều nay họp nhé " + seq,
        DeliveryState = MessageDeliveryState.Sent,
        CreatedAtUtc = new DateTimeOffset(2026, 12, 23, 7, 55, 0, TimeSpan.Zero),
    };
}
