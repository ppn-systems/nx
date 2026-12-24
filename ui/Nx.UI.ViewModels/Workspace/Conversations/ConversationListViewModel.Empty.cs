// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace.Conversations;

public sealed partial class ConversationListViewModel
{
    /// <summary>What the list says instead of conversations.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEmptyState))]
    [NotifyPropertyChangedFor(nameof(IsFirstLoadRunning))]
    [NotifyPropertyChangedFor(nameof(HasFirstLoadFailed))]
    [NotifyPropertyChangedFor(nameof(IsEverythingFiltered))]
    [NotifyPropertyChangedFor(nameof(HasNoChats))]
    [NotifyPropertyChangedFor(nameof(HasNoCustomerMessages))]
    public partial ConversationListEmptyState EmptyState { get; private set; }

    /// <summary>True when the list says something instead of conversations.</summary>
    public bool HasEmptyState => this.EmptyState != ConversationListEmptyState.None;

    /// <summary>True when <see cref="EmptyState"/> is <see cref="ConversationListEmptyState.Loading"/>.</summary>
    public bool IsFirstLoadRunning => this.EmptyState == ConversationListEmptyState.Loading;

    /// <summary>True when <see cref="EmptyState"/> is <see cref="ConversationListEmptyState.LoadFailed"/>.</summary>
    public bool HasFirstLoadFailed => this.EmptyState == ConversationListEmptyState.LoadFailed;

    /// <summary>True when <see cref="EmptyState"/> is <see cref="ConversationListEmptyState.NothingMatches"/>.</summary>
    public bool IsEverythingFiltered => this.EmptyState == ConversationListEmptyState.NothingMatches;

    /// <summary>True when <see cref="EmptyState"/> is <see cref="ConversationListEmptyState.NoChats"/>.</summary>
    public bool HasNoChats => this.EmptyState == ConversationListEmptyState.NoChats;

    /// <summary>True when <see cref="EmptyState"/> is <see cref="ConversationListEmptyState.NoCustomerMessages"/>.</summary>
    public bool HasNoCustomerMessages => this.EmptyState == ConversationListEmptyState.NoCustomerMessages;

    /// <summary>True when the inbox says where customers appear and the server has said that no account is connected.</summary>
    [ObservableProperty]
    public partial bool IsChannelAccountMissing { get; private set; }

    private FirstLoadState _chatLoad;
    private FirstLoadState _inboxLoad;

    // A list the server has answered for stays answered, whatever a later load gets.
    internal void BeginFirstLoad()
    {
        _chatLoad = _chatLoad == FirstLoadState.Answered ? _chatLoad : FirstLoadState.Running;
        _inboxLoad = _inboxLoad == FirstLoadState.Answered ? _inboxLoad : FirstLoadState.Running;
        this.RefreshEmptyState();
    }

    internal void EndFirstLoad(bool chatsAnswered, bool inboxAnswered)
    {
        _chatLoad = chatsAnswered || _chatLoad == FirstLoadState.Answered ? FirstLoadState.Answered : FirstLoadState.Failed;
        _inboxLoad = inboxAnswered || _inboxLoad == FirstLoadState.Answered ? FirstLoadState.Answered : FirstLoadState.Failed;
        this.RefreshEmptyState();
    }

    // Set by the loader, which is built after the list.
    internal Func<Task>? Reload { get; set; }

    internal void RefreshEmptyState()
    {
        this.EmptyState = this.ComputeEmptyState();
        this.IsChannelAccountMissing = this.EmptyState == ConversationListEmptyState.NoCustomerMessages && _session.HasNoChannelAccount;
    }

    private ConversationListEmptyState ComputeEmptyState()
    {
        // The search results cover the list and say their own texts.
        if (this.Conversations.Count > 0 || this.MessageSearch.IsActive)
        {
            return ConversationListEmptyState.None;
        }

        if (this.HasRoomsInSection())
        {
            return this.IsFiltering() ? ConversationListEmptyState.NothingMatches : ConversationListEmptyState.None;
        }

        FirstLoadState load = _navigation.ActiveSection == WorkspaceSection.Omnichannel ? _inboxLoad : _chatLoad;
        if (load != FirstLoadState.Answered)
        {
            return load == FirstLoadState.Running ? ConversationListEmptyState.Loading : ConversationListEmptyState.LoadFailed;
        }

        if (_navigation.ActiveSection == WorkspaceSection.InternalChat)
        {
            return ConversationListEmptyState.NoChats;
        }

        return _navigation.ActiveSection == WorkspaceSection.Omnichannel && _omnichannel.Permissions.CanRead
            ? ConversationListEmptyState.NoCustomerMessages
            : ConversationListEmptyState.None;
    }

    private bool HasRoomsInSection()
    {
        for (int i = 0; i < _cache.Rooms.Count; i++)
        {
            ConversationRoomItem room = _cache.Rooms[i];
            if (room.Section == _navigation.ActiveSection && (!room.IsHidden || this.ShowHiddenConversations))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsFiltering()
        => this.ActiveFilter != ConversationFilterKind.All
            || this.ActiveLabels.HasActiveFilter
            || this.IsStrangersFilterActive
            || !string.IsNullOrWhiteSpace(this.SearchQuery);

    /// <summary>Takes away everything that hides conversations: search text, tab, labels and the stranger filter.</summary>
    [RelayCommand]
    private void ClearListFilters()
    {
        this.SearchQuery = string.Empty;
        this.ActiveLabels.ClearFiltersCommand.Execute(null);
        this.SelectFilter(ConversationFilterKind.All);
    }

    /// <summary>Asks the server for the workspace again after the first load got no answer.</summary>
    [RelayCommand]
    private Task RetryLoadAsync() => this.Reload?.Invoke() ?? Task.CompletedTask;
}
