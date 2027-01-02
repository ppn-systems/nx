// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views.Rooms;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Components.Views.Timeline.Polls;
using Nx.UI.Components.Views.Timeline.Rows;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Onboarding;
using Nx.UI.ViewModels.Settings;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer.Panels;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Profile;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Shell.Phone;

[Collection("Headless")]
public sealed class BackHeadlessTests
{
    private const int Phone = 400;
    private const int Wide = 1320;

    /// <summary>One layer over the bare list: how it is put there and whether it is there.</summary>
    private sealed record Layer(string Name, Action<Scene> Open, Func<Scene, bool> IsOpen);

    private static Layer[] LayersOfThePhone() =>
    [
        new("dialog", s => s.Vm.CreateGroupDialog.IsOpen = true, s => s.Vm.CreateGroupDialog.IsOpen),
        new("photo viewer", s => s.Vm.MessageTimeline.PhotoViewer.IsOpen = true, s => s.Vm.MessageTimeline.PhotoViewer.IsOpen),
        new("settings", s => s.Shell.Settings.IsOpen = true, s => s.Shell.Settings.IsOpen),
        new("profile", s => s.Shell.Profile.IsOpen = true, s => s.Shell.Profile.IsOpen),
        new("conversation", s => s.OpenConversation(), s => s.Vm.Navigation.IsMobileConversationOpen),
        new("search", s => s.Vm.ConversationList.SearchQuery = "an", s => s.Vm.ConversationList.SearchQuery.Length > 0),
        new("hidden", s => s.Vm.ConversationList.ShowHiddenConversations = true, s => s.Vm.ConversationList.ShowHiddenConversations),
        new(
            "strangers",
            s => s.Vm.ConversationList.IsStrangersFilterActive = true,
            s => s.Vm.ConversationList.IsStrangersFilterActive),
        new(
            "label filter",
            s => s.Vm.ConversationList.ActiveLabels.Items[0].IsFilterChecked = true,
            s => s.Vm.ConversationList.ActiveLabels.HasActiveFilter),
        new(
            "filter tab",
            s => s.Vm.ConversationList.FilterTabs.First(t => t.Kind != ConversationFilterKind.All).SelectCommand.Execute(null),
            s => s.Vm.ConversationList.ActiveFilter != ConversationFilterKind.All),
        new(
            "contacts tab",
            s => s.SwitchTo(WorkspaceSection.Contacts),
            s => s.Vm.Navigation.ActiveSection == WorkspaceSection.Contacts),
        new(
            "omnichannel tab",
            s => s.SwitchTo(WorkspaceSection.Omnichannel),
            s => s.Vm.Navigation.ActiveSection == WorkspaceSection.Omnichannel),
        new(
            "me tab",
            s => s.SwitchTo(WorkspaceSection.PersonalMe),
            s => s.Vm.Navigation.ActiveSection == WorkspaceSection.PersonalMe),
    ];

    [Fact]
    public Task TheFilterSheet_ClosesFirst_AndATapInItHasAlreadyApplied()
        => RunAsync(Phone, scene =>
        {
            scene.SwitchTo(WorkspaceSection.Omnichannel);
            scene.Vm.FilterSheet.Open(FilterSheetKind.Inbox);
            scene.Pump();
            scene.Vm.ConversationList.Inbox.Assignee.Choices[1].SelectCommand.Execute(null);
            scene.Pump();
            Assert.True(scene.Vm.FilterSheet.IsOpen);
            Assert.True(scene.Vm.ConversationList.Inbox.HasChoices);

            Assert.True(scene.Back());

            Assert.False(scene.Vm.FilterSheet.IsOpen);
            Assert.True(scene.Vm.ConversationList.Inbox.HasChoices);
            Assert.Equal(WorkspaceSection.Omnichannel, scene.Vm.Navigation.ActiveSection);
        });

