// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views.Profile;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer.Dialogs;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Nx.UI.ViewModels.Workspace.Timeline.Forwarding;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Shell;

[Collection("Headless")]
public sealed class DialogKeyboardHeadlessTests
{
    private const string Draft = "draft";

    /// <summary>One dialog of the shell: how it opens, whether it is open, and what Enter confirms in it.</summary>
    private sealed record Case(
        string Name,
        Action<Scene> Open,
        Func<Scene, bool> IsOpen,
        Func<Scene, ICommand?>[] Confirms);

    private static Case Dialog(string name, Action<Scene, bool> set, Func<Scene, bool> get, params Func<Scene, ICommand?>[] confirms)
        => new(name, scene => set(scene, true), get, confirms);

    private static Case[] Dialogs() =>
    [
        Dialog("settings", (s, v) => s.Shell.Settings.IsOpen = v, s => s.Shell.Settings.IsOpen),
        Dialog(
            "share",
            (s, v) => s.Vm.MessageTimeline.ShareDialog.IsOpen = v,
            s => s.Vm.MessageTimeline.ShareDialog.IsOpen,
            s => s.Vm.MessageTimeline.ShareDialog.ConfirmShareCommand),
        Dialog("add members", (s, v) => s.Vm.Room.AddMembersDialog.IsOpen = v, s => s.Vm.Room.AddMembersDialog.IsOpen),
        Dialog(
            "friend request",
            (s, v) => s.Vm.CustomerInfo.ChannelFriendRequestDialog.IsOpen = v,
            s => s.Vm.CustomerInfo.ChannelFriendRequestDialog.IsOpen,
            s => s.Vm.CustomerInfo.ChannelFriendRequestDialog.FindCommand,
            s => s.Vm.CustomerInfo.ChannelFriendRequestDialog.SendCommand),
        Dialog(
            "channel tools",
            (s, v) => s.Vm.CustomerInfo.ChannelToolsDialog.IsOpen = v,
            s => s.Vm.CustomerInfo.ChannelToolsDialog.IsOpen,
            s => s.Vm.CustomerInfo.ChannelToolsDialog.RunCommand),
        Dialog(
            "channel group hub",
            (s, v) => s.Vm.CustomerInfo.ChannelGroupHubDialog.IsOpen = v,
            s => s.Vm.CustomerInfo.ChannelGroupHubDialog.IsOpen,
            s => s.Vm.CustomerInfo.ChannelGroupHubDialog.PrimarySubmitCommand),
        Dialog("customer export", (s, v) => s.Vm.CustomerInfo.Export.IsOpen = v, s => s.Vm.CustomerInfo.Export.IsOpen),
        Dialog("notify level", (s, v) => s.Vm.Room.RoomActions.NotifyLevel.IsOpen = v, s => s.Vm.Room.RoomActions.NotifyLevel.IsOpen),
        Dialog(
            "edit room",
            (s, v) => s.Vm.Room.EditRoomProfileDialog.IsOpen = v,
            s => s.Vm.Room.EditRoomProfileDialog.IsOpen,
            s => s.Vm.Room.EditRoomProfileDialog.SaveCommand),
        Dialog("disappearing", (s, v) => s.Vm.Room.RoomActions.Disappearing.IsOpen = v, s => s.Vm.Room.RoomActions.Disappearing.IsOpen),
        Dialog("mute", (s, v) => s.Vm.Room.MuteDialog.IsOpen = v, s => s.Vm.Room.MuteDialog.IsOpen),
        Dialog("danger confirmation", (s, v) => s.Vm.Room.RoomActions.Confirmation.IsOpen = v, s => s.Vm.Room.RoomActions.Confirmation.IsOpen),
        Dialog(
            "profile",
            (s, v) => s.Shell.Profile.IsOpen = v,
            s => s.Shell.Profile.IsOpen,
            s => s.Shell.Profile.Changes.SaveEditCommand),
        Dialog(
            "message actions",
            (s, v) => s.Vm.MessageTimeline.ActionSheet.IsOpen = v,
            s => s.Vm.MessageTimeline.ActionSheet.IsOpen),
        Dialog(
            "poll",
            (s, v) => s.Vm.MessageComposer.PollDialog.IsOpen = v,
            s => s.Vm.MessageComposer.PollDialog.IsOpen,
            s => s.Vm.MessageComposer.PollDialog.ConfirmCreateCommand),
        Dialog(
            "reminder",
            (s, v) => s.Vm.MessageComposer.QuickBoardDialog.IsOpen = v,
            s => s.Vm.MessageComposer.QuickBoardDialog.IsOpen,
            s => s.Vm.MessageComposer.QuickBoardDialog.ConfirmCommand),
        Dialog("new direct chat", (s, v) => s.Vm.NewDirectChatDialog.IsOpen = v, s => s.Vm.NewDirectChatDialog.IsOpen),
        Dialog(
            "create group",
            (s, v) => s.Vm.CreateGroupDialog.IsOpen = v,
            s => s.Vm.CreateGroupDialog.IsOpen,
            s => s.Vm.CreateGroupDialog.ConfirmCommand),
        Dialog("poll voters", (s, v) => s.Vm.MessageTimeline.PollVoters.IsOpen = v, s => s.Vm.MessageTimeline.PollVoters.IsOpen),
        Dialog("message details", (s, v) => s.Vm.MessageTimeline.MessageDetails.IsOpen = v, s => s.Vm.MessageTimeline.MessageDetails.IsOpen),
        Dialog("browse groups", (s, v) => s.Vm.BrowseGroupsDialog.IsOpen = v, s => s.Vm.BrowseGroupsDialog.IsOpen),
        Dialog("send contact", (s, v) => s.Vm.MessageComposer.SendContactDialog.IsOpen = v, s => s.Vm.MessageComposer.SendContactDialog.IsOpen),
        Dialog(
            "labels",
            (s, v) => s.Vm.ConversationList.ActiveLabels.IsDialogOpen = v,
            s => s.Vm.ConversationList.ActiveLabels.IsDialogOpen,
            s => s.Vm.ConversationList.ActiveLabels.SaveLabelCommand),
        Dialog("edit message", (s, v) => s.Vm.MessageTimeline.MessageActions.IsEditOpen = v, s => s.Vm.MessageTimeline.MessageActions.IsEditOpen),
        Dialog("recall", (s, v) => s.Vm.MessageTimeline.MessageActions.IsRecallOpen = v, s => s.Vm.MessageTimeline.MessageActions.IsRecallOpen),
        Dialog("photo viewer", (s, v) => s.Vm.MessageTimeline.PhotoViewer.IsOpen = v, s => s.Vm.MessageTimeline.PhotoViewer.IsOpen),
        Dialog("sign out", (s, v) => s.Shell.IsAskingSignOut = v, s => s.Shell.IsAskingSignOut),
        Dialog("receive status", (s, v) => s.Vm.AgentAvailability.IsDialogOpen = v, s => s.Vm.AgentAvailability.IsDialogOpen),
        Dialog("filter sheet", (s, v) => s.Vm.FilterSheet.Open(FilterSheetKind.Inbox), s => s.Vm.FilterSheet.IsOpen),
    ];

