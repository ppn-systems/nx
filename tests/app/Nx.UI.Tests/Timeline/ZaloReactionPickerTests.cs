// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Pins when a bubble offers the six-reaction Zalo picker and what the picker does.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed by the caller.")]
[Collection("Headless")]
public sealed class ZaloReactionPickerTests
{
    private static readonly string[] s_emojis = ["\U0001F44D", "\u2764\uFE0F", "\U0001F606", "\U0001F62E", "\U0001F62D", "\U0001F621"];

    [Fact]
    public async Task ZaloRoom_SentMessage_OffersExactlySixChoicesInContractOrder()
    {
        await WithEntryAsync(ChannelKind.ZaloPersonal, false, Message(), entry =>
        {
            Assert.True(entry.HasReactionPicker);
            Assert.False(entry.ShowQuickReact);
            Assert.Equal(s_emojis, entry.ReactionChoices.Select(c => c.Emoji));
            Assert.All(entry.ReactionChoices, c => Assert.False(string.IsNullOrEmpty(c.AccessibleName)));
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ZaloRoom_PickingEachChoice_InvokesToggleWithThatEmoji()
    {
        IWorkspaceSession session = Session(ChannelKind.ZaloPersonal, false, Message());
        List<string> toggled = [];
        _ = session.ToggleReactionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                toggled.Add(call.ArgAt<string>(2));
                return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Ok, []));
            });

        await WithEntryAsync(session, entry =>
        {
            foreach (ReactionChoiceViewModel choice in entry.ReactionChoices)
            {
                choice.Command.Execute(null);
            }

            return Task.CompletedTask;
        }).ConfigureAwait(true);

