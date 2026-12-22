// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Omnichannel;

/// <summary>Omnichannel assignment panel: assigned agents, assignee picker, assign-to-me and unassign-all.</summary>
public sealed partial class OmnichannelAssignmentViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly IActiveRoomContext _room;
    private readonly Func<ServerAccountDescriptor> _account;
    private readonly Func<bool> _showSelfOnlineStatus;
    private readonly Func<bool> _canAssign;
    private readonly Action<ConversationRoomItem> _applyRoom;
    private readonly Action<Guid> _clearError;
    private readonly Action<Guid, OpStatus> _reportFailure;
    private readonly Action<Guid, string>? _reportThrown;
    private readonly List<ConversationMemberItem> _directory = [];

    /// <summary>Creates the panel over the active-room context and the host callbacks.</summary>
    public OmnichannelAssignmentViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Func<ServerAccountDescriptor> account,
        Func<bool> showSelfOnlineStatus,
        Func<bool> canAssign,
        Action<ConversationRoomItem> applyRoom,
        Action<Guid> clearError,
        Action<Guid, OpStatus> reportFailure,
        Action<Guid, string>? reportThrown = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(showSelfOnlineStatus);
        ArgumentNullException.ThrowIfNull(canAssign);
        ArgumentNullException.ThrowIfNull(applyRoom);
        ArgumentNullException.ThrowIfNull(clearError);
        ArgumentNullException.ThrowIfNull(reportFailure);
        _session = session;
        _loc = localization;
        _room = room;
        _account = account;
        _showSelfOnlineStatus = showSelfOnlineStatus;
        _canAssign = canAssign;
        _applyRoom = applyRoom;
        _clearError = clearError;
        _reportFailure = reportFailure;
        _reportThrown = reportThrown;
    }

    /// <summary>Assigned colleagues displayed in the omnichannel details drawer.</summary>
    public ObservableRangeList<OmnichannelAssignedAgentItemViewModel> AssignedAgents { get; } = [];

    /// <summary>Multi-select colleague candidates for assigning an omnichannel conversation.</summary>
    public ObservableRangeList<OmnichannelAssigneeOptionViewModel> Candidates { get; } = [];

    /// <summary>Search filter inside the omnichannel agent assignment flyout.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Assignee summary text of the active room.</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = string.Empty;

    /// <summary>True when at least one agent is currently assigned to the active omnichannel room.</summary>
    public bool HasAssignee => this.AssignedAgents.Count > 0;

    /// <summary>
    /// True when the signed-in member may assign the active omnichannel room: holds the assign permission or is the
    /// appointed manager of the room's channel account. Only hides controls; the server stays the authority.
    /// </summary>
    public bool CanAssignActiveRoom
    {
        get
        {
            if (!_room.IsOmnichannelRoom)
            {
                return false;
            }

            ConversationRoomItem? room = _room.ActiveRoom;
            return room is not null
                && (_canAssign() || _session.IsChannelAccountManager(room.ChannelAccountId));
        }
    }

    /// <summary>True when the signed-in agent may assign the room and is not yet among its assignees.</summary>
    public bool CanAssignToSelf
    {
        get
        {
            if (!this.CanAssignActiveRoom)
            {
                return false;
            }

            ConversationRoomItem? room = _room.ActiveRoom;
            return room is not null && !ContainsGuid(room.AssigneeMemberIds, _account().MemberId);
        }
    }

    /// <summary>Clears the panel for a room that is not an omnichannel conversation.</summary>
    public void Reset()
    {
        this.AssignedAgents.Clear();
        this.Candidates.Clear();
        this.OnPropertyChanged(nameof(this.HasAssignee));
        this.NotifyAssignRightsChanged();
    }

    /// <summary>Replaces the cached organization directory used to resolve and offer assignees.</summary>
    public async Task LoadDirectoryAsync(CancellationToken ct)
    {
        IReadOnlyList<ConversationMemberItem> directory = await _session
            .LoadOrganizationDirectoryAsync(ct)
            .ConfigureAwait(true);
        _directory.Clear();
        _directory.AddRange(directory);
    }

    /// <summary>Shows the panel for a freshly opened omnichannel room: resets the search and rebuilds the lists.</summary>
    public void Show(ConversationRoomItem room)
    {
        this.SearchQuery = string.Empty;
        this.Apply(room);
    }

    /// <summary>Rebuilds the assigned agents and the candidate list from the given room.</summary>
    public void Apply(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        this.SyncAssignedAgents(room);
        this.RebuildCandidates(room.AssigneeMemberIds);
    }

    /// <summary>Rebuilds the lists of the active omnichannel room after a language change.</summary>
    public void RefreshLocalizedText()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is not null && room.Section == WorkspaceSection.Omnichannel)
        {
            this.Apply(room);
        }
    }

    /// <summary>Raises the change notifications of the assign-right properties.</summary>
    public void NotifyAssignRightsChanged()
    {
        this.OnPropertyChanged(nameof(this.CanAssignActiveRoom));
        this.OnPropertyChanged(nameof(this.CanAssignToSelf));
    }

    /// <summary>Raises the change notification that depends on the kind of the active room.</summary>
    public void NotifyActiveRoomKindChanged()
        => this.OnPropertyChanged(nameof(this.CanAssignToSelf));

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        ConversationRoomItem? room = _room.ActiveRoom;
        this.RebuildCandidates(room?.AssigneeMemberIds ?? []);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task AssignToMeAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanAssignActiveRoom)
        {
            return;
        }

        if (ContainsGuid(room.AssigneeMemberIds, _account().MemberId))
        {
            return;
        }

        List<Guid> nextIds = [.. room.AssigneeMemberIds, _account().MemberId];
        await this.ApplyAssigneesAsync(room, nextIds).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task UnassignAllAsync()
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanAssignActiveRoom)
        {
            return;
        }

        await this.ApplyAssigneesAsync(room, []).ConfigureAwait(true);
    }

    private void SyncAssignedAgents(ConversationRoomItem room)
    {
        this.Summary = room.AssigneeName;
        List<OmnichannelAssignedAgentItemViewModel> assigned = new(room.AssigneeMemberIds.Count);
        for (int i = 0; i < room.AssigneeMemberIds.Count; i++)
        {
            Guid memberId = room.AssigneeMemberIds[i];
            ConversationMemberItem? member = this.FindDirectoryMemberOrSelf(memberId);
            if (member is null)
            {
                continue;
            }

            bool isSelf = member.MemberId == _account().MemberId;
            bool isOnline = isSelf ? _showSelfOnlineStatus() && member.IsOnline : member.IsOnline;
            string statusText = isOnline ? _loc.OmnichannelAssigneeOnlineHint : _loc.OmnichannelAssigneeOfflineHint;
            assigned.Add(new OmnichannelAssignedAgentItemViewModel(
                member.MemberId,
                member.DisplayName,
                statusText,
                member.AvatarColorIndex,
                isOnline,
                this.RemoveAgentAsync));
        }

        this.AssignedAgents.ReplaceAll(assigned);
        this.OnPropertyChanged(nameof(this.HasAssignee));
        this.NotifyAssignRightsChanged();
    }

    private ConversationMemberItem? FindDirectoryMemberOrSelf(Guid memberId)
    {
        if (memberId == _account().MemberId)
        {
            return new ConversationMemberItem
            {
                MemberId = _account().MemberId,
                DisplayName = _account().DisplayName,
                RoleLabel = _loc.OmnichannelAssignToMeButton,
                IsOnline = _showSelfOnlineStatus(),
                AvatarColorIndex = AvatarPalette.FromId(_account().MemberId),
            };
        }

        for (int i = 0; i < _directory.Count; i++)
        {
            if (_directory[i].MemberId == memberId)
            {
                return _directory[i];
            }
        }

        return null;
    }

    private void RebuildCandidates(IReadOnlyList<Guid> assignedIds)
    {
        if (!_room.IsOmnichannelRoom)
        {
            this.Candidates.Clear();
            return;
        }

        string query = (this.SearchQuery ?? string.Empty).Trim();
        FoldedQuery foldedQuery = FoldedQuery.Create(query);
        List<OmnichannelAssigneeOptionViewModel> items = new(_directory.Count + 1);
        bool hasSelfInDirectory = false;
        for (int i = 0; i < _directory.Count; i++)
        {
            if (_directory[i].MemberId == _account().MemberId)
            {
                hasSelfInDirectory = true;
                break;
            }
        }

        if (!hasSelfInDirectory
            && (string.IsNullOrEmpty(query) || foldedQuery.Matches(_account().DisplayName)))
        {
            items.Add(new OmnichannelAssigneeOptionViewModel(
                _account().MemberId,
                _account().DisplayName,
                _loc.OmnichannelAssignToMeButton,
                AvatarPalette.FromId(_account().MemberId),
                _showSelfOnlineStatus(),
                ContainsGuid(assignedIds, _account().MemberId),
                isSelf: true,
                this.ToggleCandidateAsync));
        }

        for (int i = 0; i < _directory.Count; i++)
        {
            ConversationMemberItem member = _directory[i];
            if (!string.IsNullOrEmpty(query)
                && !foldedQuery.Matches(member.DisplayName)
                && !foldedQuery.Matches(member.RoleLabel))
            {
                continue;
            }

            bool isSelf = member.MemberId == _account().MemberId;
            bool isOnline = isSelf ? _showSelfOnlineStatus() && member.IsOnline : member.IsOnline;
            bool isSelected = ContainsGuid(assignedIds, member.MemberId);
            items.Add(new OmnichannelAssigneeOptionViewModel(
                member.MemberId,
                member.DisplayName,
                member.RoleLabel,
                member.AvatarColorIndex,
                isOnline,
                isSelected,
                isSelf,
                this.ToggleCandidateAsync));
        }

        this.Candidates.ReplaceAll(items);
    }

    private async Task ToggleCandidateAsync(Guid memberId)
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || room.Section != WorkspaceSection.Omnichannel || !this.CanAssignActiveRoom)
        {
            return;
        }

        List<Guid> nextIds = [.. room.AssigneeMemberIds];
        if (!nextIds.Remove(memberId))
        {
            nextIds.Add(memberId);
        }

        await this.ApplyAssigneesAsync(room, nextIds).ConfigureAwait(true);
    }

    private async Task RemoveAgentAsync(Guid memberId)
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || room.Section != WorkspaceSection.Omnichannel)
        {
            return;
        }

        List<Guid> nextIds = [.. room.AssigneeMemberIds];
        _ = nextIds.Remove(memberId);
        await this.ApplyAssigneesAsync(room, nextIds).ConfigureAwait(true);
    }

    private async Task ApplyAssigneesAsync(ConversationRoomItem room, List<Guid> nextIds)
    {
        if (!this.CanAssignActiveRoom || !ComposerLimits.SelectionFits(nextIds.Count, ComposerLimits.MaxAssignees))
        {
            return;
        }

        OpStatus status;
        IReadOnlyList<Guid> resolvedIds;
        string summary;
        try
        {
            (status, resolvedIds, summary) = await _session
                .SetOmnichannelAssigneesAsync(room.RoomId, nextIds)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (SaveCall.IsFailure(ex))
        {
            _reportThrown?.Invoke(room.RoomId, new ActionNotice(_loc).ThrownText(ex));
            return;
        }

        if (status != OpStatus.Ok)
        {
            _reportFailure(room.RoomId, status);
            return;
        }

        _clearError(room.RoomId);

        ConversationRoomItem updated = room with
        {
            AssigneeMemberIds = resolvedIds,
            AssigneeName = summary,
        };
        _applyRoom(updated);
        if (_room.ActiveRoomId == room.RoomId)
        {
            this.Apply(updated);
        }
    }

    private static bool ContainsGuid(IReadOnlyList<Guid> list, Guid target)
    {
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i] == target)
            {
                return true;
            }
        }

        return false;
    }
}