    [Fact]
    public Task EveryDialog_HoldsTheKeyboard_AndGivesItBack()
        => RunAsync(scene =>
        {
            List<Control> seen = [];
            foreach (Case dialog in Dialogs())
            {
                TextBox composer = scene.FocusComposer();
                scene.Vm.MessageComposer.ComposerText = Draft;
                int entries = scene.Vm.MessageTimeline.TimelineEntries.Count;

                dialog.Open(scene);
                scene.Pump();
                Control root = scene.OpenRoot(dialog.Name);
                seen.Add(root);
                Assert.True(scene.FocusIsIn(root), $"{dialog.Name}: focus is not inside");

                for (int i = 0; i < 10; i++)
                {
                    scene.Press(Key.Tab, PhysicalKey.Tab);
                    Assert.True(scene.FocusIsIn(root), $"{dialog.Name}: Tab left after {i + 1}");
                }

                for (int i = 0; i < 10; i++)
                {
                    scene.Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
                    Assert.True(scene.FocusIsIn(root), $"{dialog.Name}: Shift+Tab left after {i + 1}");
                }

                Assert.False(composer.Focus(), $"{dialog.Name}: the composer took the focus");

                // Typed at the dialog itself, so that no button of it is pressed by the Enter.
                _ = root.Focus();
                scene.Type("xyz");
                scene.Press(Key.Enter, PhysicalKey.Enter);
                Assert.True(dialog.IsOpen(scene), $"{dialog.Name}: closed by typing");
                Assert.True(Draft == scene.Vm.MessageComposer.ComposerText, $"{dialog.Name}: the composer changed");
                Assert.True(entries == scene.Vm.MessageTimeline.TimelineEntries.Count, $"{dialog.Name}: the conversation changed");

                scene.Press(Key.Escape, PhysicalKey.Escape);
                Assert.False(dialog.IsOpen(scene), $"{dialog.Name}: Escape did not close");
                Assert.True(ReferenceEquals(composer, scene.Focused), $"{dialog.Name}: focus did not return");
            }

            // The list is all of them: what is left are the gates, the trust question of the server screen, and the new
            // time of a customer's task, which CustomerListViewHeadlessTests holds in the customer list, and adding a
            // customer, which CustomerBookHeadlessTests holds in the list of all customers, and the closing question and
            // the member's own pipelines, which CustomerSectionHeadlessTests holds.
            KeptParts.BuildAll(scene.View);
            scene.Pump();
            Control[] others = [.. scene.Roots().Except(seen)];
            Assert.Equal(
                ["Border", "Border", "Border", "Border", "Border", "Border", "PrivacyNoticeGateView", "RequiredPasswordView"],
                others.Select(static other => other.GetType().Name).Order(StringComparer.Ordinal));
        });

    public enum Closing
    {
        Escape,
        Button,
        Back,
        TapBeside,
    }

