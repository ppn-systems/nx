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
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Core.Workspace.Omnichannel;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Groups;

/// <summary>One row in the live channel group member roster.</summary>
public sealed class ChannelGroupMemberItemViewModel
{
    internal ChannelGroupMemberItemViewModel(
        string userId,
        string displayName,
        string roleBadgeText,
        bool canPromote,
        bool canDemote,
        bool canTransferOwner,
        bool canKick,
        bool canBlock,
        IRelayCommand promoteCommand,
        IRelayCommand demoteCommand,
        IRelayCommand transferOwnerCommand,
        IRelayCommand kickCommand,
        IRelayCommand blockCommand)
    {
        this.UserId = userId;
        this.DisplayName = displayName;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = AvatarPalette.NormalizeIndex(StringComparer.Ordinal.GetHashCode(userId));
        this.RoleBadgeText = roleBadgeText;
        this.HasRoleBadge = !string.IsNullOrWhiteSpace(roleBadgeText);
        this.CanPromote = canPromote;
        this.CanDemote = canDemote;
        this.CanTransferOwner = canTransferOwner;
        this.CanKick = canKick;
        this.CanBlock = canBlock;
        this.HasActions = canPromote || canDemote || canTransferOwner || canKick || canBlock;
        this.PromoteCommand = promoteCommand;
        this.DemoteCommand = demoteCommand;
        this.TransferOwnerCommand = transferOwnerCommand;
        this.KickCommand = kickCommand;
        this.BlockCommand = blockCommand;
    }

    /// <summary>Provider user identifier (in memory only).</summary>
    public string UserId { get; }

    /// <summary>Member display name.</summary>
    public string DisplayName { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Deterministic avatar color index.</summary>
    public int ColorIndex { get; }

    /// <summary>Localized role badge label.</summary>
    public string RoleBadgeText { get; }

    /// <summary>Whether <see cref="RoleBadgeText"/> is non-empty.</summary>
    public bool HasRoleBadge { get; }

    /// <summary>Whether the connected account may promote this member to deputy.</summary>
    public bool CanPromote { get; }

    /// <summary>Whether the connected account may demote this deputy.</summary>
    public bool CanDemote { get; }

    /// <summary>Whether the connected account may transfer ownership to this member.</summary>
    public bool CanTransferOwner { get; }

    /// <summary>Whether the connected account may remove this member.</summary>
    public bool CanKick { get; }

    /// <summary>Whether the connected account may block this member.</summary>
    public bool CanBlock { get; }

    /// <summary>Whether the row action menu has at least one command.</summary>
    public bool HasActions { get; }

    /// <summary>Promotes this member to deputy.</summary>
    public IRelayCommand PromoteCommand { get; }

    /// <summary>Removes deputy status from this member.</summary>
    public IRelayCommand DemoteCommand { get; }

    /// <summary>Transfers group ownership to this member.</summary>
    public IRelayCommand TransferOwnerCommand { get; }

    /// <summary>Removes this member from the group.</summary>
    public IRelayCommand KickCommand { get; }

    /// <summary>Blocks this member from the group.</summary>
    public IRelayCommand BlockCommand { get; }
}

/// <summary>One row in the pending join request or blocked list of a channel group.</summary>
public sealed class ChannelGroupUserActionRowViewModel
{
    internal ChannelGroupUserActionRowViewModel(
        string userId,
        string displayName,
        IRelayCommand primaryCommand,
        IRelayCommand? secondaryCommand = null)
    {
        this.DisplayName = displayName;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = AvatarPalette.NormalizeIndex(StringComparer.Ordinal.GetHashCode(userId));
        this.PrimaryCommand = primaryCommand;
        this.SecondaryCommand = secondaryCommand;
    }

    /// <summary>Resolved display name or identifier.</summary>
    public string DisplayName { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar color index.</summary>
    public int ColorIndex { get; }

    /// <summary>Primary action (Approve / Unblock).</summary>
    public IRelayCommand PrimaryCommand { get; }

    /// <summary>Secondary action (Decline).</summary>
    public IRelayCommand? SecondaryCommand { get; }
}

/// <summary>Danger confirmation target for leaving or dispersing a channel group.</summary>
public enum ChannelGroupDangerKind : byte
{
    /// <summary>No confirmation open.</summary>
    None = 0,

    /// <summary>Confirm leaving the group.</summary>
    Leave = 1,

