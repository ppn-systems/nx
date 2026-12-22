// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.Contracts.Chat.Rooms;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// Presentation row for a member inside the <c>&lt; Members</c> sub-pane with role and moderation actions.
/// </summary>
public sealed partial class RoomMemberEntryViewModel : ObservableObject
{
    private readonly Func<Guid, Task> _onViewProfile;
    private readonly Func<Guid, RoomMemberRole, Task> _onSetRole;
    private readonly Func<Guid, Task> _onRemove;

    /// <summary>Initializes a new <see cref="RoomMemberEntryViewModel"/>.</summary>
    public RoomMemberEntryViewModel(
        Guid memberId,
        string displayName,
        RoomMemberRole role,
        string roleBadgeText,
        bool isOnline,
        bool isSelf,
        bool callerCanManage,
        Func<Guid, Task> onViewProfile,
        Func<Guid, RoomMemberRole, Task> onSetRole,
        Func<Guid, Task> onRemove)
    {
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = AvatarPalette.FromId(memberId);
        this.RoleBadgeText = roleBadgeText;
        this.HasRoleBadge = !string.IsNullOrEmpty(roleBadgeText);
        this.IsOnline = isOnline;
        this.CanManageTarget = callerCanManage && !isSelf && role != RoomMemberRole.Owner;
        this.CanPromoteToAdmin = this.CanManageTarget && role == RoomMemberRole.Member;
        this.CanDemoteToMember = this.CanManageTarget && role == RoomMemberRole.Moderator;
        _onViewProfile = onViewProfile;
        _onSetRole = onSetRole;
        _onRemove = onRemove;
    }

    /// <summary>Member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Member display name.</summary>
    public string DisplayName { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar color index.</summary>
    public int ColorIndex { get; }

    /// <summary>Localized role badge (<c>Owner</c> / <c>Admin</c> / empty).</summary>
    public string RoleBadgeText { get; }

    /// <summary>True when <see cref="RoleBadgeText"/> is non-empty.</summary>
    public bool HasRoleBadge { get; }

    /// <summary>True if online.</summary>
    public bool IsOnline { get; }

    /// <summary>True when caller can moderate this member.</summary>
    public bool CanManageTarget { get; }

    /// <summary>True when caller can promote this member to Admin.</summary>
    public bool CanPromoteToAdmin { get; }

    /// <summary>True when caller can demote this Admin to Member.</summary>
    public bool CanDemoteToMember { get; }

    /// <summary>Optional decoded avatar bytes.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    [RelayCommand]
    private Task ViewProfileAsync() => _onViewProfile(this.MemberId);

    [RelayCommand]
    private Task PromoteAdminAsync() => _onSetRole(this.MemberId, RoomMemberRole.Moderator);

    [RelayCommand]
    private Task DemoteAdminAsync() => _onSetRole(this.MemberId, RoomMemberRole.Member);

    [RelayCommand]
    private Task RemoveFromRoomAsync() => _onRemove(this.MemberId);
}
