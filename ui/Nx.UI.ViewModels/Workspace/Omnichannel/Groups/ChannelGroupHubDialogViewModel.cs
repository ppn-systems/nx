// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Operations;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Groups;

/// <summary>Selectable friend entry used in the channel group hub dialog.</summary>
public sealed partial class ChannelFriendCandidateViewModel : ObservableObject
{
    internal ChannelFriendCandidateViewModel(string userId, string displayName, string subtitle)
    {
        this.UserId = userId;
        this.DisplayName = displayName;
        this.Subtitle = subtitle;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = AvatarPalette.NormalizeIndex(StringComparer.Ordinal.GetHashCode(userId));
    }

    /// <summary>Provider user identifier.</summary>
    public string UserId { get; }

    /// <summary>Friend display name.</summary>
    public string DisplayName { get; }

    /// <summary>Optional alias or masked subtitle.</summary>
    public string Subtitle { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar color index.</summary>
    public int ColorIndex { get; }

    /// <summary>Whether the friend is selected.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>One pending group invitation from the channel account's invite box.</summary>
public sealed class ChannelGroupInviteRowViewModel
{
    internal ChannelGroupInviteRowViewModel(
        string groupName,
        string inviterName,
        IRelayCommand joinCommand,
        IRelayCommand deleteCommand)
    {
        this.GroupName = groupName;
        this.InviterName = inviterName;
        this.JoinCommand = joinCommand;
        this.DeleteCommand = deleteCommand;
    }

    /// <summary>Group display name.</summary>
    public string GroupName { get; }

    /// <summary>Inviter name.</summary>
    public string InviterName { get; }

    /// <summary>Accepts and joins the invited group.</summary>
    public IRelayCommand JoinCommand { get; }

    /// <summary>Deletes or blocks the group invitation.</summary>
    public IRelayCommand DeleteCommand { get; }
}

/// <summary>
/// Unified dialog for creating a channel group from friends, adding friends to an open group,
/// joining a group by invite link, and managing the group invite box.
/// </summary>
public sealed partial class ChannelGroupHubDialogViewModel : ObservableObject, IDisposable
{
    private readonly ChannelGroupOperationAwaiter _awaiter;
    private readonly IChannelAccountWorkspaceSession _accounts;
    private readonly LocalizationService _loc;
    private readonly Func<OmnichannelPermissionSet> _permissions;
    private readonly Func<IReadOnlyList<ConversationRoomItem>> _rooms;
    private readonly List<ChannelFriendCandidateViewModel> _allFriends = [];
    private HashSet<string> _excludedUserIds = new(StringComparer.Ordinal);
    private Guid _targetRoomId;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    internal ChannelGroupHubDialogViewModel(
        IChannelToolsWorkspaceSession tools,
        IChannelAccountWorkspaceSession accounts,
        LocalizationService loc,
        TimeProvider time,
        Func<OmnichannelPermissionSet> permissions,
        Func<IReadOnlyList<ConversationRoomItem>> rooms)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(permissions);
        ArgumentNullException.ThrowIfNull(rooms);

        _awaiter = new ChannelGroupOperationAwaiter(tools, time);
        _accounts = accounts;
        _loc = loc;
        _permissions = permissions;
        _rooms = rooms;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>Available channel accounts that support group management.</summary>
    public ObservableCollection<FriendRequestAccountOption> Accounts { get; } = [];

    /// <summary>Filtered friend candidates for group creation or adding members.</summary>
    public ObservableCollection<ChannelFriendCandidateViewModel> Friends { get; } = [];

    /// <summary>Pending group invitations in the invite box.</summary>
    public ObservableCollection<ChannelGroupInviteRowViewModel> Invites { get; } = [];

    /// <summary>True when the hub button in the omnichannel conversation list is offered.</summary>
    public bool CanOpenFromList => _permissions().CanHandle && this.ReachableAccounts().Count > 0;

    /// <summary>Whether the dialog is open.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Active hub mode.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCreateMode))]
    [NotifyPropertyChangedFor(nameof(IsJoinLinkMode))]
    [NotifyPropertyChangedFor(nameof(IsInviteBoxMode))]
    [NotifyPropertyChangedFor(nameof(IsAddMembersMode))]
    [NotifyPropertyChangedFor(nameof(ShowsTabs))]
    [NotifyPropertyChangedFor(nameof(ShowsAccountChoice))]
    [NotifyPropertyChangedFor(nameof(ShowsFriendPicker))]
    [NotifyPropertyChangedFor(nameof(DialogTitle))]
    [NotifyPropertyChangedFor(nameof(SubmitButtonText))]
    public partial ChannelGroupHubMode Mode { get; set; } = ChannelGroupHubMode.CreateGroup;

    /// <summary>True on Create Group mode.</summary>
    public bool IsCreateMode => this.Mode == ChannelGroupHubMode.CreateGroup;

    /// <summary>True on Join via Link mode.</summary>
    public bool IsJoinLinkMode => this.Mode == ChannelGroupHubMode.JoinLink;

    /// <summary>True on Invite Box mode.</summary>
    public bool IsInviteBoxMode => this.Mode == ChannelGroupHubMode.InviteBox;

    /// <summary>True when adding friends into an active group.</summary>
    public bool IsAddMembersMode => this.Mode == ChannelGroupHubMode.AddMembers;

    /// <summary>True when the 3 hub tabs are shown.</summary>
    public bool ShowsTabs => !this.IsAddMembersMode;

    /// <summary>True when multiple eligible accounts exist in hub mode.</summary>
    public bool ShowsAccountChoice => !this.IsAddMembersMode && this.Accounts.Count > 1;

    /// <summary>True when the searchable friend checklist is shown.</summary>
    public bool ShowsFriendPicker => this.IsCreateMode || this.IsAddMembersMode;

    /// <summary>Dialog header title.</summary>
    public string DialogTitle => this.IsAddMembersMode ? _loc.QuickActionAddMembersLabel : _loc.ChannelGroupHubDialogTitle;

    /// <summary>Primary action button text.</summary>
    public string SubmitButtonText => this.Mode switch
    {
        ChannelGroupHubMode.AddMembers => _loc.QuickActionAddMembersLabel,
        ChannelGroupHubMode.JoinLink => _loc.ChannelGroupHubJoinButton,
        ChannelGroupHubMode.CreateGroup or ChannelGroupHubMode.InviteBox or _ => _loc.ChannelGroupHubTabCreate,
    };

    /// <summary>Selected channel account.</summary>
    [ObservableProperty]
    public partial FriendRequestAccountOption? SelectedAccount { get; set; }

    /// <summary>True while an operation is executing.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Group name input when creating a group.</summary>
    [ObservableProperty]
    public partial string GroupNameInput { get; set; } = string.Empty;

    /// <summary>Search filter over friends.</summary>
    [ObservableProperty]
    public partial string FriendSearchQuery { get; set; } = string.Empty;

    partial void OnFriendSearchQueryChanged(string value)
    {
        _ = value;
        this.ApplyFriendFilter();
    }

    /// <summary>Invite link URL input.</summary>
    [ObservableProperty]
    public partial string LinkInput { get; set; } = string.Empty;

    /// <summary>Preview text for an invite link.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLinkPreview))]
    public partial string PreviewGroupTitle { get; set; } = string.Empty;

    /// <summary>True when a link preview is loaded.</summary>
    public bool HasLinkPreview => !string.IsNullOrWhiteSpace(this.PreviewGroupTitle);

    /// <summary>Whether deleting an invitation also blocks future invites from that group.</summary>
    [ObservableProperty]
    public partial bool BlockFutureInvites { get; set; }

    /// <summary>Status or failure message.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusText))]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>True when <see cref="StatusText"/> is non-empty.</summary>
    public bool HasStatusText => !string.IsNullOrWhiteSpace(this.StatusText);

    /// <summary>Re-evaluates <see cref="CanOpenFromList"/> after rooms or permissions change.</summary>
    public void NotifyAvailabilityChanged() => this.OnPropertyChanged(nameof(this.CanOpenFromList));

    /// <summary>Opens the dialog to add friends into <paramref name="room"/>.</summary>
    public void OpenForAddMembers(ConversationRoomItem room, IReadOnlyCollection<string> existingMemberIds)
    {
        ArgumentNullException.ThrowIfNull(room);
        this.Reset();
        _targetRoomId = room.RoomId;
        _excludedUserIds = new HashSet<string>(existingMemberIds, StringComparer.Ordinal);
        this.Mode = ChannelGroupHubMode.AddMembers;
        this.IsOpen = true;
        _ = this.LoadFriendsAsync();
    }

    [RelayCommand]
    private void OpenFromList()
    {
        if (!this.CanOpenFromList || _disposed)
        {
            return;
        }

        this.Reset();
        IReadOnlyList<Guid> reachable = this.ReachableAccounts();
        for (int i = 0; i < reachable.Count; i++)
        {
            Guid accountId = reachable[i];
            string? name = _accounts.FindChannelAccountName(accountId);
            this.Accounts.Add(new FriendRequestAccountOption(
                accountId,
                string.IsNullOrWhiteSpace(name) ? accountId.ToString("N")[..8] : name));
        }

        this.SelectedAccount = this.Accounts.Count > 0 ? this.Accounts[0] : null;
        this.Mode = ChannelGroupHubMode.CreateGroup;
        this.IsOpen = true;
        _ = this.LoadFriendsAsync();
    }

    [RelayCommand]
    private void Close()
    {
        this.Reset();
        this.IsOpen = false;
    }

    [RelayCommand]
    private void ShowCreateTab()
    {
        this.Mode = ChannelGroupHubMode.CreateGroup;
        this.StatusText = string.Empty;
        if (_allFriends.Count == 0)
        {
            _ = this.LoadFriendsAsync();
        }
    }

    [RelayCommand]
    private void ShowJoinLinkTab()
    {
        this.Mode = ChannelGroupHubMode.JoinLink;
        this.StatusText = string.Empty;
    }

    [RelayCommand]
    private Task ShowInvitesTabAsync()
    {
        this.Mode = ChannelGroupHubMode.InviteBox;
        this.StatusText = string.Empty;
        return this.LoadInvitesAsync();
    }

    [RelayCommand]
    private async Task LoadFriendsAsync()
    {
        if (this.IsBusy)
        {
            return;
        }

        ChannelToolExecutionRequest? req = this.BuildScopedRequest(ChannelWorkspaceOperationKind.ListAllFriends, numberValue: 1, secondNumberValue: 100);
        if (req is null)
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolResult res = await _awaiter.ExecuteAsync(req, this.NextToken()).ConfigureAwait(true);
            _allFriends.Clear();
            if (res.Status == OpStatus.Ok && res.State == ChannelOperationState.Succeeded)
            {
                for (int i = 0; i < res.Items.Count; i++)
                {
                    ChannelToolItem item = res.Items[i];
                    if (string.IsNullOrEmpty(item.Id) || _excludedUserIds.Contains(item.Id))
                    {
                        continue;
                    }

                    string name = string.IsNullOrWhiteSpace(item.Title) ? item.Id : item.Title;
                    string sub = !string.IsNullOrWhiteSpace(item.Badge) ? item.Badge : item.Subtitle;
                    _allFriends.Add(new ChannelFriendCandidateViewModel(item.Id, name, sub));
                }

                this.ApplyFriendFilter();
            }
            else if (!string.IsNullOrWhiteSpace(res.FailureReason))
            {
                this.StatusText = res.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PreviewLinkAsync()
    {
        string link = this.LinkInput.Trim();
        if (string.IsNullOrEmpty(link) || this.IsBusy)
        {
            return;
        }

        ChannelToolExecutionRequest? req = this.BuildScopedRequest(ChannelWorkspaceOperationKind.GetGroupLinkInfo, targetId: link, numberValue: 1);
        if (req is null)
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolResult res = await _awaiter.ExecuteAsync(req, this.NextToken()).ConfigureAwait(true);
            if (res.Status == OpStatus.Ok && res.State == ChannelOperationState.Succeeded)
            {
                string title = res.Items.Count > 0 ? res.Items[0].Title : res.TextResult;
                long count = res.Items.Count > 0 ? res.Items[0].Count : res.NumberResult;
                this.PreviewGroupTitle = count > 0 ? $"{title} ({count})" : title;
            }
            else
            {
                this.StatusText = string.IsNullOrWhiteSpace(res.FailureReason) ? _loc.ChannelToolsRequestFailed : res.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task PrimarySubmitAsync()
    {
        if (this.IsBusy || this.IsInviteBoxMode)
        {
            return;
        }

        ChannelToolExecutionRequest? req = null;
        if (this.IsCreateMode)
        {
            string[] picked = [.. _allFriends.Where(static f => f.IsSelected).Select(static f => f.UserId)];
            string name = this.GroupNameInput.Trim();
            if (string.IsNullOrEmpty(name) || picked.Length == 0)
            {
                return;
            }

            req = this.BuildScopedRequest(ChannelWorkspaceOperationKind.CreateGroup, textValue: name, items: picked);
        }
        else if (this.IsAddMembersMode)
        {
            string[] picked = [.. _allFriends.Where(static f => f.IsSelected).Select(static f => f.UserId)];
            if (picked.Length == 0)
            {
                return;
            }

            req = this.BuildScopedRequest(ChannelWorkspaceOperationKind.AddUsersToGroup, items: picked);
        }
        else if (this.IsJoinLinkMode)
        {
            string link = this.LinkInput.Trim();
            if (string.IsNullOrEmpty(link))
            {
                return;
            }

            req = this.BuildScopedRequest(ChannelWorkspaceOperationKind.JoinGroupViaLink, targetId: link);
        }

        if (req is null)
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolResult res = await _awaiter.ExecuteAsync(req, this.NextToken()).ConfigureAwait(true);
            if (res.Status == OpStatus.Ok && res.State == ChannelOperationState.Succeeded)
            {
                this.Close();
            }
            else
            {
                this.StatusText = string.IsNullOrWhiteSpace(res.FailureReason) ? _loc.ChannelToolsRequestFailed : res.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        this.Reset();
    }

    private async Task LoadInvitesAsync()
    {
        if (this.IsBusy)
        {
            return;
        }

        ChannelToolExecutionRequest? req = this.BuildScopedRequest(ChannelWorkspaceOperationKind.ListGroupInviteBox, numberValue: 1, secondNumberValue: 20);
        if (req is null)
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolResult res = await _awaiter.ExecuteAsync(req, this.NextToken()).ConfigureAwait(true);
            this.Invites.Clear();
            if (res.Status == OpStatus.Ok && res.State == ChannelOperationState.Succeeded)
            {
                for (int i = 0; i < res.Items.Count; i++)
                {
                    ChannelToolItem item = res.Items[i];
                    string groupId = item.Id;
                    this.Invites.Add(new ChannelGroupInviteRowViewModel(
                        string.IsNullOrWhiteSpace(item.Title) ? groupId : item.Title,
                        item.Subtitle,
                        new AsyncRelayCommand(() => this.ActOnInviteAsync(groupId, join: true)),
                        new AsyncRelayCommand(() => this.ActOnInviteAsync(groupId, join: false))));
                }
            }
            else if (!string.IsNullOrWhiteSpace(res.FailureReason))
            {
                this.StatusText = res.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    private async Task ActOnInviteAsync(string groupId, bool join)
    {
        if (this.IsBusy || string.IsNullOrEmpty(groupId))
        {
            return;
        }

        ChannelToolExecutionRequest? req = join
            ? this.BuildScopedRequest(ChannelWorkspaceOperationKind.JoinGroupInviteBox, targetId: groupId)
            : this.BuildScopedRequest(ChannelWorkspaceOperationKind.DeleteGroupInviteBox, targetId: groupId, items: [groupId], flagValue: this.BlockFutureInvites);
        if (req is null)
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolResult res = await _awaiter.ExecuteAsync(req, this.NextToken()).ConfigureAwait(true);
            if (res.Status == OpStatus.Ok && res.State == ChannelOperationState.Succeeded)
            {
                await this.LoadInvitesAsync().ConfigureAwait(true);
            }
            else
            {
                this.StatusText = string.IsNullOrWhiteSpace(res.FailureReason) ? _loc.ChannelToolsRequestFailed : res.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    private ChannelToolExecutionRequest? BuildScopedRequest(
        ChannelWorkspaceOperationKind kind,
        string targetId = "",
        string textValue = "",
        long numberValue = 0,
        long secondNumberValue = 0,
        bool flagValue = false,
        string[]? items = null)
    {
        Guid conversationId = _targetRoomId;
        Guid accountId = conversationId == Guid.Empty ? (this.SelectedAccount?.AccountId ?? Guid.Empty) : Guid.Empty;
        if (conversationId == Guid.Empty && accountId == Guid.Empty)
        {
            return null;
        }

        return new ChannelToolExecutionRequest(
            conversationId,
            accountId,
            Guid.Empty,
            kind,
            targetId,
            string.Empty,
            textValue,
            numberValue,
            secondNumberValue,
            flagValue,
            Guid.Empty,
            items ?? []);
    }

    private IReadOnlyList<Guid> ReachableAccounts()
    {
        HashSet<Guid> seen = [];
        List<Guid> list = [];
        IReadOnlyList<ConversationRoomItem> rooms = _rooms();
        for (int i = 0; i < rooms.Count; i++)
        {
            ConversationRoomItem room = rooms[i];
            if (room.Section == WorkspaceSection.Omnichannel
                && room.ChannelAccountId != Guid.Empty
                && room.ExternalChannel is { } kind
                && ChannelCapabilitiesTable.For(kind).GroupManagement
                && seen.Add(room.ChannelAccountId))
            {
                list.Add(room.ChannelAccountId);
            }
        }

        return list;
    }

    private void ApplyFriendFilter()
    {
        FoldedQuery query = FoldedQuery.Create(this.FriendSearchQuery);
        this.Friends.Clear();
        for (int i = 0; i < _allFriends.Count; i++)
        {
            ChannelFriendCandidateViewModel friend = _allFriends[i];
            if (query.Matches(friend.DisplayName) || query.Matches(friend.Subtitle))
            {
                this.Friends.Add(friend);
            }
        }
    }

    private void Reset()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _targetRoomId = Guid.Empty;
        _excludedUserIds.Clear();
        _allFriends.Clear();
        this.Friends.Clear();
        this.Invites.Clear();
        this.Accounts.Clear();
        this.SelectedAccount = null;
        this.GroupNameInput = string.Empty;
        this.FriendSearchQuery = string.Empty;
        this.LinkInput = string.Empty;
        this.PreviewGroupTitle = string.Empty;
        this.BlockFutureInvites = false;
        this.StatusText = string.Empty;
        this.IsBusy = false;
    }

    private CancellationToken NextToken()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        return _cts.Token;
    }
}
