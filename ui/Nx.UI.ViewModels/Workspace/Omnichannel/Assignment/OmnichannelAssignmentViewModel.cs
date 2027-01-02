// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Omnichannel.Assignment;

/// <summary>Omnichannel assignment panel: assigned agents, assignee picker, assign-to-me and unassign-all.</summary>
public sealed partial class OmnichannelAssignmentViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly IActiveRoomContext _room;
    private readonly Func<ServerAccountDescriptor> _account;
    private readonly Func<bool> _canAssign;
    private readonly Action<ConversationRoomItem> _applyRoom;
    private readonly Action<Guid> _clearError;
    private readonly Action<Guid, OpStatus> _reportFailure;
    private readonly Action<Guid, string>? _reportThrown;
    private readonly Dictionary<Guid, string> _names = [];
    private readonly HashSet<Guid> _asked = [];

    // The conversation the panel was last filled for.
    private Guid _filledFor;

    // The assignee the member is being asked about, so that a rebuilt list still asks.
    private Guid? _askingAbout;

    // Set when another conversation took the panel's place: the picker lists nobody until it is opened again.
    private bool _pickerDropped;

    /// <summary>Creates the panel over the active-room context and the host callbacks.</summary>
    public OmnichannelAssignmentViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        IActiveRoomContext room,
        Func<ServerAccountDescriptor> account,
        Func<bool> canAssign,
        Action<ConversationRoomItem> applyRoom,
        Action<Guid> clearError,
        Action<Guid, OpStatus> reportFailure,
        Action<Guid, string>? reportThrown = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(room);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(canAssign);
        ArgumentNullException.ThrowIfNull(applyRoom);
        ArgumentNullException.ThrowIfNull(clearError);
        ArgumentNullException.ThrowIfNull(reportFailure);
        _session = session;
        _loc = localization;
        _room = room;
        _account = account;
        _canAssign = canAssign;
        _applyRoom = applyRoom;
        _clearError = clearError;
        _reportFailure = reportFailure;
        _reportThrown = reportThrown;
        this.Search = new MemberSearch(session.MemberDirectory, localization, time ?? TimeProvider.System, this.OnSearchResults);
    }

    /// <summary>The colleague search behind the assignee picker.</summary>
    public MemberSearch Search { get; }

    /// <summary>Completes when the names asked for last have been applied.</summary>
    /// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
    public Task NamesResolved { get; private set; } = Task.CompletedTask;

    /// <summary>Assigned colleagues displayed in the omnichannel details drawer.</summary>
    public ObservableRangeList<OmnichannelAssignedAgentItemViewModel> AssignedAgents { get; } = [];

    /// <summary>Multi-select colleague candidates for assigning an omnichannel conversation.</summary>
    public ObservableRangeList<OmnichannelAssigneeOptionViewModel> Candidates { get; } = [];

    /// <summary>Search filter inside the omnichannel agent assignment flyout.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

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
                && (_canAssign() || _session.ChannelAccounts.IsChannelAccountManager(room.ChannelAccountId));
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
        _askingAbout = null;
        this.Search.Close();
        this.AssignedAgents.Clear();
        this.Candidates.Clear();
        this.OnPropertyChanged(nameof(this.HasAssignee));
        this.NotifyAssignRightsChanged();
    }

    // Another conversation on screen closes the panel: nothing of the one before stays to be clicked.
    internal void ShowConversation(Guid roomId)
    {
        if (roomId == _filledFor)
        {
            return;
        }

        _filledFor = Guid.Empty;
        _pickerDropped = true;
        this.SearchQuery = string.Empty;
        this.Reset();
    }

    /// <summary>Shows the panel for a freshly opened omnichannel room: resets the search and rebuilds the lists.</summary>
    public void Show(ConversationRoomItem room)
    {
        this.Search.Close();
        this.SearchQuery = string.Empty;

        // Every assignee is asked for again each time a room is opened: a known name may have changed or been erased.
        _asked.Clear();
        this.Apply(room);
    }

    /// <summary>Rebuilds the assigned agents and the candidate list from the given room.</summary>
    public void Apply(ConversationRoomItem room)
    {
        ArgumentNullException.ThrowIfNull(room);
        _filledFor = room.RoomId;
        this.SyncAssignedAgents(room);
        this.RebuildCandidates(room.AssigneeMemberIds);
    }

    /// <summary>Asks for the assignees' names again after the session learnt, changed or erased a name.</summary>
    public void RefreshNames()
    {
        if (_room.ActiveRoom is { Section: WorkspaceSection.Omnichannel } room)
        {
            _asked.Clear();
            this.SyncAssignedAgents(room);
        }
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
        this.Search.SetQuery(value);
        this.RebuildCandidates(_room.ActiveRoom?.AssigneeMemberIds ?? []);
    }

    [RelayCommand]
    private Task OpenPickerAsync()
    {
        _pickerDropped = false;
        this.Search.Close();
        this.SearchQuery = string.Empty;
        return this.Search.OpenAsync();
    }

    private void OnSearchResults()
    {
        IReadOnlyList<ConversationMemberItem> found = this.Search.Results;
        for (int i = 0; i < found.Count; i++)
        {
            _names[found[i].MemberId] = found[i].DisplayName;
        }

        this.RebuildCandidates(_room.ActiveRoom?.AssigneeMemberIds ?? []);
    }

    private async Task ResolveNamesAsync(List<Guid> memberIds)
    {
        IReadOnlyDictionary<Guid, string> names = await SessionCallGuard
            .RunAsync(
                () => _session.MemberDirectory.ResolveMemberNamesAsync(memberIds),
                new Dictionary<Guid, string>())
            .ConfigureAwait(true);
        if (names.Count == 0)
        {
            return;
        }

        foreach (KeyValuePair<Guid, string> pair in names)
        {
            _names[pair.Key] = pair.Value;
        }

        if (_room.ActiveRoom is { Section: WorkspaceSection.Omnichannel } room)
        {
            this.SyncAssignedAgents(room);
        }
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
        List<OmnichannelAssignedAgentItemViewModel> assigned = new(room.AssigneeMemberIds.Count);
        List<Guid> unknown = [];
        for (int i = 0; i < room.AssigneeMemberIds.Count; i++)
        {
            Guid memberId = room.AssigneeMemberIds[i];
            bool isSelf = memberId == _account().MemberId;
            string? name = isSelf ? _account().DisplayName : _names.GetValueOrDefault(memberId);
            // The name already here stays on screen until the answer replaces it.
            if (!isSelf && _asked.Add(memberId))
            {
                unknown.Add(memberId);
            }

            // An agent whose name is not here yet is still an assignee, and is shown as one.
            assigned.Add(new OmnichannelAssignedAgentItemViewModel(
                memberId,
                name ?? _loc.AgentAvailabilityUnknownMember,
                AvatarPalette.FromId(memberId),
                id => this.RemoveAgentAsync(room.RoomId, id),
                this.AskAbout,
                _askingAbout == memberId,
                _loc.Format(nameof(LocalizationService.AssigneeRemoveQuestionFormat), name ?? _loc.AgentAvailabilityUnknownMember)));
        }

        this.AssignedAgents.ReplaceAll(assigned);
        this.OnPropertyChanged(nameof(this.HasAssignee));
        this.NotifyAssignRightsChanged();
        if (unknown.Count > 0)
        {
            this.NamesResolved = this.ResolveNamesAsync(unknown);
        }
    }

    // One question at a time.
    private void AskAbout(Guid? memberId)
    {
        _askingAbout = memberId;
        foreach (OmnichannelAssignedAgentItemViewModel agent in this.AssignedAgents)
        {
            agent.IsAsking = agent.MemberId == memberId;
        }
    }

    private void RebuildCandidates(IReadOnlyList<Guid> assignedIds)
    {
        if (!_room.IsOmnichannelRoom || _pickerDropped)
        {
            this.Candidates.Clear();
            return;
        }

        // A row answers for the conversation its mark was read from.
        Guid roomId = _room.ActiveRoomId;
        Task Toggle(Guid memberId) => this.ToggleCandidateAsync(roomId, memberId);
        FoldedQuery foldedQuery = FoldedQuery.Create((this.SearchQuery ?? string.Empty).Trim());
        IReadOnlyList<ConversationMemberItem> found = this.Search.Results;
        List<OmnichannelAssigneeOptionViewModel> items = new(found.Count + 1);

        // The search never returns the signed-in member, so their row is matched here.
        if (foldedQuery.Matches(_account().DisplayName))
        {
            items.Add(new OmnichannelAssigneeOptionViewModel(
                _account().MemberId,
                _account().DisplayName,
                _loc.OmnichannelAssignToMeButton,
                AvatarPalette.FromId(_account().MemberId),
                ContainsGuid(assignedIds, _account().MemberId),
                Toggle));
        }

        for (int i = 0; i < found.Count; i++)
        {
            ConversationMemberItem member = found[i];
            if (member.MemberId == _account().MemberId)
            {
                continue;
            }

            items.Add(new OmnichannelAssigneeOptionViewModel(
                member.MemberId,
                member.DisplayName,
                MemberSecondLine.Of(member, _loc),
                member.AvatarColorIndex,
                ContainsGuid(assignedIds, member.MemberId),
                Toggle));
        }

        this.Candidates.ReplaceAll(items);
    }

    private async Task ToggleCandidateAsync(Guid roomId, Guid memberId)
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || room.RoomId != roomId || room.Section != WorkspaceSection.Omnichannel || !this.CanAssignActiveRoom)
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

    private async Task RemoveAgentAsync(Guid roomId, Guid memberId)
    {
        ConversationRoomItem? room = _room.ActiveRoom;
        if (room is null || room.RoomId != roomId || room.Section != WorkspaceSection.Omnichannel)
        {
            return;
        }

        _askingAbout = null;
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
                .CustomerConversations.SetOmnichannelAssigneesAsync(room.RoomId, nextIds)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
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