    /// <summary>Confirm dispersing the group.</summary>
    Disperse = 2,
}

/// <summary>
/// Live group roster, settings, invite link, leave/disperse, and board controller for an external channel group.
/// Member names live in memory only while the conversation and details pane are open (D17).
/// </summary>
public sealed partial class ChannelGroupViewModel : ObservableObject, IDisposable
{
    private readonly IChannelToolsWorkspaceSession _tools;
    private readonly ChannelGroupOperationAwaiter _awaiter;
    private readonly LocalizationService _loc;
    private readonly Func<bool> _isDetailsOpen;
    private readonly Func<bool> _canHandle;
    private readonly Func<string, Task>? _clipboardWriter;
    private readonly Action<ConversationRoomItem, IReadOnlyCollection<string>> _openAddMembers;
    private readonly Func<IReadOnlyList<ChannelGroupMemberItemViewModel>>? _fallbackParticipants;
    private readonly List<ChannelGroupMemberItemViewModel> _allMembers = [];
    private ConversationRoomItem? _room;
    private CancellationTokenSource? _cts;
    private bool _loaded;
    private bool _settingsLoaded;
    private bool _disposed;

    internal ChannelGroupViewModel(
        IChannelToolsWorkspaceSession tools,
        LocalizationService loc,
        TimeProvider time,
        Func<bool> isDetailsOpen,
        Func<bool> canHandle,
        Func<string, Task>? clipboardWriter,
        Action<ConversationRoomItem, IReadOnlyCollection<string>> openAddMembers,
        Func<IReadOnlyList<ChannelGroupMemberItemViewModel>>? fallbackParticipants = null)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(loc);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(isDetailsOpen);
        ArgumentNullException.ThrowIfNull(canHandle);
        ArgumentNullException.ThrowIfNull(openAddMembers);

        _tools = tools;
        _awaiter = new ChannelGroupOperationAwaiter(tools, time);
        _loc = loc;
        _isDetailsOpen = isDetailsOpen;
        _canHandle = canHandle;
        _clipboardWriter = clipboardWriter;
        _openAddMembers = openAddMembers;
        _fallbackParticipants = fallbackParticipants;
        this.Board = new ChannelGroupBoardViewModel(
            _awaiter,
            loc,
            () => _canHandle() && !this.IsAccountOffline,
            () => _room?.RoomId ?? Guid.Empty,
            () => _room?.IsGroup ?? false);

        _tools.LiveSignalReceived += this.OnLiveSignalReceived;
    }

    /// <summary>Group board, reminders, and pinned messages controller.</summary>
    public ChannelGroupBoardViewModel Board { get; }

    /// <summary>Filtered live group members.</summary>
    public ObservableCollection<ChannelGroupMemberItemViewModel> FilteredMembers { get; } = [];

    /// <summary>Pending join requests.</summary>
    public ObservableCollection<ChannelGroupUserActionRowViewModel> PendingItems { get; } = [];

    /// <summary>Blocked group members.</summary>
    public ObservableCollection<ChannelGroupUserActionRowViewModel> BlockedItems { get; } = [];

    /// <summary>Whether the active conversation supports native channel group management.</summary>
    [ObservableProperty]
    public partial bool IsSupported { get; set; }

    /// <summary>Whether the active conversation supports channel board/reminders/pins.</summary>
    [ObservableProperty]
    public partial bool HasBoard { get; set; }

    /// <summary>Whether the member may mutate group state.</summary>
    public bool CanHandle => _canHandle() && !this.IsAccountOffline;

    /// <summary>Whether a load or mutation is currently running.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCurrentTabEmpty))]
    public partial bool IsBusy { get; set; }

    /// <summary>True when the channel account is disconnected or degraded and fell back to message senders.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanHandle))]
    [NotifyPropertyChangedFor(nameof(CanAddMembers))]
    [NotifyPropertyChangedFor(nameof(CanManageSettings))]
    [NotifyPropertyChangedFor(nameof(CanDisperseGroup))]
    public partial bool IsAccountOffline { get; set; }

    /// <summary>Formatted member count shown in the overview card.</summary>
    [ObservableProperty]
    public partial string MemberCountText { get; set; } = string.Empty;

    /// <summary>Status or error line shown inside the sub-panes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatusText))]
    public partial string StatusText { get; set; } = string.Empty;

    /// <summary>Whether <see cref="StatusText"/> is non-empty.</summary>
    public bool HasStatusText => !string.IsNullOrWhiteSpace(this.StatusText);

    /// <summary>Current role of the connected channel account inside the group.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOwner))]
    [NotifyPropertyChangedFor(nameof(IsOwnerOrDeputy))]
    [NotifyPropertyChangedFor(nameof(CanAddMembers))]
    [NotifyPropertyChangedFor(nameof(CanManageSettings))]
    [NotifyPropertyChangedFor(nameof(CanDisperseGroup))]
    public partial ChannelGroupMemberRole OwnRole { get; set; } = ChannelGroupMemberRole.Member;

    /// <summary>True when the connected channel account is the group owner.</summary>
    public bool IsOwner => this.OwnRole == ChannelGroupMemberRole.Owner;