        Assert.Equal(s_emojis, toggled);
    }

    [Fact]
    public async Task ZaloRoom_AgentReactionEmoji_MarksOnlyThatChoiceSelected()
    {
        ChatMessageItem message = Message() with { Reactions = [new ReactionSummaryItem("\U0001F62E", 1, false), new ReactionSummaryItem("\U0001F62D", 1, true)] };
        await WithEntryAsync(ChannelKind.ZaloPersonal, false, message, entry =>
        {
            Assert.Equal(["\U0001F62D"], entry.ReactionChoices.Where(c => c.IsSelected).Select(c => c.Emoji));
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ZaloRoom_AccountUnavailable_PickerIsDisabled()
    {
        await WithEntryAsync(ChannelKind.ZaloPersonal, true, Message(), entry =>
        {
            Assert.True(entry.HasReactionPicker);
            Assert.False(entry.IsReactionPickerEnabled);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
        await WithEntryAsync(ChannelKind.ZaloPersonal, false, Message(), entry =>
        {
            Assert.True(entry.IsReactionPickerEnabled);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ZaloRoom_FailedOrRecalledOrNote_HasNoPicker()
    {
        ChatMessageItem[] messages =
        [
            Message() with { DeliveryState = MessageDeliveryState.Failed },
            Message() with { IsRecalled = true, Body = string.Empty },
            Message() with { IsInternalNote = true },
        ];
        foreach (ChatMessageItem message in messages)
        {
            await WithEntryAsync(ChannelKind.ZaloPersonal, false, message, entry =>
            {
                Assert.False(entry.HasReactionPicker);
                Assert.Empty(entry.ReactionChoices);
                return Task.CompletedTask;
            }).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task MessengerRoom_KeepsSingleQuickLikeAndNoPicker()
    {
        await WithEntryAsync(ChannelKind.FacebookPage, false, Message(), entry =>
        {
            Assert.False(entry.HasReactionPicker);
            Assert.Empty(entry.ReactionChoices);
            Assert.True(entry.ShowQuickReact);
            Assert.NotNull(entry.QuickReactCommand);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ZaloRoom_RenderedBubble_UsesReactionPickerControl()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        int count = await headless.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(
                    Session(ChannelKind.ZaloPersonal, false, Message()),
                    new LocalizationService()).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    ConversationTimelineView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 900,
                        Height = 700,
                        Content = view,
                        RequestedThemeVariant = ThemeVariant.Light,
                    });
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    Assert.Empty(view.GetVisualDescendants().OfType<ReactionPickerControl>());
                    RowPointer.OverEveryRow(window, view);
                    return view.GetVisualDescendants().OfType<ReactionPickerControl>().Count(c => c.IsVisible);
                }
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task PickerControl_ChoicesPanelIsHorizontal()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        (Orientation Orientation, string[] Emojis) = await headless.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(
                    Session(ChannelKind.ZaloPersonal, false, Message()),
                    new LocalizationService()).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    MessageEntryViewModel entry = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());
                    ReactionPickerControl picker = new() { DataContext = entry };
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 600,
                        Height = 400,
                        Content = new Border { Padding = new Thickness(200), Child = picker },
                        RequestedThemeVariant = ThemeVariant.Light,
                    });
                    window.Show();
                    Dispatcher.UIThread.RunJobs();

                    Button trigger = Assert.IsType<Button>(picker.Content);
                    Flyout flyout = Assert.IsType<Flyout>(trigger.Flyout);
                    flyout.ShowAt(trigger);
                    Dispatcher.UIThread.RunJobs();

                    Border content = Assert.IsType<Border>(flyout.Content);
                    ItemsControl list = Assert.IsType<ItemsControl>(content.Child);
                    Assert.Equal("ReactionChoicesList", list.Name);
                    StackPanel panel = Assert.IsType<StackPanel>(list.ItemsPanelRoot);
                    string[] emojis = [.. list.GetVisualDescendants().OfType<Button>().Select(b => (string)b.Content!)];
                    flyout.Hide();
                    return (panel.Orientation, emojis);
                }
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(Orientation.Horizontal, Orientation);
        Assert.Equal(s_emojis, Emojis);
    }

    [Fact]
    public async Task PickerControl_ClickingChoice_ClosesFlyoutAndTogglesOnce()
    {
        IWorkspaceSession session = Session(ChannelKind.ZaloPersonal, false, Message());
        List<string> toggled = [];
        _ = session.ToggleReactionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                toggled.Add(call.ArgAt<string>(2));
                return Task.FromResult<(OpStatus Status, IReadOnlyList<ReactionSummaryItem> Reactions)>((OpStatus.Ok, []));
            });

        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        bool[] openAfterClick = await headless.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    MessageEntryViewModel entry = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());
                    ReactionPickerControl picker = new() { DataContext = entry };
                    Window window = HeadlessWindows.Track(new Window
                    {
                        Width = 600,
                        Height = 400,
                        Content = new Border { Padding = new Thickness(200), Child = picker },
                        RequestedThemeVariant = ThemeVariant.Light,
                    });
                    window.Show();
                    Dispatcher.UIThread.RunJobs();
                    Button trigger = Assert.IsType<Button>(picker.Content);
                    Flyout flyout = Assert.IsType<Flyout>(trigger.Flyout);

                    bool[] states = new bool[s_emojis.Length];
                    for (int i = 0; i < s_emojis.Length; i++)
                    {
                        flyout.ShowAt(trigger);
                        Dispatcher.UIThread.RunJobs();
                        Assert.True(flyout.IsOpen);
                        Border content = Assert.IsType<Border>(flyout.Content);
                        ItemsControl list = Assert.IsType<ItemsControl>(content.Child);
                        Button choice = list.GetVisualDescendants().OfType<Button>().ElementAt(i);
                        TopLevel popupRoot = Assert.IsType<TopLevel>(TopLevel.GetTopLevel(choice), exactMatch: false);
                        Point center = choice.TranslatePoint(new Point(choice.Bounds.Width / 2, choice.Bounds.Height / 2), popupRoot)!.Value;
                        popupRoot.MouseDown(center, MouseButton.Left);
                        popupRoot.MouseUp(center, MouseButton.Left);
                        for (int pump = 0; pump < 12; pump++)
                        {
                            Dispatcher.UIThread.RunJobs();
                        }

                        states[i] = flyout.IsOpen;
                    }

                    return states;
                }
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.DoesNotContain(true, openAfterClick);
        Assert.Equal(s_emojis, toggled);
    }

    [Fact]
    public async Task PickerControl_PlacementKeepsInsideWindow()
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        PopupPositionerConstraintAdjustment adjustment = await headless.Dispatch(
            () =>
            {
                ReactionPickerControl picker = new();
                Button trigger = Assert.IsType<Button>(picker.Content);
                Flyout flyout = Assert.IsType<Flyout>(trigger.Flyout);
                return Task.FromResult(flyout.PlacementConstraintAdjustment);
            },
            CancellationToken.None).ConfigureAwait(true);

        Assert.True(adjustment.HasFlag(PopupPositionerConstraintAdjustment.SlideX));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnReaction_IsRingedAndSaidAsSelected_InBothPickers(bool touchMenu)
    {
        ChatMessageItem message = Message() with { Reactions = [new ReactionSummaryItem("\U0001F62D", 1, true)] };
        (string Name, bool Ringed)[] choices = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(
                    Session(ChannelKind.ZaloPersonal, false, message),
                    new LocalizationService()).ConfigureAwait(true);
                await using (vm.ConfigureAwait(true))
                {
                    MessageEntryViewModel entry = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());
                    Control host = touchMenu ? new MessageActionsBar { DataContext = entry } : new ReactionPickerControl { DataContext = entry };
                    Window window = HeadlessWindows.Track(new Window { Width = 600, Height = 600, Content = new Border { Padding = new Thickness(200), Child = host } }).Themed();
                    window.Show();
                    Dispatcher.UIThread.RunJobs();

                    Flyout flyout;
                    if (host is MessageActionsBar bar)
                    {
                        Assert.True(bar.ShowBubbleMenu(bar, byFinger: true));
                        flyout = Assert.IsType<Flyout>(bar.Children.OfType<Button>().Single(b => b.Name == "MoreButton").Flyout);
                    }
                    else
                    {
                        Button trigger = Assert.IsType<Button>(((ReactionPickerControl)host).Content);
                        flyout = Assert.IsType<Flyout>(trigger.Flyout);
                        flyout.ShowAt(trigger);
                    }

                    Dispatcher.UIThread.RunJobs();
                    string listName = touchMenu ? "TouchReactionChoices" : "ReactionChoicesList";
                    ItemsControl list = Assert.IsType<ItemsControl>(Assert.IsType<Border>(flyout.Content).GetSelfAndLogicalDescendants().Single(c => c is ItemsControl { Name: var n } && n == listName));
                    (string, bool)[] seen =
                    [
                        .. list.GetVisualDescendants().OfType<Button>().Select(b => (
                            AutomationProperties.GetName(b)!,
                            b.BorderThickness.Left >= 2 && b.BorderBrush is ISolidColorBrush { Color.A: > 0 })),
                    ];
                    ViewPictures.Save(window, touchMenu ? "reaction-touch-phone" : "reaction-picker-desktop", TopLevel.GetTopLevel(list));
                    flyout.Hide();
                    return seen;
                }
            },
            CancellationToken.None).ConfigureAwait(true);

        string selected = new LocalizationService().SelectedState;
        Assert.Equal(6, choices.Length);
        (string Name, bool Ringed) mine = Assert.Single(choices, c => c.Ringed);
        Assert.Equal(choices[4], mine);
        Assert.EndsWith($", {selected}", mine.Name, StringComparison.Ordinal);
        _ = Assert.Single(choices, c => c.Name.Contains(selected, StringComparison.Ordinal));
    }

    private static ChatMessageItem Message()
        => new()
        {
            MessageId = Guid.Parse("01930000-0000-7000-8000-00000000e401"),
            RoomId = ChannelVmFixture.Room,
            RoomSeq = 1,
            SenderId = ChannelVmFixture.Contact,
            SenderName = "Lan",
            Body = "xin chào",
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero),
        };

    private static IWorkspaceSession Session(ChannelKind? channel, bool unavailable, ChatMessageItem message)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle));
        ConversationRoomItem room = session.LoadRoomsAsync(CancellationToken.None).GetAwaiter().GetResult()[0] with
        {
            ExternalChannel = channel,
            IsExternalSendUnavailable = unavailable,
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
        return session;
    }

    private static Task WithEntryAsync(ChannelKind? channel, bool unavailable, ChatMessageItem message, Func<MessageEntryViewModel, Task> assert)
        => WithEntryAsync(Session(channel, unavailable, message), assert);

    private static async Task WithEntryAsync(IWorkspaceSession session, Func<MessageEntryViewModel, Task> assert)
    {
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>());
            await assert(entry).ConfigureAwait(true);
        }
    }
}
