// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private readonly List<ConversationMemberItem> _omnichannelDirectoryCache = [];
    private OmnichannelPermissionSet _channelPermissions = OmnichannelPermissionSet.Empty;
    private Guid _editingQuickReplyId;
    private QuickReplyScope _editingQuickReplyScope = QuickReplyScope.Personal;

    private enum OmnichannelErrorKind
    {
        General,
        QuickReply,
        Tag,
        Contact,
    }

    /// <summary>Assigned colleagues displayed in the omnichannel details drawer.</summary>
    public ObservableRangeList<OmnichannelAssignedAgentItemViewModel> OmnichannelAssignedAgents { get; } = [];

    /// <summary>Multi-select colleague candidates for assigning an omnichannel conversation.</summary>
    public ObservableRangeList<OmnichannelAssigneeOptionViewModel> OmnichannelAssigneeCandidates { get; } = [];

    /// <summary>All quick-reply cards managed from the composer toolbar flyout.</summary>
    public ObservableRangeList<QuickReplyEntryViewModel> QuickReplyEntries { get; } = [];

    /// <summary>Quick-reply cards filtered by <see cref="QuickReplySearchQuery"/>.</summary>
    public ObservableRangeList<QuickReplyEntryViewModel> FilteredQuickReplyEntries { get; } = [];

    /// <summary>Search filter inside the omnichannel agent assignment flyout.</summary>
    [ObservableProperty]
    public partial string AssigneeSearchQuery { get; set; } = string.Empty;

    /// <summary>True immediately after copying the customer contact handle.</summary>
    [ObservableProperty]
    public partial bool IsCustomerHandleCopied { get; set; }

    /// <summary>True while inline editing the omnichannel customer display name and handle.</summary>
    [ObservableProperty]
    public partial bool IsEditingCustomerInfo { get; set; }

    /// <summary>Inline customer display name input.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveCustomerInfo))]
    public partial string EditCustomerNameInput { get; set; } = string.Empty;

    /// <summary>Inline customer contact handle input.</summary>
    [ObservableProperty]
    public partial string EditCustomerHandleInput { get; set; } = string.Empty;

    /// <summary>Search filter inside the composer toolbar quick-reply flyout.</summary>
    [ObservableProperty]
    public partial string QuickReplySearchQuery { get; set; } = string.Empty;

    /// <summary>True when the inline quick-reply create/edit form is open.</summary>
    [ObservableProperty]
    public partial bool IsQuickReplyEditorOpen { get; set; }

    /// <summary>True when the omnichannel Merged Profile overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsMergedProfileSectionExpanded { get; set; } = true;

    /// <summary>True when the omnichannel Assigned Staff overview card is expanded.</summary>
    [ObservableProperty]
    public partial bool IsAssigneeSectionExpanded { get; set; } = true;

    /// <summary>Quick-reply shortcut input (e.g. <c>/schedule</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial string QuickReplyShortcutInput { get; set; } = string.Empty;

    /// <summary>Quick-reply short title input.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial string QuickReplyTitleInput { get; set; } = string.Empty;

    /// <summary>Quick-reply message content input.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial string QuickReplyContentInput { get; set; } = string.Empty;

    /// <summary>Neutral localized error of the last failed omnichannel action; empty when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOmnichannelError))]
    public partial string OmnichannelErrorText { get; set; } = string.Empty;

    /// <summary>True when <see cref="OmnichannelErrorText"/> is non-empty.</summary>
    public bool HasOmnichannelError => !string.IsNullOrEmpty(this.OmnichannelErrorText);

    /// <summary>True when the quick-reply being created is shared with the organization.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial bool IsQuickReplyShared { get; set; }

    /// <summary>True when the quick-reply editor is changing an existing reply (its scope is then read-only).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowQuickReplyScopeToggle))]
    [NotifyPropertyChangedFor(nameof(CanSaveQuickReply))]
    public partial bool IsEditingExistingQuickReply { get; set; }

    /// <summary>True when the member may tag and edit conversations (handle permission).</summary>
    public bool CanHandleOmnichannel => _channelPermissions.CanHandle;

    /// <summary>True when the member may manage the organization tag catalog.</summary>
    public bool CanAssignOmnichannel => _channelPermissions.CanAssign;

    /// <summary>True when the member may manage organization-shared quick replies.</summary>
    public bool CanManageSharedQuickReplies => _channelPermissions.CanManageSharedQuickReplies;

    /// <summary>True when the member may edit the customer name and phone.</summary>
    public bool CanEditCustomerInfo => _channelPermissions.CanHandle;

    /// <summary>True when the "shared with organization" scope toggle is offered in the quick-reply editor.</summary>
    public bool ShowQuickReplyScopeToggle => this.CanManageSharedQuickReplies && !this.IsEditingExistingQuickReply;

    /// <summary>Localized open/pending/resolved state of the active omnichannel room, or empty.</summary>
    public string ActiveOmnichannelStateText
    {
        get
        {
            ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
            if (room is null || room.Section != WorkspaceSection.Omnichannel)
            {
                return string.Empty;
            }

            return room.ChannelState switch
            {
                ConversationState.Open => _loc.OmnichannelStatusOpen,
                ConversationState.Pending => _loc.OmnichannelStatusPending,
                ConversationState.Resolved => _loc.OmnichannelStatusResolved,
                _ => string.Empty,
            };
        }
    }

    /// <summary>True when at least one agent is currently assigned to the active omnichannel room.</summary>
    public bool HasDetailsAssignee => this.OmnichannelAssignedAgents.Count > 0;

    /// <summary>
    /// True when the signed-in member may assign the active omnichannel room: holds the assign permission or is the
    /// appointed manager of the room's channel account. Only hides controls; the server stays the authority.
    /// </summary>
    public bool CanAssignActiveOmnichannelRoom
    {
        get
        {
            if (!this.IsOmnichannelRoom)
            {
                return false;
            }

            ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
            return room is not null
                && (this.CanAssignOmnichannel || _session.IsChannelAccountManager(room.ChannelAccountId));
        }
    }

    /// <summary>True when the signed-in agent may assign the room and is not yet among its assignees.</summary>
    public bool CanAssignOmnichannelToSelf
    {
        get
        {
            if (!this.CanAssignActiveOmnichannelRoom)
            {
                return false;
            }

            ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
            return room is not null && !ContainsGuid(room.AssigneeMemberIds, this.Account.MemberId);
        }
    }

    /// <summary>True when the inline customer info editor can be saved.</summary>
    public bool CanSaveCustomerInfo
        => this.CanEditCustomerInfo && !string.IsNullOrWhiteSpace(this.EditCustomerNameInput);

    /// <summary>True when <see cref="FilteredQuickReplyEntries"/> contains at least one item.</summary>
    public bool HasFilteredQuickReplies => this.FilteredQuickReplyEntries.Count > 0;

    /// <summary>True when the inline quick-reply editor has valid shortcut, title, and content.</summary>
    public bool CanSaveQuickReply
        => this.CanHandleOmnichannel
            && this.CanWriteQuickReplyScope(this.IsEditingExistingQuickReply ? _editingQuickReplyScope : this.PendingQuickReplyScope)
            && !string.IsNullOrWhiteSpace(this.QuickReplyShortcutInput)
            && !string.IsNullOrWhiteSpace(this.QuickReplyTitleInput)
            && !string.IsNullOrWhiteSpace(this.QuickReplyContentInput);

    private QuickReplyScope PendingQuickReplyScope
        => this.IsQuickReplyShared && this.CanManageSharedQuickReplies ? QuickReplyScope.Organization : QuickReplyScope.Personal;

    partial void OnEditCustomerNameInputChanged(string value)
    {
        _ = value;
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
    }

    partial void OnQuickReplyShortcutInputChanged(string value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnQuickReplyTitleInputChanged(string value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnQuickReplyContentInputChanged(string value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnIsQuickReplySharedChanged(bool value) => this.NotifySaveQuickReplyChanged(value);

    partial void OnIsEditingExistingQuickReplyChanged(bool value) => this.NotifySaveQuickReplyChanged(value);

    private void NotifySaveQuickReplyChanged(object? changed)
    {
        _ = changed;
        this.SaveQuickReplyCommand.NotifyCanExecuteChanged();
    }

    private bool CanWriteQuickReplyScope(QuickReplyScope scope)
        => scope == QuickReplyScope.Organization ? this.CanManageSharedQuickReplies : this.CanHandleOmnichannel;

    partial void OnAssigneeSearchQueryChanged(string value)
    {
        _ = value;
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        this.RebuildAssigneeCandidates(room?.AssigneeMemberIds ?? []);
    }

    partial void OnQuickReplySearchQueryChanged(string value)
    {
        _ = value;
        this.FilterQuickReplyEntries();
    }

    [RelayCommand]
    private void ToggleMergedProfileSection()
        => this.IsMergedProfileSectionExpanded = !this.IsMergedProfileSectionExpanded;

    [RelayCommand]
    private void ToggleAssigneeSection()
        => this.IsAssigneeSectionExpanded = !this.IsAssigneeSectionExpanded;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AssignOmnichannelToMeAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanAssignActiveOmnichannelRoom)
        {
            return;
        }

        if (ContainsGuid(room.AssigneeMemberIds, this.Account.MemberId))
        {
            return;
        }

        List<Guid> nextIds = [.. room.AssigneeMemberIds, this.Account.MemberId];
        await this.ApplyOmnichannelAssigneesAsync(room, nextIds).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task UnassignAllOmnichannelAgentsAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanAssignActiveOmnichannelRoom)
        {
            return;
        }

        await this.ApplyOmnichannelAssigneesAsync(room, []).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CopyCustomerHandleAsync()
    {
        if (string.IsNullOrWhiteSpace(this.DetailsCustomerHandle) || _clipboardTextWriter is null)
        {
            return;
        }

        await _clipboardTextWriter(this.DetailsCustomerHandle).ConfigureAwait(true);
        this.IsCustomerHandleCopied = true;
    }

    [RelayCommand]
    private void BeginEditCustomerInfo()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanEditCustomerInfo)
        {
            return;
        }

        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.Overview;
        this.EditCustomerNameInput = room.Title;
        this.EditCustomerHandleInput = room.CustomerHandle;
        this.OmnichannelErrorText = string.Empty;
        this.IsEditingCustomerInfo = true;
    }

    [RelayCommand]
    private void CancelEditCustomerInfo()
    {
        this.OmnichannelErrorText = string.Empty;
        this.IsEditingCustomerInfo = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanSaveCustomerInfo))]
    private async Task SaveCustomerInfoAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || !this.CanSaveCustomerInfo)
        {
            return;
        }

        string nextName = this.EditCustomerNameInput.Trim();
        string nextPhone = (this.EditCustomerHandleInput ?? string.Empty).Trim();
        string previousTitle = this.ActiveRoomTitle;
        string previousInitials = this.ActiveRoomInitials;
        string previousHandle = this.DetailsCustomerHandle;

        // Optimistic: header, cache and details show the new values while the server call is in flight.
        this.OmnichannelErrorText = string.Empty;
        _cache.UpdateRoom(room with { Title = nextName, CustomerHandle = nextPhone });
        this.ActiveRoomTitle = nextName;
        this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(nextName);
        this.DetailsCustomerHandle = nextPhone;
        this.RefreshConversationList();

        OpStatus status = await _session
            .UpdateOmnichannelCustomerInfoAsync(room.RoomId, nextName, nextPhone)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            this.IsEditingCustomerInfo = false;
            this.IsCustomerHandleCopied = false;
            return;
        }

        _cache.UpdateRoom(room);
        this.ActiveRoomTitle = previousTitle;
        this.ActiveRoomInitials = previousInitials;
        this.DetailsCustomerHandle = previousHandle;
        this.RefreshConversationList();
        this.FailOmnichannelAction(status, OmnichannelErrorKind.Contact);
    }

    [RelayCommand]
    private void OpenNewQuickReplyEditor()
    {
        if (!this.CanHandleOmnichannel)
        {
            return;
        }

        _editingQuickReplyId = Guid.Empty;
        _editingQuickReplyScope = QuickReplyScope.Personal;
        this.IsEditingExistingQuickReply = false;
        this.IsQuickReplyShared = false;
        this.OmnichannelErrorText = string.Empty;
        this.QuickReplyShortcutInput = string.Empty;
        this.QuickReplyTitleInput = string.Empty;
        this.QuickReplyContentInput = string.Empty;
        this.IsQuickReplyEditorOpen = true;
    }

    [RelayCommand]
    private void CancelQuickReplyEditor()
    {
        this.OmnichannelErrorText = string.Empty;
        this.IsQuickReplyEditorOpen = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false, CanExecute = nameof(CanSaveQuickReply))]
    private async Task SaveQuickReplyAsync()
    {
        if (!this.CanSaveQuickReply)
        {
            return;
        }

        Guid id = _editingQuickReplyId;
        QuickReplyScope scope = this.IsEditingExistingQuickReply ? _editingQuickReplyScope : this.PendingQuickReplyScope;
        string shortcut = NormalizeQuickReplyShortcut(this.QuickReplyShortcutInput);
        string title = this.QuickReplyTitleInput.Trim();
        string content = this.QuickReplyContentInput.Trim();

        // Optimistic: the list shows the reply while the server call is in flight.
        List<QuickReplyTemplate> previous = [.. _cache.QuickReplies];
        List<QuickReplyTemplate> optimistic = [.. previous];
        QuickReplyTemplate draft = new(id == Guid.Empty ? Guid.CreateVersion7() : id, scope, shortcut, title, content, true);
        int index = id == Guid.Empty ? -1 : optimistic.FindIndex(q => q.Id == id);
        if (index >= 0)
        {
            optimistic[index] = draft;
        }
        else
        {
            optimistic.Add(draft);
        }

        this.OmnichannelErrorText = string.Empty;
        this.ApplyUpdatedQuickReplies(optimistic);

        (OpStatus status, IReadOnlyList<QuickReplyTemplate> updated) = await _session
            .UpsertQuickReplyAsync(id, scope, this.QuickReplyShortcutInput, this.QuickReplyTitleInput, this.QuickReplyContentInput)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            this.ApplyUpdatedQuickReplies(updated);
            this.IsQuickReplyEditorOpen = false;
            return;
        }

        this.ApplyUpdatedQuickReplies(previous);
        this.FailOmnichannelAction(status, OmnichannelErrorKind.QuickReply);
    }

    private async Task RefreshOmnichannelDetailsAsync(ConversationRoomItem room, CancellationToken ct)
    {
        if (room.Section != WorkspaceSection.Omnichannel)
        {
            this.OmnichannelAssignedAgents.Clear();
            this.OmnichannelAssigneeCandidates.Clear();
            this.OnPropertyChanged(nameof(this.HasDetailsAssignee));
            this.RaiseAssignRightChanged();
            return;
        }

        IReadOnlyList<ConversationMemberItem> directory = await _session
            .LoadOrganizationDirectoryAsync(ct)
            .ConfigureAwait(true);
        _omnichannelDirectoryCache.Clear();
        _omnichannelDirectoryCache.AddRange(directory);

        (OpStatus contactStatus, string? phone) = await _session
            .LoadOmnichannelContactAsync(room.RoomId, ct)
            .ConfigureAwait(true);
        if (contactStatus == OpStatus.Ok && phone is not null)
        {
            ConversationRoomItem withPhone = _cache.FindRoom(room.RoomId) ?? room;
            if (!string.Equals(withPhone.CustomerHandle, phone, StringComparison.Ordinal))
            {
                _cache.UpdateRoom(withPhone with { CustomerHandle = phone });
            }

            if (this.ActiveRoomId == room.RoomId && !this.IsEditingCustomerInfo)
            {
                this.DetailsCustomerHandle = phone;
            }
        }

        this.AssigneeSearchQuery = string.Empty;
        this.SyncAssignedAgentsVisuals(room);
        this.RebuildAssigneeCandidates(room.AssigneeMemberIds);
    }

    private void SyncAssignedAgentsVisuals(ConversationRoomItem room)
    {
        this.DetailsAssignee = room.AssigneeName;
        List<OmnichannelAssignedAgentItemViewModel> assigned = new(room.AssigneeMemberIds.Count);
        for (int i = 0; i < room.AssigneeMemberIds.Count; i++)
        {
            Guid memberId = room.AssigneeMemberIds[i];
            ConversationMemberItem? member = this.FindDirectoryMemberOrSelf(memberId);
            if (member is null)
            {
                continue;
            }

            bool isSelf = member.MemberId == this.Account.MemberId;
            bool isOnline = isSelf ? this.ShowSelfOnlineStatus && member.IsOnline : member.IsOnline;
            string statusText = isOnline ? _loc.OmnichannelAssigneeOnlineHint : _loc.OmnichannelAssigneeOfflineHint;
            assigned.Add(new OmnichannelAssignedAgentItemViewModel(
                member.MemberId,
                member.DisplayName,
                statusText,
                member.AvatarColorIndex,
                isOnline,
                this.RemoveOmnichannelAssigneeCoreAsync));
        }

        this.OmnichannelAssignedAgents.ReplaceAll(assigned);
        this.OnPropertyChanged(nameof(this.HasDetailsAssignee));
        this.RaiseAssignRightChanged();
    }

    private ConversationMemberItem? FindDirectoryMemberOrSelf(Guid memberId)
    {
        if (memberId == this.Account.MemberId)
        {
            return new ConversationMemberItem
            {
                MemberId = this.Account.MemberId,
                DisplayName = this.Account.DisplayName,
                RoleLabel = _loc.OmnichannelAssignToMeButton,
                IsOnline = this.ShowSelfOnlineStatus,
                AvatarColorIndex = AvatarPalette.FromId(this.Account.MemberId),
            };
        }

        for (int i = 0; i < _omnichannelDirectoryCache.Count; i++)
        {
            if (_omnichannelDirectoryCache[i].MemberId == memberId)
            {
                return _omnichannelDirectoryCache[i];
            }
        }

        return null;
    }

    private void RebuildAssigneeCandidates(IReadOnlyList<Guid> assignedIds)
    {
        if (!this.IsOmnichannelRoom)
        {
            this.OmnichannelAssigneeCandidates.Clear();
            return;
        }

        string query = (this.AssigneeSearchQuery ?? string.Empty).Trim();
        List<OmnichannelAssigneeOptionViewModel> items = new(_omnichannelDirectoryCache.Count + 1);
        bool hasSelfInDirectory = false;
        for (int i = 0; i < _omnichannelDirectoryCache.Count; i++)
        {
            if (_omnichannelDirectoryCache[i].MemberId == this.Account.MemberId)
            {
                hasSelfInDirectory = true;
                break;
            }
        }

        if (!hasSelfInDirectory
            && (string.IsNullOrEmpty(query) || VietnameseTextFolder.ContainsFolded(this.Account.DisplayName, query)))
        {
            items.Add(new OmnichannelAssigneeOptionViewModel(
                this.Account.MemberId,
                this.Account.DisplayName,
                _loc.OmnichannelAssignToMeButton,
                AvatarPalette.FromId(this.Account.MemberId),
                this.ShowSelfOnlineStatus,
                ContainsGuid(assignedIds, this.Account.MemberId),
                isSelf: true,
                this.ToggleOmnichannelAssigneeCoreAsync));
        }

        for (int i = 0; i < _omnichannelDirectoryCache.Count; i++)
        {
            ConversationMemberItem member = _omnichannelDirectoryCache[i];
            if (!string.IsNullOrEmpty(query)
                && !VietnameseTextFolder.ContainsFolded(member.DisplayName, query)
                && !VietnameseTextFolder.ContainsFolded(member.RoleLabel, query))
            {
                continue;
            }

            bool isSelf = member.MemberId == this.Account.MemberId;
            bool isOnline = isSelf ? this.ShowSelfOnlineStatus && member.IsOnline : member.IsOnline;
            bool isSelected = ContainsGuid(assignedIds, member.MemberId);
            items.Add(new OmnichannelAssigneeOptionViewModel(
                member.MemberId,
                member.DisplayName,
                member.RoleLabel,
                member.AvatarColorIndex,
                isOnline,
                isSelected,
                isSelf,
                this.ToggleOmnichannelAssigneeCoreAsync));
        }

        this.OmnichannelAssigneeCandidates.ReplaceAll(items);
    }

    private async Task ToggleOmnichannelAssigneeCoreAsync(Guid memberId)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanAssignActiveOmnichannelRoom)
        {
            return;
        }

        List<Guid> nextIds = [.. room.AssigneeMemberIds];
        if (!nextIds.Remove(memberId))
        {
            nextIds.Add(memberId);
        }

        await this.ApplyOmnichannelAssigneesAsync(room, nextIds).ConfigureAwait(true);
    }

    private async Task RemoveOmnichannelAssigneeCoreAsync(Guid memberId)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
        {
            return;
        }

        List<Guid> nextIds = [.. room.AssigneeMemberIds];
        _ = nextIds.Remove(memberId);
        await this.ApplyOmnichannelAssigneesAsync(room, nextIds).ConfigureAwait(true);
    }

    private bool CanSetOmnichannelState()
        => _cache.FindRoom(this.ActiveRoomId)?.Section == WorkspaceSection.Omnichannel;

    [RelayCommand(CanExecute = nameof(CanSetOmnichannelState), AllowConcurrentExecutions = false)]
    private Task SetOmnichannelStateOpenAsync() => this.ApplyOmnichannelStateAsync(ConversationState.Open);

    [RelayCommand(CanExecute = nameof(CanSetOmnichannelState), AllowConcurrentExecutions = false)]
    private Task SetOmnichannelStatePendingAsync() => this.ApplyOmnichannelStateAsync(ConversationState.Pending);

    [RelayCommand(CanExecute = nameof(CanSetOmnichannelState), AllowConcurrentExecutions = false)]
    private Task SetOmnichannelStateResolvedAsync() => this.ApplyOmnichannelStateAsync(ConversationState.Resolved);

    private async Task ApplyOmnichannelStateAsync(ConversationState state)
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
        {
            return;
        }

        OpStatus status = await _session.SetOmnichannelStateAsync(room.RoomId, state).ConfigureAwait(true);
        if (status != OpStatus.Ok)
        {
            return;
        }

        ConversationRoomItem current = _cache.FindRoom(room.RoomId) ?? room;
        _cache.UpdateRoom(current with { ChannelState = state });
        this.OnPropertyChanged(nameof(this.ActiveOmnichannelStateText));
        this.RefreshConversationList();
    }

    private void OnSessionOmnichannelConversationChanged(ConversationRoomItem room)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _cache.UpsertRoom(room);
            this.RefreshConversationList();
            if (room.RoomId == this.ActiveRoomId)
            {
                this.IsExternalSendUnavailable = room.IsExternalSendUnavailable;
                if (!this.IsEditingCustomerInfo)
                {
                    this.ActiveRoomTitle = room.Title;
                    this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(room.Title);
                    this.DetailsCustomerHandle = room.CustomerHandle;
                }

                this.SyncAssignedAgentsVisuals(room);
                this.RebuildAssigneeCandidates(room.AssigneeMemberIds);
                this.OnPropertyChanged(nameof(this.ActiveOmnichannelStateText));
            }
        });

    private void OnSessionChannelAccountNoticesChanged(IReadOnlyList<ChannelAccountNoticeItem> notices)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ApplyChannelAccountNotices(notices);
            }
        });

    private void RaiseAssignRightChanged()
    {
        this.OnPropertyChanged(nameof(this.CanAssignActiveOmnichannelRoom));
        this.OnPropertyChanged(nameof(this.CanAssignOmnichannelToSelf));
    }

    private void ApplyChannelAccountNotices(IReadOnlyList<ChannelAccountNoticeItem> notices)
    {
        _channelAccountNotices = notices ?? [];
        this.RaiseAssignRightChanged();
        this.OnPropertyChanged(nameof(this.HasChannelAccountNotice));
        this.OnPropertyChanged(nameof(this.ChannelAccountNoticeText));
    }

    private async Task ApplyOmnichannelAssigneesAsync(ConversationRoomItem room, List<Guid> nextIds)
    {
        if (!this.CanAssignActiveOmnichannelRoom)
        {
            return;
        }

        (OpStatus status, IReadOnlyList<Guid> resolvedIds, string summary) = await _session
            .SetOmnichannelAssigneesAsync(room.RoomId, nextIds)
            .ConfigureAwait(true);

        if (status != OpStatus.Ok)
        {
            return;
        }

        ConversationRoomItem updated = room with
        {
            AssigneeMemberIds = resolvedIds,
            AssigneeName = summary,
        };
        _cache.UpdateRoom(updated);
        this.SyncAssignedAgentsVisuals(updated);
        this.RebuildAssigneeCandidates(updated.AssigneeMemberIds);
    }

    private void RebuildQuickReplyEntries(IReadOnlyList<QuickReplyTemplate> replies)
    {
        List<QuickReplyEntryViewModel> entries = new(replies.Count);
        for (int i = 0; i < replies.Count; i++)
        {
            entries.Add(new QuickReplyEntryViewModel(
                replies[i],
                this.InsertQuickReply,
                this.EditQuickReplyCore,
                this.DeleteQuickReplyCoreAsync,
                this.CanHandleOmnichannel && this.CanWriteQuickReplyScope(replies[i].Scope)));
        }

        this.QuickReplyEntries.ReplaceAll(entries);
        this.FilterQuickReplyEntries();
    }

    private void FilterQuickReplyEntries()
    {
        string query = (this.QuickReplySearchQuery ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(query))
        {
            this.FilteredQuickReplyEntries.ReplaceAll(this.QuickReplyEntries);
            this.OnPropertyChanged(nameof(this.HasFilteredQuickReplies));
            return;
        }

        List<QuickReplyEntryViewModel> matches = [];
        for (int i = 0; i < this.QuickReplyEntries.Count; i++)
        {
            QuickReplyEntryViewModel item = this.QuickReplyEntries[i];
            if (VietnameseTextFolder.ContainsFolded(item.Shortcut, query)
                || VietnameseTextFolder.ContainsFolded(item.Title, query)
                || VietnameseTextFolder.ContainsFolded(item.Content, query))
            {
                matches.Add(item);
            }
        }

        this.FilteredQuickReplyEntries.ReplaceAll(matches);
        this.OnPropertyChanged(nameof(this.HasFilteredQuickReplies));
    }

    private void EditQuickReplyCore(QuickReplyTemplate template)
    {
        if (!this.CanHandleOmnichannel || !this.CanWriteQuickReplyScope(template.Scope))
        {
            return;
        }

        _editingQuickReplyId = template.Id;
        _editingQuickReplyScope = template.Scope;
        this.IsEditingExistingQuickReply = true;
        this.IsQuickReplyShared = template.Scope == QuickReplyScope.Organization;
        this.OmnichannelErrorText = string.Empty;
        this.QuickReplyShortcutInput = template.Shortcut;
        this.QuickReplyTitleInput = template.Title;
        this.QuickReplyContentInput = template.Content;
        this.IsQuickReplyEditorOpen = true;
    }

    private async Task DeleteQuickReplyCoreAsync(Guid id)
    {
        List<QuickReplyTemplate> previous = [.. _cache.QuickReplies];
        QuickReplyTemplate? target = previous.Find(q => q.Id == id);
        if (target is null || !this.CanHandleOmnichannel || !this.CanWriteQuickReplyScope(target.Scope))
        {
            return;
        }

        this.OmnichannelErrorText = string.Empty;
        this.ApplyUpdatedQuickReplies([.. previous.Where(q => q.Id != id)]);

        (OpStatus status, IReadOnlyList<QuickReplyTemplate> updated) = await _session
            .DeleteQuickReplyAsync(id)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            this.ApplyUpdatedQuickReplies(updated);
            return;
        }

        this.ApplyUpdatedQuickReplies(previous);
        this.FailOmnichannelAction(status, OmnichannelErrorKind.QuickReply);
    }

    private void ApplyUpdatedQuickReplies(IReadOnlyList<QuickReplyTemplate> updated)
    {
        _cache.ReplaceQuickReplies(updated);
        this.DrawerQuickReplies.ReplaceAll(updated);
        this.RebuildQuickReplyEntries(updated);
        this.UpdateSuggestions(this.ComposerText);
    }

    private void OnSessionQuickRepliesChanged(IReadOnlyList<QuickReplyTemplate> replies)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ApplyUpdatedQuickReplies(replies);
            }
        });

    private void OnSessionOmnichannelPermissionsChanged(OmnichannelPermissionSet permissions)
        => _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                this.ApplyOmnichannelPermissions(permissions);
            }
        });

    private void ApplyOmnichannelPermissions(OmnichannelPermissionSet permissions)
    {
        _channelPermissions = permissions ?? OmnichannelPermissionSet.Empty;
        this.RaiseAssignRightChanged();
        this.OmnichannelLabels.CanManage = _channelPermissions.CanAssign;
        this.OnPropertyChanged(nameof(this.CanHandleOmnichannel));
        this.OnPropertyChanged(nameof(this.CanAssignOmnichannel));
        this.OnPropertyChanged(nameof(this.CanManageSharedQuickReplies));
        this.OnPropertyChanged(nameof(this.CanEditCustomerInfo));
        this.OnPropertyChanged(nameof(this.ShowQuickReplyScopeToggle));
        this.OnPropertyChanged(nameof(this.CanSaveQuickReply));
        this.OnPropertyChanged(nameof(this.CanSaveCustomerInfo));
        this.SaveQuickReplyCommand.NotifyCanExecuteChanged();
        this.SaveCustomerInfoCommand.NotifyCanExecuteChanged();
        this.RebuildQuickReplyEntries(_cache.QuickReplies);
    }

    /// <summary>Records a neutral error line; a refusal also re-reads the permissions from the session.</summary>
    private void FailOmnichannelAction(OpStatus status, OmnichannelErrorKind kind)
    {
        this.OmnichannelErrorText = this.OmnichannelErrorFor(status, kind);
        if (status == OpStatus.Forbidden)
        {
            this.ApplyOmnichannelPermissions(_session.OmnichannelPermissions ?? OmnichannelPermissionSet.Empty);
        }
    }

    private string OmnichannelErrorFor(OpStatus status, OmnichannelErrorKind kind)
    {
        if (status == OpStatus.Forbidden)
        {
            return _loc.OmnichannelErrorNoPermission;
        }

        return (status, kind) switch
        {
            (OpStatus.Conflict, OmnichannelErrorKind.QuickReply) => _loc.OmnichannelErrorQuickReplyDuplicate,
            (OpStatus.Conflict, OmnichannelErrorKind.Tag) => _loc.OmnichannelErrorTagDuplicate,
            (OpStatus.Invalid, OmnichannelErrorKind.QuickReply) => _loc.OmnichannelErrorQuickReplyInvalid,
            (OpStatus.Invalid, OmnichannelErrorKind.Tag) => _loc.OmnichannelErrorTagInvalid,
            (OpStatus.Invalid, OmnichannelErrorKind.Contact) => _loc.OmnichannelErrorPhoneInvalid,
            (OpStatus.NotFound, OmnichannelErrorKind.Contact) => _loc.OmnichannelErrorContactNotFound,
            _ => _loc.OmnichannelErrorGeneric,
        };
    }

    private static string NormalizeQuickReplyShortcut(string? shortcut)
    {
        string trimmed = (shortcut ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        return (trimmed.StartsWith('/') ? trimmed : "/" + trimmed).ToLowerInvariant();
    }

    private void NotifyOmnichannelLocaleChanged()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is not null && room.Section == WorkspaceSection.Omnichannel)
        {
            this.SyncAssignedAgentsVisuals(room);
            this.RebuildAssigneeCandidates(room.AssigneeMemberIds);
        }
    }
}
