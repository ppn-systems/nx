// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Rooms;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>Create Group modal: invite-only group with selected colleagues and optional avatar.</summary>
public sealed partial class CreateGroupModalViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<Guid> _selfMemberId;
    private readonly Func<CancellationToken, Task<PickedMediaFile?>> _pickImage;
    private readonly Action<ConversationRoomItem> _insertRoom;
    private readonly Func<ConversationRoomItem, CancellationToken, Task> _openCreatedRoom;
    private readonly List<AddMemberCandidateViewModel> _allCandidates = [];
    private PickedMediaFile? _avatarFile;

    /// <summary>Initializes a new <see cref="CreateGroupModalViewModel"/>.</summary>
    /// <param name="session">Workspace session used for the directory, group creation and avatar upload.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="selfMemberId">Returns the signed-in member id.</param>
    /// <param name="pickImage">Opens the platform image picker.</param>
    /// <param name="insertRoom">Inserts the created room at the top of the room list.</param>
    /// <param name="openCreatedRoom">Navigates into the created room.</param>
    public CreateGroupModalViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<Guid> selfMemberId,
        Func<CancellationToken, Task<PickedMediaFile?>> pickImage,
        Action<ConversationRoomItem> insertRoom,
        Func<ConversationRoomItem, CancellationToken, Task> openCreatedRoom)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(selfMemberId);
        ArgumentNullException.ThrowIfNull(pickImage);
        ArgumentNullException.ThrowIfNull(insertRoom);
        ArgumentNullException.ThrowIfNull(openCreatedRoom);
        _session = session;
        _loc = localization;
        _selfMemberId = selfMemberId;
        _pickImage = pickImage;
        _insertRoom = insertRoom;
        _openCreatedRoom = openCreatedRoom;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the Create Group modal overlay is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True after the group was not created.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    /// <summary>True after a group was created whose picture was not set; stays until dismissed.</summary>
    [ObservableProperty]
    public partial bool IsAvatarNotSetNoticeVisible { get; set; }

    /// <summary>New group name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>New group description.</summary>
    [ObservableProperty]
    public partial string Topic { get; set; } = string.Empty;

    /// <summary>Selected preview image bytes for the new group avatar.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Search filter for colleague selection.</summary>
    [ObservableProperty]
    public partial string MemberSearchQuery { get; set; } = string.Empty;

    /// <summary>Number of colleagues checked to be invited.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    [NotifyPropertyChangedFor(nameof(IsSelectionOverLimit))]
    public partial int SelectedCount { get; set; }

    /// <summary>True when the new group has a non-empty name and the invitation fits one request.</summary>
    public bool CanConfirm => !string.IsNullOrWhiteSpace(this.Name) && !this.IsSelectionOverLimit;

    /// <summary>True when more colleagues are checked than one create request can carry.</summary>
    public bool IsSelectionOverLimit => !ComposerLimits.SelectionFits(this.SelectedCount, ComposerLimits.MaxMembersPerRequest);

    /// <summary>Localized inline message shown while <see cref="IsSelectionOverLimit"/> is true.</summary>
    public string SelectionLimitText => _loc.Format("SelectionLimitExceededFormat", ComposerLimits.MaxMembersPerRequest);

    /// <summary>Filtered colleagues available to invite.</summary>
    public ObservableRangeList<AddMemberCandidateViewModel> Candidates { get; } = [];

    /// <summary>
    /// Opens the modal with a preselected peer and loads organization colleagues to invite.
    /// Not a command, so callers bypass the concurrency guard of <see cref="OpenCommand"/>.
    /// </summary>
    /// <param name="preselectedPeerMemberId">Colleague checked from the start, or <see langword="null"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A task that completes once the candidate list is loaded.</returns>
    public async Task OpenWithPreselectedAsync(Guid? preselectedPeerMemberId, CancellationToken ct)
    {
        this.Name = string.Empty;
        this.Topic = string.Empty;
        this.AvatarBytes = null;
        _avatarFile = null;
        this.MemberSearchQuery = string.Empty;
        this.SaveFailed = false;
        this.IsAvatarNotSetNoticeVisible = false;
        this.IsOpen = true;

        List<AddMemberCandidateViewModel> loaded = await MemberDirectoryPicker
            .LoadCandidatesAsync(
                _session,
                _selfMemberId(),
                alreadyJoinedIds: null,
                preselectedPeerMemberId,
                string.Empty,
                this.UpdateSelectedCount,
                ct)
            .ConfigureAwait(true);

        _allCandidates.Clear();
        _allCandidates.AddRange(loaded);
        this.UpdateSelectedCount();

        this.Filter();
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task OpenAsync(CancellationToken ct) => this.OpenWithPreselectedAsync(null, ct);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAvatarAsync(CancellationToken ct)
    {
        PickedMediaFile? file = await _pickImage(ct).ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        _avatarFile = file;
        this.AvatarBytes = file.Data;
    }

    partial void OnMemberSearchQueryChanged(string value)
    {
        _ = value;
        this.Filter();
    }

    private void UpdateSelectedCount()
    {
        int count = 0;
        for (int i = 0; i < _allCandidates.Count; i++)
        {
            if (_allCandidates[i].IsSelected)
            {
                count++;
            }
        }

        this.SelectedCount = count;
    }

    private void Filter()
        => this.Candidates.ReplaceAll(
            MemberDirectoryPicker.FilterCandidates(_allCandidates, this.MemberSearchQuery));

    [RelayCommand]
    private void Close()
    {
        _avatarFile = null;
        this.IsOpen = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync(CancellationToken ct)
    {
        string trimmedName = (this.Name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName) || this.IsSelectionOverLimit)
        {
            return;
        }

        string trimmedTopic = (this.Topic ?? string.Empty).Trim();
        List<Guid> initialMemberIds = [];
        for (int i = 0; i < _allCandidates.Count; i++)
        {
            if (_allCandidates[i].IsSelected)
            {
                initialMemberIds.Add(_allCandidates[i].MemberId);
            }
        }

        this.SaveFailed = false;
        ConversationRoomItem? created = await SaveCall
            .RunAsync<ConversationRoomItem?>(
                async () => await _session
                    .CreateChannelAsync(trimmedName, trimmedTopic, isPrivate: true, initialMemberIds, ct)
                    .ConfigureAwait(true),
                null)
            .ConfigureAwait(true);
        // The session answers a refusal with a room without an id.
        if (created is null || created.RoomId == Guid.Empty)
        {
            this.SaveFailed = true;
            return;
        }

        // The group exists from here on: whatever fails next, the dialog closes so it is not created twice.
        bool avatarNotSet = false;
        if (_avatarFile is { } avatarFile)
        {
            _avatarFile = null;
            (created, avatarNotSet) = await this.SetAvatarAsync(created, trimmedName, trimmedTopic, avatarFile, ct).ConfigureAwait(true);
        }

        _insertRoom(created);
        this.IsOpen = false;
        this.IsAvatarNotSetNoticeVisible = avatarNotSet;
        _ = await SaveCall
            .RunAsync(
                async () =>
                {
                    await _openCreatedRoom(created, ct).ConfigureAwait(true);
                    return true;
                },
                false)
            .ConfigureAwait(true);
    }

    [RelayCommand]
    private void DismissAvatarNotice() => this.IsAvatarNotSetNoticeVisible = false;

    // Cancellation is caught too: the group already exists, so nothing may leave the dialog open.
    [SuppressMessage("Design", "CA1031", Justification = "Any failure here means the picture was not set; the notice says so.")]
    private async Task<(ConversationRoomItem Room, bool NotSet)> SetAvatarAsync(
        ConversationRoomItem created,
        string name,
        string topic,
        PickedMediaFile avatarFile,
        CancellationToken ct)
    {
        try
        {
            (OpStatus uploadStatus, Guid avatarObjectId) = await _session
                .UploadRoomAvatarAsync(created.RoomId, avatarFile, ct)
                .ConfigureAwait(true);
            if (uploadStatus != OpStatus.Ok || avatarObjectId == Guid.Empty)
            {
                return (created, true);
            }

            OpStatus saved = await _session
                .UpdateRoomProfileAsync(created.RoomId, name, topic, avatarObjectId, ct)
                .ConfigureAwait(true);
            return saved == OpStatus.Ok
                ? (created with { AvatarObjectId = avatarObjectId, AvatarBytes = avatarFile.Data }, false)
                : (created, true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SaveCall.Record(ex);
            return (created, true);
        }
    }
}
