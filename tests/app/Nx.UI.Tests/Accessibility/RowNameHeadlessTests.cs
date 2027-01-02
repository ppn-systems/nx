// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.LogicalTree;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel.FriendRequests;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Composer;
using Nx.UI.Components.Views.Contacts;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Details.Groups;
using Nx.UI.Components.Views.Details.Omnichannel;
using Nx.UI.Components.Views.Profile;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Components.Views.Settings;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Components.Views.Timeline.Dialogs;
using Nx.UI.Components.Views.Timeline.Polls;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer.Panels;
using Nx.UI.ViewModels.Workspace.Composer.Suggestions;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Profile;
using Nx.UI.ViewModels.Workspace.Rooms.Members;
using Nx.UI.ViewModels.Workspace.Timeline.Forwarding;
using Nx.UI.ViewModels.Workspace.Timeline.FriendInvites;
using Nx.UI.ViewModels.Workspace.Timeline.MessageActions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Accessibility;

/// <summary>A screen reader reads the rows of every list, and the drop-downs, as people see them.</summary>
[Collection("Headless")]
public sealed class RowNameHeadlessTests
{
    private const string Colleague = "Đồng nghiệp";

    [Fact]
    public Task EveryKindOfTimelineRow_IsReadByItsWords()
        => RunSceneAsync(async scene =>
        {
            WorkspaceViewModel vm = scene.Workspace;
            MessageEntryViewModel[] messages = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.Equal(3, messages.Length);
            _ = Assert.Single(messages, m => m.IsOutgoing && !m.IsInternalNote);
            _ = Assert.Single(messages, m => !m.IsOutgoing && !m.IsInternalNote);
            _ = Assert.Single(messages, m => m.IsInternalNote);

            HistoryGapEntryViewModel gap = Gap();
            (TimelineEntryViewModel Entry, string Name)[] rows =
            [
                (new GroupWelcomeEntryViewModel("Phòng thu", "PT", 0, null, "Thêm người", "Nhắc tên", "Trả lời"), "Phòng thu. Nhắc tên. Trả lời"),
                (new HistoryStartEntryViewModel("Đầu cuộc trò chuyện"), "Đầu cuộc trò chuyện"),
                (gap, "Còn tin nhắn chưa tải"),
                (Invite(), "Bạn nhận được lời mời kết bạn: Chào shop"),
                (new DateSeparatorEntryViewModel("Hôm nay, 18/12"), "Hôm nay, 18/12"),
                (new UnreadDividerEntryViewModel("Tin nhắn chưa đọc"), "Tin nhắn chưa đọc"),
                (new SystemEventEntryViewModel("An đã vào nhóm", "09:00"), "An đã vào nhóm · 09:00"),
                .. messages.Select(m => ((TimelineEntryViewModel)m, m.AccessibleSummary)),
            ];

            // A new kind of row has to be added here, with what it is read as.
            Assert.Equal(
                Kinds(typeof(TimelineEntryViewModel)),
                rows.Select(r => r.Entry.GetType().Name).Distinct().Order(StringComparer.Ordinal));

            vm.MessageTimeline.TimelineEntries.Clear();
            foreach ((TimelineEntryViewModel entry, string _) in rows)
            {
                vm.MessageTimeline.TimelineEntries.Add(entry);
            }

            MessageListView view = new() { DataContext = vm };
            Show(view, 900, 2400, window =>
            {
                ListBox list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "TimelineListBox");
                List<AutomationPeer> read = AutomationTree.Rows(list);
                Assert.Equal(rows.Select(r => r.Name), read.Select(r => r.GetName()));
                // The card's name is made of three of its lines; none of them is read again under it.
                Assert.DoesNotContain(
                    AutomationTree.Under(read[0]).Where(p => p.IsControlElement()).Select(p => p.GetName()),
                    word => word is "Phòng thu" or "Nhắc tên" or "Trả lời");

                // These rows are their words alone: nothing under them is read on its own.
                foreach (AutomationPeer row in new[] { read[1], read[4], read[5], read[6] })
                {
                    Assert.DoesNotContain(AutomationTree.Under(row).Skip(1), p => p.IsControlElement());
                }

                AutomationTree.AssertSaidOnce(read[2]);

                AutomationTree.AssertNamed(window);

                gap.IsLoading = true;
                HeadlessPump.Run();
                Assert.Equal(vm.L.HistoryLoading, read[2].GetName());
                AutomationTree.AssertSaidOnce(read[2]);

                gap.IsLoading = false;
                gap.HasFailed = true;
                HeadlessPump.Run();
                Assert.Equal(vm.L.HistoryFailed, read[2].GetName());
                AutomationTree.AssertSaidOnce(read[2]);
            });
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task ConversationRows_TheirMenu_AndTheSearchResults_AreReadByTheirWords()
        => RunAsync(async (vm, _) =>
        {
            ConversationListView view = new() { DataContext = vm };
            Window window = Open(view, 420, 3000);
            try
            {
                ListBox list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "ConversationsListBox");
                List<AutomationPeer> read = AutomationTree.Rows(list);
                Assert.NotEmpty(read);
                Assert.Equal(vm.ConversationList.Conversations.Select(c => c.Title), read.Select(r => r.GetName()));
                read.ForEach(AutomationTree.AssertSaidOnce);
                AutomationTree.AssertNamed(window);

                Border row = list.GetVisualDescendants().OfType<Border>().First(b => b.ContextMenu is not null);
                row.ContextMenu!.Open(row);
                HeadlessPump.Run();
                Assert.Equal(
                    [vm.L.QuickActionPinLabel, vm.L.QuickActionUnpinLabel, vm.L.MarkUnreadMenuLabel, vm.L.MarkReadMenuLabel, vm.L.QuickActionMuteLabel, vm.L.QuickActionUnmuteLabel],
                    row.ContextMenu.Items.OfType<MenuItem>().Select(m => AutomationTree.Peer(m).GetName()));
                row.ContextMenu.Close();

                view.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "SearchInput").Text = "an";
                HeadlessPump.Run();
                ListBox results = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "SidebarRoomResults");
                Assert.True(results.IsEffectivelyVisible);
                List<AutomationPeer> found = AutomationTree.Rows(results);
                Assert.NotEmpty(found);
                Assert.Equal(vm.ConversationList.Conversations.Take(found.Count).Select(c => c.Title), found.Select(r => r.GetName()));
                found.ForEach(AutomationTree.AssertSaidOnce);
                AutomationTree.AssertNamed(window);
            }
            finally
            {
                window.Close();
            }

            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task EveryKindOfContactRow_IsReadByItsWords()
        => RunAsync(async (vm, _) =>
        {
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            ContactsView view = new() { DataContext = vm };
            Show(view, 1000, 3000, window =>
            {
                ContactListRowViewModel[] rows = [.. vm.Contacts.Friends.FriendRows];
                Assert.Equal(Kinds(typeof(ContactListRowViewModel)), rows.Select(r => r.GetType().Name).Distinct().Order(StringComparer.Ordinal));

                ListBox list = view.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "FriendsListBox");
                List<AutomationPeer> read = AutomationTree.Rows(list);
                Assert.Equal(
                    rows.Select(r => r is ContactAlphaHeaderRowViewModel header ? header.Letter : ((FriendContactItemViewModel)r).DisplayName),
                    read.Select(r => r.GetName()));
                read.ForEach(AutomationTree.AssertSaidOnce);
                AutomationTree.AssertNamed(window);

                string friend = rows.OfType<FriendContactItemViewModel>().First().DisplayName;
                Assert.Contains(AutomationTree.Under(AutomationTree.Peer(list)), p => p.GetName() == vm.L.ContactsActionMessage + ": " + friend);
            });
        });

    [Fact]
    public Task DropDowns_HaveANameAndSayWhatIsChosen()
        => RunAsync(async (vm, fake) =>
        {
            LocalizationService loc = vm.L;
            ProfileDialogViewModel profile = new(loc, new FakeFilePickerService(), () => fake.Profile, () => fake.Account);
            await profile.OpenOwnProfileAsync().ConfigureAwait(true);
            profile.BeginEditCommand.Execute(null);
            profile.Form.SelectedBirthDay = 12;
            profile.Form.SelectedBirthMonth = 6;
            profile.Form.SelectedBirthYear = 1995;
            ProfileDialogView birthday = new() { DataContext = profile };
            Show(birthday, 900, 900, _ => Assert.Equal(
                [(loc.ProfileBirthDayName, "12"), (loc.ProfileBirthMonthName, "6"), (loc.ProfileBirthYearName, "1995")],
                Boxes(birthday)));

            vm.MessageComposer.PollDialog.Open();
            CreatePollDialogView poll = new() { DataContext = vm };
            Show(poll, 900, 900, _ => Assert.Equal(
                [(loc.PollEndTimeLabel, vm.MessageComposer.PollDialog.EndChoices[0])],
                Boxes(poll)));

            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), localization: loc);
            await shell.Settings.LoadAsync().ConfigureAwait(true);
            GeneralSettingsView general = new() { DataContext = shell.Settings };
            Show(general, 900, 900, _ => Assert.Equal(
                [(loc.SettingsChangeLanguageLabel, loc.LanguageOptionVietnamese)],
                Boxes(general)));
        });

    [Fact]
    public Task PeopleInListsAndDialogs_AreReadByNameAndSecondLine()
        => RunShellAsync(async shell =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;
            string selected = vm.L.SelectedState;

            await vm.CreateGroupDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            vm.CreateGroupDialog.Candidates[0].IsSelected = true;
            Show(new CreateGroupDialogView { DataContext = shell }, 900, 900, window => Assert.Equal(
                vm.CreateGroupDialog.Candidates.Select(c => Said(c.DisplayName, c.SecondLine, c.IsSelected ? selected : string.Empty)),
                Names<AddMemberCandidateViewModel>(window, c => c.ToggleSelectCommand)));
            vm.CreateGroupDialog.CloseCommand.Execute(null);

            await vm.NewDirectChatDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Show(new NewDirectChatDialogView { DataContext = shell }, 900, 900, window => Assert.Equal(
                vm.NewDirectChatDialog.Colleagues.Select(c => Said(c.DisplayName, c.Subtitle)),
                Names<DirectoryMemberItemViewModel>(window, c => c.StartChatCommand)));
            vm.NewDirectChatDialog.CloseCommand.Execute(null);

            await vm.MessageComposer.SendContactDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Show(new SendContactDialogView { DataContext = vm }, 900, 900, window => Assert.Equal(
                vm.MessageComposer.SendContactDialog.Candidates.Select(c => Said(c.DisplayName, c.Subtitle)),
                Names<DirectoryMemberItemViewModel>(window, c => c.StartChatCommand)));
            vm.MessageComposer.SendContactDialog.CloseCommand.Execute(null);

            await vm.Room.AddMembersDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            AddRoomMembersDialogViewModel add = vm.Room.AddMembersDialog;
            add.Candidates.First(c => c.CanSelect).IsSelected = true;
            Show(new AddRoomMembersDialogView { DataContext = add }, 900, 900, window => Assert.Equal(
                add.Candidates.Select(c => Said(c.DisplayName, c.SecondLine, c.IsAlreadyJoined ? c.JoinedLabel : string.Empty, c.IsSelected ? selected : string.Empty)),
                Names<AddMemberCandidateViewModel>(window, c => c.ToggleSelectCommand)));
            Assert.Contains(add.Candidates, c => c.IsAlreadyJoined);
            add.CloseCommand.Execute(null);

            ShareMessageDialogViewModel share = vm.MessageTimeline.ShareDialog;
            share.Open(
                new ChatMessageItem { MessageId = Guid.CreateVersion7(), RoomId = Guid.CreateVersion7(), SenderId = Guid.CreateVersion7(), SenderName = Colleague, Body = "chào", RoomSeq = 1, ModSeq = 1, CreatedAtUtc = SectionScene.Now },
                [new ConversationRoomItem { RoomId = Guid.CreateVersion7(), Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PublicChannel, Title = "Phòng thu" }],
                []);
            share.FilteredTargets.Single().IsSelected = true;
            Show(new ShareMessageDialogView { DataContext = share }, 900, 900, window => Assert.Equal(
                [Said("Phòng thu", selected)],
                Names<ShareTargetItemViewModel>(window, t => t.ToggleSelectCommand)));
            share.CloseCommand.Execute(null);

            Show(new MobileMeView { DataContext = shell }, 420, 900, window => Assert.Equal(
                Said(shell.ActiveAccountDisplayName, shell.ActiveOrganizationName),
                Name(window, shell.OpenOwnProfileCommand)));

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Contacts).ConfigureAwait(true);
            vm.Contacts.ActiveSubTab = ContactsSubTab.JoinedGroups;
            Show(new GroupsTabView { DataContext = vm }, 900, 2000, window =>
            {
                Assert.Contains(vm.Contacts.Groups.JoinedGroups, g => g.HasLabel);
                Assert.Equal(
                    vm.Contacts.Groups.JoinedGroups.Select(g => Said(g.Title, g.MemberCountText, g.HasLabel ? g.PrimaryLabelName : string.Empty)),
                    Names<JoinedGroupContactItemViewModel>(window, g => g.OpenGroupCommand));
                AutomationTree.AssertNamed(window);
            });
        });

    [Fact]
    public Task ButtonsThatStartWithAGlyphOrAHiddenLabel_AreReadByWhatTheyShow()
        => RunShellAsync(async shell =>
        {
            WorkspaceViewModel vm = shell.ActiveWorkspace!;

            ComposerEmojiPickerViewModel picker = vm.MessageComposer.StickerEmojiPicker;
            picker.SelectStickerTabCommand.Execute(null);
            Show(new StickerEmojiFlyoutView { DataContext = picker }, 420, 900, window => Assert.Equal(
                picker.FilteredStickers.Select(s => s.Label),
                Names<StickerOptionViewModel>(window, s => s.SelectCommand)));

            vm.MessageComposer.ComposerText = "@";
            Assert.True(vm.MessageComposer.Autocomplete.HasSuggestions);
            Show(new ComposerContextView { DataContext = vm }, 600, 600, window => Assert.Equal(
                vm.MessageComposer.Autocomplete.Suggestions.Select(s => s.TriggerToken + " " + s.Title),
                window.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.DataContext is ComposerSuggestionItemViewModel)
                    .Select(b => AutomationTree.Peer(b).GetName())));

            MessageEntryViewModel reacted = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First(m => m.HasReactions);
            Show(new ReactionBarControl { DataContext = reacted }, 420, 200, window => Assert.Equal(
                reacted.Reactions.Select(r => r.Emoji + " " + r.Count),
                Names<ReactionChipViewModel>(window, r => r.ToggleCommand)));

            Show(new BoardPaneView { DataContext = vm }, 420, 900, window =>
                Assert.Equal(vm.L.BoardAddNoteButton, Name(window, vm.Room.Board.CreateCommand)));

            QuickReplyEntryViewModel[] replies = [.. vm.MessageComposer.QuickReplyLibrary.FilteredQuickReplyEntries];
            Assert.NotEmpty(replies);
            Show(new QuickReplyFlyoutView { DataContext = vm }, 420, 900, window => Assert.Equal(
                replies.Select(r => r.Shortcut + " · " + r.Title),
                Names<QuickReplyEntryViewModel>(window, r => r.InsertCommand)));

            vm.Room.RoomActions.IsPinned = false;
            Show(new RoomQuickActionsView { DataContext = vm }, 420, 400, PinAndMute);
            Show(new OmnichannelQuickActionsView { DataContext = vm }, 420, 400, PinAndMute);

            ConversationListView list = new() { DataContext = vm };
            Show(list, 420, 900, window =>
            {
                Button more = list.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ConversationMoreButton");
                more.Flyout!.ShowAt(more);
                HeadlessPump.Run();
                Button toggle = ((Control)((Flyout)more.Flyout).Content!).GetLogicalDescendants().OfType<Button>()
                    .Single(i => i.Command == vm.ConversationList.ToggleShowHiddenConversationsCommand);
                Assert.Equal(vm.L.ShowHiddenConversationsMenu, AutomationTree.Peer(toggle).GetName());
                vm.ConversationList.ShowHiddenConversations = true;
                HeadlessPump.Run();
                Assert.Equal(vm.L.HideHiddenConversationsMenu, AutomationTree.Peer(toggle).GetName());
                more.Flyout.Hide();
            });

            void PinAndMute(Window window)
            {
                Assert.Equal(vm.L.QuickActionMuteLabel, Name(window, vm.Room.MuteDialog.OpenOrUnmuteCommand));
                Assert.Equal(vm.L.QuickActionPinLabel, Name(window, vm.Room.RoomActions.TogglePinCommand));
                vm.Room.RoomActions.IsPinned = true;
                HeadlessPump.Run();
                Assert.Equal(vm.L.QuickActionUnpinLabel, Name(window, vm.Room.RoomActions.TogglePinCommand));
                vm.Room.RoomActions.IsPinned = false;
            }

            await Task.CompletedTask.ConfigureAwait(true);
        });

    private static string Said(params string[] lines) => string.Join(", ", lines.Where(l => l.Length > 0));

    private static string Name(Window window, ICommand command)
        => AutomationTree.Peer(window.GetVisualDescendants().OfType<Button>().First(b => b.Command == command)).GetName();

    // The button of each item that does the item's main thing, in the order the list shows them.
    private static string[] Names<T>(Window window, Func<T, ICommand> command)
    {
        string[] names =
        [
            .. window.GetVisualDescendants().OfType<Button>()
                .Where(b => b.DataContext is T item && b is not CheckBox && b.Command == command(item))
                .Select(b => AutomationTree.Peer(b).GetName()),
        ];
        Assert.NotEmpty(names);
        return names;
    }

    private static async Task RunShellAsync(Func<AppShellViewModel, Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: true);
                await using (shell.ConfigureAwait(true))
                {
                    HeadlessPump.Run();
                    await body(shell).ConfigureAwait(true);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static IEnumerable<string> Kinds(Type row)
        => row.Assembly.GetTypes().Where(t => t.IsSubclassOf(row) && !t.IsAbstract).Select(t => t.Name).Order(StringComparer.Ordinal);

    private static (string Name, string? Value)[] Boxes(Control view)
        => [.. view.GetVisualDescendants().OfType<ComboBox>()
            .Select(AutomationTree.Peer)
            .Select(p => (p.GetName(), p.GetProvider<IValueProvider>()!.Value))];

    private static FriendInviteEntryViewModel Invite()
    {
        FriendInviteCard card = new("Bạn nhận được lời mời kết bạn: Chào shop", "Lời mời kết bạn", "Bích Ngọc", "BN", 1, null,
            "Đang chờ xác nhận", string.Empty, true, false, true, "Đồng ý", "Từ chối", "Đóng lời mời",
            "Đồng ý lời mời kết bạn của Bích Ngọc", "Từ chối lời mời kết bạn của Bích Ngọc");
        ConstructorInfo made = typeof(FriendInviteEntryViewModel).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
        Action<FriendInviteEntryViewModel, ChannelFriendInviteAnswer> answer = static (_, _) => { };
        return (FriendInviteEntryViewModel)made.Invoke([Guid.CreateVersion7(), Guid.CreateVersion7(), card, new ChannelFriendInviteItem(ChannelFriendInviteState.Waiting, ChannelFriendInviteNote.None, DateTimeOffset.UnixEpoch), answer]);
    }

    // Only the timeline projector makes one, and only from a history with a hole in it.
    private static HistoryGapEntryViewModel Gap()
    {
        LocalizationService loc = new();
        ConstructorInfo made = typeof(HistoryGapEntryViewModel).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
        return (HistoryGapEntryViewModel)made.Invoke([1, loc.Get("HistoryGapRowName"), loc.Get("HistoryGapLoad"), loc.HistoryLoading, loc.HistoryFailed, true, null]);
    }

    private static Window Open(Control view, int width, int height)
    {
        Window window = HeadlessWindows.Track(new Window { Width = width, Height = height, Content = view });
        window.Show();
        HeadlessPump.Run();
        return window;
    }

    private static void Show(Control view, int width, int height, Action<Window> body)
    {
        Window window = Open(view, width, height);
        try
        {
            body(window);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task RunAsync(Func<WorkspaceViewModel, FakeWorkspaceSession, Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
                FakeWorkspaceSession fake = new(time);
                await using (fake.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(fake, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        await body(vm, fake).ConfigureAwait(true);
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    // One message of mine, one of a colleague and one internal note.
    private static async Task RunSceneAsync(Func<SectionScene, Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                SectionScene scene = new(1, 0, 0, new FakeSynchronousUIDispatcher());
                await using (scene.ConfigureAwait(true))
                {
                    Guid room = SectionScene.InternalId(0);
                    ChatMessageItem Said(int seq, Guid sender, string body, bool note = false) => new()
                    {
                        MessageId = Guid.CreateVersion7(),
                        RoomId = room,
                        RoomSeq = seq,
                        ModSeq = seq,
                        SenderId = sender,
                        SenderName = Colleague,
                        Body = body,
                        IsInternalNote = note,
                        IsMine = sender == scene.Session.Account.MemberId,
                        CreatedAtUtc = SectionScene.Now.AddMinutes(seq - 10),
                    };

                    Guid me = scene.Session.Account.MemberId;
                    Guid them = Guid.Parse("01930000-0000-7000-8000-000000000003");
                    IReadOnlyList<ChatMessageItem> page = [Said(1, them, "chào"), Said(2, me, "chào bạn"), Said(3, them, "ghi chú", note: true)];
                    _ = scene.Session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(page));
                    _ = scene.Session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(page));
                    await scene.Workspace.InitializeAsync().ConfigureAwait(true);
                    await scene.Workspace.SelectRoomAsync(room).ConfigureAwait(true);
                    await body(scene).ConfigureAwait(true);
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
}
