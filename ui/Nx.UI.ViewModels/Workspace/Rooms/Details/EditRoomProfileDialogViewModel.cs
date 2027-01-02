// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;

namespace Nx.UI.ViewModels.Workspace.Rooms.Details;

/// <summary>Edit Group Profile dialog (name, topic, avatar) of the group or channel it was opened for.</summary>
public sealed partial class EditRoomProfileDialogViewModel : ObservableObject
{
    private readonly IRoomManagementWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<Guid, ConversationRoomItem?> _findRoom;
    private readonly Func<CancellationToken, Task<PickedMediaFile?>> _pickImage;
    private readonly Action<ConversationRoomItem, byte[]?> _applySaved;
    private readonly Func<PickedMediaFile, CancellationToken, Task<(OpStatus Status, Guid ObjectId)>>? _uploadChannelAvatar;
    private readonly Func<ConversationRoomItem, string, Guid, bool, CancellationToken, Task<OpStatus>>? _saveChannelGroup;

    /// <summary>Initializes a new <see cref="EditRoomProfileDialogViewModel"/>.</summary>
    /// <param name="session">Workspace session used to upload the avatar and save the profile.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="findRoom">The room as the host holds it now; null when it is not listed.</param>
    /// <param name="pickImage">Opens the platform image picker.</param>
    /// <param name="applySaved">Invoked with the updated room and avatar preview after a successful save; a null preview means the shown one stays.</param>
    /// <param name="uploadChannelAvatar">Optional media uploader when editing an external channel group.</param>
    /// <param name="saveChannelGroup">Optional save handler when editing an external channel group.</param>
    public EditRoomProfileDialogViewModel(
        IRoomManagementWorkspaceSession session,
        LocalizationService localization,
        Func<Guid, ConversationRoomItem?> findRoom,
        Func<CancellationToken, Task<PickedMediaFile?>> pickImage,
        Action<ConversationRoomItem, byte[]?> applySaved,
        Func<PickedMediaFile, CancellationToken, Task<(OpStatus Status, Guid ObjectId)>>? uploadChannelAvatar = null,
        Func<ConversationRoomItem, string, Guid, bool, CancellationToken, Task<OpStatus>>? saveChannelGroup = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(findRoom);
        ArgumentNullException.ThrowIfNull(pickImage);
        ArgumentNullException.ThrowIfNull(applySaved);
        _session = session;
        _loc = localization;
        _findRoom = findRoom;
        _pickImage = pickImage;
        _applySaved = applySaved;
        _uploadChannelAvatar = uploadChannelAvatar;
        _saveChannelGroup = saveChannelGroup;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the Edit Group Profile dialog is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Editable group name input.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>True for a unit's group: its name is the unit's, changed in the admin portal.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameHelpText))]
    public partial bool IsNameLocked { get; set; }

    /// <summary>What a screen reader adds to the name input.</summary>
    public string NameHelpText => this.IsNameLocked ? _loc.ManagedRoomNameNotice : string.Empty;

    /// <summary>Editable group topic/description input.</summary>
    [ObservableProperty]
    public partial string Topic { get; set; } = string.Empty;

    /// <summary>Uploaded S3 avatar object ID for the edited group.</summary>
    [ObservableProperty]
    public partial Guid AvatarObjectId { get; set; }

    /// <summary>Preview bytes for the edited group avatar.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Avatar initials of the edited group, captured when the dialog opens.</summary>
    [ObservableProperty]
    public partial string Initials { get; set; } = string.Empty;

    /// <summary>Avatar color index of the edited group, captured when the dialog opens.</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; set; }

    /// <summary>
    /// Raised with what to say when a save failed although the dialog that asked for it had been closed; an empty
    /// sentence takes back what was said before.
    /// </summary>
    internal event Action<string>? Late;

    /// <summary>True after the picture or the profile was not saved.</summary>
    [ObservableProperty]
    public partial bool SaveFailed { get; set; }

    // Changes on every open and close, so a late answer never closes or edits a later dialog.
    private int _dialog;

    // The room the form was filled from and what it held then: a field still equal to it was not changed here.
    private Guid _roomId;
    private string _openedName = string.Empty;
    private string _openedTopic = string.Empty;
    private Guid _openedAvatarObjectId;
    private bool _pickedAvatar;

    /// <summary>Fills the form from <paramref name="room"/> and shows the dialog.</summary>
    /// <param name="room">Room being edited.</param>
    /// <param name="avatarBytes">Current avatar preview bytes.</param>
    /// <param name="initials">Avatar initials shown while no avatar image exists.</param>
    /// <param name="colorIndex">Avatar background color index.</param>
    public void Open(ConversationRoomItem room, byte[]? avatarBytes, string initials, int colorIndex)
    {
        ArgumentNullException.ThrowIfNull(room);
        _roomId = room.RoomId;
        _openedName = room.Title.Trim();
        _openedTopic = room.Topic.Trim();
        _openedAvatarObjectId = room.AvatarObjectId;
        _pickedAvatar = false;
        this.IsNameLocked = room.ManagedUnitKind != OrganizationUnitKind.None;
        this.Name = room.Title;
        this.Topic = room.Topic;
        this.AvatarObjectId = room.AvatarObjectId;
        this.AvatarBytes = avatarBytes;
        this.Initials = initials;
        this.ColorIndex = colorIndex;
        this.SaveFailed = false;
        this.Late?.Invoke(string.Empty);
        _dialog++;
        this.IsOpen = true;
    }

    /// <summary>Shows a locked name as the room holds it now, after it was changed in the admin portal.</summary>
    internal void Follow(ConversationRoomItem room)
    {
        if (this.IsOpen && this.IsNameLocked && room.RoomId == _roomId)
        {
            this.Name = room.Title;
        }
    }

    [RelayCommand]
    private void Close()
    {
        _dialog++;
        this.IsOpen = false;
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAvatarAsync(CancellationToken ct)
    {
        Guid roomId = _roomId;
        int dialog = _dialog;
        if (roomId == Guid.Empty)
        {
            return;
        }

        PickedMediaFile? file = await _pickImage(ct).ConfigureAwait(true);
        if (file is null || dialog != _dialog)
        {
            return;
        }

        ConversationRoomItem? currentRoom = _findRoom(roomId);
        this.SaveFailed = currentRoom is null;
        if (this.SaveFailed)
        {
            return;
        }

        (OpStatus status, Guid objectId) = currentRoom!.Section == WorkspaceSection.Omnichannel && _uploadChannelAvatar is not null
            ? await SessionCallGuard.RunAsync(() => _uploadChannelAvatar(file, ct), (OpStatus.Unavailable, Guid.Empty)).ConfigureAwait(true)
            : await SessionCallGuard.RunAsync(() => _session.UploadRoomAvatarAsync(roomId, file, ct), (OpStatus.Unavailable, Guid.Empty)).ConfigureAwait(true);
        if (dialog != _dialog)
        {
            return;
        }

        this.SaveFailed = status != OpStatus.Ok || objectId == Guid.Empty;
        if (!this.SaveFailed)
        {
            this.AvatarObjectId = objectId;
            this.AvatarBytes = file.Data;
            _pickedAvatar = true;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveAsync(CancellationToken ct)
    {
        Guid roomId = _roomId;
        if (roomId == Guid.Empty)
        {
            return;
        }

        ConversationRoomItem? room = _findRoom(roomId);
        if (room is null)
        {
            this.SaveFailed = true;
            return;
        }

        // What was not changed here goes out as the room holds it now, not as it was when the dialog opened.
        string name = (this.Name ?? string.Empty).Trim();
        // A locked name goes out exactly as the room holds it: the server refuses any other.
        if (name == _openedName || room.ManagedUnitKind != OrganizationUnitKind.None)
        {
            name = room.Title;
        }

        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        string topic = (this.Topic ?? string.Empty).Trim();
        if (topic == _openedTopic)
        {
            topic = room.Topic;
        }

        Guid avatarObjectId = _pickedAvatar ? this.AvatarObjectId : room.AvatarObjectId;
        byte[]? avatarBytes = _pickedAvatar || avatarObjectId == _openedAvatarObjectId ? this.AvatarBytes : null;
        int opened = _dialog;
        this.SaveFailed = false;
        OpStatus status = room.Section == WorkspaceSection.Omnichannel && _saveChannelGroup is not null
            ? await SessionCallGuard
                .RunAsync(() => _saveChannelGroup(room, name, avatarObjectId, _pickedAvatar, ct), OpStatus.Unavailable)
                .ConfigureAwait(true)
            : await SessionCallGuard
                .RunAsync(() => _session.UpdateRoomProfileAsync(roomId, name, topic, avatarObjectId, ct), OpStatus.Unavailable)
                .ConfigureAwait(true);

        if (status == OpStatus.Ok && _findRoom(roomId) is { } current)
        {
            ConversationRoomItem updated = current with
            {
                Title = name,
                Topic = topic,
                AvatarObjectId = avatarObjectId,
            };
            _applySaved(updated, avatarBytes);
        }

        if (opened != _dialog)
        {
            this.Late?.Invoke(status == OpStatus.Ok ? string.Empty : _loc.SaveFailedNotice);
            return;
        }

        this.SaveFailed = status != OpStatus.Ok;
        this.IsOpen = this.SaveFailed;
    }
}