    /// <summary>True when the connected channel account is owner or deputy.</summary>
    public bool IsOwnerOrDeputy => this.OwnRole is ChannelGroupMemberRole.Owner or ChannelGroupMemberRole.Deputy;

    /// <summary>True when adding members is offered.</summary>
    public bool CanAddMembers => this.IsSupported && _canHandle() && !this.IsAccountOffline;

    /// <summary>True when group settings and link controls can be saved.</summary>
    public bool CanManageSettings => this.IsSupported && _canHandle() && !this.IsAccountOffline;

    /// <summary>True when dispersing the group is offered.</summary>
    public bool CanDisperseGroup => this.IsSupported && _canHandle() && !this.IsAccountOffline && this.IsOwner;

    /// <summary>Active tab in the members sub-pane.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMembersTab))]
    [NotifyPropertyChangedFor(nameof(IsPendingTab))]
    [NotifyPropertyChangedFor(nameof(IsBlockedTab))]
    [NotifyPropertyChangedFor(nameof(IsCurrentTabEmpty))]
    public partial ChannelGroupMemberTab SelectedMemberTab { get; set; } = ChannelGroupMemberTab.Members;

    /// <summary>True on the Members tab.</summary>
    public bool IsMembersTab => this.SelectedMemberTab == ChannelGroupMemberTab.Members;

    /// <summary>True on the Pending tab.</summary>
    public bool IsPendingTab => this.SelectedMemberTab == ChannelGroupMemberTab.Pending;

    /// <summary>True on the Blocked tab.</summary>
    public bool IsBlockedTab => this.SelectedMemberTab == ChannelGroupMemberTab.Blocked;

    /// <summary>True when the active member tab has no items and is not loading.</summary>
    public bool IsCurrentTabEmpty => !this.IsBusy && this.SelectedMemberTab switch
    {
        ChannelGroupMemberTab.Members => this.FilteredMembers.Count == 0,
        ChannelGroupMemberTab.Pending => this.PendingItems.Count == 0,
        ChannelGroupMemberTab.Blocked => this.BlockedItems.Count == 0,
        _ => true,
    };

    /// <summary>Unaccented Vietnamese search filter for the member list.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        this.ApplyFilter();
    }

    /// <summary>Group setting: lock name and avatar edits.</summary>
    [ObservableProperty]
    public partial bool SettingBlockName { get; set; }

    /// <summary>Group setting: highlight admin messages.</summary>
    [ObservableProperty]
    public partial bool SettingSignAdminMsg { get; set; }

    /// <summary>Group setting: only admins can pin, note, or create polls.</summary>
    [ObservableProperty]
    public partial bool SettingSetTopicOnly { get; set; }

    /// <summary>Group setting: allow new members to read recent history.</summary>
    [ObservableProperty]
    public partial bool SettingEnableMsgHistory { get; set; }

    /// <summary>Group setting: require approval for join requests.</summary>
    [ObservableProperty]
    public partial bool SettingJoinApproval { get; set; }

    /// <summary>Group setting: lock creating notes and reminders.</summary>
    [ObservableProperty]
    public partial bool SettingLockCreatePost { get; set; }

    /// <summary>Group setting: lock creating polls.</summary>
    [ObservableProperty]
    public partial bool SettingLockCreatePoll { get; set; }

    /// <summary>Group setting: only admins may send messages.</summary>
    [ObservableProperty]
    public partial bool SettingLockSendMsg { get; set; }

    /// <summary>Group setting: hide member list from regular members.</summary>
    [ObservableProperty]
    public partial bool SettingLockViewMember { get; set; }

    /// <summary>Active group invite link URL.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInviteLink))]
    public partial string InviteLink { get; set; } = string.Empty;

    /// <summary>True when a group invite link is present.</summary>
    public bool HasInviteLink => !string.IsNullOrWhiteSpace(this.InviteLink);

    /// <summary>Whether leaving the group should be silent.</summary>
    [ObservableProperty]
    public partial bool SilentLeave { get; set; }

    /// <summary>Pending dangerous group action awaiting confirmation.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirmingDanger))]
    [NotifyPropertyChangedFor(nameof(IsConfirmingLeave))]
    public partial ChannelGroupDangerKind PendingDangerKind { get; set; } = ChannelGroupDangerKind.None;

    /// <summary>True when leave or disperse confirmation is visible.</summary>
    public bool IsConfirmingDanger => this.PendingDangerKind != ChannelGroupDangerKind.None;

    /// <summary>True when leave confirmation is visible.</summary>
    public bool IsConfirmingLeave => this.PendingDangerKind == ChannelGroupDangerKind.Leave;

