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
    [ObservableProperty]
    public partial string Title { get; private set; }

    /// <summary>Formatted member count subtitle.</summary>
    [ObservableProperty]
    public partial string MemberCountText { get; private set; }

    /// <summary>Avatar initials fallback.</summary>
    [ObservableProperty]
    public partial string Initials { get; private set; }

    /// <summary>Avatar palette index.</summary>
    [ObservableProperty]
    public partial int ColorIndex { get; private set; }

    /// <summary>Cached avatar image bytes.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>True when this group has an assigned personal label.</summary>
    [ObservableProperty]
    public partial bool HasLabel { get; private set; }

    /// <summary>Color index of the primary assigned label.</summary>
    [ObservableProperty]
    public partial int PrimaryLabelColorIndex { get; private set; }

    /// <summary>Name of the primary assigned label.</summary>
    [ObservableProperty]
    public partial string PrimaryLabelName { get; private set; }

    /// <summary>False for the room of a class, campus or team, which the server lets nobody leave.</summary>
    [ObservableProperty]
    public partial bool CanLeave { get; private set; }

    // Which picture the bytes are of.
    internal Guid AvatarObjectId { get; set; }

    // What the room says now; only what differs is raised.
    internal void Take(string title, string memberCountText, int colorIndex, bool hasLabel, int labelColorIndex, string labelName, bool canLeave)
    {
        if (!string.Equals(this.Title, title, StringComparison.Ordinal))
        {
            this.Title = title;
            this.Initials = VietnameseTextFolder.ExtractInitials(title);
        }

        this.MemberCountText = memberCountText;
        this.ColorIndex = colorIndex;
        this.HasLabel = hasLabel;
        this.PrimaryLabelColorIndex = labelColorIndex;
        this.PrimaryLabelName = labelName;
        this.CanLeave = canLeave;
    }

    /// <summary>Opens this group conversation.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task OpenGroupAsync() => _onOpenGroup(this.RoomId);

    /// <summary>Asks whether to leave this group conversation.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task LeaveGroupAsync() => _onLeaveGroup(this.RoomId);
}
