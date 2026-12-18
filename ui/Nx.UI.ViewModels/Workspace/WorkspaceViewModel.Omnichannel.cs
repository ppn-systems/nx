// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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

            return room.OmniState switch
            {
                OmniConversationState.Open => _loc.OmnichannelStatusOpen,
                OmniConversationState.Pending => _loc.OmnichannelStatusPending,
                OmniConversationState.Resolved => _loc.OmnichannelStatusResolved,
                _ => string.Empty,
            };
        }
    }

    /// <summary>True when at least one agent is currently assigned to the active omnichannel room.</summary>
    public bool HasDetailsAssignee => this.OmnichannelAssignedAgents.Count > 0;

    /// <summary>True when the signed-in agent is not yet among the active omnichannel room's assignees.</summary>
    public bool CanAssignOmnichannelToSelf
    {
        get
        {
            if (!this.IsOmnichannelRoom)
            {
                return false;
            }

            ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
            return room is not null && !ContainsGuid(room.AssigneeMemberIds, this.Account.MemberId);
        }
    }

    /// <summary>True when the inline customer info editor can be saved.</summary>
    public bool CanSaveCustomerInfo => !string.IsNullOrWhiteSpace(this.EditCustomerNameInput);

    /// <summary>True when <see cref="FilteredQuickReplyEntries"/> contains at least one item.</summary>
    public bool HasFilteredQuickReplies => this.FilteredQuickReplyEntries.Count > 0;

    /// <summary>True when the inline quick-reply editor has valid shortcut, title, and content.</summary>
    public bool CanSaveQuickReply
        => !string.IsNullOrWhiteSpace(this.QuickReplyShortcutInput)
            && !string.IsNullOrWhiteSpace(this.QuickReplyTitleInput)
            && !string.IsNullOrWhiteSpace(this.QuickReplyContentInput);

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
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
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
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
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
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
        {
            return;
        }

        this.IsDetailsPaneOpen = true;
        this.ActiveDetailsSubPane = DetailsSubPane.Overview;
        this.EditCustomerNameInput = room.Title;
        this.EditCustomerHandleInput = room.CustomerHandle;
        this.IsEditingCustomerInfo = true;
    }

    [RelayCommand]
    private void CancelEditCustomerInfo() => this.IsEditingCustomerInfo = false;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveCustomerInfoAsync()
    {
        ConversationRoomItem? room = _cache.FindRoom(this.ActiveRoomId);
        if (room is null || !this.CanSaveCustomerInfo)
        {
            return;
        }

        string nextName = this.EditCustomerNameInput.Trim();
        string nextHandle = (this.EditCustomerHandleInput ?? string.Empty).Trim();
        OpStatus status = await _session
            .UpdateOmnichannelCustomerInfoAsync(room.RoomId, nextName, nextHandle)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            _cache.UpdateRoom(room with
            {
                Title = nextName,
                CustomerHandle = nextHandle,
            });
            this.ActiveRoomTitle = nextName;
            this.ActiveRoomInitials = VietnameseTextFolder.ExtractInitials(nextName);
            this.DetailsCustomerHandle = nextHandle;
            this.IsEditingCustomerInfo = false;
            this.IsCustomerHandleCopied = false;
            this.RefreshConversationList();
        }
    }

    [RelayCommand]
    private void OpenNewQuickReplyEditor()
    {
        this.QuickReplyShortcutInput = string.Empty;
        this.QuickReplyTitleInput = string.Empty;
        this.QuickReplyContentInput = string.Empty;
        this.IsQuickReplyEditorOpen = true;
    }

    [RelayCommand]
    private void CancelQuickReplyEditor() => this.IsQuickReplyEditorOpen = false;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveQuickReplyAsync()
    {
        if (!this.CanSaveQuickReply)
        {
            return;
        }

        (OpStatus status, IReadOnlyList<QuickReplyTemplate> updated) = await _session
            .UpsertQuickReplyAsync(
                this.QuickReplyShortcutInput,
                this.QuickReplyTitleInput,
                this.QuickReplyContentInput)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            this.ApplyUpdatedQuickReplies(updated);
            this.IsQuickReplyEditorOpen = false;
        }
    }

    private async Task RefreshOmnichannelDetailsAsync(ConversationRoomItem room, CancellationToken ct)
    {
        if (room.Section != WorkspaceSection.Omnichannel)
        {
            this.OmnichannelAssignedAgents.Clear();
            this.OmnichannelAssigneeCandidates.Clear();
            this.OnPropertyChanged(nameof(this.HasDetailsAssignee));
            this.OnPropertyChanged(nameof(this.CanAssignOmnichannelToSelf));
            return;
        }

        IReadOnlyList<ConversationMemberItem> directory = await _session
            .LoadOrganizationDirectoryAsync(ct)
            .ConfigureAwait(true);
        _omnichannelDirectoryCache.Clear();
        _omnichannelDirectoryCache.AddRange(directory);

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
        this.OnPropertyChanged(nameof(this.CanAssignOmnichannelToSelf));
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
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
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
    private Task SetOmnichannelStateOpenAsync() => this.ApplyOmnichannelStateAsync(OmniConversationState.Open);

    [RelayCommand(CanExecute = nameof(CanSetOmnichannelState), AllowConcurrentExecutions = false)]
    private Task SetOmnichannelStatePendingAsync() => this.ApplyOmnichannelStateAsync(OmniConversationState.Pending);

    [RelayCommand(CanExecute = nameof(CanSetOmnichannelState), AllowConcurrentExecutions = false)]
    private Task SetOmnichannelStateResolvedAsync() => this.ApplyOmnichannelStateAsync(OmniConversationState.Resolved);

    private async Task ApplyOmnichannelStateAsync(OmniConversationState state)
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
        _cache.UpdateRoom(current with { OmniState = state });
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
                this.SyncAssignedAgentsVisuals(room);
                this.RebuildAssigneeCandidates(room.AssigneeMemberIds);
                this.OnPropertyChanged(nameof(this.ActiveOmnichannelStateText));
            }
        });

    private async Task ApplyOmnichannelAssigneesAsync(ConversationRoomItem room, List<Guid> nextIds)
    {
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
                this.DeleteQuickReplyCoreAsync));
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
        this.QuickReplyShortcutInput = template.Shortcut;
        this.QuickReplyTitleInput = template.Title;
        this.QuickReplyContentInput = template.Content;
        this.IsQuickReplyEditorOpen = true;
    }

    private async Task DeleteQuickReplyCoreAsync(string shortcut)
    {
        (OpStatus status, IReadOnlyList<QuickReplyTemplate> updated) = await _session
            .DeleteQuickReplyAsync(shortcut)
            .ConfigureAwait(true);

        if (status == OpStatus.Ok)
        {
            this.ApplyUpdatedQuickReplies(updated);
        }
    }

    private void ApplyUpdatedQuickReplies(IReadOnlyList<QuickReplyTemplate> updated)
    {
        _cache.ReplaceQuickReplies(updated);
        this.DrawerQuickReplies.ReplaceAll(updated);
        this.RebuildQuickReplyEntries(updated);
        this.UpdateSuggestions(this.ComposerText);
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
