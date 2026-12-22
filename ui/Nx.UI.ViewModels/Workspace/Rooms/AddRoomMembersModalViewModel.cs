// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>Add Members modal of a group or channel: colleague picker with search and confirm.</summary>
public sealed partial class AddRoomMembersModalViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<bool> _canOpen;
    private readonly Func<Guid> _activeRoomId;
    private readonly Func<Guid> _selfMemberId;
    private readonly Func<IReadOnlyList<ConversationMemberItem>> _joinedMembers;
    private readonly Func<CancellationToken, Task> _onMembersAdded;
    private readonly List<AddMemberCandidateViewModel> _allCandidates = [];

    /// <summary>Initializes a new <see cref="AddRoomMembersModalViewModel"/>.</summary>
    /// <param name="session">Workspace session used for the directory and the add call.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="canOpen">True when the active room is a group or channel that can take members.</param>
    /// <param name="activeRoomId">Returns the active room id.</param>
    /// <param name="selfMemberId">Returns the signed-in member id.</param>
    /// <param name="joinedMembers">Returns the members already in the active room.</param>
    /// <param name="onMembersAdded">Invoked after the members were added successfully.</param>
    public AddRoomMembersModalViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<bool> canOpen,
        Func<Guid> activeRoomId,
        Func<Guid> selfMemberId,
        Func<IReadOnlyList<ConversationMemberItem>> joinedMembers,
        Func<CancellationToken, Task> onMembersAdded)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(canOpen);
        ArgumentNullException.ThrowIfNull(activeRoomId);
        ArgumentNullException.ThrowIfNull(selfMemberId);
        ArgumentNullException.ThrowIfNull(joinedMembers);
        ArgumentNullException.ThrowIfNull(onMembersAdded);
        _session = session;
        _loc = localization;
        _canOpen = canOpen;
        _activeRoomId = activeRoomId;
        _selfMemberId = selfMemberId;
        _joinedMembers = joinedMembers;
        _onMembersAdded = onMembersAdded;
        this.Notice = new ActionNotice(localization);
    }

    /// <summary>Why the members were not added.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the Add Members modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Search query inside the Add Members modal.</summary>
    [ObservableProperty]
    public partial string SearchQuery { get; set; } = string.Empty;

    /// <summary>Number of newly selected candidates to add.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyPropertyChangedFor(nameof(IsSelectionOverLimit))]
    public partial int SelectedCount { get; set; }

    /// <summary>True when at least one candidate is checked and the selection fits one request.</summary>
    public bool CanConfirm => this.SelectedCount > 0 && !this.IsSelectionOverLimit;

    /// <summary>True when more candidates are checked than one add request can carry.</summary>
    public bool IsSelectionOverLimit => !ComposerLimits.SelectionFits(this.SelectedCount, ComposerLimits.MaxMembersPerRequest);

    /// <summary>Localized inline message shown while <see cref="IsSelectionOverLimit"/> is true.</summary>
    public string SelectionLimitText => _loc.Format("SelectionLimitExceededFormat", ComposerLimits.MaxMembersPerRequest);

    /// <summary>Filtered candidates inside the Add Members modal.</summary>
    public ObservableRangeList<AddMemberCandidateViewModel> Candidates { get; } = [];

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        this.Filter();
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task OpenAsync(CancellationToken ct)
    {
        if (!_canOpen())
        {
            return;
        }

        this.SearchQuery = string.Empty;
        this.Notice.Clear();
        this.IsOpen = true;

        HashSet<Guid> joined = [];
        IReadOnlyList<ConversationMemberItem> members = _joinedMembers();
        for (int i = 0; i < members.Count; i++)
        {
            _ = joined.Add(members[i].MemberId);
        }

        List<AddMemberCandidateViewModel> loaded = await MemberDirectoryPicker
            .LoadCandidatesAsync(
                _session,
                _selfMemberId(),
                joined,
                preselectedPeerId: null,
                _loc.AddMembersJoinedLabel,
                this.UpdateSelectedCount,
                ct)
            .ConfigureAwait(true);

        _allCandidates.Clear();
        _allCandidates.AddRange(loaded);

        this.UpdateSelectedCount();
        this.Filter();
    }

    [RelayCommand]
    private void Close()
    {
        this.Notice.Clear();
        this.IsOpen = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync(CancellationToken ct)
    {
        Guid roomId = _activeRoomId();
        if (roomId == Guid.Empty)
        {
            this.IsOpen = false;
            return;
        }

        List<Guid> toAdd = [];
        for (int i = 0; i < _allCandidates.Count; i++)
        {
            if (_allCandidates[i].IsSelected && _allCandidates[i].CanSelect)
            {
                toAdd.Add(_allCandidates[i].MemberId);
            }
        }

        if (toAdd.Count == 0 || !ComposerLimits.SelectionFits(toAdd.Count, ComposerLimits.MaxMembersPerRequest))
        {
            this.IsOpen = toAdd.Count != 0;
            return;
        }

        int turn = this.Notice.Turn;
        if (!await this.Notice.RunAsync(() => _session.AddRoomMembersAsync(roomId, toAdd, ct)).ConfigureAwait(true))
        {
            return;
        }

        if (turn == this.Notice.Turn)
        {
            this.IsOpen = false;
        }

        if (_activeRoomId() == roomId)
        {
            _ = await SaveCall
                .RunAsync(
                    async () =>
                    {
                        await _onMembersAdded(ct).ConfigureAwait(true);
                        return true;
                    },
                    false)
                .ConfigureAwait(true);
        }
    }

    private void Filter()
    {
        FoldedQuery foldedQuery = FoldedQuery.Create(this.SearchQuery);
        List<AddMemberCandidateViewModel> filtered = [];
        for (int i = 0; i < _allCandidates.Count; i++)
        {
            AddMemberCandidateViewModel c = _allCandidates[i];
            if (!foldedQuery.Matches(c.DisplayName)
                && !foldedQuery.Matches(c.RoleLabel))
            {
                continue;
            }

            filtered.Add(c);
        }

        this.Candidates.ReplaceAll(filtered);
    }

    private void UpdateSelectedCount()
    {
        int count = 0;
        for (int i = 0; i < _allCandidates.Count; i++)
        {
            if (_allCandidates[i].IsSelected && _allCandidates[i].CanSelect)
            {
                count++;
            }
        }

        this.SelectedCount = count;
    }
}