    /// <summary>Updates the active room and clears in-memory member data from any prior room.</summary>
    public void SetRoom(ConversationRoomItem? room)
    {
        if (_room?.RoomId == room?.RoomId && _room?.ExternalChannel == room?.ExternalChannel && _room?.IsGroup == room?.IsGroup)
        {
            _room = room;
            return;
        }

        this.ClearInMemory();
        _room = room;

        ChannelCapabilities? caps = room?.ExternalChannel is { } kind ? ChannelCapabilitiesTable.For(kind) : null;
        this.IsSupported = room is { Section: WorkspaceSection.Omnichannel, IsGroup: true } && caps is { GroupManagement: true };
        this.HasBoard = room is { Section: WorkspaceSection.Omnichannel }
            && caps is not null
            && ((room.IsGroup && caps.GroupBoard) || caps.RemindersAndAutoReply || caps.MessagePinsAndReceipts);
        this.MemberCountText = room is { GroupMemberCount: > 0 }
            ? _loc.Format(nameof(LocalizationService.GroupParticipantsShownOnlyFormat), room.GroupMemberCount)
            : _loc.SectionGroupMemberTitle;
        this.OnPropertyChanged(nameof(this.CanHandle));
        this.OnPropertyChanged(nameof(this.CanAddMembers));
        this.OnPropertyChanged(nameof(this.CanManageSettings));
        this.OnPropertyChanged(nameof(this.CanDisperseGroup));

        if (this.IsSupported && _isDetailsOpen())
        {
            _ = this.EnsureMembersLoadedAsync();
        }
    }

    /// <summary>Called when the details pane opens or closes: loads on open and drops member names on close (D17).</summary>
    public void NotifyDetailsOpenChanged()
    {
        if (!_isDetailsOpen())
        {
            this.ClearInMemory();
            return;
        }

        if (this.IsSupported && !_loaded)
        {
            _ = this.EnsureMembersLoadedAsync();
        }
    }

    /// <summary>Ensures live group info and members are loaded when opening the members sub-pane.</summary>
    public Task EnsureMembersLoadedAsync()
        => this.IsSupported && !_loaded ? this.ReloadMembersAndInfoAsync() : Task.CompletedTask;

    /// <summary>Ensures group settings and invite link are loaded when opening the manage-group sub-pane.</summary>
    public Task EnsureManageLoadedAsync()
        => this.IsSupported && !_settingsLoaded ? this.LoadManageStateAsync() : Task.CompletedTask;

    /// <summary>Ensures board items are loaded when opening the board sub-pane.</summary>
    public Task EnsureBoardLoadedAsync()
        => this.HasBoard ? this.Board.LoadAsync() : Task.CompletedTask;

    /// <summary>Updates local offline fallback members if the account is currently offline.</summary>
    public void ApplyOfflineFallback(IReadOnlyList<GroupParticipantItemViewModel> participants)
    {
        ArgumentNullException.ThrowIfNull(participants);
        if (!this.IsAccountOffline || !this.IsSupported)
        {
            return;
        }

        this.PopulateFallback(participants);
    }

    /// <summary>Refreshes localized count and role strings after a locale switch.</summary>
    public void RefreshLocalizedText()
    {
        if (_room is not null)
        {
            int count = _allMembers.Count > 0 ? Math.Max(_allMembers.Count, _room.GroupMemberCount) : _room.GroupMemberCount;
            this.MemberCountText = count > 0
                ? _loc.Format(nameof(LocalizationService.GroupParticipantsShownOnlyFormat), count)
                : _loc.SectionGroupMemberTitle;
        }
    }

    [RelayCommand]
    private void SelectMembersTab() => this.SelectedMemberTab = ChannelGroupMemberTab.Members;

