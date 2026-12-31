// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Timeline.Polls;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>A message row creates what its message has, and its buttons only when somebody reaches for them.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
public sealed class LazyRowHeadlessTests
{
    private static readonly Type[] s_notInPlainText =
    [
        typeof(MessageActionsBar), typeof(ReactionPickerControl), typeof(QuickReactButton), typeof(ReactionBarControl),
        typeof(AttachmentPreviewControl), typeof(QuoteReplyCardControl), typeof(PollCardView),
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlainTextRow_CreatesOnlyWhatItShows(bool mine)
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine)]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            Border row = Row(host);

            // Hidden controls count too: each one is built, bound and styled.
            Control[] created = [.. row.GetLogicalDescendants().OfType<Control>().Concat(row.GetVisualDescendants().OfType<Control>()).Distinct()];

            // A row built 166 and more before its parts came on demand.
            Assert.InRange(created.Length, 1, 80);
            Assert.DoesNotContain(created, c => s_notInPlainText.Contains(c.GetType()));
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task OpeningARoom_CreatesRowsForWhatIsNearTheScreenOnly()
    {
        ChatMessageItem[] messages = [.. Enumerable.Range(1, 200).Select(static i => Message(mine: i % 2 == 0) with { RoomSeq = i })];
        (Func<Task<WorkspaceViewModel>> open, _) = Room(messages);

        await ConversationViewHost.RunAsync(open, host =>
        {
            Assert.InRange(Rows(host).Length, 1, 60);
            Assert.Empty(host.View.GetVisualDescendants().OfType<MessageActionsBar>());
            Assert.Empty(host.View.GetVisualDescendants().OfType<ReactionPickerControl>());
            Assert.Empty(host.View.GetVisualDescendants().OfType<QuickReactButton>());
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    public static TheoryData<string, bool> Parts()
    {
        TheoryData<string, bool> data = [];
        foreach (string part in new[] { "quote", "attachment", "reactions", "pinned", "edited", "starred" })
        {
            data.Add(part, false);
            data.Add(part, true);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public async Task APart_ComesWithTheChangeThatBringsIt_AndGoesWithTheOneThatTakesItBack(string part, bool mine)
    {
        ChatMessageItem plain = Message(mine);
        (Func<Task<WorkspaceViewModel>> open, IWorkspaceSession session) = Room([plain]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Assert.False(Shows(host, part));

            void Change(bool to)
            {
                if (part == "starred")
                {
                    ((MessageEntryViewModel)Row(host).DataContext!).ToggleStarCommand.Execute(null);
                }
                else
                {
                    Raise(session, to ? With(plain, part) : plain);
                }

                host.Pump();
            }

            Change(to: true);
            Assert.True(Shows(host, part));

            Change(to: false);
            Assert.False(Shows(host, part));
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    // A poll and a recall are never taken back, so these two only come.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APoll_ComesWithTheChangeThatBringsIt(bool mine)
    {
        ChatMessageItem plain = Message(mine);
        (Func<Task<WorkspaceViewModel>> open, IWorkspaceSession session) = Room([plain]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            Assert.False(Shows(host, "poll"));

            Raise(session, With(plain, "poll"));
            host.Pump();

            Assert.True(Shows(host, "poll"));
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARecall_PutsItsLineWhereTheWordsWere(bool mine)
    {
        ChatMessageItem plain = Message(mine);
        (Func<Task<WorkspaceViewModel>> open, IWorkspaceSession session) = Room([plain]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            Raise(session, plain with { IsRecalled = true, Body = string.Empty });
            host.Pump();

            MessageEntryViewModel entry = (MessageEntryViewModel)Row(host).DataContext!;
            Assert.Contains(Texts(host), t => t == entry.RecalledText);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AConnectorsPlaceholder_IsShownAsItsLine(bool mine)
    {
        ChatMessageItem message = Message(mine) with { Body = "[chat.photo]" };
        (Func<Task<WorkspaceViewModel>> open, _) = Room([message], static room => room with { ExternalChannel = ChannelKind.ZaloPersonal });

        await ConversationViewHost.RunAsync(open, host =>
        {
            MessageEntryViewModel entry = (MessageEntryViewModel)Row(host).DataContext!;
            Assert.True(entry.IsPlaceholderBody);
            Assert.Contains(Texts(host), t => t == entry.PlaceholderText);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true, true, true, "Chiều nay họp nhé")]
    [InlineData(true, false, false, "Tin nhắn trước đó")]
    [InlineData(false, false, true, "Xem tin nhắn được trích dẫn")]
    public async Task AQuoteCard_TakesAClickOnlyWhenTheMessageCanBeShown(bool customer, bool loaded, bool clickable, string snippet)
    {
        ChatMessageItem quoted = Message(mine: false);
        ChatMessageItem reply = Message(mine: true) with
        {
            RoomSeq = 2,
            QuoteReply = new QuoteReplyPreview(loaded ? quoted.MessageId : Guid.CreateVersion7(), "Lan", string.Empty),
        };
        (Func<Task<WorkspaceViewModel>> open, _) = Room(
            [quoted, reply],
            room => customer ? room with { ExternalChannel = ChannelKind.ZaloPersonal, Section = WorkspaceSection.Omnichannel } : room);

        await ConversationViewHost.RunAsync(open, host =>
        {
            QuoteReplyCardControl card = Assert.Single(host.View.GetVisualDescendants().OfType<QuoteReplyCardControl>(), static c => c.IsEffectivelyVisible);
            Button button = Assert.Single(card.GetVisualDescendants().OfType<Button>());

            Assert.Equal((clickable, clickable), (button.IsHitTestVisible, button.Focusable));
            Assert.Equal(snippet, ((MessageEntryViewModel)card.DataContext!).QuoteSnippet);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task ThePill_MovesToTheNewestMessageOfOnesOwn()
    {
        ChatMessageItem first = Message(mine: true);
        (Func<Task<WorkspaceViewModel>> open, IWorkspaceSession session) = Room([first]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            // The pill itself: its tick hides on its own when there is none, which would leave an empty pill unseen.
            static int Pills(Control row) => row.GetVisualDescendants().OfType<Border>().Count(static b => b.IsEffectivelyVisible
                && b.Child is StackPanel line && line.Children.OfType<DeliveryTickIconControl>().Any(static t => t.TickSize == 14));
            Assert.Equal(1, Pills(Rows(host)[0]));

            Raise(session, Message(mine: true) with { RoomSeq = 2, CreatedAtUtc = first.CreatedAtUtc.AddSeconds(30) });
            host.Pump();

            Assert.Equal([0, 1], Rows(host).Select(Pills));
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheSendersPicture_StandsUnderTheLastMessageOfTheirRun()
    {
        ChatMessageItem first = Message(mine: false);
        (Func<Task<WorkspaceViewModel>> open, IWorkspaceSession session) = Room([first]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            static int Pictures(Control row) => row.GetVisualDescendants().OfType<SenderAvatarView>().Count(static a => a.IsEffectivelyVisible);
            Assert.Equal(1, Pictures(Rows(host)[0]));

            Raise(session, first with { MessageId = Guid.CreateVersion7(), ClientMessageId = Guid.CreateVersion7(), RoomSeq = 2, CreatedAtUtc = first.CreatedAtUtc.AddSeconds(30) });
            host.Pump();

            Assert.Equal([0, 1], Rows(host).Select(Pictures));
            Assert.Empty(Rows(host)[0].GetVisualDescendants().OfType<SenderAvatarView>());
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("mine")]
    [InlineData("note")]
    public async Task AMessageThatWasNotSent_OffersToSendItAgain(string kind)
    {
        ChatMessageItem message = Message(mine: true) with { DeliveryState = MessageDeliveryState.Failed };
        message = kind == "note"
            ? message with { IsInternalNote = true }
            : message with { IsKept = true, IsRefusalTransient = true };
        (Func<Task<WorkspaceViewModel>> open, _) = Room([message]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            MessageEntryViewModel entry = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();
            Assert.True(entry.HasSendStatus);
            Assert.Contains(Texts(host), t => t == entry.SendStatusText);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task ThePointer_BringsTheButtons_IntoTheRoomHeldForThem(bool mine, bool sharingBlocked, bool messengerRoom)
    {
        // In a customer room only what the customer wrote stands on the other side.
        (Func<Task<WorkspaceViewModel>> open, _) = Room(
            [Message(mine) with { IsFromCustomer = messengerRoom && !mine }],
            room => room with { IsSharingBlocked = sharingBlocked, ExternalChannel = messengerRoom ? ChannelKind.FacebookPage : null, Section = messengerRoom ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat });

        await ConversationViewHost.RunAsync(open, host =>
        {
            Border row = Row(host);
            Assert.Equal(mine ? typeof(OutgoingMessageRow) : typeof(IncomingMessageRow), row.GetType());
            PointerPart[] slots = [.. row.GetVisualDescendants().OfType<PointerPart>().Where(static p => p.IsVisible)];
            string reaction = messengerRoom ? "QuickReactSlot" : "PickerSlot";
            Assert.Equal(["ActionsSlot", reaction], slots.Select(static s => s.Name!).Order(StringComparer.Ordinal));
            Assert.All(slots, static s => Assert.Null(s.Child));
            Rect[] before = [.. slots.Select(s => Box(s, host.Window))];
            double height = row.Bounds.Height;

            RowPointer.Over(host.Window, row);
            host.Pump();

            MessageActionsBar bar = Assert.Single(row.GetVisualDescendants().OfType<MessageActionsBar>());
            _ = messengerRoom
                ? (Control)Assert.Single(row.GetVisualDescendants().OfType<QuickReactButton>())
                : Assert.Single(row.GetVisualDescendants().OfType<ReactionPickerControl>());
            Assert.Equal(sharingBlocked ? 2 : 3, bar.GetVisualDescendants().OfType<Button>().Count(static b => b.IsVisible));
            Assert.Equal(1, bar.Opacity);
            Assert.Equal(before, slots.Select(s => Box(s, host.Window)));
            Assert.Equal(height, row.Bounds.Height);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFirstClick_OnAButtonThePointerBrought_Works(bool mine)
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine)]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Border row = Row(host);
            Assert.Empty(row.GetVisualDescendants().OfType<MessageActionsBar>());

            // Where the reply button will be: the left end of the room held for the buttons.
            PointerPart slot = row.GetVisualDescendants().OfType<PointerPart>().Single(static p => p.Name == "ActionsSlot");
            Point reply = slot.TranslatePoint(new Point(14, 14), host.Window)!.Value;
            host.Window.MouseMove(reply);
            host.Pump();
            host.Window.MouseDown(reply, MouseButton.Left);
            host.Window.MouseUp(reply, MouseButton.Left);
            host.Pump();

            Assert.Equal(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single().SenderName, vm.MessageComposer.QuoteReplyAuthor);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARoomWithAPicker_GetsItFromThePointer_AndItOpensOnTheFirstClick(bool mine)
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine)]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Border row = Row(host);
            PointerPart slot = row.GetVisualDescendants().OfType<PointerPart>().Single(static p => p.Name == "PickerSlot");
            Assert.Null(slot.Child);
            Rect before = Box(slot, host.Window);

            Point centre = slot.TranslatePoint(new Point(12, 12), host.Window)!.Value;
            host.Window.MouseMove(centre);
            host.Pump();
            host.Window.MouseDown(centre, MouseButton.Left);
            host.Window.MouseUp(centre, MouseButton.Left);
            host.Pump();

            Button trigger = (Button)((ReactionPickerControl)slot.Child!).Content!;
            Assert.True(((Avalonia.Controls.Flyout)trigger.Flyout!).IsOpen);
            Assert.Equal(before, Box(slot, host.Window));
            trigger.Flyout!.Hide();
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FocusOnTheWords_BringsTheButtonsOfTheRow(bool mine)
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine)]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            Border row = Row(host);

            Assert.True(row.GetVisualDescendants().OfType<SelectableTextBlock>().Single().Focus(NavigationMethod.Tab));
            host.Pump();

            _ = Assert.Single(row.GetVisualDescendants().OfType<MessageActionsBar>());
            _ = Assert.Single(row.GetVisualDescendants().OfType<ReactionPickerControl>());
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(KeyModifiers.None, 0)]
    [InlineData(KeyModifiers.Shift, 2)]
    public async Task FocusThatArrivesWhereTheButtonsBelong_GoesOnIntoThem(KeyModifiers keys, int landsOn)
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine: true)]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            PointerPart slot = Row(host).GetVisualDescendants().OfType<PointerPart>().Single(static p => p.Name == "ActionsSlot");

            // What the Tab key does when the slot is next in the order.
            _ = slot.Focus(NavigationMethod.Tab, keys);
            host.Pump();

            Button[] buttons = [.. slot.GetVisualDescendants().OfType<Button>()];
            Assert.Same(buttons[landsOn], host.Window.FocusManager!.GetFocusedElement());
            // Its place in the tab order is the buttons' from now on.
            Assert.False(slot.Focusable);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task FocusThatArrivesWhereThePickerBelongs_GoesOnIntoIt()
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine: true)]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            PointerPart slot = Row(host).GetVisualDescendants().OfType<PointerPart>().Single(static p => p.Name == "PickerSlot");

            _ = slot.Focus(NavigationMethod.Tab);
            host.Pump();

            Assert.Same(((ReactionPickerControl)slot.Child!).Content, host.Window.FocusManager!.GetFocusedElement());
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task FocusThatMovesBetweenBuiltButtons_StaysWhereItWasPut()
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine: true)]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            PointerPart slot = Row(host).GetVisualDescendants().OfType<PointerPart>().Single(static p => p.Name == "ActionsSlot");
            _ = slot.Focus(NavigationMethod.Tab);
            host.Pump();
            Button second = slot.GetVisualDescendants().OfType<Button>().ElementAt(1);

            _ = second.Focus(NavigationMethod.Tab);
            host.Pump();

            Assert.Same(second, host.Window.FocusManager!.GetFocusedElement());
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("reactions", false)]
    [InlineData("reactions", true)]
    [InlineData("pinned", false)]
    [InlineData("pinned", true)]
    [InlineData("quote", false)]
    [InlineData("attachment", true)]
    public async Task APartThatArrivesAboveWhatIsRead_LeavesItWhereItIs(string part, bool mine)
    {
        ChatMessageItem[] messages = [.. Enumerable.Range(1, 60).Select(seq => Message(mine) with { RoomSeq = seq })];
        (Func<Task<WorkspaceViewModel>> open, IWorkspaceSession session) = Room(messages);

        await ConversationViewHost.RunAsync(open, host =>
        {
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            ListBox list = host.Find<ListBox>("TimelineListBox");
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            // Into the middle of the room, step by step as a reader gets there.
            for (int step = 1; step <= 5; step++)
            {
                scroll.Offset = scroll.Offset.WithY(step * 400);
                host.Pump();
            }

            double Top(Control row) => row.TranslatePoint(default, scroll)!.Value.Y;
            Border[] rows = Rows(host);
            Border read = rows.First(r => Top(r) >= 0);
            long seq = ((MessageEntryViewModel)read.DataContext!).Message.RoomSeq;
            double top = Top(read);
            double offset = scroll.Offset.Y;

            Raise(session, With(messages[(int)seq - 3], part));
            host.Pump();

            // The row above did grow, and the list took it up in the offset. The pin stands in the line that is there already.
            Assert.Equal(part != "pinned", scroll.Offset.Y > offset);
            Border after = Rows(host).Single(r => ((MessageEntryViewModel)r.DataContext!).Message.RoomSeq == seq);
            Assert.Equal(top, Top(after), 1.0);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AScreenReader_FindsTheButtonsOfAMessageNobodyPointedAt(bool mine)
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine)]);

        await ConversationViewHost.RunAsync(open, host =>
        {
            Border row = Row(host);
            MessageEntryViewModel entry = (MessageEntryViewModel)row.DataContext!;
            Assert.Empty(row.GetVisualDescendants().OfType<MessageActionsBar>());

            List<string> names = [];
            void Walk(AutomationPeer peer)
            {
                names.Add(peer.GetName());
                foreach (AutomationPeer child in peer.GetChildren())
                {
                    Walk(child);
                }
            }

            Walk(ControlAutomationPeer.CreatePeerForElement(row));

            Assert.Contains(entry.QuoteReplyTooltip, names);
            Assert.Contains(entry.MoreOptionsTooltip, names);
            Assert.Contains(entry.ReactionPickerAccessibleName, names);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ARowWithAFlyoutOpen_GoesAwayCleanly_WhenTheSectionIsSwitched(bool mine, bool picker)
    {
        (Func<Task<WorkspaceViewModel>> open, _) = Room([Message(mine)]);

        await ConversationViewHost.RunAsync(open, async host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            Border row = Row(host);
            RowPointer.Over(host.Window, row);
            host.Pump();
            Control owner = picker
                ? Assert.Single(row.GetVisualDescendants().OfType<ReactionPickerControl>())
                : Assert.Single(row.GetVisualDescendants().OfType<MessageActionsBar>());
            Button trigger = owner.GetVisualDescendants().OfType<Button>().Single(b => picker ? b.Flyout is not null : b.Name == "MoreButton");
            Avalonia.Controls.Flyout menu = (Avalonia.Controls.Flyout)trigger.Flyout!;
            menu.ShowAt(trigger);
            host.Pump();
            Assert.True(menu.IsOpen);

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            host.Pump();

            Assert.False(menu.IsOpen);
            Assert.Empty(Rows(host, andNotes: true));
            Assert.Empty(host.View.GetVisualDescendants().OfType<PointerPart>());
        }, width: 1280).ConfigureAwait(true);
    }

    [Fact]
    public async Task APartOfThePointer_DropsItsButtons_WhenTheRowNoLongerHasThem()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                PointerPart part = new()
                {
                    ButtonSize = 24,
                    Template = new Avalonia.Controls.Templates.FuncDataTemplate<object>(static (_, _) => new Button()),
                };
                Window window = HeadlessWindows.Track(new Window { Content = part });
                window.Show();
                part.IsShown = true;
                Assert.Null(part.Child);
                Assert.True(part.Focusable);
                _ = Assert.IsType<Button>(part.Reach());

                part.IsShown = false;
                Assert.Null(part.Child);
                Assert.False(part.Focusable);
                Assert.Null(part.Reach());
                window.Close();
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task APartThatIsNotShown_HasNoControls()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                LazyPart part = new() { Template = new Avalonia.Controls.Templates.FuncDataTemplate<object>(static (_, _) => new TextBlock()) };
                Window window = HeadlessWindows.Track(new Window { Content = part });
                window.Show();
                Assert.Null(part.Child);
                Assert.False(part.IsVisible);

                part.IsShown = true;
                _ = Assert.IsType<TextBlock>(part.Child);
                Assert.True(part.IsVisible);

                part.IsShown = false;
                Assert.Null(part.Child);
                Assert.False(part.IsVisible);
                window.Close();
                return Task.FromResult(true);
            },
            System.Threading.CancellationToken.None).ConfigureAwait(true);
    }

    private static ChatMessageItem Message(bool mine) => new()
    {
        MessageId = Guid.CreateVersion7(),
        ClientMessageId = Guid.CreateVersion7(),
        RoomId = PhoneRoom.Room,
        RoomSeq = 1,
        SenderId = mine ? PhoneRoom.Me : Guid.Parse("01930000-0000-7000-8000-0000000000a3"),
        SenderName = mine ? "Tôi" : "Minh Khai",
        IsMine = mine,
        Body = "Chiều nay họp nhé",
        DeliveryState = MessageDeliveryState.Sent,
        CreatedAtUtc = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero),
    };

    private static ChatMessageItem With(ChatMessageItem message, string part) => part switch
    {
        "quote" => message with { QuoteReply = new QuoteReplyPreview(Guid.CreateVersion7(), "Lan", "trước đó") },
        "poll" => message with { Poll = new PollItem { Options = ["Cơm", "Phở"], Counts = [1, 0], VoterCount = 1 } },
        "attachment" => message with { Attachment = ChatAttachmentPreview.Create(Guid.CreateVersion7(), "ke-hoach.pdf", "application/pdf", 2048) },
        "reactions" => message with { Reactions = [new ReactionSummaryItem("👍", 1, false)] },
        "pinned" => message with { IsPinned = true },
        "edited" => message with { IsEdited = true },
        _ => throw new ArgumentOutOfRangeException(nameof(part), part, null),
    };

    private static bool Shows(ConversationViewHost host, string part)
    {
        Border row = Row(host);
        bool Has<T>() where T : Control => row.GetVisualDescendants().OfType<T>().Any(static c => c.IsEffectivelyVisible);
        bool Icon(string key) => row.GetVisualDescendants().OfType<PathIcon>()
            .Any(i => i.IsEffectivelyVisible && i.Width == 10 && host.Window.TryFindResource(key, out object? data) && ReferenceEquals(i.Data, (Geometry)data!));
        return part switch
        {
            "quote" => Has<QuoteReplyCardControl>(),
            "poll" => Has<PollCardView>(),
            "attachment" => Has<AttachmentPreviewControl>(),
            "reactions" => Has<ReactionBarControl>(),
            "pinned" => Icon("Nx.Icon.Pin"),
            "starred" => Icon("Nx.Icon.Star"),
            _ => Texts(host).Contains(((MessageEntryViewModel)row.DataContext!).EditedText),
        };
    }

    private static IEnumerable<string?> Texts(ConversationViewHost host)
        => Rows(host, andNotes: true).SelectMany(static r => r.GetVisualDescendants().OfType<TextBlock>()).Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text);

    private static Rect Box(Control control, Window window) => new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);

    private static Border[] Rows(ConversationViewHost host, bool andNotes = false)
        => [.. host.View.GetVisualDescendants().OfType<Border>()
            .Where(b => b.DataContext is MessageEntryViewModel && (b is IncomingMessageRow or OutgoingMessageRow || (andNotes && b is InternalNoteMessageRow)))
            .OrderBy(static b => ((MessageEntryViewModel)b.DataContext!).Message.RoomSeq)];

    private static Border Row(ConversationViewHost host) => Assert.Single(Rows(host));

    private static void Raise(IWorkspaceSession session, ChatMessageItem message)
        => session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(message);

    private static (Func<Task<WorkspaceViewModel>> Open, IWorkspaceSession Session) Room(
        IReadOnlyList<ChatMessageItem> messages, Func<ConversationRoomItem, ConversationRoomItem>? shape = null)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        return (() => PhoneRoom.OpenAsync(messages, compact: false, session, shape), session);
    }
}
