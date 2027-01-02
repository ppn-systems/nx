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
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Collections;
using Nx.UI.ViewModels.Workspace.Composer;

namespace Nx.UI.ViewModels.Workspace.Conversations.NewChat;

/// <summary>Create Group dialog: a group with selected colleagues, an optional avatar and, with the right, open to all.</summary>
public sealed partial class CreateGroupDialogViewModel : ObservableObject
{
    private const string CreatePublicPermission = "chat.channel.create_public";

    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<Guid> _selfMemberId;
    private readonly Func<CancellationToken, Task<PickedMediaFile?>> _pickImage;
    private readonly Action<ConversationRoomItem> _insertRoom;
    private readonly Func<ConversationRoomItem, CancellationToken, Task> _openCreatedRoom;
    private readonly MemberCandidates _members;
    private readonly Func<CancellationToken, Task> _reloadRooms;
    private PickedMediaFile? _avatarFile;

    // Changes on every open and close, so a late answer never closes or edits a later dialog.
    private int _dialog;

    /// <summary>Initializes a new <see cref="CreateGroupDialogViewModel"/>.</summary>
    /// <param name="session">Workspace session used for the directory, group creation and avatar upload.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="selfMemberId">Returns the signed-in member id.</param>
    /// <param name="pickImage">Opens the platform image picker.</param>
    /// <param name="insertRoom">Inserts the created room at the top of the room list.</param>
    /// <param name="openCreatedRoom">Navigates into the created room.</param>
    /// <param name="reloadRooms">Reads the room list again after a creation that got no answer.</param>
    /// <param name="time">Clock of the search delay; the system clock when null.</param>
    public CreateGroupDialogViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<Guid> selfMemberId,
        Func<CancellationToken, Task<PickedMediaFile?>> pickImage,
        Action<ConversationRoomItem> insertRoom,
        Func<ConversationRoomItem, CancellationToken, Task> openCreatedRoom,
        Func<CancellationToken, Task> reloadRooms,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(reloadRooms);
        _reloadRooms = reloadRooms;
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
        _members = new MemberCandidates(localization, this.UpdateSelectedCount);
        this.Search = new MemberSearch(session, localization, time ?? TimeProvider.System, this.ShowCandidates);
    }

    /// <summary>The colleague search behind the checklist.</summary>
    public MemberSearch Search { get; }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the Create Group dialog overlay is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>True after the group was not created.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    /// <summary>True after a creation got no answer: the group may exist.</summary>
    [ObservableProperty]
    public partial bool MayAlreadyExist { get; set; }

    /// <summary>Text shown after the dialog was closed before the server said the group was not created.</summary>
    [ObservableProperty]
    public partial string LateFailureText { get; set; } = string.Empty;

    /// <summary>True when <see cref="LateFailureText"/> has something to show.</summary>
    [ObservableProperty]
    public partial bool IsLateFailureVisible { get; set; }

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

    /// <summary>True when anyone in the organization can find and join the new group.</summary>
    [ObservableProperty]
    public partial bool IsPublic { get; set; }

    /// <summary>True when the member may create such a group, as of the opening of the dialog.</summary>
    [ObservableProperty]
    public partial bool CanCreatePublic { get; set; }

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
    /// Opens the dialog with a preselected peer and searches organization colleagues to invite.
    /// Not a command, so callers bypass the concurrency guard of <see cref="OpenCommand"/>.
    /// </summary>
    /// <param name="preselectedPeerMemberId">Colleague checked from the start, or <see langword="null"/>.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>A task that completes once the first page of candidates is listed.</returns>
    public async Task OpenWithPreselectedAsync(Guid? preselectedPeerMemberId, CancellationToken ct)
    {
        this.Name = string.Empty;
        this.Topic = string.Empty;
        this.IsPublic = false;
        this.CanCreatePublic = _session.Account.EffectivePermissions.Contains(CreatePublicPermission);
        this.AvatarBytes = null;
        _avatarFile = null;
        this.Search.Close();
        this.MemberSearchQuery = string.Empty;
        this.SaveFailed = false;
        this.MayAlreadyExist = false;
        this.IsLateFailureVisible = false;
        this.IsAvatarNotSetNoticeVisible = false;
        int dialog = ++_dialog;
        this.IsOpen = true;

        _members.Reset([], string.Empty);
        if (preselectedPeerMemberId is { } peer && peer != _selfMemberId())
        {
            // Ticked from the start, whether or not a page holds them.
            _members.Select(peer, _loc.AgentAvailabilityUnknownMember);
        }

        this.UpdateSelectedCount();
        Task firstPage = this.Search.OpenAsync();
        if (preselectedPeerMemberId is { } selected)
        {
            IReadOnlyDictionary<Guid, string> names = await SessionCallGuard
                .RunAsync(
                    () => _session.ResolveMemberNamesAsync([selected], ct),
                    new Dictionary<Guid, string>())
                .ConfigureAwait(true);
            if (dialog == _dialog && names.TryGetValue(selected, out string? name))
            {
                _members.Rename(selected, name);
                this.ShowCandidates();
            }
        }

        await firstPage.ConfigureAwait(true);
        if (preselectedPeerMemberId is { } preselected
            && dialog == _dialog
            && await this.CannotBeAddedAsync(preselected, ct).ConfigureAwait(true)
            && dialog == _dialog)
        {
            _members.Remove(preselected);
            this.UpdateSelectedCount();
            this.ShowCandidates();
        }
    }

    // A direct chat outlives a disabled or erased peer, and one of them makes the whole create fail. The search offers
    // active members only, so the peer is looked for under their own email; without a usable answer they stay ticked.
    private async Task<bool> CannotBeAddedAsync(Guid memberId, CancellationToken ct)
    {
        if (memberId == _selfMemberId() || Holds(this.Search.Results, memberId))
        {
            return false;
        }

        (OpStatus status, MemberProfileModel? profile) = await SessionCallGuard
            .RunAsync(
                () => _session.GetMemberProfileAsync(memberId, ct),
                (OpStatus.Unavailable, null))
            .ConfigureAwait(true);
        if (status == OpStatus.NotFound)
        {
            return true;
        }

        if (status != OpStatus.Ok || profile is null)
        {
            return false;
        }

        // An erased member has a blank name.
        if (string.IsNullOrWhiteSpace(profile.DisplayName))
        {
            return true;
        }

        if (profile.Email.Length == 0)
        {
            return false;
        }

        MemberSearchPage? page = await SessionCallGuard
            .RunAsync<MemberSearchPage?>(
                async () => await _session
                    .SearchOrganizationMembersAsync(profile.Email[..Math.Min(profile.Email.Length, MemberSearch.MaxQueryLength)], null, ct)
                    .ConfigureAwait(true),
                null)
            .ConfigureAwait(true);
        return page is { Status: OpStatus.Ok, Next: null } && !Holds(page.Members, memberId);
    }

    private static bool Holds(IReadOnlyList<ConversationMemberItem> members, Guid memberId)
    {
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].MemberId == memberId)
            {
                return true;
            }
        }

        return false;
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

    partial void OnMemberSearchQueryChanged(string value) => this.Search.SetQuery(value);

    private void UpdateSelectedCount() => this.SelectedCount = _members.SelectedIds().Count;

    private void ShowCandidates() => this.Candidates.ReplaceAll(_members.Show(this.Search.Results));

    [RelayCommand]
    private void Close()
    {
        _avatarFile = null;
        _dialog++;
        this.IsOpen = false;
        this.Search.Close();
    }

    [RelayCommand]
    private void DismissLateFailure() => this.IsLateFailureVisible = false;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task ConfirmAsync(CancellationToken ct)
    {
        string trimmedName = (this.Name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName) || this.IsSelectionOverLimit)
        {
            return;
        }

        string trimmedTopic = (this.Topic ?? string.Empty).Trim();
        List<Guid> initialMemberIds = _members.SelectedIds();

        this.SaveFailed = false;
        this.MayAlreadyExist = false;
        this.IsLateFailureVisible = false;
        int dialog = _dialog;
        PickedMediaFile? avatar = _avatarFile;
        ConversationRoomItem? created;
        try
        {
            created = await _session
                .CreateChannelAsync(trimmedName, trimmedTopic, isPrivate: !(this.IsPublic && this.CanCreatePublic), initialMemberIds, ct)
                .ConfigureAwait(true);
        }
        catch (Exception ex) when (SessionCallGuard.IsFailure(ex))
        {
            // No answer: the server may have created the group, and a second try would create another.
            SessionCallGuard.Record(ex);
            _ = await SessionCallGuard
                .RunAsync(
                    async () =>
                    {
                        await _reloadRooms(ct).ConfigureAwait(true);
                        return true;
                    },
                    false)
                .ConfigureAwait(true);
            this.ReportNotCreated(dialog, mayExist: true);
            return;
        }

        if (created is null || created.RoomId == Guid.Empty)
        {
            this.ReportNotCreated(dialog, mayExist: false);
            return;
        }

        // The group exists from here on: whatever fails next, the dialog closes so it is not created twice.
        bool avatarNotSet = false;
        if (avatar is { } avatarFile)
        {
            (created, avatarNotSet) = await this.SetAvatarAsync(created, trimmedName, trimmedTopic, avatarFile, ct).ConfigureAwait(true);
        }

        _insertRoom(created);
        this.IsAvatarNotSetNoticeVisible = avatarNotSet;
        if (dialog != _dialog)
        {
            // The member moved on: the group is listed, and whatever they opened since stays.
            return;
        }

        _avatarFile = null;
        this.IsOpen = false;
        this.Search.Close();
        _ = await SessionCallGuard
            .RunAsync(
                async () =>
                {
                    await _openCreatedRoom(created, ct).ConfigureAwait(true);
                    return true;
                },
                false)
            .ConfigureAwait(true);
    }

    private void ReportNotCreated(int dialog, bool mayExist)
    {
        if (dialog == _dialog)
        {
            this.SaveFailed = !mayExist;
            this.MayAlreadyExist = mayExist;
            return;
        }

        this.LateFailureText = mayExist ? _loc.GroupMayExistNotice : _loc.SaveFailedNotice;
        this.IsLateFailureVisible = true;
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
            SessionCallGuard.Record(ex);
            return (created, true);
        }
    }
}
