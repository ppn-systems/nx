// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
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
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();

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

    [Theory]
    [InlineData("another")]
    [InlineData("none")]
    [InlineData("recalled")]
    public async Task AnOpenMenu_ClosesWhenItsRowShowsAnotherMessageOrNone_AndRunsNothing(string then)
    {
        ChatMessageItem[] messages = [Message(1, mine: true), Message(2, mine: true)];
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages, compact: false, session: session), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            (MessageActionsBar bar, Flyout flyout, MessageEntryViewModel[] rows) = OpenMenuOnTheFirst(host);
            Control menu = (Control)flyout.Content!;
            Assert.Equal(All, string.Join(' ', Lines(menu).Select(static l => l.Said)));

            // A row control that is reused is given another message or none; a message taken back is the same one.
            bar.DataContext = then switch
            {
                "another" => rows[1],
                "none" => null,
                _ => new MessageEntryViewModel(
                    rows[0].Model with { Message = rows[0].Message with { IsRecalled = true } }, null, Substitute.For<IMessageRowActions>()),
            };
            host.Pump();

            Assert.False(flyout.IsOpen);
            Assert.Empty(menu.GetLogicalDescendants().OfType<MessageMenuItemView>());
            Assert.False(host.Workspace.MessageTimeline.MessageActions.IsRecallOpen);
            _ = session.DidNotReceiveWithAnyArgs().HideMessageForMeAsync(default, default);
            _ = session.DidNotReceiveWithAnyArgs().RecallMessageAsync(default, default);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnOpenMenu_StaysForANewViewModelOfItsMessage_AndKeepsTheFocus()
    {
        ChatMessageItem message = Message(1, mine: true);
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync([message], compact: false, session: session), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            (MessageActionsBar bar, Flyout flyout, MessageEntryViewModel[] rows) = OpenMenuOnTheFirst(host);
            Control menu = (Control)flyout.Content!;
            Button pin = menu.GetVisualDescendants().OfType<MessageMenuItemView>().Single(static b => b.Name == "PinMessageButton");
            Assert.True(pin.Focus(NavigationMethod.Tab));
            string before = ((MessageMenuAction)pin.DataContext!).Label;

            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message with { IsPinned = true, ModSeq = 9 });
            host.Pump();
            MessageEntryViewModel pinned = host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.NotSame(rows[0], pinned);
            bar.DataContext = pinned;
            host.Pump();

            Assert.True(flyout.IsOpen);
            Assert.True(pin.IsFocused);
            Assert.NotEqual(before, ((MessageMenuAction)pin.DataContext!).Label);
            Assert.Equal(All, string.Join(' ', Lines(menu).Select(static l => l.Said)));
            flyout.Hide();
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    // The owner's case, in the list itself: messages arrive and the list moves while a menu or the picker is open.
    [Theory]
    [InlineData("menu")]
    [InlineData("picker")]
    public async Task InTheList_ARowThatIsGivenBack_TakesItsOpenMenuWithIt(string opened)
    {
        ChatMessageItem[] messages = [.. Enumerable.Range(1, 60).Select(static i => Message(i, mine: true))];
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages, compact: false, session: session), host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            host.Workspace.MessageTimeline.ScrollToBottomCommand.Execute(null);
            host.Pump();
            Border row = host.View.GetVisualDescendants().OfType<Border>()
                .Last(static b => b is OutgoingMessageRow && b.DataContext is MessageEntryViewModel && b.IsEffectivelyVisible);
            object shown = row.DataContext!;
            RowPointer.Over(host.Window, row);
            host.Pump();
            Control owner = opened == "menu"
                ? row.GetVisualDescendants().OfType<MessageActionsBar>().Single()
                : row.GetVisualDescendants().OfType<ReactionPickerControl>().Single();
            Button trigger = owner.GetLogicalDescendants().OfType<Button>().Single(static b => b.Name is "MoreButton" or "TriggerButton");
            trigger.Flyout!.ShowAt(trigger);
            host.Pump();
            Assert.True(((Flyout)trigger.Flyout!).IsOpen);

            for (int i = 61; i <= 90; i++)
            {
                session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(i, mine: false));
                host.Pump();
                host.Workspace.MessageTimeline.ScrollToBottomCommand.Execute(null);
                host.Pump();
                // Open on its own message, or not open.
                Assert.True(!((Flyout)trigger.Flyout!).IsOpen || ReferenceEquals(shown, row.DataContext));
            }

            Assert.False(((Flyout)trigger.Flyout!).IsOpen);
            _ = session.DidNotReceiveWithAnyArgs().HideMessageForMeAsync(default, default);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task WhatIsConfirmed_IsTheMessageThatWasChosen()
    {
        ChatMessageItem[] messages = [Message(1, mine: true), Message(2, mine: true)];
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();

        await ConversationViewHost.RunAsync(() => PhoneRoom.OpenAsync(messages, compact: false, session: session), async host =>
        {
            PhoneRoom.AddTheme(host.Window);
            (MessageActionsBar bar, Flyout flyout, MessageEntryViewModel[] rows) = OpenMenuOnTheFirst(host);
            Button recall = ((Control)flyout.Content!).GetVisualDescendants().OfType<MessageMenuItemView>()
                .Single(static b => b.Name == "RecallMessageButton");
            recall.Command!.Execute(recall.CommandParameter);
            MessageActionsViewModel actions = host.Workspace.MessageTimeline.MessageActions;
            Assert.True(actions.IsRecallOpen);

            bar.DataContext = rows[1];
            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(Message(3, mine: true));
            host.Pump();
            await actions.ConfirmRecallCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = session.Received(1).RecallMessageAsync(PhoneRoom.Room, rows[0].MessageId);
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
    [InlineData("oversee", "Copy Pin Star Details Delete!")]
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

    private static string Said(MessageMenuAction[] menu)
        => string.Join(' ', menu.Select(static a => a.Kind + (a.IsDanger ? "!" : string.Empty)));

    private static (MessageActionsBar Bar, Flyout Menu, MessageEntryViewModel[] Rows) OpenMenuOnTheFirst(ConversationViewHost host)
    {
        host.Pump();
        MessageEntryViewModel[] rows = [.. host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
        MessageActionsBar bar = new() { DataContext = rows[0] };
        host.Window.Content = null;
        host.Window.Content = new Panel { Children = { host.View, bar } };
        host.Pump();
        Assert.True(bar.ShowBubbleMenu(bar, byFinger: false));
        host.Pump();
        return (bar, (Flyout)bar.GetLogicalDescendants().OfType<Button>().Single(static b => b.Name == "MoreButton").Flyout!, rows);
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