    [Fact]
    public Task TheInboxFilters_GoInOnePress_BeforeTheTab()
        => RunAsync(Phone, scene =>
        {
            scene.SwitchTo(WorkspaceSection.Omnichannel);
            InboxFilterViewModel inbox = scene.Vm.ConversationList.Inbox;
            scene.Vm.ConversationList.FilterTabs.First(t => t.Kind == ConversationFilterKind.Unread).SelectCommand.Execute(null);
            inbox.PhoneChoices[1].SelectCommand.Execute(null);
            inbox.Assignee.Choices[1].SelectCommand.Execute(null);
            scene.Pump();

            Assert.True(scene.Back());
            Assert.False(inbox.HasChoices);
            Assert.Equal(ConversationFilterKind.Unread, scene.Vm.ConversationList.ActiveFilter);
            Assert.True(scene.Back());
            Assert.Equal(ConversationFilterKind.All, scene.Vm.ConversationList.ActiveFilter);
        });

    [Fact]
    public Task EveryLayerOfTheList_IsClosedByOnePress_AndTheBareListLeavesTheApp()
        => RunAsync(Phone, scene =>
        {
            Assert.False(scene.Back(), "bare list");

            foreach (Layer layer in LayersOfThePhone())
            {
                layer.Open(scene);
                scene.Pump();
                Assert.True(layer.IsOpen(scene), $"{layer.Name}: did not open");

                Assert.True(scene.Back(), $"{layer.Name}: unhandled");
                Assert.False(layer.IsOpen(scene), $"{layer.Name}: still there");
                Assert.False(scene.Back(), $"{layer.Name}: a second press found something");
            }
        });

    [Fact]
    public Task ThreeStackedLayers_CloseOneByOne_FromTheTop()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();
            scene.Vm.ToggleDetailsPaneCommand.Execute(null);
            scene.Vm.Room.DetailsDrawer.SubPane = DetailsSubPane.Members;
            scene.Vm.MessageComposer.PollDialog.IsOpen = true;
            scene.Pump();

            Assert.True(scene.Back());
            Assert.False(scene.Vm.MessageComposer.PollDialog.IsOpen);
            Assert.Equal(DetailsSubPane.Members, scene.Vm.Room.DetailsDrawer.SubPane);

            Assert.True(scene.Back());
            Assert.Equal(DetailsSubPane.Overview, scene.Vm.Room.DetailsDrawer.SubPane);
            Assert.True(scene.Vm.Navigation.IsMobileDetailsOpen);