    // A dialog is built on the first opening and kept: every way of closing it works on that one and on the next.
    [Theory]
    [InlineData(Closing.Escape)]
    [InlineData(Closing.Button)]
    [InlineData(Closing.Back)]
    [InlineData(Closing.TapBeside)]
    public Task EveryDialog_OpensAndCloses_TheFirstAndTheSecondTime(Closing closing)
        => RunAsync(scene =>
        {
            List<string> closedByTap = [];
            foreach (Case dialog in Dialogs())
            {
                TextBox composer = scene.FocusComposer();
                for (int opening = 1; opening <= 2; opening++)
                {
                    string at = $"{dialog.Name}, opening {opening}";
                    dialog.Open(scene);
                    scene.Pump();
                    Control root = scene.OpenRoot(at);
                    Assert.True(scene.FocusIsIn(root), $"{at}: focus is not inside");

                    switch (closing)
                    {
                        case Closing.Escape:
                            scene.Press(Key.Escape, PhysicalKey.Escape);
                            break;
                        case Closing.Button:
                            ICommand? close = root.GetValue(DialogBehavior.CloseProperty);
                            Button button = root.GetVisualDescendants().OfType<Button>()
                                .First(candidate => candidate.IsEffectivelyVisible && ReferenceEquals(candidate.Command, close));
                            _ = button.Focus();
                            scene.Press(Key.Enter, PhysicalKey.Enter);
                            break;
                        case Closing.Back:
                            scene.Window.RaiseEvent(new RoutedEventArgs(TopLevel.BackRequestedEvent));
                            scene.Pump();
                            break;
                        case Closing.TapBeside:
                            // The bare corner of the root, where one is: the press is the root's own.
                            scene.Click(root.TranslatePoint(new Point(2, 2), scene.Window)!.Value, touch: false);
                            if (dialog.IsOpen(scene))
                            {
                                scene.Press(Key.Escape, PhysicalKey.Escape);
                            }
                            else
                            {
                                closedByTap.Add(dialog.Name);
                            }

                            break;
                        default:
                            Assert.Fail("unknown way of closing");
                            break;
                    }

                    Assert.False(dialog.IsOpen(scene), $"{at}: did not close");
                    Assert.True(ReferenceEquals(composer, scene.Focused), $"{at}: focus did not return");
                }
            }

            if (closing == Closing.TapBeside)
            {
                string[] expected =
                [
                    "add members", "friend request", "channel tools", "channel group hub", "customer export", "notify level", "edit room", "disappearing", "mute",
                    "danger confirmation", "profile", "message actions", "poll voters", "receive status", "filter sheet",
                ];
                Assert.Equal(expected.SelectMany(static name => (string[])[name, name]), closedByTap);
            }
        });

    [Fact]
    public Task TheDangerConfirmation_FocusesCancel_EveryTime()
        => RunAsync(scene =>
        {
            DangerConfirmViewModel confirmation = scene.Vm.Room.RoomActions.Confirmation;
            for (int opening = 1; opening <= 2; opening++)
            {
                confirmation.IsOpen = true;
                scene.Pump();
                Assert.Equal("DangerCancel", (scene.Focused as Control)?.Name);
                confirmation.IsOpen = false;
                scene.Pump();
            }
        });

    // D17: a dialog built after the workspace locked is under the lock like one built before.
    [Fact]
    public Task ADialogFirstBuiltUnderTheLock_GetsNeitherTheFocusNorAKey()
        => RunAsync(scene =>
        {
            scene.Shell.Settings.LockNowCommand.Execute(null);
            scene.Pump();
            Control locked = scene.OpenRoot("lock");

            scene.Vm.Room.MuteDialog.IsOpen = true;
            scene.Pump();

            Control mute = scene.OpenRoots().Single(root => !ReferenceEquals(root, locked));
            Assert.True(scene.FocusIsIn(locked));
            Assert.False(mute.Focus());
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.True(scene.Vm.Room.MuteDialog.IsOpen);
        });

    [Fact]
    public Task EveryDialog_ConfirmsWithTheCommandOfItsButton_OrNotAtAll()
        => RunAsync(scene =>
        {
            foreach (Case dialog in Dialogs())
            {
                dialog.Open(scene);
                scene.Pump();
                Control root = scene.OpenRoot(dialog.Name);

                ICommand[] actual =
                [
                    .. Tree.Below(root).Prepend(root)
                        .Select(DialogBehavior.GetConfirm).OfType<ICommand>(),
                ];
                ICommand?[] expected = [.. dialog.Confirms.Select(confirm => confirm(scene))];
                Assert.True(expected.SequenceEqual(actual), $"{dialog.Name}: confirm commands differ");

                scene.Press(Key.Escape, PhysicalKey.Escape);
                Assert.False(dialog.IsOpen(scene), dialog.Name);
            }
        });

    [Fact]
    public Task EveryScrim_IsADialog()
        => RunAsync(scene =>
        {
            Assert.True(scene.View.TryFindResource("Nx.BackdropScrim", scene.Window.ActualThemeVariant, out object? scrim));
            KeptParts.BuildAll(scene.View);
            scene.Pump();
            Control[] scrims =
            [
                .. Tree.Below(scene.View).OfType<Border>()
                    .Where(border => ReferenceEquals(border.Background, scrim) && border.IsHitTestVisible),
            ];

            // A scrim that takes no pointer input, like the drop hint, covers nothing and is no dialog.
            Assert.Equal(32, scrims.Length);
            Assert.All(scrims, border => Assert.True(
                DialogBehavior.GetIsDialog(border),
                $"a scrim in {border.FindLogicalAncestorOfType<UserControl>()?.GetType().Name} has no dialog behaviour"));
        });

