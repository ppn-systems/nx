// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Rooms.Members;

/// <summary>Add Members dialog of a group or channel: colleague picker with search and confirm.</summary>
public sealed partial class AddRoomMembersDialogViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<bool> _canOpen;
    private readonly Func<Guid> _activeRoomId;
    private readonly Func<Guid> _selfMemberId;
    private readonly Func<IReadOnlyList<ConversationMemberItem>> _joinedMembers;
    private readonly Func<CancellationToken, Task> _onMembersAdded;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly MemberCandidates _members;
    private readonly Func<ConversationRoomItem, bool>? _mayAdd;
    private Guid _openedFor;

    /// <summary>Initializes a new <see cref="AddRoomMembersDialogViewModel"/>.</summary>
    /// <param name="session">Workspace session used for the directory and the add call.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="canOpen">True when the active room is a group or channel that can take members.</param>
    /// <param name="activeRoomId">Returns the active room id.</param>
    /// <param name="findRoom">Reads a room from the list.</param>
    /// <param name="selfMemberId">Returns the signed-in member id.</param>
    /// <param name="joinedMembers">Returns the members already in the active room.</param>
    /// <param name="onMembersAdded">Invoked after the members were added successfully.</param>
    /// <param name="time">Clock of the search delay; the system clock when null.</param>
    /// <param name="mayAdd">True while the caller may add members to a room; always, when null.</param>
    public AddRoomMembersDialogViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<bool> canOpen,
        Func<Guid> activeRoomId,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<Guid> selfMemberId,
        Func<IReadOnlyList<ConversationMemberItem>> joinedMembers,
        Func<CancellationToken, Task> onMembersAdded,
        TimeProvider? time = null,
        Func<ConversationRoomItem, bool>? mayAdd = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(canOpen);
        ArgumentNullException.ThrowIfNull(activeRoomId);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(selfMemberId);
        ArgumentNullException.ThrowIfNull(joinedMembers);
        ArgumentNullException.ThrowIfNull(onMembersAdded);
        _session = session;
        _loc = localization;
        _canOpen = canOpen;
        _activeRoomId = activeRoomId;
        _findRoom = findRoom;
        _selfMemberId = selfMemberId;
        _joinedMembers = joinedMembers;
        _onMembersAdded = onMembersAdded;
        _mayAdd = mayAdd;
        this.Notice = new ActionNotice(localization);
        _members = new MemberCandidates(localization, this.UpdateSelectedCount);
        this.Search = new MemberSearch(session.MemberDirectory, localization, time ?? TimeProvider.System, this.ShowCandidates);
    }

    /// <summary>The colleague search behind the list.</summary>
    public MemberSearch Search { get; }

    /// <summary>Why the members were not added.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the Add Members dialog is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Search query inside the Add Members dialog.</summary>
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
    public string SelectionLimitText => _loc.Format(nameof(LocalizationService.SelectionLimitExceededFormat), ComposerLimits.MaxMembersPerRequest);

    /// <summary>Filtered candidates inside the Add Members dialog.</summary>
    public ObservableRangeList<AddMemberCandidateViewModel> Candidates { get; } = [];

    partial void OnSearchQueryChanged(string value) => this.Search.SetQuery(value);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task OpenAsync()
    {
        if (!_canOpen())
        {
            return Task.CompletedTask;
        }

        this.Search.Close();
        this.SearchQuery = string.Empty;
        this.Notice.Clear();
        _openedFor = _activeRoomId();
        this.IsOpen = true;

        HashSet<Guid> joined = [];
        IReadOnlyList<ConversationMemberItem> members = _joinedMembers();
        for (int i = 0; i < members.Count; i++)
        {
            _ = joined.Add(members[i].MemberId);
        }

        _ = joined.Remove(_selfMemberId());
        _members.Reset(joined, _loc.AddMembersJoinedLabel);
        this.UpdateSelectedCount();
        return this.Search.OpenAsync();
    }

    [RelayCommand]
    private void Close()
    {
        this.Notice.Clear();
        this.IsOpen = false;
        this.Search.Close();
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync(CancellationToken ct)
    {
        Guid roomId = _openedFor;
        if (roomId == Guid.Empty)
        {
            this.IsOpen = false;
            return;
        }

        List<Guid> toAdd = _members.SelectedIds();

        if (toAdd.Count == 0 || !ComposerLimits.SelectionFits(toAdd.Count, ComposerLimits.MaxMembersPerRequest))
        {
            this.IsOpen = toAdd.Count != 0;
            return;
        }

        int turn = this.Notice.Turn;
        // Also when the command is called after the right went away and the dialog closed.
        ConversationRoomItem? room = _findRoom(roomId) is { Kind: ConversationKind.PublicChannel or ConversationKind.PrivateChannel } found ? found : null;
        OpStatus refusal = room is null ? OpStatus.NotFound : _mayAdd?.Invoke(room) == false ? OpStatus.Forbidden : OpStatus.Ok;
        if (!await this.Notice
                .RunAsync(() => refusal == OpStatus.Ok ? _session.RoomManagement.AddRoomMembersAsync(roomId, toAdd, ct) : Task.FromResult(refusal))
                .ConfigureAwait(true))
        {
            return;
        }

        if (turn == this.Notice.Turn)
        {
            this.IsOpen = false;
            this.Search.Close();
        }

        if (_activeRoomId() == roomId)
        {
            _ = await SessionCallGuard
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

    private void UpdateSelectedCount() => this.SelectedCount = _members.SelectedIds().Count;

    private void ShowCandidates() => this.Candidates.ReplaceAll(_members.Show(this.Search.Results));
}
