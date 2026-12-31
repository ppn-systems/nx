// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>The chat screen of a phone: what a finger can hit, what an eye can read, and the way back to the newest.</summary>
[Collection("Headless")]
public sealed class PhoneChatHeadlessTests
{
    private const double Touch = 44;

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    [InlineData(390)]
    public Task AGroupRoom_HasTargetsOf44AndNoTextUnder12(int width)
        => RunAsync(PhoneRoom.Messages("quote"), width, shape: null, host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            Named(host, "CompactTitleButton", "MobileBackButton", "MobileInfoButton", "MobileStickerButton", "MobileMoreToolsButton", "CompactPhotoButton");
            AssertNoSmallText(host);

            vm.MessageComposer.ComposerText = "Chào bạn";
            host.Pump();
            Named(host, "CompactSendButton");

            MessageListPills(host, vm);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(320)]
    [InlineData(390)]
    public Task ReactionChips_AreTargetsOf44(int width)
        => RunAsync(PhoneRoom.Messages("reactions"), width, shape: null, host =>
        {
            List<Button> chips = [.. Shown<Button>(host).Where(static b => b.Classes.Contains("reaction"))];
            Assert.NotEmpty(chips);
            chips.ForEach(static chip => AssertTouch(chip, "reaction"));
            AssertNoSmallText(host);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task TheTrayAndAFailedSend_HaveTargetsOf44(int width)
        => RunAsync(PhoneRoom.Messages("failed"), width, shape: null, async host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            List<Button> retry = [.. Shown<Button>(host).Where(static b => b.Classes.Contains("send-action"))];
            Assert.NotEmpty(retry);
            retry.ForEach(static b => AssertTouch(b, "send again"));

            _ = await vm.MessageComposer.Attachments.TryAttachAsync(static () => Task.FromResult<IReadOnlyList<PickedMediaFile>>(
                [new PickedMediaFile { FileName = "bang-tinh.xlsx", ContentType = "application/octet-stream", Data = [1, 2, 3] }])).ConfigureAwait(true);
            host.Pump();

            Button remove = Shown<Button>(host).Single(static b => b.Classes.Contains("tile-remove"));
            Button all = Shown<Button>(host).Single(static b => b.Classes.Contains("tray-action"));
            AssertTouch(remove, "remove one file");
            AssertTouch(all, "remove all files");
            AssertNoSmallText(host);
        });

    [Fact]
    public Task TheHeaderButtonsOfAPhone_AreTargetsOf44()
        => RunAsync(PhoneRoom.Messages("prose"), 320, shape: null, host =>
        {
            Button search = Shown<Button>(host).Single(b => ReferenceEquals(b.Command, host.Workspace.Room.DetailsDrawer.OpenSearchInChatCommand));
            AssertTouch(search, "search");
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task TheRiskBadge_IsItsOwnTargetBesideTheName(int width)
        => RunAsync(PhoneRoom.Messages("prose"), width, AsCustomer, host =>
        {
            Button badge = host.Find<Button>("UnofficialChannelBadge");
            Button title = host.Find<Button>("CompactTitleButton");
            Assert.True(badge.IsEffectivelyVisible);
            AssertTouch(badge, "badge");
            Assert.Null(badge.FindAncestorOfType<Button>());
            Named(host, "CompactTitleButton", "MobileInfoButton");
            Assert.True(title.TranslatePoint(new Point(title.Bounds.Width, 0), host.Window)!.Value.X <= badge.TranslatePoint(default, host.Window)!.Value.X + 2.5);
            AssertNoSmallText(host);
            return Task.CompletedTask;
        });

    [Fact]
    public Task TheLabelsOfAPhone_StandInTheDetails_NotInTheHeader()
        => ConversationViewHost.RunAsync(
            () => PhoneRoom.OpenAsync(PhoneRoom.Messages("prose")),
            host =>
            {
                Assert.DoesNotContain(
                    host.View.GetVisualDescendants().OfType<Button>(),
                    b => b.IsEffectivelyVisible && Avalonia.Automation.AutomationProperties.GetName(b) == host.Workspace.L.HeaderLabelTagTooltip);

                ConversationDetailsView details = new() { DataContext = host.Workspace };
                host.Window.Content = details;
                PhoneRoom.AddTheme(host.Window);
                host.Workspace.ToggleDetailsPaneCommand.Execute(null);
                host.Pump();

                Button row = details.GetVisualDescendants().OfType<Button>().Single(static b => b.Name == "DetailsLabelsRow");
                Assert.True(row.IsEffectivelyVisible);
                AssertTouch(row, "labels row");
                Assert.NotNull(row.Flyout);

                host.Workspace.Navigation.IsCompactLayout = false;
                host.Pump();
                Assert.False(row.IsEffectivelyVisible);
                return Task.CompletedTask;
            },
            360);

    [Theory]
    [InlineData(320)]
    [InlineData(360)]
    public Task TheHeaderAvatarAndName_AreOneButtonThatOpensTheDetails(int width)
        => RunAsync(PhoneRoom.Messages("prose"), width, shape: null, host =>
        {
            Button title = host.Find<Button>("CompactTitleButton");
            Assert.Same(host.Workspace.ToggleDetailsPaneCommand, title.Command);
            _ = Assert.Single(title.GetVisualDescendants().OfType<AvatarBadgeControl>());
            Assert.Contains(title.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == host.Workspace.Room.ActiveRoomTitle);
            return Task.CompletedTask;
        });

    [Theory]
    [InlineData(320, AppLocale.Vietnamese)]
    [InlineData(360, AppLocale.Vietnamese)]
    [InlineData(320, AppLocale.English)]
    [InlineData(360, AppLocale.English)]
    public Task ACustomerConversation_NamesBothModesAboveTheInput(int width, AppLocale locale)
        => RunAsync(PhoneRoom.Messages("prose"), width, AsCustomer, host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            vm.L.Locale = locale;
            host.Pump();
            Button reply = host.Find<Button>("CompactReplyModeCustomer");
            Button note = host.Find<Button>("CompactReplyModeNote");
            TextBox input = host.Find<TextBox>("ComposerInput");
            Assert.True(reply.IsEffectivelyVisible && note.IsEffectivelyVisible);
            AssertTouch(reply, "reply");
            AssertTouch(note, "note");
            Assert.True(Bottom(host, reply) <= Top(host, input), "The two choices must stand above the input.");
            foreach (TextBlock word in new[] { reply, note }.SelectMany(static b => b.GetVisualDescendants().OfType<TextBlock>()))
            {
                Assert.DoesNotContain(word.TextLayout.TextLines, static line => line.HasCollapsed);
                Assert.True(word.FontSize >= 12);
            }

            Assert.Contains("active", reply.Classes);
            Assert.DoesNotContain("note", note.Classes);
            vm.MessageComposer.ComposerText = "Xin chào";
            host.Pump();
            Button send = host.Find<Button>("CompactSendButton");
            Assert.DoesNotContain("note", send.Classes);

            note.Command!.Execute(null);
            host.Pump();

            Assert.True(vm.MessageComposer.IsInternalNoteMode);
            Assert.DoesNotContain("active", reply.Classes);
            Assert.Contains("note", note.Classes);
            Assert.Contains("note", send.Classes);
            _ = Assert.Single(send.GetVisualDescendants().OfType<PathIcon>(), static icon => icon.IsEffectivelyVisible);

            reply.Command!.Execute(null);
            host.Pump();
            Assert.False(vm.MessageComposer.IsInternalNoteMode);
            return Task.CompletedTask;
        });

    [Fact]
    public Task TextBubblesLeaveRoomOnTheOtherSide_AndTheTypeIsLargerOnAPhone()
        => RunAsync(PhoneRoom.Messages("prose"), 390, shape: null, host =>
        {
            foreach (Border bubble in Shown<Border>(host).Where(static b => b.Name == "Bubble"))
            {
                bool mine = bubble.FindAncestorOfType<OutgoingMessageRow>() is not null;
                double left = bubble.TranslatePoint(default, host.Window)!.Value.X;
                double free = mine ? left : host.Window.Width - left - bubble.Bounds.Width;
                Assert.True(free >= 56, $"{(mine ? "own" : "other")} bubble leaves {free}");
            }

            RichMessageTextControl body = Shown<RichMessageTextControl>(host).First();
            SelectableTextBlock text = body.GetVisualDescendants().OfType<SelectableTextBlock>().Single();
            Assert.Equal((16d, 22d), (text.FontSize, text.LineHeight));
            Assert.Equal(16, host.Find<TextBox>("ComposerInput").FontSize);
            return Task.CompletedTask;
        });

    [Fact]
    public Task TheDesktop_KeepsItsType()
        => RunAsync(PhoneRoom.Messages("prose"), 1100, shape: null, host =>
        {
            SelectableTextBlock text = Shown<RichMessageTextControl>(host).First().GetVisualDescendants().OfType<SelectableTextBlock>().Single();
            Assert.Equal((14d, 20d), (text.FontSize, text.LineHeight));
            Assert.Equal(14, host.Find<TextBox>("ComposerInput").FontSize);
            return Task.CompletedTask;
        }, compact: false);

    [Fact]
    public Task TheWayBackToTheNewest_ShowsBeyondOneScreen_AndDoesNotScrollByItself()
        => RunAsync([.. Enumerable.Range(0, 12).SelectMany(static _ => PhoneRoom.Messages("prose")).Select(static (m, i) => m with { MessageId = Guid.CreateVersion7(), ClientMessageId = Guid.CreateVersion7(), RoomSeq = i + 1 })], 360, shape: null, host =>
        {
            ScrollViewer list = host.Find<ListBox>("TimelineListBox").FindDescendantOfType<ScrollViewer>()!;
            Button back = host.Find<Button>("BackToNewestButton");
            for (int i = 0; i < 4; i++)
            {
                host.Find<ListBox>("TimelineListBox").ScrollIntoView(host.Workspace.MessageTimeline.TimelineEntries.Count - 1);
                host.Pump();
            }

            Assert.False(back.IsEffectivelyVisible);

            list.Offset = list.Offset.WithY(list.Offset.Y - (list.Viewport.Height / 2));
            host.Pump();
            Assert.False(back.IsEffectivelyVisible);

            list.Offset = list.Offset.WithY(list.Offset.Y - list.Viewport.Height);
            host.Pump();
            Assert.True(back.IsEffectivelyVisible);
            AssertTouch(back, "back to newest");
            double stays = list.Offset.Y;
            host.Pump();
            Assert.Equal(stays, list.Offset.Y);
            Assert.False(host.Find<Border>("BackToNewestBadge").IsEffectivelyVisible);

            host.Workspace.MessageTimeline.FloatingNewMessageCount = 3;
            host.Pump();
            Assert.True(host.Find<Border>("BackToNewestBadge").IsEffectivelyVisible);

            back.Command!.Execute(null);
            host.Pump();
            Assert.False(back.IsEffectivelyVisible);
            return Task.CompletedTask;
        });

    // The quote bar, the failed send and the tray appear only once the composer is used.
    private static void MessageListPills(ConversationViewHost host, WorkspaceViewModel vm)
    {
        vm.MessageComposer.ComposerText = string.Empty;
        MessageEntryViewModelFirst(vm).ReplyCommand.Execute(null);
        host.Pump();
        Button cancel = Shown<Button>(host).Single(b => ReferenceEquals(b.Command, vm.MessageComposer.CancelQuoteReplyCommand));
        AssertTouch(cancel, "cancel reply");
        foreach (Button quote in Shown<QuoteReplyCardControl>(host).Select(static c => c.GetVisualDescendants().OfType<Button>().First()))
        {
            AssertTouch(quote, "quote card");
        }

        AssertNoSmallText(host);
    }

    private static ViewModels.Workspace.Timeline.Rows.MessageEntryViewModel MessageEntryViewModelFirst(WorkspaceViewModel vm)
        => vm.MessageTimeline.TimelineEntries.OfType<ViewModels.Workspace.Timeline.Rows.MessageEntryViewModel>().First();

    private static ConversationRoomItem AsCustomer(ConversationRoomItem room)
        => room with
        {
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
        };

    private static Task RunAsync(
        IReadOnlyList<ChatMessageItem> messages,
        int width,
        Func<ConversationRoomItem, ConversationRoomItem>? shape,
        Func<ConversationViewHost, Task> body,
        bool compact = true)
        => ConversationViewHost.RunAsync(
            () => PhoneRoom.OpenAsync(messages, compact, shape: shape),
            host =>
            {
                PhoneRoom.AddTheme(host.Window);
                host.View.SetCompactMode(compact);
                host.Pump();
                return body(host);
            },
            width);

    private static IEnumerable<T> Shown<T>(ConversationViewHost host)
        where T : Control
        => host.View.GetVisualDescendants().OfType<T>().Where(static c => c.IsEffectivelyVisible);

    private static void Named(ConversationViewHost host, params string[] names)
    {
        foreach (string name in names)
        {
            Button button = host.Find<Button>(name);
            Assert.True(button.IsEffectivelyVisible, name);
            AssertTouch(button, name);
            Assert.True(button.TranslatePoint(new Point(button.Bounds.Width, 0), host.Window)!.Value.X <= host.Window.Width, $"{name} leaves the window");
        }
    }

    private static void AssertTouch(Control control, string what)
        => Assert.True(control.Bounds.Width >= Touch && control.Bounds.Height >= Touch, $"{what}: {control.Bounds.Width} x {control.Bounds.Height}");

    // Initials in a picture, the sign of a platform and the kind drawn on a file are marks, not text to read.
    private static void AssertNoSmallText(ConversationViewHost host)
    {
        foreach (TextBlock text in Shown<TextBlock>(host))
        {
            if (text.FindAncestorOfType<AvatarBadgeControl>() is null && text.FindAncestorOfType<ChannelLogoControl>() is null && text.FindAncestorOfType<FileTypeBadgeControl>() is null && !string.IsNullOrEmpty(text.Text))
            {
                Assert.True(text.FontSize >= 12, $"'{text.Text}' is {text.FontSize}");
            }
        }
    }

    private static double Top(ConversationViewHost host, Control control) => control.TranslatePoint(default, host.Window)!.Value.Y;

    private static double Bottom(ConversationViewHost host, Control control) => Top(host, control) + control.Bounds.Height;
}
