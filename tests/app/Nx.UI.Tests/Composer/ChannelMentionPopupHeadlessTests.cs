// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Headless checks of the channel group @mention popup: view wiring, caret and IME push, key routing.</summary>
[Collection("Headless")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class ChannelMentionPopupHeadlessTests
{
    private const string Lan = "Nguyễn Lan";
    private const string Hung = "Đinh Hùng";

    [Fact]
    public async Task Popup_OpensOnAt_InAMentionCapableGroupRoom()
    {
        await RunGroupAsync(c =>
        {
            c.Type("@");
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.True(c.Popup.IsEffectivelyVisible);
            Assert.Equal(2, c.RowCount());
            List<AutomationPeer> read = AutomationTree.Rows(c.ListBox);
            Assert.Equal([Lan, Hung], read.Select(r => r.GetName()));
            read.ForEach(AutomationTree.AssertSaidOnce);
            AutomationTree.AssertNamed(c.ListBox);

            c.Type("ngu");
            Assert.Equal("@ngu", c.Vm.MessageComposer.ComposerText);
            Assert.Equal(1, c.RowCount());
            Assert.Equal(Lan, c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.Candidates[0].DisplayName);
        });
    }

    [Fact]
    public async Task Popup_StaysClosed_ForAnInternalRoomAndForADirectRoom()
    {
        ChannelRecallMenuTimelineTests.Harness direct = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: false).ConfigureAwait(true);
        await RunAsync(direct.Vm, c =>
        {
            c.Type("@");
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.False(c.Popup.IsVisible);
        });

        ComposerMentionTests.MentionHarness internalRoom = await ComposerMentionTests.MentionHarness
            .CreateAsync(members: [ComposerMentionTests.Member(1, "Bình")]).ConfigureAwait(true);
        await RunAsync(internalRoom.Vm, c =>
        {
            c.Type("@");
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.False(c.Popup.IsVisible);
        });
    }

    [Fact]
    public async Task DownThenEnter_AcceptsTheSecondCandidate_AndInsertsTheNameWithATrailingSpace()
    {
        await RunGroupAsync(c =>
        {
            c.Type("@");
            c.Press(Key.Down, PhysicalKey.ArrowDown);
            c.Press(Key.Enter, PhysicalKey.Enter);

            Assert.Equal("@" + Hung + " ", c.Vm.MessageComposer.ComposerText);
            Assert.Equal(11, c.Composer.CaretIndex);
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.Equal(0, c.SentCount());
        });
    }

    [Fact]
    public async Task Tab_AcceptsTheHighlightedCandidate()
    {
        await RunGroupAsync(c =>
        {
            c.Type("@");
            c.Press(Key.Tab, PhysicalKey.Tab);

            Assert.Equal("@" + Lan + " ", c.Vm.MessageComposer.ComposerText);
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
        });
    }

    [Fact]
    public async Task Up_WrapsToTheLastCandidate()
    {
        await RunGroupAsync(c =>
        {
            c.Type("@");
            Assert.Equal(0, c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.SelectedIndex);
            c.Press(Key.Up, PhysicalKey.ArrowUp);

            Assert.Equal(1, c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.SelectedIndex);
            Assert.Equal(1, c.ListBox.SelectedIndex);
        });
    }

    [Fact]
    public async Task Escape_ClosesThePopup_AndDoesNotCancelAQuote_AndDoesNotReopenForTheSameAt()
    {
        await RunGroupAsync(c =>
        {
            c.Type("@");
            c.Vm.MessageComposer.ActiveQuoteReply = new QuoteReplyPreview(Guid.NewGuid(), "Khách", "xin chào");
            c.Pump();

            c.Press(Key.Escape, PhysicalKey.Escape);

            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.NotNull(c.Vm.MessageComposer.ActiveQuoteReply);

            c.Composer.CaretIndex = 1;
            c.Pump();
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
        });
    }

    [Fact]
    public async Task Enter_WhilePickerClosed_StillSends()
    {
        await RunGroupAsync(c =>
        {
            c.Type("hello");
            c.Press(Key.Enter, PhysicalKey.Enter);

            Assert.Equal(1, c.SentCount());
        });
    }

    [Fact]
    public async Task Enter_WhilePickerOpenWithNoRow_FallsThroughToSend()
    {
        await RunGroupAsync(c =>
        {
            c.Type("@zzz");
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsEmpty);

            c.Press(Key.Enter, PhysicalKey.Enter);

            Assert.Equal(1, c.SentCount());
        });
    }

    [Fact]
    public async Task TapOnACandidate_Accepts()
    {
        await RunGroupAsync(c =>
        {
            c.Type("@");
            ListBoxItem item = c.ListBox.GetVisualDescendants().OfType<ListBoxItem>().First();
            Point center = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), c.Window)!.Value;
            c.Window.MouseDown(center, MouseButton.Left);
            c.Window.MouseUp(center, MouseButton.Left);
            c.Pump();

            Assert.Equal("@" + Lan + " ", c.Vm.MessageComposer.ComposerText);
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.True(c.Composer.IsFocused);
        });
    }

    [Fact]
    public async Task MidTextPick_PutsTheCaretAfterTheInsertedName()
    {
        await RunGroupAsync(c =>
        {
            c.Composer.Text = "hi @la bye";
            c.Composer.CaretIndex = 6;
            c.Pump();
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);

            c.Press(Key.Enter, PhysicalKey.Enter);

            Assert.Equal("hi @" + Lan + "  bye", c.Vm.MessageComposer.ComposerText);
            Assert.Equal(3 + 1 + Lan.Length + 1, c.Composer.CaretIndex);
        });
    }

    [Fact]
    public async Task ImeCaseA_FastVietnameseTyping_NeverOpensOrMutates()
    {
        await RunGroupAsync(c =>
        {
            string[] words = ["Tiếng", "Việt", "có", "dấu"];
            for (int i = 0; i < words.Length; i++)
            {
                c.Presenter.PreeditText = words[i];
                c.Pump();
                Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
                c.Presenter.PreeditText = string.Empty;
                c.Window.KeyTextInput(words[i]);
                if (i < words.Length - 1)
                {
                    c.Window.KeyTextInput(" ");
                }

                c.Pump();
                Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            }

            Assert.Equal("Tiếng Việt có dấu", c.Vm.MessageComposer.ComposerText);
            Assert.True(c.Vm.MessageComposer.ComposerText.IsNormalized(NormalizationForm.FormC));
            Assert.Equal(0, c.SentCount());
        });
    }

    [Fact]
    public async Task ImeCaseD_AtNguWhileComposing_DoesNotOpenOrAccept_ThenOpensOnCommit()
    {
        await RunGroupAsync(c =>
        {
            // Assigning Text resets the headless preedit, so start composing after the "@" is in place.
            c.Composer.Text = "@";
            c.Composer.CaretIndex = 1;
            c.Pump();
            c.Presenter.PreeditText = "ngu";
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsComposing);
            c.Pump();
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsComposing);
            int before = c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.SelectedIndex;

            c.Press(Key.Down, PhysicalKey.ArrowDown);
            Assert.Equal(before, c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.SelectedIndex);
            c.Press(Key.Tab, PhysicalKey.Tab);
            Assert.Equal("@", c.Vm.MessageComposer.ComposerText);
            _ = c.Composer.Focus();
            c.Presenter.PreeditText = "ngu";
            c.Pump();
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsComposing);
            c.Press(Key.Enter, PhysicalKey.Enter);
            Assert.DoesNotContain(Lan, c.Vm.MessageComposer.ComposerText, StringComparison.Ordinal);
            Assert.Equal(0, c.SentCount());

            c.Composer.Text = "@ngu";
            c.Composer.CaretIndex = 4;
            c.Presenter.PreeditText = string.Empty;
            c.Pump();
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            Assert.Equal(Lan, Assert.Single(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.Candidates).DisplayName);

            c.Press(Key.Enter, PhysicalKey.Enter);
            Assert.Equal("@" + Lan + " ", c.Vm.MessageComposer.ComposerText);
        });
    }

    [Fact]
    public async Task ImeCaseF_PastedNfdText_IsNotMutatedByThePicker()
    {
        await RunGroupAsync(c =>
        {
            const string nfd = "@Nguye\u0302\u0303n";
            c.Composer.Text = nfd;
            c.Composer.CaretIndex = nfd.Length;
            c.Pump();
            Assert.Equal(nfd, c.Vm.MessageComposer.ComposerText);
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);

            c.Press(Key.Enter, PhysicalKey.Enter);

            Assert.Equal("@" + Lan + " ", c.Vm.MessageComposer.ComposerText);
            Assert.DoesNotContain(c.Vm.MessageComposer.ComposerText, static ch => CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark && ch is '\u0302' or '\u0303');
        });
    }

    [Fact]
    public async Task Backspace_IsNeverIntercepted()
    {
        await RunGroupAsync(c =>
        {
            c.Type("@");
            Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);

            KeyEventArgs back = new() { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Back, KeyModifiers = KeyModifiers.None };
            Assert.False(ComposerKeyboardBehavior.TryRouteMentionPickerKey(c.Composer, back, c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker, static () => true));
            Assert.False(back.Handled);

            c.Press(Key.Back, PhysicalKey.Backspace);

            Assert.Equal(string.Empty, c.Vm.MessageComposer.ComposerText);
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
        });
    }

    [Fact]
    public async Task InternalMemberSuggestions_AreUnchanged()
    {
        ComposerMentionTests.MentionHarness h = await ComposerMentionTests.MentionHarness
            .CreateAsync(members: [ComposerMentionTests.Member(1, "Bình")]).ConfigureAwait(true);
        await RunAsync(h.Vm, c =>
        {
            c.Type("@");
            Assert.True(c.Vm.MessageComposer.Autocomplete.HasSuggestions);
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);

            KeyEventArgs down = new() { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Down, KeyModifiers = KeyModifiers.None };
            KeyEventArgs enter = new() { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, KeyModifiers = KeyModifiers.None };
            Assert.False(ComposerKeyboardBehavior.TryRouteMentionPickerKey(c.Composer, down, c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker, static () => true));
            Assert.False(ComposerKeyboardBehavior.TryRouteMentionPickerKey(c.Composer, enter, c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker, static () => true));
            Assert.False(down.Handled || enter.Handled);
            Assert.True(c.Vm.MessageComposer.Autocomplete.HasSuggestions);
        });
    }

    [Fact]
    public async Task ShiftEnter_WhilePickerOpenWithRows_IsNotSwallowed()
    {
        await RunGroupAsync(c =>
        {
            AssertModifiedEnterIsNotSwallowed(c, KeyModifiers.Shift);

            c.PressWithModifiers(Key.Enter, PhysicalKey.Enter, RawInputModifiers.Shift);

            Assert.DoesNotContain(Lan, c.Vm.MessageComposer.ComposerText, StringComparison.Ordinal);
            Assert.Equal(0, c.SentCount());
        });
    }

    [Fact]
    public async Task CtrlEnter_WhilePickerOpenWithRows_IsNotSwallowed()
        => await RunGroupAsync(c => AssertModifiedEnterIsNotSwallowed(c, KeyModifiers.Control)).ConfigureAwait(true);

    [Fact]
    public async Task Escape_WhilePickerClosed_StillCancelsAPendingQuoteReply()
    {
        await RunGroupAsync(c =>
        {
            Assert.False(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
            c.Vm.MessageComposer.ActiveQuoteReply = new QuoteReplyPreview(Guid.NewGuid(), "Khách", "xin chào");
            c.Pump();
            Assert.NotNull(c.Vm.MessageComposer.ActiveQuoteReply);

            c.Press(Key.Escape, PhysicalKey.Escape);

            Assert.Null(c.Vm.MessageComposer.ActiveQuoteReply);
        });
    }

    private static void AssertModifiedEnterIsNotSwallowed(Context c, KeyModifiers modifiers)
    {
        c.Type("@");
        Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
        Assert.NotEmpty(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.Candidates);
        int accepted = 0;
        KeyEventArgs enter = new() { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter, KeyModifiers = modifiers };

        bool routed = ComposerKeyboardBehavior.TryRouteMentionPickerKey(
            c.Composer,
            enter,
            c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker,
            () =>
            {
                accepted++;
                return true;
            });

        Assert.False(routed);
        Assert.False(enter.Handled);
        Assert.Equal(0, accepted);
        Assert.True(c.Vm.MessageComposer.Autocomplete.ChannelMentionPicker.IsOpen);
    }

    private static async Task RunGroupAsync(Action<Context> body)
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        IGroupParticipantClient client = h.Session.GroupParticipantClient!;
        List<GroupParticipantItem> items =
        [
            new("uid-1", Lan, DateTimeOffset.UnixEpoch.AddMinutes(0)),
            new("uid-2", Hung, DateTimeOffset.UnixEpoch.AddMinutes(-1)),
        ];
        _ = client.GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GroupParticipantList(OpStatus.Ok, items.Count, false, items)));
        GroupConversationComposerTests.ArrangeSend(h);
        await RunAsync(h.Vm, body, h.Session).ConfigureAwait(true);
    }

    private static async Task RunAsync(WorkspaceViewModel vm, Action<Context> body, IWorkspaceSession? session = null)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                await using (vm.ConfigureAwait(true))
                {
                    ConversationTimelineView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 900, Content = view });
                    window.Show();
                    try
                    {
                        Context context = new(window, view, vm, session);
                        context.Pump();
                        _ = context.Composer.Focus();
                        context.Pump();
                        body(context);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private sealed class Context
    {
        private readonly IWorkspaceSession? _session;

        public Context(Window window, ConversationTimelineView view, WorkspaceViewModel vm, IWorkspaceSession? session)
        {
            this.Window = window;
            this.Vm = vm;
            _session = session;
            this.Composer = view.GetVisualDescendants().OfType<TextBox>().First(static tb => tb.Name == "ComposerInput");
            this.Popup = view.GetVisualDescendants().OfType<Border>().First(static b => b.Name == "ChannelMentionPopup");
            this.ListBox = view.GetVisualDescendants().OfType<ListBox>().First(static l => l.Name == "ChannelMentionList");
        }

        public Window Window { get; }

        public WorkspaceViewModel Vm { get; }

        public TextBox Composer { get; }

        public Border Popup { get; }

        public ListBox ListBox { get; }

        public TextPresenter Presenter => this.Composer.GetVisualDescendants().OfType<TextPresenter>().First();

        public void Pump()
        {
            for (int i = 0; i < 6; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
        }

        public void Type(string text)
        {
            foreach (char ch in text)
            {
                this.Window.KeyTextInput(ch.ToString());
                this.Pump();
            }
        }

        public void Press(Key key, PhysicalKey physical)
        {
            this.Window.KeyPress(key, RawInputModifiers.None, physical, null);
            this.Pump();
        }

        public void PressWithModifiers(Key key, PhysicalKey physical, RawInputModifiers modifiers)
        {
            this.Window.KeyPress(key, modifiers, physical, null);
            this.Pump();
        }

        public int RowCount() => this.ListBox.GetVisualDescendants().OfType<ListBoxItem>().Count();

        public int SentCount()
            => _session is null ? 0 : _session.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == "SendMessageAsync");
    }
}
