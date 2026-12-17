// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>
/// Member entry displayed in the right-hand room details drawer.
/// </summary>
public sealed class MemberListItemViewModel
{
    /// <summary>Initializes a new <see cref="MemberListItemViewModel"/>.</summary>
    public MemberListItemViewModel(
        Guid memberId,
        string displayName,
        string avatarInitials,
        int avatarColorIndex,
        string roleLabel,
        bool isOnline)
    {
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.AvatarInitials = avatarInitials;
        this.AvatarColorIndex = avatarColorIndex;
        this.RoleLabel = roleLabel;
        this.IsOnline = isOnline;
    }

    /// <summary>Member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Display name.</summary>
    public string DisplayName { get; }

    /// <summary>Avatar initials.</summary>
    public string AvatarInitials { get; }

    /// <summary>Avatar color palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; }

    /// <summary>Localized role label.</summary>
    public string RoleLabel { get; }

    /// <summary>Online status.</summary>
    public bool IsOnline { get; }
}