            Assert.True(scene.Back());
            Assert.False(scene.Vm.Navigation.IsMobileDetailsOpen);
            Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);

            Assert.True(scene.Back());
            Assert.False(scene.Vm.Navigation.IsMobileConversationOpen);
            Assert.False(scene.Back());
        });

    [Fact]
    public Task ACustomerConversation_GoesBackToItsList_ThenToTheFirstTab()
        => RunAsync(Phone, scene =>
        {
            scene.SwitchTo(WorkspaceSection.Omnichannel);
            scene.OpenConversation();

            Assert.True(scene.Back());
            Assert.False(scene.Vm.Navigation.IsMobileConversationOpen);
            Assert.Equal(WorkspaceSection.Omnichannel, scene.Vm.Navigation.ActiveSection);

            Assert.True(scene.Back());
            Assert.Equal(WorkspaceSection.InternalChat, scene.Vm.Navigation.ActiveSection);
        });

    [Fact]
    public Task WhatIsNotOnScreen_IsNoLayer()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();

            // A selection behind a closed drawer.
            scene.Vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
            Assert.True(scene.Back());
            Assert.False(scene.Vm.Navigation.IsMobileConversationOpen);

            // The composer behind an open drawer.
            scene.OpenConversation();
            scene.Vm.ToggleDetailsPaneCommand.Execute(null);
            scene.Vm.MessageComposer.Panels.IsMobileToolsOpen = true;
            scene.Vm.MessageTimeline.SharedMedia.ClearSelection();
            scene.Pump();
            Assert.True(scene.Back());
            Assert.False(scene.Vm.Navigation.IsMobileDetailsOpen);
            Assert.True(scene.Vm.MessageComposer.Panels.IsMobileToolsOpen);
        });

    [Fact]
    public Task TheDrawersOfTheComposer_CloseBeforeTheConversation()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();
            ComposerPanelsViewModel panels = scene.Vm.MessageComposer.Panels;
            foreach (IRelayCommand open in (IRelayCommand[])[panels.ToggleMobileToolsCommand, panels.ToggleMobileStickerCommand, panels.ToggleMobileQuickRepliesCommand])
            {
                open.Execute(null);
                scene.Pump();

                Assert.True(scene.Back());
                Assert.False(panels.IsMobileToolsOpen || panels.IsMobileStickerOpen || panels.IsMobileQuickRepliesOpen);
                Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);
            }
        });

    [Fact]
    public Task TheSelectionOfSharedMedia_EndsBeforeItsPage()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();
            scene.Vm.ToggleDetailsPaneCommand.Execute(null);
            scene.Vm.Room.DetailsDrawer.SubPane = DetailsSubPane.Files;
            scene.Vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
            scene.Pump();

            Assert.True(scene.Back());
            Assert.False(scene.Vm.MessageTimeline.SharedMedia.IsSelecting);
            Assert.Equal(DetailsSubPane.Files, scene.Vm.Room.DetailsDrawer.SubPane);
        });

    [Fact]
    public Task APageInsideADialog_GoesBackBeforeTheDialogCloses()
        => RunAsync(Phone, scene =>
        {
            SettingsViewModel settings = scene.Shell.Settings;
            settings.IsOpen = true;
            settings.IsMobileSectionDetailOpen = true;
            scene.Pump();
            Assert.True(scene.Back());
            Assert.False(settings.IsMobileSectionDetailOpen);
            Assert.True(settings.IsOpen);
            Assert.True(scene.Back());
            Assert.False(settings.IsOpen);

            ConversationLabelManagerViewModel labels = scene.Vm.ConversationList.ActiveLabels;
            labels.IsDialogOpen = true;
            labels.IsEditing = true;
            scene.Pump();
            Assert.True(scene.Back());
            Assert.False(labels.IsEditing);
            Assert.True(labels.IsDialogOpen);
            Assert.True(scene.Back());
            Assert.False(labels.IsDialogOpen);

            ProfileDialogViewModel profile = scene.Shell.Profile;
            profile.IsOpen = true;
            profile.IsEditing = true;
            scene.Pump();
            Assert.True(scene.Back());
            Assert.False(profile.IsEditing);
            Assert.True(profile.IsOpen);
            Assert.True(scene.Back());
            Assert.False(profile.IsOpen);
        });

    [Fact]
    public Task ADialog_IsClosedByTheRulesOfEscape()
        => RunAsync(Phone, scene =>
        {
            Assert.False(DialogBehavior.CloseTop(scene.View));

            CreateGroupDialogViewModel group = scene.Vm.CreateGroupDialog;
            group.IsOpen = true;
            scene.Pump();

            // A word being composed is committed first, and the dialog stays.
            TextBox name = scene.View.GetVisualDescendants().OfType<TextBox>().First(box => box.IsEffectivelyVisible
                && box.FindAncestorOfType<CreateGroupDialogView>() is not null);
            _ = name.Focus();
            name.FindDescendantOfType<TextPresenter>()!.PreeditText = "chị";
            Assert.True(scene.Back());
            Assert.True(group.IsOpen);
            Assert.Equal("chị", name.Text);

            // A busy dialog that disabled its button keeps its rule, and the press goes no further.
            Button close = scene.View.GetVisualDescendants().OfType<Button>()
                .First(button => ReferenceEquals(button.Command, group.CloseCommand));
            close.IsEnabled = false;
            Assert.True(scene.Back());
            Assert.True(group.IsOpen);

            close.IsEnabled = true;
            Assert.True(scene.Back());
            Assert.False(group.IsOpen);
        });

    [Fact]
    public Task CloseTop_ClosesADropDownBeforeItsDialog()
        => RunAsync(Phone, scene =>
        {
            scene.Vm.MessageComposer.PollDialog.IsOpen = true;
            scene.Pump();
            ComboBox list = scene.View.GetVisualDescendants().OfType<ComboBox>()
                .First(box => box.IsEffectivelyVisible && box.FindAncestorOfType<CreatePollDialogView>() is not null);
            list.IsDropDownOpen = true;
            scene.Pump();

            Assert.True(DialogBehavior.CloseTop(scene.View));
            Assert.False(list.IsDropDownOpen);
            Assert.True(scene.Vm.MessageComposer.PollDialog.IsOpen);
        });

    [Fact]
    public Task BackOnTheStrangersList_ShowsTheMainList_AndOpensNoChat()
        => RunAsync(Phone, scene =>
        {
            Guid before = scene.Vm.Room.ActiveRoomId;
            scene.OpenStrangers();

            Assert.True(scene.Vm.ConversationList.IsStrangersFilterActive);
            scene.AssertNoChatOpen();
            Assert.Equal(before, scene.Vm.Room.ActiveRoomId);
            ConversationListItemViewModel stranger = scene.Vm.ConversationList.Conversations[0];
            int unread = stranger.UnreadCount;
            Assert.True(unread > 0);

            Assert.True(scene.Back());
            Assert.False(scene.Vm.ConversationList.IsStrangersFilterActive);
            scene.AssertNoChatOpen();
            Assert.Equal(before, scene.Vm.Room.ActiveRoomId);
            Assert.Equal(unread, stranger.UnreadCount);
            Assert.False(scene.Back());
        });

    [Fact]
    public Task AStrangersChat_GoesBackToTheStrangers_ThenToTheMainList()
        => RunAsync(Phone, scene =>
        {
            scene.OpenStrangers();
            scene.OpenConversation();
            Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);

            Assert.True(scene.Back());
            Assert.True(scene.Vm.ConversationList.IsStrangersFilterActive);
            scene.AssertNoChatOpen();

            Assert.True(scene.Back());
            Assert.False(scene.Vm.ConversationList.IsStrangersFilterActive);
            scene.AssertNoChatOpen();
            Assert.False(scene.Back());
        });

    [Fact]
    public Task OpeningTheStrangers_ClosesWhatLiesOverTheList()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();
            scene.Vm.ToggleDetailsPaneCommand.Execute(null);
            scene.Vm.MessageComposer.Panels.IsMobileToolsOpen = true;

            scene.OpenStrangers();

            scene.AssertNoChatOpen();
            Assert.False(scene.Vm.Navigation.IsMobileDetailsOpen);
            Assert.False(scene.Vm.MessageComposer.Panels.IsMobileToolsOpen);
        });

    [Fact]
    public Task InTheWideLayout_TheStrangersFilterStillOpensAChat()
        => RunAsync(Wide, scene =>
        {
            scene.OpenStrangers();
            Guid stranger = scene.Vm.ConversationList.Conversations[0].RoomId;
            Assert.Equal(stranger, scene.Vm.Room.ActiveRoomId);

            Assert.True(scene.Back());
            Assert.NotEqual(stranger, scene.Vm.Room.ActiveRoomId);
            Assert.Equal(scene.Vm.ConversationList.Conversations[0].RoomId, scene.Vm.Room.ActiveRoomId);
        });

    [Fact]
    public Task OfTwoPopups_TheOneOnTopClosesFirst()
        => RunAsync(Phone, scene =>
        {
            Button plus = scene.View.GetVisualDescendants().OfType<Button>().First(b => b.Name == "MobileListPlusButton");
            plus.Flyout!.ShowAt(plus);
            scene.Pump();
            Popup lower = Assert.Single(scene.Popups());
            Control row = scene.View.GetVisualDescendants().OfType<Border>()
                .First(border => border.ContextMenu is not null && border.IsEffectivelyVisible);
            row.ContextMenu!.Open(row);
            scene.Pump();
            Assert.Equal(2, scene.Popups().Length);

            Assert.True(scene.Back());
            Assert.Same(lower, Assert.Single(scene.Popups()));
            Assert.True(scene.Back());
            Assert.Empty(scene.Popups());
        });

    [Fact]
    public Task TheTrustQuestion_IsRejectedBeforeTheServerScreenIsLeft()
        => RunAsync(Phone, scene =>
        {
            scene.Shell.ShowAddServerCommand.Execute(null);
            scene.Shell.ChooseServer.PendingTofuServer = new()
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            };
            scene.Pump();

            Assert.True(scene.Back());
            Assert.Null(scene.Shell.ChooseServer.PendingTofuServer);
            Assert.True(scene.Shell.IsShowingChooseServer);
        });

    [Fact]
    public Task ASubPageOfTheChats_IsNoLayerOnAnotherTab()
        => RunAsync(Wide, scene =>
        {
            scene.OpenConversation();
            scene.Vm.Room.DetailsDrawer.SubPane = DetailsSubPane.Members;
            scene.SwitchTo(WorkspaceSection.Contacts);

            Assert.True(scene.Back());
            Assert.Equal(WorkspaceSection.InternalChat, scene.Vm.Navigation.ActiveSection);
        });

    [Fact]
    public Task ASearchHiddenBehindTheCustomerList_IsNoLayer()
        => RunAsync(Phone, scene =>
        {
            scene.SwitchTo(WorkspaceSection.Omnichannel);
            scene.Vm.ConversationList.SearchQuery = "an";
            scene.SwitchTo(WorkspaceSection.Crm);
            Assert.True(scene.Vm.Customers.IsShown);

            _ = scene.Back();

            Assert.Equal("an", scene.Vm.ConversationList.SearchQuery);
            Assert.Equal(WorkspaceSection.InternalChat, scene.Vm.Navigation.ActiveSection);
        });

    [Fact]
    public Task AFilterOfTheChats_IsNoLayerOnAnotherTab()
        => RunAsync(Phone, scene =>
        {
            foreach (WorkspaceSection tab in (WorkspaceSection[])[WorkspaceSection.Contacts, WorkspaceSection.PersonalMe])
            {
                scene.Vm.ConversationList.SearchQuery = "an";
                scene.SwitchTo(tab);

                Assert.True(scene.Back());
                Assert.Equal(WorkspaceSection.InternalChat, scene.Vm.Navigation.ActiveSection);
                Assert.Equal("an", scene.Vm.ConversationList.SearchQuery);
            }
        });

    [Fact]
    public Task AContactsSearch_IsNoLayerOnAnotherTab_NorOnAnotherSubTab()
        => RunAsync(Phone, scene =>
        {
            scene.Vm.Contacts.Friends.FriendsSearchQuery = "an";
            Assert.False(scene.Back());
            Assert.Equal("an", scene.Vm.Contacts.Friends.FriendsSearchQuery);

            scene.SwitchTo(WorkspaceSection.Contacts);
            scene.Vm.Contacts.Friends.FriendsSearchQuery = string.Empty;
            scene.Vm.Contacts.Groups.GroupsSearchQuery = "an";
            Assert.True(scene.Back());
            Assert.Equal(WorkspaceSection.InternalChat, scene.Vm.Navigation.ActiveSection);
            Assert.Equal("an", scene.Vm.Contacts.Groups.GroupsSearchQuery);
        });

    [Fact]
    public Task AContactsSearch_IsClearedBeforeTheTabIsLeft()
        => RunAsync(Phone, scene =>
        {
            scene.SwitchTo(WorkspaceSection.Contacts);
            ContactsViewModel contacts = scene.Vm.Contacts;

            contacts.Friends.FriendsSearchQuery = "an";
            Assert.True(scene.Back());
            Assert.Equal(string.Empty, contacts.Friends.FriendsSearchQuery);
            Assert.Equal(WorkspaceSection.Contacts, scene.Vm.Navigation.ActiveSection);

            contacts.SelectSubTabCommand.Execute(ContactsSubTab.JoinedGroups);
            contacts.Groups.GroupsSearchQuery = "an";
            Assert.True(scene.Back());
            Assert.Equal(string.Empty, contacts.Groups.GroupsSearchQuery);
            Assert.Equal(WorkspaceSection.Contacts, scene.Vm.Navigation.ActiveSection);

            // A query of a box that is not on screen is no layer.
            contacts.Friends.FriendsSearchQuery = "an";
            Assert.True(scene.Back());
            Assert.Equal(WorkspaceSection.InternalChat, scene.Vm.Navigation.ActiveSection);
        });

    [Fact]
    public Task AFlyoutAndAContextMenu_CloseFirst()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();

            RowPointer.OverEveryRow(scene.Window, scene.View);
            MessageActionsBar actions = scene.View.GetVisualDescendants().OfType<MessageActionsBar>()
                .First(bar => bar.IsEffectivelyVisible || bar.GetVisualParent() is not null);
            // A phone has the sheet in place of a menu beside the bubble.
            Assert.True(actions.ShowBubbleMenu(actions, byFinger: true));
            scene.Pump();
            Assert.True(scene.Vm.MessageTimeline.ActionSheet.IsOpen);
            Assert.True(scene.Back());
            scene.Pump();
            Assert.False(scene.Vm.MessageTimeline.ActionSheet.IsOpen);
            Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);

            Button more = actions.GetVisualDescendants().OfType<Button>().First(b => b.Name == "MoreButton");
            more.Flyout!.ShowAt(scene.View);
            scene.Pump();
            _ = Assert.Single(scene.Popups());

            Assert.True(scene.Back());
            Assert.Empty(scene.Popups());
            Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);

            Assert.True(scene.Back());
            scene.Pump();
            Control row = scene.View.GetVisualDescendants().OfType<Border>()
                .First(border => border.ContextMenu is not null && border.IsEffectivelyVisible);
            row.ContextMenu!.Open(row);
            scene.Pump();
            Assert.True(row.ContextMenu.IsOpen);

            Assert.True(scene.Back());
            Assert.False(row.ContextMenu.IsOpen);
            Assert.False(scene.Back());
        });

    [Fact]
    public Task AToolTip_IsNotALayer()
        => RunAsync(Phone, scene =>
        {
            Button plus = scene.View.GetVisualDescendants().OfType<Button>().First(b => b.Name == "MobileListPlusButton");
            ToolTip.SetTip(plus, "tip");
            ToolTip.SetIsOpen(plus, true);
            scene.Pump();
            _ = Assert.Single(scene.Popups());

            Assert.False(scene.Back());
        });

    [Fact]
    public Task TheServerScreen_StepsBack_ThenCloses_AndCoversTheWorkspace()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();
            scene.Shell.ShowAddServerCommand.Execute(null);
            scene.Shell.ChooseServer.PinnedServer = new()
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            };
            scene.Pump();

            Assert.True(scene.Back());
            Assert.False(scene.Shell.ChooseServer.HasPinnedServer);
            Assert.True(scene.Shell.IsShowingChooseServer);

            Assert.True(scene.Back());
            Assert.False(scene.Shell.IsShowingChooseServer);
            Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);

            // The first screen of a new install has nowhere to go back to.
            scene.Shell.IsShowingChooseServer = true;
            scene.Shell.ChooseServer.CanCancel = false;
            scene.Pump();
            Assert.False(scene.Back());
            Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);
        });

    [Theory]
    [InlineData("lock")]
    [InlineData("privacy")]
    public Task AtAGate_BackIsLeftToTheSystem(string gate)
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();
            if (gate == "lock")
            {
                scene.Shell.Settings.LockNowCommand.Execute(null);
            }
            else
            {
                scene.Shell.PrivacyNotice.State = PrivacyNoticeGateState.Failed;
            }

            scene.Pump();

            Assert.False(scene.Back());
            Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);
        });

    [Fact]
    public Task InTheWideLayout_BackClosesADialogAndASubPage_NeverTheConversation()
        => RunAsync(Wide, scene =>
        {
            scene.OpenConversation();
            scene.Vm.MessageComposer.PollDialog.IsOpen = true;
            scene.Vm.Room.DetailsDrawer.SubPane = DetailsSubPane.Members;
            scene.Pump();

            Assert.True(scene.Back());
            Assert.False(scene.Vm.MessageComposer.PollDialog.IsOpen);
            Assert.True(scene.Back());
            Assert.Equal(DetailsSubPane.Overview, scene.Vm.Room.DetailsDrawer.SubPane);

            // What the narrow layout left behind is no layer here.
            scene.Vm.MessageComposer.Panels.IsMobileToolsOpen = true;
            Assert.False(scene.Back());
            Assert.True(scene.Vm.Navigation.IsDetailsPaneOpen);
            Assert.NotNull(scene.Vm.ConversationList.SelectedConversation);

            // Also with the details pane closed, where nothing lies over the composer.
            scene.Vm.ToggleDetailsPaneCommand.Execute(null);
            scene.Vm.MessageComposer.Panels.IsMobileToolsOpen = true;
            scene.Pump();
            Assert.False(scene.Back());

            // Settings shows its menu beside the page: one press closes it.
            scene.Shell.Settings.IsOpen = true;
            scene.Shell.Settings.IsMobileSectionDetailOpen = true;
            scene.Pump();
            Assert.True(scene.Back());
            Assert.False(scene.Shell.Settings.IsOpen);
        });

    [Fact]
    public Task OnADesktop_NothingIsClosed()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();

            // The lifetime of a running application cannot be set again, and no headless one is a desktop.
            FieldInfo field = typeof(Application).GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                .Single(static f => f.FieldType == typeof(IApplicationLifetime));
            object? before = field.GetValue(Application.Current);
            using ClassicDesktopStyleApplicationLifetime desktop = new();
            field.SetValue(Application.Current, desktop);
            try
            {
                // Alt+Left is how Avalonia raises the same event, and how macOS moves the caret one word.
                scene.AltLeft();
                Assert.False(scene.Back());
                Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);
            }
            finally
            {
                field.SetValue(Application.Current, before);
            }

            // The same key without a desktop closes the conversation: the two presses above had something to close.
            scene.AltLeft();
            Assert.False(scene.Vm.Navigation.IsMobileConversationOpen);
        });

    [Fact]
    public Task AShellThatLeftTheWindow_NoLongerAnswers()
        => RunAsync(Phone, scene =>
        {
            scene.OpenConversation();
            scene.Window.Content = null;
            scene.Pump();

            Assert.False(scene.Back());
            Assert.True(scene.Vm.Navigation.IsMobileConversationOpen);
        });

    private static async Task RunAsync(int width, Action<Scene> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time);
                await using (shell.ConfigureAwait(true))
                {
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 840, Content = view });
                    window.Show();
                    try
                    {
                        Scene scene = new(window, view, shell);
                        scene.Pump();

                        // A phone starts on the list, as after the back button of the conversation it restored.
                        if (width == Phone)
                        {
                            scene.Vm.BackToConversationListCommand.Execute(null);
                            scene.Pump();
                        }

                        body(scene);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private sealed class Scene(Window window, AppShellView view, AppShellViewModel shell)
    {
        public Window Window => window;

        public AppShellView View => view;

        public AppShellViewModel Shell => shell;

        public WorkspaceViewModel Vm => shell.ActiveWorkspace!;

        // What Avalonia raises on the top level when Android asks to go back.
        public bool Back()
        {
            RoutedEventArgs e = new(TopLevel.BackRequestedEvent);
            window.RaiseEvent(e);
            this.Pump();
            return e.Handled;
        }

        public void Pump() => HeadlessPump.Run(4);

        public void AltLeft()
        {
            window.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
            this.Pump();
        }

        public void OpenConversation()
        {
            this.Vm.ConversationList.SelectedConversation = this.Vm.ConversationList.Conversations[0];
            this.Pump();
        }

        public void OpenStrangers()
        {
            this.Vm.OpenStrangersFilterCommand.Execute(null);
            this.Pump();
        }

        public void AssertNoChatOpen()
        {
            Assert.False(this.Vm.Navigation.IsMobileConversationOpen);
            Assert.Null(this.Vm.ConversationList.SelectedConversation);
        }

        public void SwitchTo(WorkspaceSection section)
        {
            this.Vm.SwitchSectionCommand.Execute(section);
            this.Pump();
        }

        public Popup[] Popups()
            =>
            [
                .. window.GetVisualDescendants().OfType<OverlayPopupHost>()
                    .Select(static host => (Popup)host.Parent!).Where(static popup => popup.IsOpen),
            ];
    }
}
