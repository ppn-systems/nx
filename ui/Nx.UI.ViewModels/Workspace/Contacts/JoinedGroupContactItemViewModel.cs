// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>
/// Joined group or channel row in the Contacts workspace.
/// </summary>
public sealed partial class JoinedGroupContactItemViewModel : ObservableObject
{
    private readonly Func<Guid, Task> _onOpenGroup;
    private readonly Func<Guid, Task> _onLeaveGroup;

    /// <summary>Initializes a new <see cref="JoinedGroupContactItemViewModel"/>.</summary>
    public JoinedGroupContactItemViewModel(
        Guid roomId,
        string title,
        string memberCountText,
        int colorIndex,
        byte[]? avatarBytes,
        bool hasLabel,
        int primaryLabelColorIndex,
        string primaryLabelName,
        bool canLeave,
        LocalizationService localization,
        Func<Guid, Task> onOpenGroup,
        Func<Guid, Task> onLeaveGroup)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(onOpenGroup);
        ArgumentNullException.ThrowIfNull(onLeaveGroup);

        this.RoomId = roomId;
        this.Title = title;
        this.MemberCountText = memberCountText;
        this.Initials = VietnameseTextFolder.ExtractInitials(title);
        this.ColorIndex = colorIndex;
        this.AvatarBytes = avatarBytes;
        this.HasLabel = hasLabel;
        this.PrimaryLabelColorIndex = primaryLabelColorIndex;
        this.PrimaryLabelName = primaryLabelName;
        this.CanLeave = canLeave;
        this.L = localization;
        _onOpenGroup = onOpenGroup;
        _onLeaveGroup = onLeaveGroup;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>Room identifier.</summary>
    public Guid RoomId { get; }

    /// <summary>Group display name.</summary>
    public string Title { get; }

    /// <summary>Formatted member count subtitle.</summary>
    public string MemberCountText { get; }

    /// <summary>Avatar initials fallback.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>Cached avatar image bytes.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>True when this group has an assigned personal label.</summary>
    public bool HasLabel { get; }

    /// <summary>Color index of the primary assigned label.</summary>
    public int PrimaryLabelColorIndex { get; }

    /// <summary>Name of the primary assigned label.</summary>
    public string PrimaryLabelName { get; }

    /// <summary>False for the room of a class, campus or team, which the server lets nobody leave.</summary>
    public bool CanLeave { get; }

    /// <summary>Opens this group conversation.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task OpenGroupAsync() => _onOpenGroup(this.RoomId);

    /// <summary>Asks whether to leave this group conversation.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task LeaveGroupAsync() => _onLeaveGroup(this.RoomId);
}
