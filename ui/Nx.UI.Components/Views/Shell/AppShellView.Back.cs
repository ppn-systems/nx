// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer.Panels;
using Nx.UI.ViewModels.Workspace.Contacts;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Conversations.Labels;
using Nx.UI.ViewModels.Workspace.Profile;
using Nx.UI.ViewModels.Workspace.Rooms.Details;

namespace Nx.UI.Components.Views.Shell;

/// <summary>
/// The system Back of a phone: each press closes the one layer on top, as its own button does. A press that finds
/// nothing to close stays unhandled, so that the system leaves the app.
/// </summary>
public sealed partial class AppShellView
{
    private TopLevel? _backSource;

    private void ListenForBack()
    {
        _backSource = TopLevel.GetTopLevel(this);
        _backSource?.BackRequested += this.OnBackRequested;
    }

    private void StopListeningForBack()
    {
        _backSource?.BackRequested -= this.OnBackRequested;
        _backSource = null;
    }

    // Only a phone has a system Back. Elsewhere Avalonia raises the same event for Alt+Left, which moves the caret one
    // word on macOS and on an iPad with a keyboard.
    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime
            && !OperatingSystem.IsIOS()
            && this.GoBack())
        {
            e.Handled = true;
        }
    }

    // Top first. The order is what is drawn over what.
    private bool GoBack()
    {
        // Back never goes past a gate, and never changes what a gate covers.
        if (_shell is not { } shell
            || shell.IsWorkspaceLocked
            || shell.PrivacyNotice.IsBlocking
            || shell.RequiredPassword.IsBlocking)
        {
            return false;
        }

        if (this.ClosePopup() || DialogBehavior.CloseTop(this, root => this.StepBackInDialog(root)))
        {
            return true;
        }

        if (shell.IsShowingChooseServer)
        {
            return shell.ChooseServer.HasPinnedServer
                ? Press(shell.ChooseServer.ChangeServerCommand)
                : shell.ChooseServer.CanCancel && Press(shell.ChooseServer.CancelCommand);
        }

        return shell.ActiveWorkspace is { } workspace && GoBackInWorkspace(workspace);
    }

    // A flyout, a context menu or a drop-down. A tool tip is not a layer: nobody opened it.
    private bool ClosePopup()
    {
        // A phone draws every popup inside the window, the last one over the others.
        Popup? popup = TopLevel.GetTopLevel(this)?.GetVisualDescendants().OfType<OverlayPopupHost>()
            .Select(static host => host.Parent as Popup)
            .LastOrDefault(static popup => popup is { Child: not ToolTip });
        if (popup is null)
        {
            return false;
        }

        popup.IsOpen = false;
        return true;
    }

    // A page inside a dialog that has its own back button.
    private bool StepBackInDialog(Control root) => root.DataContext switch
    {
        ViewModels.Settings.SettingsViewModel { IsMobileSectionDetailOpen: true } settings
            when _shell is { IsCompactLayout: true } => Press(settings.BackToMobileMenuCommand),
        ConversationLabelManagerViewModel { IsEditing: true } labels => Press(labels.BackToListCommand),
        ProfileDialogViewModel { IsEditing: true } profile => Press(profile.CancelEditCommand),
        _ => false,
    };

    private static bool GoBackInWorkspace(WorkspaceViewModel workspace)
    {
        WorkspaceNavigationViewModel navigation = workspace.Navigation;
        bool chats = navigation.IsInternalChatSection || navigation.IsOmnichannelSection;
        if (chats && GoBackInConversation(workspace))
        {
            return true;
        }

        if (navigation.IsCrmSection && workspace.Customers.Record.IsOpen)
        {
            return Press(workspace.Customers.Record.CloseCommand);
        }

        if ((chats && ClearListFilter(workspace)) || (navigation.IsContactsSection && ClearContactsSearch(workspace)))
        {
            return true;
        }

        if (navigation is { IsCompactLayout: true, IsContactsSection: true })
        {
            return Press(workspace.BackFromContactsCommand);
        }

        return !navigation.IsInternalChatSection
            && Press(workspace.SwitchSectionCommand, WorkspaceSection.InternalChat);
    }

    // The composer, then the details drawer from the inside out, then the conversation itself.
    private static bool GoBackInConversation(WorkspaceViewModel workspace)
    {
        WorkspaceNavigationViewModel navigation = workspace.Navigation;
        bool compact = navigation.IsCompactLayout;
        if (compact && !navigation.IsMobileConversationOpen)
        {
            return false;
        }

        bool drawer = compact ? navigation.IsMobileDetailsOpen : navigation.IsDetailsPaneOpen;
        ComposerPanelsViewModel panels = workspace.MessageComposer.Panels;
        if (compact && !drawer
            && (panels.IsMobileToolsOpen || panels.IsMobileStickerOpen || panels.IsMobileQuickRepliesOpen))
        {
            panels.CloseAll();
            return true;
        }

        if (drawer && workspace.MessageTimeline.SharedMedia.IsSelecting)
        {
            return Press(workspace.MessageTimeline.SharedMedia.ExitSelectionCommand);
        }

        // A sub page goes back to the overview. In the narrow layout the overview closes the drawer.
        if (drawer && (compact || workspace.Room.DetailsDrawer.SubPane != DetailsSubPane.Overview))
        {
            return Press(workspace.Room.DetailsDrawer.BackCommand);
        }

        // In the wide layout the conversation is beside the list, and nothing covers it.
        return compact && Press(workspace.BackToConversationListCommand);
    }

    private static bool ClearListFilter(WorkspaceViewModel workspace)
    {
        ConversationListViewModel list = workspace.ConversationList;
        if (list.SearchQuery.Length > 0)
        {
            list.SearchQuery = string.Empty;
            return true;
        }

        if (list.ShowHiddenConversations)
        {
            return Press(list.ToggleShowHiddenConversationsCommand);
        }

        if (list.IsStrangersFilterActive)
        {
            return Press(workspace.ClearStrangersFilterCommand);
        }

        if (list.Inbox.HasChoices)
        {
            return Press(list.Inbox.ClearCommand);
        }

        if (list.ActiveLabels.HasActiveFilter)
        {
            return Press(list.ActiveLabels.ClearFiltersCommand);
        }

        return list.ActiveFilter != ConversationFilterKind.All
            && Press(list.FilterTabs.FirstOrDefault(static tab => tab.Kind == ConversationFilterKind.All)?.SelectCommand);
    }

    // Only the search box that is on screen.
    private static bool ClearContactsSearch(WorkspaceViewModel workspace)
    {
        ContactsViewModel contacts = workspace.Contacts;
        if (contacts.IsFriendsTab && contacts.Friends.FriendsSearchQuery.Length > 0)
        {
            contacts.Friends.FriendsSearchQuery = string.Empty;
            return true;
        }

        if (contacts.IsGroupsTab && contacts.Groups.GroupsSearchQuery.Length > 0)
        {
            contacts.Groups.GroupsSearchQuery = string.Empty;
            return true;
        }

        return false;
    }

    // Back runs the command of the layer's own button.
    private static bool Press(ICommand? command, object? parameter = null)
    {
        command?.Execute(parameter);
        return command is not null;
    }
}
