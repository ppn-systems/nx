// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Text;
using Nx.UI.Core.Text.Search;

namespace Nx.UI.ViewModels.Workspace.Conversations.NewChat;

/// <summary>
/// Candidate organization colleague row inside the Add Members dialog.
/// </summary>
public sealed partial class AddMemberCandidateViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;

    /// <summary>Initializes a new <see cref="AddMemberCandidateViewModel"/>.</summary>
    public AddMemberCandidateViewModel(
        Guid memberId,
        string displayName,
        string roleLabel,
        bool isAlreadyJoined,
        string joinedLabel,
        Action onSelectionChanged)
    {
        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.RoleLabel = roleLabel;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = AvatarPalette.FromId(memberId);
        this.IsAlreadyJoined = isAlreadyJoined;
        this.CanSelect = !isAlreadyJoined;
        this.JoinedLabel = joinedLabel;
        _onSelectionChanged = onSelectionChanged;
    }

    /// <summary>Member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Colleague display name.</summary>
    public string DisplayName { get; }

    /// <summary>Organization role label.</summary>
    public string RoleLabel { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar color index.</summary>
    public int ColorIndex { get; }

    /// <summary>True if already a member of the target room.</summary>
    public bool IsAlreadyJoined { get; }

    /// <summary>True when the candidate can be toggled for addition.</summary>
    public bool CanSelect { get; }

    /// <summary>Localized <c>Joined</c> status label.</summary>
    public string JoinedLabel { get; }

    /// <summary>True when checked for addition.</summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        _ = value;
        _onSelectionChanged();
    }

    [RelayCommand]
    private void ToggleSelect()
    {
        if (this.CanSelect)
        {
            this.IsSelected = !this.IsSelected;
        }
    }
}
