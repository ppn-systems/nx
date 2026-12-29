// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.ViewModels.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Navigation of the right details drawer: the active sub-pane, its header and the overview-card expanders.</summary>
public sealed partial class DetailsDrawerViewModel : ObservableObject
{
    private readonly LocalizationService _loc;
    private readonly IActiveRoomContext _room;
    private readonly Func<bool> _isCompactLayout;
    private readonly Func<bool> _isDirectRoom;
    private readonly Func<bool> _canManage;
    private readonly Func<bool> _isOversee;
    private readonly Action _showPane;
    private readonly Action<bool> _setMobileDetailsOpen;

    /// <summary>Creates the drawer navigation over the active-room context and the host callbacks.</summary>
    public DetailsDrawerViewModel(
        LocalizationService localization,
        IActiveRoomContext room,
        Func<bool> isCompactLayout,
        Func<bool> isDirectRoom,
        Func<bool> canManage,
        Func<bool> isOversee,
        Action showPane,
        Action<bool> setMobileDetailsOpen)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(isCompactLayout);
        ArgumentNullException.ThrowIfNull(isDirectRoom);
        ArgumentNullException.ThrowIfNull(canManage);
        ArgumentNullException.ThrowIfNull(isOversee);
        ArgumentNullException.ThrowIfNull(showPane);
        ArgumentNullException.ThrowIfNull(setMobileDetailsOpen);
        _loc = localization;
        _room = room;
        _isCompactLayout = isCompactLayout;
        _isDirectRoom = isDirectRoom;
        _canManage = canManage;
        _isOversee = isOversee;
        _showPane = showPane;
        _setMobileDetailsOpen = setMobileDetailsOpen;
    }

    /// <summary>Raised each time the board pane is asked for.</summary>
    internal event Action? BoardOpened;

    /// <summary>Active sub-pane inside the right details drawer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOverview))]
    [NotifyPropertyChangedFor(nameof(IsMembers))]
    [NotifyPropertyChangedFor(nameof(IsManageGroup))]
    [NotifyPropertyChangedFor(nameof(IsBoard))]
    [NotifyPropertyChangedFor(nameof(IsPhotosVideos))]
    [NotifyPropertyChangedFor(nameof(IsFiles))]
    [NotifyPropertyChangedFor(nameof(IsLinks))]
    [NotifyPropertyChangedFor(nameof(IsMediaStorage))]
    [NotifyPropertyChangedFor(nameof(IsMutualGroups))]
    [NotifyPropertyChangedFor(nameof(IsSearchInChat))]
    [NotifyPropertyChangedFor(nameof(HasBackButton))]
    [NotifyPropertyChangedFor(nameof(HeaderTitle))]
    public partial DetailsSubPane SubPane { get; set; } = DetailsSubPane.Overview;

    /// <summary>True when viewing the main overview pane.</summary>
    public bool IsOverview => this.SubPane == DetailsSubPane.Overview;

    /// <summary>True when viewing the <c>&lt; Members</c> sub-pane.</summary>
    public bool IsMembers => this.SubPane == DetailsSubPane.Members;

    /// <summary>True when viewing the <c>&lt; Manage group</c> sub-pane.</summary>
    public bool IsManageGroup => this.SubPane == DetailsSubPane.ManageGroup;

    /// <summary>True when viewing the <c>&lt; Board</c> sub-pane.</summary>
    public bool IsBoard => this.SubPane == DetailsSubPane.Board;

    /// <summary>True when viewing the <c>&lt; Photos/Videos</c> sub-pane.</summary>
    public bool IsPhotosVideos => this.SubPane == DetailsSubPane.PhotosVideos;

    /// <summary>True when viewing the <c>&lt; Files</c> sub-pane.</summary>
    public bool IsFiles => this.SubPane == DetailsSubPane.Files;

    /// <summary>True when viewing the <c>&lt; Links</c> sub-pane.</summary>
    public bool IsLinks => this.SubPane == DetailsSubPane.Links;

    /// <summary>True when viewing any of the media storage tabs (photos/videos, files, links).</summary>
    public bool IsMediaStorage => this.SubPane is DetailsSubPane.PhotosVideos or DetailsSubPane.Files or DetailsSubPane.Links;

    /// <summary>True when viewing the <c>&lt; Mutual groups</c> sub-pane.</summary>
    public bool IsMutualGroups => this.SubPane == DetailsSubPane.MutualGroups;

    /// <summary>True when viewing the <c>Search in chat</c> sub-pane.</summary>
    public bool IsSearchInChat => this.SubPane == DetailsSubPane.SearchInChat;

    /// <summary>True when a sub-pane back button should appear in the drawer header.</summary>
    public bool HasBackButton => this.SubPane != DetailsSubPane.Overview || _isCompactLayout();

    /// <summary>Localized header title for the right details drawer.</summary>
    public string HeaderTitle => this.SubPane switch
    {
        DetailsSubPane.Members => _loc.DetailsMembersHeaderTitle,
        DetailsSubPane.ManageGroup => _loc.DetailsManageGroupHeaderTitle,
        DetailsSubPane.Board => _loc.DetailsGroupBoardHeaderTitle,
        DetailsSubPane.PhotosVideos or DetailsSubPane.Files or DetailsSubPane.Links => _loc.DetailsMediaStorageHeaderTitle,
        DetailsSubPane.MutualGroups => _loc.DetailsMutualGroupsHeaderTitle,
        DetailsSubPane.SearchInChat => _loc.DetailsSearchChatHeaderTitle,
        DetailsSubPane.Overview or _ => _isCompactLayout()
            ? _loc.MobileDetailsInfoHeader
            : (_room.IsOmnichannelRoom
                ? _loc.OmnichannelCustomerInfoHeaderTitle
                : (_isDirectRoom() ? _loc.ConversationInfoHeaderTitle : _loc.GroupInfoHeaderTitle)),
    };

    /// <summary>True when the Group member overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsMembersExpanded { get; set; } = true;

    /// <summary>True when the Group board overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsBoardExpanded { get; set; } = true;

    /// <summary>True when the Photos/Videos overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsPhotosVideosExpanded { get; set; } = true;

    /// <summary>True when the File overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsFilesExpanded { get; set; } = true;

    /// <summary>True when the Link overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsLinksExpanded { get; set; } = true;

    /// <summary>True when the Privacy settings overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsPrivacyExpanded { get; set; } = true;

    /// <summary>True when the omnichannel customer channels card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsCustomerChannelsExpanded { get; set; } = true;

    /// <summary>True when the omnichannel Assigned Staff overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsAssigneeExpanded { get; set; } = true;

    /// <summary>True when the sales care card of a customer is expanded.</summary>
    [ObservableProperty]
    public partial bool IsCareExpanded { get; set; } = true;

    /// <summary>Called by the host after the compact-layout flag changed so the back button and header title are re-read.</summary>
    public void NotifyLayoutChanged()
    {
        this.OnPropertyChanged(nameof(this.HasBackButton));
        this.OnPropertyChanged(nameof(this.HeaderTitle));
    }

    /// <summary>
    /// Called by the host after the active-room kind or oversee mode changed: the header title is re-read, and a room
    /// without a search closes it.
    /// </summary>
    public void NotifyRoomKindChanged()
    {
        if (!this.CanSearchInChat() && this.IsSearchInChat)
        {
            this.SubPane = DetailsSubPane.Overview;
        }

        this.OpenSearchInChatCommand.NotifyCanExecuteChanged();
        this.OnPropertyChanged(nameof(this.HeaderTitle));
    }

    [RelayCommand]
    private void Back()
    {
        if (this.SubPane != DetailsSubPane.Overview)
        {
            this.SubPane = DetailsSubPane.Overview;
            return;
        }

        if (_isCompactLayout())
        {
            _setMobileDetailsOpen(false);
        }
    }

    [RelayCommand]
    private void ToggleMembers() => this.IsMembersExpanded = !this.IsMembersExpanded;

    [RelayCommand]
    private void ToggleBoard() => this.IsBoardExpanded = !this.IsBoardExpanded;

    [RelayCommand]
    private void TogglePhotosVideos() => this.IsPhotosVideosExpanded = !this.IsPhotosVideosExpanded;

    [RelayCommand]
    private void ToggleFiles() => this.IsFilesExpanded = !this.IsFilesExpanded;

    [RelayCommand]
    private void ToggleLinks() => this.IsLinksExpanded = !this.IsLinksExpanded;

    [RelayCommand]
    private void TogglePrivacy() => this.IsPrivacyExpanded = !this.IsPrivacyExpanded;

    [RelayCommand]
    private void ToggleCustomerChannels() => this.IsCustomerChannelsExpanded = !this.IsCustomerChannelsExpanded;

    [RelayCommand]
    private void ToggleAssignee() => this.IsAssigneeExpanded = !this.IsAssigneeExpanded;

    [RelayCommand]
    private void ToggleCare() => this.IsCareExpanded = !this.IsCareExpanded;

    // The server searches internal messages only, and refuses a reader who is not a member (oversee mode).
    private bool CanSearchInChat() => !_room.IsOmnichannelRoom && !_isOversee();

    [RelayCommand(CanExecute = nameof(CanSearchInChat))]
    private void OpenSearchInChat()
    {
        // Execute does not ask CanExecute by itself.
        if (!this.CanSearchInChat())
        {
            return;
        }

        _showPane();
        if (_isCompactLayout())
        {
            _setMobileDetailsOpen(true);
        }

        this.SubPane = DetailsSubPane.SearchInChat;
    }

    [RelayCommand]
    private void OpenMembers()
    {
        _showPane();
        if (_isCompactLayout())
        {
            _setMobileDetailsOpen(true);
        }

        this.SubPane = DetailsSubPane.Members;
    }

    [RelayCommand]
    private void OpenManageGroup()
    {
        if (!_canManage())
        {
            return;
        }

        _showPane();
        this.SubPane = DetailsSubPane.ManageGroup;
    }

    [RelayCommand]
    private void OpenBoard()
    {
        _showPane();
        this.SubPane = DetailsSubPane.Board;
        this.BoardOpened?.Invoke();
    }

    [RelayCommand]
    private void OpenPhotosVideos()
    {
        _showPane();
        this.SubPane = DetailsSubPane.PhotosVideos;
    }

    [RelayCommand]
    private void OpenFiles()
    {
        _showPane();
        this.SubPane = DetailsSubPane.Files;
    }

    [RelayCommand]
    private void OpenLinks()
    {
        _showPane();
        this.SubPane = DetailsSubPane.Links;
    }

    [RelayCommand]
    private void OpenMutualGroups()
    {
        _showPane();
        this.SubPane = DetailsSubPane.MutualGroups;
    }
}