    [RelayCommand]
    private async Task SelectPendingTabAsync()
    {
        this.SelectedMemberTab = ChannelGroupMemberTab.Pending;
        await this.LoadPendingAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task SelectBlockedTabAsync()
    {
        this.SelectedMemberTab = ChannelGroupMemberTab.Blocked;
        await this.LoadBlockedAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private Task RefreshMembersAsync()
        => this.SelectedMemberTab switch
        {
            ChannelGroupMemberTab.Pending => this.LoadPendingAsync(),
            ChannelGroupMemberTab.Blocked => this.LoadBlockedAsync(),
            ChannelGroupMemberTab.Members or _ => this.ReloadMembersAndInfoAsync(),
        };

    [RelayCommand]
    private void OpenAddMembers()
    {
        if (_room is null || !this.CanAddMembers)
        {
            return;
        }

        _openAddMembers(_room, [.. _allMembers.Select(static m => m.UserId)]);
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (_room is null || !this.CanManageSettings || this.IsBusy)
        {
            return;
        }

        long mask = new ChannelGroupSettings(
            this.SettingBlockName,
            this.SettingSignAdminMsg,
            this.SettingSetTopicOnly,
            this.SettingEnableMsgHistory,
            this.SettingJoinApproval,
            this.SettingLockCreatePost,
            this.SettingLockCreatePoll,
            this.SettingLockSendMsg,
            this.SettingLockViewMember).ToMask();

        await this.RunMutationAsync(
            ChannelWorkspaceOperationKind.UpdateGroupSettings,
            numberValue: mask,
            afterSuccess: this.LoadManageStateAsync).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task EnableLinkAsync()
        => this.RunManageLinkAsync(ChannelWorkspaceOperationKind.EnableGroupLink);

    [RelayCommand]
    private Task DisableLinkAsync()
        => this.RunManageLinkAsync(ChannelWorkspaceOperationKind.DisableGroupLink);

    [RelayCommand]
    private Task CopyLinkAsync()
        => string.IsNullOrWhiteSpace(this.InviteLink) || _clipboardWriter is null
            ? Task.CompletedTask
            : _clipboardWriter(this.InviteLink);

    [RelayCommand]
    private void AskLeave()
    {
        if (this.CanHandle)
        {
            this.PendingDangerKind = ChannelGroupDangerKind.Leave;
        }
    }

    [RelayCommand]
    private void AskDisperse()
    {
        if (this.CanDisperseGroup)
        {
            this.PendingDangerKind = ChannelGroupDangerKind.Disperse;
        }
    }

    [RelayCommand]
    private void CancelDanger() => this.PendingDangerKind = ChannelGroupDangerKind.None;

    [RelayCommand]
    private async Task ConfirmDangerAsync()
    {
        ChannelGroupDangerKind kind = this.PendingDangerKind;
        if (kind == ChannelGroupDangerKind.None || _room is null || this.IsBusy)
        {
            return;
        }

        this.PendingDangerKind = ChannelGroupDangerKind.None;
        ChannelWorkspaceOperationKind op = kind == ChannelGroupDangerKind.Disperse
            ? ChannelWorkspaceOperationKind.DisperseGroup
            : (this.SilentLeave ? ChannelWorkspaceOperationKind.LeaveGroupSilently : ChannelWorkspaceOperationKind.LeaveGroup);
        await this.RunMutationAsync(op, flagValue: this.SilentLeave).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tools.LiveSignalReceived -= this.OnLiveSignalReceived;
        this.Board.Dispose();
        this.ClearInMemory();
    }

    private void OnLiveSignalReceived(ChannelToolLiveSignal signal)
    {
        if (signal.Kind == ChannelLiveSignalKind.GroupChanged
            && _room is { } room
            && signal.ConversationId == room.RoomId
            && this.IsSupported
            && _isDetailsOpen())
        {
            _ = this.ReloadMembersAndInfoAsync();
        }
    }

    private async Task ReloadMembersAndInfoAsync()
    {
        if (_room is not { } room || !this.IsSupported)
        {
            return;
        }

        Guid roomId = room.RoomId;
        CancellationToken ct = this.NextToken();
        this.IsBusy = true;
        this.StatusText = string.Empty;
        this.OnPropertyChanged(nameof(this.IsCurrentTabEmpty));
        try
        {
            ChannelToolResult info = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, ChannelWorkspaceOperationKind.GetGroupInfo, string.Empty, string.Empty, string.Empty, 0, 0, false, Guid.Empty, []),
                ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || _room?.RoomId != roomId)
            {
                return;
            }

            if (info.Status == OpStatus.Conflict || (info.Status == OpStatus.Ok && info.State == ChannelOperationState.Failed && info.FailureReason is "account_not_active" or "listener_unavailable"))
            {
                this.EnterOfflineFallback();
                return;
            }

            if (info.Status == OpStatus.Ok && info.State == ChannelOperationState.Succeeded && info.Items.Count > 0)
            {
                this.ApplyGroupInfo(info.Items[0], info.NumberResult);
            }

            ChannelToolResult roster = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, ChannelWorkspaceOperationKind.ListGroupMembers, string.Empty, string.Empty, string.Empty, 0, 0, false, Guid.Empty, []),
                ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || _room?.RoomId != roomId)
            {
                return;
            }

            if (roster.Status == OpStatus.Conflict || (roster.Status == OpStatus.Ok && roster.State == ChannelOperationState.Failed && roster.FailureReason is "account_not_active" or "listener_unavailable"))
            {
                this.EnterOfflineFallback();
                return;
            }

            this.IsAccountOffline = false;
            _loaded = true;
            if (roster.Status == OpStatus.Ok && roster.State == ChannelOperationState.Succeeded)
            {
                this.ApplyRoster(roster.Items);
            }
            else if (!string.IsNullOrWhiteSpace(roster.FailureReason))
            {
                this.StatusText = roster.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
            this.OnPropertyChanged(nameof(this.IsCurrentTabEmpty));
        }
    }