    [Fact]
    public Task Enter_InASingleLineInput_Confirms_OnlyWhenItCanRun_AndNotInAMultiLineInput()
        => RunAsync(scene =>
        {
            QuickBoardDialogViewModel reminder = scene.Vm.MessageComposer.QuickBoardDialog;
            CreatePollDialogViewModel poll = scene.Vm.MessageComposer.PollDialog;

            _ = scene.FocusComposer();
            poll.Open();
            scene.Pump();
            TextBox question = Assert.IsType<TextBox>(scene.Focused);
            Assert.False(poll.CanCreate);
            scene.Type("Question");
            scene.Press(Key.Enter, PhysicalKey.Enter);
            Assert.True(poll.IsOpen);
            Assert.False(poll.HasError);
            poll.Options[0].Text = "one";
            poll.Options[1].Text = "two";
            Assert.True(poll.CanCreate);
            _ = question.Focus();
            scene.Press(Key.Enter, PhysicalKey.Enter);
            Assert.False(poll.IsOpen);

            reminder.OpenNoteCommand.Execute(null);
            scene.Pump();
            TextBox[] inputs = [.. scene.OpenRoot("note").GetVisualDescendants().OfType<TextBox>().Where(static i => i.IsEffectivelyVisible)];
            _ = inputs[1].Focus();
            Assert.True(inputs[1].AcceptsReturn);
            scene.Type("line");
            scene.Press(Key.Enter, PhysicalKey.Enter);
            Assert.True(reminder.IsOpen);
            Assert.Contains("\n", reminder.Content, StringComparison.Ordinal);

            _ = inputs[0].Focus();
            scene.Type("Title");
            scene.Press(Key.Enter, PhysicalKey.Enter, RawInputModifiers.Control);
            Assert.True(reminder.IsOpen);
            scene.Press(Key.Enter, PhysicalKey.Enter);
            Assert.False(reminder.IsOpen);
        });

