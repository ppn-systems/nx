// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>
/// Card item representing a pending group or channel invitation.
/// </summary>
public sealed partial class RoomInvitationItemViewModel : ObservableObject
{
    private readonly Func<Guid, bool, Task> _onRespond;

    /// <summary>Initializes a new <see cref="RoomInvitationItemViewModel"/>.</summary>
    public RoomInvitationItemViewModel(
        Guid invitationId,
        string roomName,
        string invitedBySubtitle,
        int colorIndex,
        LocalizationService localization,
        Func<Guid, bool, Task> onRespond)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(onRespond);

        this.InvitationId = invitationId;
        this.RoomName = roomName;
        this.InvitedBySubtitle = invitedBySubtitle;
        this.Initials = VietnameseTextFolder.ExtractInitials(roomName);
        this.ColorIndex = colorIndex;
        this.L = localization;
        _onRespond = onRespond;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>Invitation identifier.</summary>
    public Guid InvitationId { get; }

    /// <summary>Target group or channel name.</summary>
    public string RoomName { get; }

    /// <summary>Formatted inviter and member-count subtitle.</summary>
    public string InvitedBySubtitle { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>Picture, or <see langword="null"/> while there is none: the initials stand then.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Accepts the group invitation and joins the group.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task AcceptAsync() => _onRespond(this.InvitationId, true);

    /// <summary>Declines the group invitation.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task RejectAsync() => _onRespond(this.InvitationId, false);
}