    private async Task LoadManageStateAsync()
    {
        if (_room is not { } room || !this.IsSupported)
        {
            return;
        }

        Guid roomId = room.RoomId;
        CancellationToken ct = this.NextToken();
        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolResult info = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, ChannelWorkspaceOperationKind.GetGroupInfo, string.Empty, string.Empty, string.Empty, 0, 0, false, Guid.Empty, []),
                ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _room?.RoomId != roomId)
            {
                return;
            }

            if (info.Status == OpStatus.Conflict)
            {
                this.EnterOfflineFallback();
                return;
            }

            if (info.Status == OpStatus.Ok && info.State == ChannelOperationState.Succeeded && info.Items.Count > 0)
            {
                this.ApplyGroupInfo(info.Items[0], info.NumberResult);
            }

            ChannelToolResult link = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, ChannelWorkspaceOperationKind.GetGroupLinkDetail, string.Empty, string.Empty, string.Empty, 0, 0, false, Guid.Empty, []),
                ct).ConfigureAwait(true);
            if (ct.IsCancellationRequested || _room?.RoomId != roomId)
            {
                return;
            }

            if (link.Status == OpStatus.Ok && link.State == ChannelOperationState.Succeeded)
            {
                this.ApplyLinkResult(link);
            }

            _settingsLoaded = true;
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    private async Task LoadPendingAsync()
    {
        if (_room is not { } room || !this.IsSupported)
        {
            return;
        }

        Guid roomId = room.RoomId;
        CancellationToken ct = this.NextToken();
        this.IsBusy = true;
        this.StatusText = string.Empty;
        this.OnPropertyChanged(nameof(this.IsCurrentTabEmpty));
        try
        {
            ChannelToolResult res = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, ChannelWorkspaceOperationKind.ListPendingGroupMembers, string.Empty, string.Empty, string.Empty, 0, 0, false, Guid.Empty, []),
                ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || _room?.RoomId != roomId)
            {
                return;
            }

            this.PendingItems.Clear();
            if (res.Status == OpStatus.Ok && res.State == ChannelOperationState.Succeeded)
            {
                bool allow = this.IsOwnerOrDeputy && _canHandle();
                for (int i = 0; i < res.Items.Count; i++)
                {
                    ChannelToolItem item = res.Items[i];
                    string uid = item.Id;
                    this.PendingItems.Add(new ChannelGroupUserActionRowViewModel(
                        uid,
                        string.IsNullOrWhiteSpace(item.Title) ? uid : item.Title,
                        new AsyncRelayCommand(() => this.ReviewJoinAsync(uid, true), () => allow),
                        new AsyncRelayCommand(() => this.ReviewJoinAsync(uid, false), () => allow)));
                }
            }
        }
        finally
        {
            this.IsBusy = false;
            this.OnPropertyChanged(nameof(this.IsCurrentTabEmpty));
        }
    }

    private async Task LoadBlockedAsync()
    {
        if (_room is not { } room || !this.IsSupported)
        {
            return;
        }

        Guid roomId = room.RoomId;
        CancellationToken ct = this.NextToken();
        this.IsBusy = true;
        this.StatusText = string.Empty;
        this.OnPropertyChanged(nameof(this.IsCurrentTabEmpty));
        try
        {
            ChannelToolResult res = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(roomId, Guid.Empty, Guid.Empty, ChannelWorkspaceOperationKind.ListGroupBlockedMembers, string.Empty, string.Empty, string.Empty, 1, 50, false, Guid.Empty, []),
                ct).ConfigureAwait(true);

            if (ct.IsCancellationRequested || _room?.RoomId != roomId)
            {
                return;
            }

            this.BlockedItems.Clear();
            if (res.Status == OpStatus.Ok && res.State == ChannelOperationState.Succeeded)
            {
                bool allow = this.IsOwnerOrDeputy && _canHandle();
                for (int i = 0; i < res.Items.Count; i++)
                {
                    ChannelToolItem item = res.Items[i];
                    string uid = item.Id;
                    this.BlockedItems.Add(new ChannelGroupUserActionRowViewModel(
                        uid,
                        string.IsNullOrWhiteSpace(item.Title) ? uid : item.Title,
                        new AsyncRelayCommand(() => this.UnblockMemberAsync(uid), () => allow)));
                }
            }
        }
        finally
        {
            this.IsBusy = false;
            this.OnPropertyChanged(nameof(this.IsCurrentTabEmpty));
        }
    }

    private Task ReviewJoinAsync(string uid, bool approve)
        => this.RunMutationAsync(
            ChannelWorkspaceOperationKind.ReviewJoinRequests,
            targetId: uid,
            items: [uid],
            flagValue: approve,
            afterSuccess: this.LoadPendingAsync);

    private Task UnblockMemberAsync(string uid)
        => this.RunMutationAsync(
            ChannelWorkspaceOperationKind.RemoveGroupBlockedMembers,
            targetId: uid,
            items: [uid],
            afterSuccess: this.LoadBlockedAsync);

    private async Task RunManageLinkAsync(ChannelWorkspaceOperationKind kind)
    {
        if (_room is not { } room || !this.CanManageSettings || this.IsBusy)
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolResult result = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(room.RoomId, Guid.Empty, Guid.Empty, kind, string.Empty, string.Empty, string.Empty, 0, 0, false, Guid.Empty, []),
                this.NextToken()).ConfigureAwait(true);

            if (result.Status == OpStatus.Ok && result.State == ChannelOperationState.Succeeded)
            {
                if (kind == ChannelWorkspaceOperationKind.DisableGroupLink)
                {
                    this.InviteLink = string.Empty;
                }
                else
                {
                    this.ApplyLinkResult(result);
                }
            }
            else
            {
                this.StatusText = string.IsNullOrWhiteSpace(result.FailureReason)
                    ? _loc.ChannelToolsRequestFailed
                    : result.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    private async Task RunMutationAsync(
        ChannelWorkspaceOperationKind kind,
        string targetId = "",
        long numberValue = 0,
        bool flagValue = false,
        string[]? items = null,
        Func<Task>? afterSuccess = null)
    {
        if (_room is not { } room || !_canHandle() || this.IsBusy)
        {
            return;
        }

        this.IsBusy = true;
        this.StatusText = string.Empty;
        try
        {
            ChannelToolResult result = await _awaiter.ExecuteAsync(
                new ChannelToolExecutionRequest(room.RoomId, Guid.Empty, Guid.Empty, kind, targetId, string.Empty, string.Empty, numberValue, 0, flagValue, Guid.Empty, items ?? []),
                this.NextToken()).ConfigureAwait(true);

            if (result.Status == OpStatus.Ok && result.State == ChannelOperationState.Succeeded)
            {
                if (afterSuccess is not null)
                {
                    await afterSuccess().ConfigureAwait(true);
                }
            }
            else
            {
                this.StatusText = string.IsNullOrWhiteSpace(result.FailureReason)
                    ? _loc.ChannelToolsRequestFailed
                    : result.FailureReason;
            }
        }
        finally
        {
            this.IsBusy = false;
        }
    }

    private void ApplyGroupInfo(ChannelToolItem info, long fallbackMask)
    {
        this.OwnRole = info.Badge switch
        {
            nameof(ChannelGroupMemberRole.Owner) => ChannelGroupMemberRole.Owner,
            nameof(ChannelGroupMemberRole.Deputy) => ChannelGroupMemberRole.Deputy,
            _ => ChannelGroupMemberRole.Member,
        };

        if (info.Count > 0)
        {
            this.MemberCountText = _loc.Format(nameof(LocalizationService.GroupParticipantsShownOnlyFormat), info.Count);
        }

        long mask = info.TimestampUnixMs != 0 ? info.TimestampUnixMs : fallbackMask;
        ChannelGroupSettings settings = ChannelGroupSettings.FromMask(mask);
        this.SettingBlockName = settings.BlockName;
        this.SettingSignAdminMsg = settings.SignAdminMsg;
        this.SettingSetTopicOnly = settings.SetTopicOnly;
        this.SettingEnableMsgHistory = settings.EnableMsgHistory;
        this.SettingJoinApproval = settings.JoinApproval;
        this.SettingLockCreatePost = settings.LockCreatePost;
        this.SettingLockCreatePoll = settings.LockCreatePoll;
        this.SettingLockSendMsg = settings.LockSendMsg;
        this.SettingLockViewMember = settings.LockViewMember;
    }

    private void ApplyLinkResult(ChannelToolResult link)
    {
        if (link.Items.Count > 0)
        {
            this.InviteLink = link.Items[0].Title;
        }
        else
        {
            this.InviteLink = link.TextResult;
        }
    }

    private void ApplyRoster(IReadOnlyList<ChannelToolItem> items)
    {
        _allMembers.Clear();
        bool canHandle = _canHandle();
        bool isOwner = this.IsOwner;
        bool isAdmin = this.IsOwnerOrDeputy;

        for (int i = 0; i < items.Count; i++)
        {
            ChannelToolItem item = items[i];
            ChannelGroupMemberRole role = item.Badge switch
            {
                nameof(ChannelGroupMemberRole.Owner) => ChannelGroupMemberRole.Owner,
                nameof(ChannelGroupMemberRole.Deputy) => ChannelGroupMemberRole.Deputy,
                _ => ChannelGroupMemberRole.Member,
            };

            string badge = role switch
            {
                ChannelGroupMemberRole.Owner => _loc.ChannelGroupRoleOwner,
                ChannelGroupMemberRole.Deputy => _loc.ChannelGroupRoleDeputy,
                ChannelGroupMemberRole.Member or _ => string.Empty,
            };

            bool isSelf = item.Enabled;
            bool canPromote = canHandle && isOwner && !isSelf && role == ChannelGroupMemberRole.Member;
            bool canDemote = canHandle && isOwner && !isSelf && role == ChannelGroupMemberRole.Deputy;
            bool canTransferOwner = canHandle && isOwner && !isSelf;
            bool canKick = canHandle && isAdmin && !isSelf && role != ChannelGroupMemberRole.Owner;
            bool canBlock = canHandle && isAdmin && !isSelf && role != ChannelGroupMemberRole.Owner;
            string uid = item.Id;
            _allMembers.Add(new ChannelGroupMemberItemViewModel(
                uid,
                string.IsNullOrWhiteSpace(item.Title) ? uid : item.Title,
                badge,
                canPromote,
                canDemote,
                canTransferOwner,
                canKick,
                canBlock,
                new AsyncRelayCommand(() => this.RunMutationAsync(ChannelWorkspaceOperationKind.PromoteGroupAdmin, targetId: uid, afterSuccess: this.ReloadMembersAndInfoAsync)),
                new AsyncRelayCommand(() => this.RunMutationAsync(ChannelWorkspaceOperationKind.RemoveGroupDeputy, targetId: uid, items: [uid], afterSuccess: this.ReloadMembersAndInfoAsync)),
                new AsyncRelayCommand(() => this.RunMutationAsync(ChannelWorkspaceOperationKind.ChangeGroupOwner, targetId: uid, afterSuccess: this.ReloadMembersAndInfoAsync)),
                new AsyncRelayCommand(() => this.RunMutationAsync(ChannelWorkspaceOperationKind.KickGroupMember, targetId: uid, afterSuccess: this.ReloadMembersAndInfoAsync)),
                new AsyncRelayCommand(() => this.RunMutationAsync(ChannelWorkspaceOperationKind.AddGroupBlockedMembers, targetId: uid, items: [uid], afterSuccess: this.ReloadMembersAndInfoAsync))));
        }

        if (_allMembers.Count > 0)
        {
            int count = _room is { GroupMemberCount: > 0 } ? Math.Max(_room.GroupMemberCount, _allMembers.Count) : _allMembers.Count;
            this.MemberCountText = _loc.Format(nameof(LocalizationService.GroupParticipantsShownOnlyFormat), count);
        }

        this.ApplyFilter();
    }

    private void EnterOfflineFallback()
    {
        this.IsAccountOffline = true;
        _loaded = true;
        if (_fallbackParticipants is not null)
        {
            _allMembers.Clear();
            IReadOnlyList<ChannelGroupMemberItemViewModel> fallback = _fallbackParticipants();
            for (int i = 0; i < fallback.Count; i++)
            {
                _allMembers.Add(fallback[i]);
            }

            this.ApplyFilter();
        }
    }

    private void PopulateFallback(IReadOnlyList<GroupParticipantItemViewModel> participants)
    {
        _allMembers.Clear();
        for (int i = 0; i < participants.Count; i++)
        {
            GroupParticipantItemViewModel p = participants[i];
            _allMembers.Add(new ChannelGroupMemberItemViewModel(
                $"fallback-{i}",
                p.DisplayName,
                string.Empty,
                false,
                false,
                false,
                false,
                false,
                new RelayCommand(static () => { }),
                new RelayCommand(static () => { }),
                new RelayCommand(static () => { }),
                new RelayCommand(static () => { }),
                new RelayCommand(static () => { })));
        }

        this.ApplyFilter();
    }

    private void ApplyFilter()
    {
        FoldedQuery query = FoldedQuery.Create(this.SearchQuery);
        this.FilteredMembers.Clear();
        for (int i = 0; i < _allMembers.Count; i++)
        {
            ChannelGroupMemberItemViewModel member = _allMembers[i];
            if (query.Matches(member.DisplayName))
            {
                this.FilteredMembers.Add(member);
            }
        }

        this.OnPropertyChanged(nameof(this.IsCurrentTabEmpty));
    }

    private void ClearInMemory()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _loaded = false;
        _settingsLoaded = false;
        _allMembers.Clear();
        this.FilteredMembers.Clear();
        this.PendingItems.Clear();
        this.BlockedItems.Clear();
        this.Board.Clear();
        this.SearchQuery = string.Empty;
        this.StatusText = string.Empty;
        this.InviteLink = string.Empty;
        this.IsAccountOffline = false;
        this.OwnRole = ChannelGroupMemberRole.Member;
        this.PendingDangerKind = ChannelGroupDangerKind.None;
        this.IsBusy = false;
        this.OnPropertyChanged(nameof(this.IsCurrentTabEmpty));
    }

    private CancellationToken NextToken()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        return _cts.Token;
    }
}
