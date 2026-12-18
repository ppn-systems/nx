// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>Edit Group Profile modal (name, topic, avatar) of the active group or channel.</summary>
public sealed partial class EditRoomProfileModalViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<Guid> _activeRoomId;
    private readonly Func<ConversationRoomItem?> _activeRoom;
    private readonly Func<CancellationToken, Task<PickedMediaFile?>> _pickImage;
    private readonly Action<ConversationRoomItem, byte[]?> _applySaved;

    /// <summary>Initializes a new <see cref="EditRoomProfileModalViewModel"/>.</summary>
    /// <param name="session">Workspace session used to upload the avatar and save the profile.</param>
    /// <param name="localization">Localized resource accessor.</param>
    /// <param name="activeRoomId">Returns the active room id.</param>
    /// <param name="activeRoom">Returns the active room, or <see langword="null"/> when none is selected.</param>
    /// <param name="pickImage">Opens the platform image picker.</param>
    /// <param name="applySaved">Invoked with the updated room and avatar preview after a successful save.</param>
    public EditRoomProfileModalViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<Guid> activeRoomId,
        Func<ConversationRoomItem?> activeRoom,
        Func<CancellationToken, Task<PickedMediaFile?>> pickImage,
        Action<ConversationRoomItem, byte[]?> applySaved)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(activeRoomId);
        ArgumentNullException.ThrowIfNull(activeRoom);
        ArgumentNullException.ThrowIfNull(pickImage);
        ArgumentNullException.ThrowIfNull(applySaved);
        _session = session;
        _loc = localization;
        _activeRoomId = activeRoomId;
        _activeRoom = activeRoom;
        _pickImage = pickImage;
        _applySaved = applySaved;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L => _loc;

    /// <summary>True when the Edit Group Profile modal is visible.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Editable group name input.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Editable group topic/description input.</summary>
    [ObservableProperty]
    public partial string Topic { get; set; } = string.Empty;

    /// <summary>Uploaded S3 avatar object ID for the edited group.</summary>
    [ObservableProperty]
    public partial Guid AvatarObjectId { get; set; }

    /// <summary>Preview bytes for the edited group avatar.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Avatar initials of the edited group, captured when the modal opens.</summary>
    [ObservableProperty]
    public partial string Initials { get; set; } = string.Empty;

    /// <summary>Avatar color index of the edited group, captured when the modal opens.</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; set; }

    /// <summary>Fills the form from <paramref name="room"/> and shows the modal.</summary>
    /// <param name="room">Room being edited.</param>
    /// <param name="avatarBytes">Current avatar preview bytes.</param>
    /// <param name="initials">Avatar initials shown while no avatar image exists.</param>
    /// <param name="colorIndex">Avatar background color index.</param>
    public void Open(ConversationRoomItem room, byte[]? avatarBytes, string initials, int colorIndex)
    {
        ArgumentNullException.ThrowIfNull(room);
        this.Name = room.Title;
        this.Topic = room.Topic;
        this.AvatarObjectId = room.AvatarObjectId;
        this.AvatarBytes = avatarBytes;
        this.Initials = initials;
        this.ColorIndex = colorIndex;
        this.IsOpen = true;
    }

    [RelayCommand]
    private void Close() => this.IsOpen = false;

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task PickAvatarAsync(CancellationToken ct)
    {
        if (_activeRoomId() == Guid.Empty)
        {
            return;
        }

        PickedMediaFile? file = await _pickImage(ct).ConfigureAwait(true);
        if (file is null)
        {
            return;
        }

        (OpStatus status, Guid objectId) = await _session.UploadRoomAvatarAsync(_activeRoomId(), file, ct).ConfigureAwait(true);
        if (status == OpStatus.Ok && objectId != Guid.Empty)
        {
            this.AvatarObjectId = objectId;
            this.AvatarBytes = file.Data;
        }
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SaveAsync(CancellationToken ct)
    {
        ConversationRoomItem? room = _activeRoom();
        string name = (this.Name ?? string.Empty).Trim();
        if (room is null || string.IsNullOrEmpty(name))
        {
            return;
        }

        string topic = (this.Topic ?? string.Empty).Trim();
        OpStatus status = await _session
            .UpdateRoomProfileAsync(room.RoomId, name, topic, this.AvatarObjectId, ct)
            .ConfigureAwait(true);

        this.IsOpen = false;
        if (status == OpStatus.Ok)
        {
            ConversationRoomItem updated = room with
            {
                Title = name,
                Topic = topic,
                AvatarObjectId = this.AvatarObjectId,
            };
            _applySaved(updated, this.AvatarBytes);
        }
    }
}