    [Fact]
    public Task Enter_InASearchBoxOfADialogReadyToConfirm_ConfirmsNothing()
        => RunAsync(scene =>
        {
            _ = scene.FocusComposer();
            int entries = scene.Vm.MessageTimeline.TimelineEntries.Count;

            ShareMessageDialogViewModel share = scene.Vm.MessageTimeline.ShareDialog;
            scene.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last().ShareCommand.Execute(null);
            scene.Pump();
            share.FilteredTargets[0].IsSelected = true;
            Assert.True(share.CanConfirmShare);
            EnterIn(scene, "share", share.L.ShareSearchPlaceholder);
            Assert.True(share.IsOpen);
            Assert.False(share.IsSharing);
            EnterIn(scene, "share", share.L.ShareDescriptionPlaceholder);
            Assert.False(share.IsOpen);

            CreateGroupDialogViewModel group = scene.Vm.CreateGroupDialog;
            group.OpenCommand.Execute(null);
            scene.Pump();
            group.Name = "Group";
            group.Candidates.First(static c => c.CanSelect).IsSelected = true;
            Assert.True(group.CanConfirm);
            EnterIn(scene, "create group", group.L.CreateGroupSearchMembersPlaceholder);
            Assert.True(group.IsOpen);
            EnterIn(scene, "create group", group.L.ChannelTopicPlaceholder);
            Assert.False(group.IsOpen);
            group.OpenCommand.Execute(null);
            scene.Pump();
            group.Name = "Group two";
            EnterIn(scene, "create group", group.L.ChannelNamePlaceholder);
            Assert.False(group.IsOpen);

            AddRoomMembersDialogViewModel add = scene.Vm.Room.AddMembersDialog;
            scene.Vm.ConversationList.SelectedConversation = scene.Vm.ConversationList.Conversations
                .First(static room => room.Kind is ConversationKind.PublicChannel or ConversationKind.PrivateChannel);
            scene.Pump();
            add.OpenCommand.Execute(null);
            scene.Pump();
            add.Candidates.First(static c => c.CanSelect).IsSelected = true;
            Assert.True(add.CanConfirm);
            EnterIn(scene, "add members", add.L.AddMembersSearchPlaceholder);
            Assert.True(add.IsOpen);
            add.CloseCommand.Execute(null);

            QuickBoardDialogViewModel reminder = scene.Vm.MessageComposer.QuickBoardDialog;
            reminder.OpenReminderCommand.Execute(null);
            scene.Pump();
            reminder.Title = "Title";
            CalendarDatePicker date = scene.OpenRoot("reminder").GetVisualDescendants().OfType<CalendarDatePicker>().Single();
            _ = date.GetVisualDescendants().OfType<TextBox>().Single().Focus();
            scene.Press(Key.Enter, PhysicalKey.Enter);
            Assert.True(reminder.IsOpen);
            reminder.CloseCommand.Execute(null);
            entries = scene.Vm.MessageTimeline.TimelineEntries.Count;

            // These have no confirm at all.
            scene.Vm.BrowseGroupsDialog.IsOpen = true;
            scene.Pump();
            EnterIn(scene, "browse groups", scene.Vm.BrowseGroupsDialog.L.BrowseGroupsSearchPlaceholder);
            Assert.True(scene.Vm.BrowseGroupsDialog.IsOpen);
            scene.Vm.BrowseGroupsDialog.IsOpen = false;

            scene.Vm.NewDirectChatDialog.IsOpen = true;
            scene.Pump();
            EnterIn(scene, "new direct chat", scene.Vm.NewDirectChatDialog.L.NewDirectChatSearchPlaceholder);
            Assert.True(scene.Vm.NewDirectChatDialog.IsOpen);
            scene.Vm.NewDirectChatDialog.IsOpen = false;

            scene.Vm.MessageComposer.SendContactDialog.IsOpen = true;
            scene.Pump();
            EnterIn(scene, "send contact", scene.Vm.L.MemberSearchPlaceholder);
            Assert.True(scene.Vm.MessageComposer.SendContactDialog.IsOpen);
            Assert.Equal(entries, scene.Vm.MessageTimeline.TimelineEntries.Count);
        });

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public Task APointerOnBlankSpaceOfADialog_LeavesTheFocusInItsInput(bool touch, bool onHeading, bool composing)
        => RunAsync(scene =>
        {
            QuickBoardDialogViewModel reminder = scene.Vm.MessageComposer.QuickBoardDialog;
            reminder.OpenNoteCommand.Execute(null);
            scene.Pump();
            Border root = Assert.IsType<Border>(scene.OpenRoot("note"));
            TextBox title = Assert.IsType<TextBox>(scene.Focused);
            title.Text = "xin ";
            title.CaretIndex = 4;
            TextPresenter presenter = title.FindDescendantOfType<TextPresenter>()!;
            presenter.PreeditText = composing ? "chào" : null;
            scene.Pump();

            Control target = onHeading
                ? root.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == reminder.DialogTitle)
                : root.Child!;
            Point at = target.TranslatePoint(new Point(4, 4), scene.Window)!.Value;
            scene.Click(at, touch);
            Assert.Same(title, scene.Focused);
            Assert.True(reminder.IsOpen);
            Assert.Equal(composing ? "chào" : null, presenter.PreeditText);

            // Another input still takes the focus from a pointer.
            if (!composing)
            {
                TextBox content = root.GetVisualDescendants().OfType<TextBox>().Single(static box => box.AcceptsReturn);
                scene.Click(content.TranslatePoint(new Point(content.Bounds.Width / 2, content.Bounds.Height / 2), scene.Window)!.Value, touch);
                Assert.Same(content, scene.Focused);
                scene.Click(title.TranslatePoint(new Point(title.Bounds.Width / 2, title.Bounds.Height / 2), scene.Window)!.Value, touch);
                scene.Click(at, touch);
                Assert.Same(title, scene.Focused);
            }

            presenter.PreeditText = null;
            scene.Press(Key.Enter, PhysicalKey.Enter);
            Assert.False(reminder.IsOpen);
        });

    [Fact]
    public Task Enter_OnAFocusedButton_PressesThatButton()
        => RunAsync(scene =>
        {
            QuickBoardDialogViewModel reminder = scene.Vm.MessageComposer.QuickBoardDialog;
            reminder.OpenNoteCommand.Execute(null);
            scene.Pump();
            reminder.Title = "Title";
            Button cancel = scene.OpenRoot("note").GetVisualDescendants().OfType<Button>()
                .Last(button => ReferenceEquals(button.Command, reminder.CloseCommand));
            _ = cancel.Focus();
            int entries = scene.Vm.MessageTimeline.TimelineEntries.Count;
            scene.Press(Key.Enter, PhysicalKey.Enter);
            Assert.False(reminder.IsOpen);
            Assert.Equal(entries, scene.Vm.MessageTimeline.TimelineEntries.Count);
        });

    [Fact]
    public Task Escape_AndEnter_WaitForTheInputMethod()
        => RunAsync(scene =>
        {
            QuickBoardDialogViewModel reminder = scene.Vm.MessageComposer.QuickBoardDialog;
            reminder.OpenNoteCommand.Execute(null);
            scene.Pump();
            reminder.Title = "Title";
            TextBox title = Assert.IsType<TextBox>(scene.Focused);
            title.FindDescendantOfType<TextPresenter>()!.PreeditText = "chào";

            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.True(reminder.IsOpen);
            scene.Press(Key.Enter, PhysicalKey.Enter);
            Assert.True(reminder.IsOpen);

            title.FindDescendantOfType<TextPresenter>()!.PreeditText = null;
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(reminder.IsOpen);
        });

    [Fact]
    public Task ADialogThatOpensOverAWordBeingComposed_KeepsTheWord()
        => RunAsync(scene =>
        {
            TextBox composer = scene.FocusComposer();
            composer.Text = "xin ";
            composer.CaretIndex = 4;
            composer.FindDescendantOfType<TextPresenter>()!.PreeditText = "chào";
            scene.Pump();

            scene.Vm.Room.MuteDialog.IsOpen = true;
            scene.Pump();

            Assert.Equal("xin chào", scene.Vm.MessageComposer.ComposerText);
            Assert.True(scene.FocusIsIn(scene.OpenRoot("mute")));
        });

    [Fact]
    public Task Tab_GoesRound_InBothDirections()
        => RunAsync(scene =>
        {
            scene.Vm.Room.MuteDialog.IsOpen = true;
            scene.Pump();
            Button[] buttons = [.. scene.OpenRoot("mute").GetVisualDescendants().OfType<Button>().Where(static b => b.IsEffectivelyVisible)];

            _ = buttons[^1].Focus();
            scene.Press(Key.Tab, PhysicalKey.Tab);
            Assert.Same(buttons[0], scene.Focused);
            scene.Press(Key.Tab, PhysicalKey.Tab);
            Assert.Same(buttons[1], scene.Focused);
            scene.Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Same(buttons[0], scene.Focused);
            scene.Press(Key.Tab, PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Same(buttons[^1], scene.Focused);
        });

    [Fact]
    public Task Escape_ClosesTheDropDown_TheDatePicker_AndTheFlyout_BeforeTheDialog()
        => RunAsync(scene =>
        {
            CreatePollDialogViewModel poll = scene.Vm.MessageComposer.PollDialog;
            poll.Open();
            scene.Pump();
            ComboBox end = scene.OpenRoot("poll").GetVisualDescendants().OfType<ComboBox>().Single();
            end.IsDropDownOpen = true;
            scene.Pump();
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(end.IsDropDownOpen);
            Assert.True(poll.IsOpen);
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(poll.IsOpen);

            QuickBoardDialogViewModel reminder = scene.Vm.MessageComposer.QuickBoardDialog;
            reminder.OpenReminderCommand.Execute(null);
            scene.Pump();
            Control root = scene.OpenRoot("reminder");
            CalendarDatePicker date = root.GetVisualDescendants().OfType<CalendarDatePicker>().Single();
            date.IsDropDownOpen = true;
            scene.Pump();
            _ = root.Focus();
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(date.IsDropDownOpen);
            Assert.True(reminder.IsOpen);

            TimePicker time = root.GetVisualDescendants().OfType<TimePicker>().Single();
            time.GetVisualDescendants().OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            scene.Pump();
            Popup clock = time.GetVisualDescendants().OfType<Popup>().Single();
            Assert.True(clock.IsOpen);
            _ = root.Focus();
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(clock.IsOpen);
            Assert.True(reminder.IsOpen);
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(reminder.IsOpen);

            ShareMessageDialogViewModel share = scene.Vm.MessageTimeline.ShareDialog;
            share.IsOpen = true;
            scene.Pump();
            Control shareRoot = scene.OpenRoot("share");
            Button filter = shareRoot.GetVisualDescendants().OfType<Button>().First(static b => b.Flyout is not null);
            filter.Flyout!.ShowAt(filter);
            scene.Pump();
            _ = shareRoot.Focus();
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(filter.Flyout.IsOpen);
            Assert.True(share.IsOpen);
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(share.IsOpen);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task OfTwoDialogs_OnlyTheOneDrawnOnTopActs(bool lowerFirst)
        => RunAsync(scene =>
        {
            TextBox composer = scene.FocusComposer();

            // The settings are drawn over the profile, whichever of them opened first.
            if (lowerFirst)
            {
                scene.Shell.Profile.IsOpen = true;
                scene.Pump();
                scene.Shell.Settings.IsOpen = true;
            }
            else
            {
                scene.Shell.Settings.IsOpen = true;
                scene.Pump();
                scene.Shell.Profile.IsOpen = true;
            }

            scene.Pump();
            Control[] open = scene.OpenRoots();
            Control profile = open.Single(static r => r.FindLogicalAncestorOfType<ProfileDialogView>() is not null);
            Control settings = open.Single(static r => r.FindLogicalAncestorOfType<SettingsDialogView>() is not null);
            Assert.True(scene.FocusIsIn(settings));
            Assert.False(profile.Focus());

            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(scene.Shell.Settings.IsOpen);
            Assert.True(scene.Shell.Profile.IsOpen);
            Assert.True(scene.FocusIsIn(profile));

            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(scene.Shell.Profile.IsOpen);
            Assert.Same(composer, scene.Focused);
        });

    [Fact]
    public Task ADialogClosedUnderAnother_LeavesItsPreviousFocusToThatOne()
        => RunAsync(scene =>
        {
            TextBox composer = scene.FocusComposer();
            Button opener = scene.View.GetVisualDescendants().OfType<Button>()
                .First(static b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled);
            _ = opener.Focus();
            Assert.NotSame(composer, scene.Focused);
            scene.Shell.Profile.IsOpen = true;
            scene.Pump();
            scene.Shell.Settings.IsOpen = true;
            scene.Pump();

            scene.Shell.Profile.IsOpen = false;
            scene.Pump();
            Assert.True(scene.FocusIsIn(scene.OpenRoot("settings")));

            scene.Shell.Settings.IsOpen = false;
            scene.Pump();
            Assert.Same(opener, scene.Focused);
        });

    [Theory]
    [InlineData(1320, true)]
    [InlineData(390, false)]
    public Task WhenWhatHadTheFocusIsGone_TheComposerGetsIt_OnlyInAWideLayout(int width, bool composerExpected)
        => RunAsync(
            scene =>
            {
                TextBox composer = scene.FocusComposer();
                _ = scene.Window.FocusManager!.Focus(null);
                scene.Shell.Settings.IsOpen = true;
                scene.Pump();
                scene.Shell.Settings.IsOpen = false;
                scene.Pump();
                Assert.Equal(composerExpected, ReferenceEquals(composer, scene.Focused));
            },
            width);

    [Fact]
    public Task AKeyAimedAtWhatIsCovered_DoesNotReachIt()
        => RunAsync(scene =>
        {
            TextBox composer = scene.FocusComposer();
            scene.Vm.MessageComposer.ComposerText = Draft;
            int entries = scene.Vm.MessageTimeline.TimelineEntries.Count;
            scene.Vm.Room.MuteDialog.IsOpen = true;
            scene.Pump();
            Control root = scene.OpenRoot("mute");

            composer.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = composer, Key = Key.Enter });
            composer.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Source = composer, Text = "xyz" });
            scene.Pump();
            Assert.Equal(Draft, scene.Vm.MessageComposer.ComposerText);
            Assert.Equal(entries, scene.Vm.MessageTimeline.TimelineEntries.Count);
            Assert.True(scene.FocusIsIn(root));

            _ = scene.Window.FocusManager!.Focus(null);
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.False(scene.Vm.Room.MuteDialog.IsOpen);
        });

    [Fact]
    public Task CtrlV_AndTheShortcuts_DoNothingUnderADialog()
        => RunAsync(async scene =>
        {
            scene.Clipboard.ClipboardMediaFiles.Add(new() { FileName = "a.png", ContentType = "image/png", Data = [1, 2, 3] });
            _ = scene.FocusComposer();
            scene.Vm.Room.MuteDialog.IsOpen = true;
            scene.Pump();
            Control root = scene.OpenRoot("mute");

            scene.Press(Key.V, PhysicalKey.V, RawInputModifiers.Control);
            scene.Press(Key.S, PhysicalKey.S, RawInputModifiers.Control | RawInputModifiers.Alt);
            await Task.Yield();
            scene.Pump();
            Assert.False(scene.Vm.MessageComposer.Attachments.HasPendingAttachment);
            Assert.True(scene.FocusIsIn(root));

            scene.Press(Key.Escape, PhysicalKey.Escape);

            // The same keys with nothing open: the conversation takes them.
            _ = scene.View.GetVisualDescendants().OfType<Button>().First(static b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled).Focus();
            scene.Press(Key.V, PhysicalKey.V, RawInputModifiers.Control);
            await Task.Yield();
            scene.Pump();
            Assert.True(scene.Vm.MessageComposer.Attachments.HasPendingAttachment);
        });

    [Fact]
    public Task TheLockScreen_KeepsTheKeyboard_AndRefusesEscape()
        => RunAsync(scene =>
        {
            _ = scene.FocusComposer();
            scene.Shell.Settings.LockNowCommand.Execute(null);
            scene.Pump();
            scene.AssertGateHolds(() => scene.Shell.IsWorkspaceLocked);
        });

    [Fact]
    public Task ThePrivacyNotice_KeepsTheKeyboard_AndRefusesEscape()
        => RunAsync(scene =>
        {
            _ = scene.FocusComposer();
            scene.Shell.PrivacyNotice.State = PrivacyNoticeGateState.Failed;
            scene.Pump();
            scene.AssertGateHolds(() => scene.Shell.PrivacyNotice.IsBlocking);
        });

    [Fact]
    public Task TheTrustQuestion_HoldsTheKeyboard_AndEscapeRejects()
        => RunAsync(scene =>
        {
            scene.Shell.IsShowingChooseServer = true;
            scene.Pump();
            scene.Shell.ChooseServer.PendingTofuServer = new()
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            };
            scene.Pump();
            Control root = scene.OpenRoot("trust");
            Assert.True(scene.FocusIsIn(root));
            scene.Press(Key.Tab, PhysicalKey.Tab);
            Assert.True(scene.FocusIsIn(root));
            scene.Press(Key.Escape, PhysicalKey.Escape);
            Assert.Null(scene.Shell.ChooseServer.PendingTofuServer);
        });

    [Fact]
    public Task OnAPhone_TheDialogItselfTakesTheFocus_SoThatNoKeyboardJumpsUp()
        => RunAsync(scene =>
        {
            bool before = DialogBehavior.KeepsSoftKeyboardClosed;
            DialogBehavior.KeepsSoftKeyboardClosed = true;
            try
            {
                scene.Vm.MessageComposer.QuickBoardDialog.OpenNoteCommand.Execute(null);
                scene.Pump();
                Assert.Same(scene.OpenRoot("note"), scene.Focused);
            }
            finally
            {
                DialogBehavior.KeepsSoftKeyboardClosed = before;
            }
        });

    [Fact]
    public Task KeysUsedInADialog_StillCountAsActivity()
        => RunAsync(scene =>
        {
            scene.Shell.Settings.LockOnIdle = true;
            _ = scene.FocusComposer();
            scene.Vm.Room.MuteDialog.IsOpen = true;
            scene.Pump();
            _ = scene.Shell.EvaluateIdleLock();

            scene.Time.Advance(TimeSpan.FromMinutes(4));
            scene.Press(Key.Tab, PhysicalKey.Tab);
            scene.Time.Advance(TimeSpan.FromMinutes(4));

            Assert.False(scene.Shell.EvaluateIdleLock());
            scene.Time.Advance(TimeSpan.FromMinutes(6));
            Assert.True(scene.Shell.EvaluateIdleLock());
        });

    // Dialogs of their own, for orders that the client's dialogs do not open in today.
    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(1, 0, 0)]
    [InlineData(0, 1, 1)]
    public async Task OfSiblingDialogs_TheOneDrawnLastIsOnTop_AndADialogInsideOneIsOverIt(int firstZ, int secondZ, int expected)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                int[] closed = new int[3];
                Border[] roots =
                [
                    new() { ZIndex = firstZ },
                    new() { ZIndex = secondZ },
                ];
                Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 300, Content = new Panel { Children = { roots[0], roots[1] } } });
                for (int i = 0; i < roots.Length; i++)
                {
                    int index = i;
                    DialogBehavior.SetClose(roots[i], new RelayCommand(() => closed[index]++));
                    DialogBehavior.SetIsDialog(roots[i], true);
                }

                window.Show();
                Dispatcher.UIThread.RunJobs();
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Assert.Equal(1, closed[expected]);
                Assert.Equal(1, closed.Sum());

                Border inner = new();
                DialogBehavior.SetClose(inner, new RelayCommand(() => closed[2]++));
                DialogBehavior.SetIsDialog(inner, true);
                roots[expected].Child = inner;
                Dispatcher.UIThread.RunJobs();
                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Assert.Equal(1, closed[2]);
                window.Close();
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    [Fact]
    public async Task ATapBeside_ClosesADialogOnlyWhileItAsksForIt()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                int closed = 0;
                Border root = new() { Background = Brushes.Black, Child = new Border { Width = 50, Height = 50, Background = Brushes.White } };
                DialogBehavior.SetClose(root, new RelayCommand(() => closed++));
                DialogBehavior.SetIsDialog(root, true);
                Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 300, Content = root });
                window.Show();
                Dispatcher.UIThread.RunJobs();

                void Tap(Point at)
                {
                    window.MouseDown(at, MouseButton.Left);
                    window.MouseUp(at, MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                }

                Tap(new Point(5, 5));
                Assert.Equal(0, closed);

                DialogBehavior.SetCloseOnTapBeside(root, true);
                Tap(new Point(200, 150));
                Assert.Equal(0, closed);
                Tap(new Point(5, 5));
                Assert.Equal(1, closed);

                DialogBehavior.SetCloseOnTapBeside(root, false);
                Tap(new Point(5, 5));
                Assert.Equal(1, closed);
                window.Close();
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    // A dialog of its own, for what no dialog of the client does today.
    [Fact]
    public async Task ADisabledCloseButton_IsAlsoKeptByEscape_AndAPopupClosesBeforeTheDialog()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                int closed = 0;
                RelayCommand close = new(() => closed++);
                Button button = new() { Command = close, IsEnabled = false };
                Button inPopup = new();
                Popup popup = new() { Child = inPopup, PlacementTarget = button };
                Border root = new() { Child = new StackPanel { Children = { button, popup } } };
                DialogBehavior.SetClose(root, close);
                DialogBehavior.SetIsDialog(root, true);
                Window window = HeadlessWindows.Track(new Window { Width = 400, Height = 300, Content = root });
                window.Show();
                Dispatcher.UIThread.RunJobs();

                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Assert.Equal(0, closed);

                button.IsEnabled = true;
                popup.IsOpen = true;
                Dispatcher.UIThread.RunJobs();
                Assert.True(inPopup.Focus());
                inPopup.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Source = inPopup, Key = Key.Escape });
                Assert.False(popup.IsOpen);
                Assert.Equal(0, closed);

                window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
                Assert.Equal(1, closed);
                window.Close();
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static void EnterIn(Scene scene, string name, string placeholder)
    {
        TextBox input = scene.OpenRoot(name).GetVisualDescendants().OfType<TextBox>()
            .Single(box => box.PlaceholderText == placeholder);
        Assert.True(input.Focus(), $"{name}: {placeholder}");
        scene.Press(Key.Enter, PhysicalKey.Enter);
    }

    private static Task RunAsync(Action<Scene> body, int width = 1320)
        => RunAsync(
            scene =>
            {
                body(scene);
                return Task.CompletedTask;
            },
            width);

    private static async Task RunAsync(Func<Scene, Task> body, int width = 1320)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
                FakeClipboardService clipboard = new();
                AppShellViewModel shell = FakeWorkspaceShell.Create(
                    new FakeSynchronousUIDispatcher(),
                    time,
                    clipboardService: clipboard,
                    idleLockTimeout: TimeSpan.FromMinutes(5));
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 840, Content = view });
                    window.Show();
                    try
                    {
                        Scene scene = new(window, view, shell, clipboard, time);
                        scene.Pump();
                        await body(scene).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class Scene(Window window, AppShellView view, AppShellViewModel shell, FakeClipboardService clipboard, FakeTimeProvider time)
    {
        public Window Window => window;

        public AppShellView View => view;

        public AppShellViewModel Shell => shell;

        public FakeClipboardService Clipboard => clipboard;

        public FakeTimeProvider Time => time;

        public WorkspaceViewModel Vm => shell.ActiveWorkspace!;

        public IInputElement? Focused => window.FocusManager?.GetFocusedElement();

        public void Pump() => HeadlessPump.Run(4);

        public Control[] Roots() => [.. Tree.Below(view).Where(DialogBehavior.GetIsDialog)];

        public Control[] OpenRoots() => [.. this.Roots().Where(static root => TopLevel.GetTopLevel(root) is not null && root.IsEffectivelyVisible)];

        public Control OpenRoot(string name)
        {
            Control[] open = this.OpenRoots();
            Assert.True(open.Length == 1, $"{name}: {open.Length} dialogs are shown");
            return open[0];
        }

        public bool FocusIsIn(Control root)
            => this.Focused is Visual focused && (ReferenceEquals(focused, root) || root.IsVisualAncestorOf(focused));

        public TextBox FocusComposer()
        {
            if (this.Vm.ConversationList.SelectedConversation is null)
            {
                this.Vm.ConversationList.SelectedConversation = this.Vm.ConversationList.Conversations[0];
                this.Pump();
            }

            TextBox composer = view.GetVisualDescendants().OfType<TextBox>().Single(static b => b.Name == "ComposerInput" && b.IsEffectivelyVisible);
            _ = composer.Focus();
            this.Pump();
            return composer;
        }

        public void Press(Key key, PhysicalKey physical, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            window.KeyPress(key, modifiers, physical, null);
            window.KeyRelease(key, modifiers, physical, null);
            this.Pump();
        }

        public void Click(Point at, bool touch)
        {
            if (touch)
            {
                IHeadlessTouchPointer finger = window.TouchBegin(at);
                window.TouchEnd(finger, at);
            }
            else
            {
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
            }

            this.Pump();
        }

        public void Type(string text)
        {
            window.KeyTextInput(text);
            this.Pump();
        }

        public void AssertGateHolds(Func<bool> stillShut)
        {
            Control root = this.OpenRoot("gate");
            Assert.True(this.FocusIsIn(root));
            for (int i = 0; i < 10; i++)
            {
                this.Press(Key.Tab, PhysicalKey.Tab);
                Assert.True(this.FocusIsIn(root), $"Tab left after {i + 1}");
            }

            this.Press(Key.Escape, PhysicalKey.Escape);
            Assert.True(stillShut());
            Assert.True(this.FocusIsIn(root));
        }
    }
}
