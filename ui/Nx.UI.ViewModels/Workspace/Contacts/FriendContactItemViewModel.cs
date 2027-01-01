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
/// Accepted intra-organization friend row inside the alphabetical Friends list.
/// </summary>
public sealed partial class FriendContactItemViewModel : ContactListRowViewModel
{
    private readonly Func<Guid, Task> _onOpenChat;
    private readonly Func<Guid, Task> _onViewProfile;
    private readonly Func<Guid, Task> _onRemoveFriend;

    /// <summary>Initializes a new <see cref="FriendContactItemViewModel"/>.</summary>
    public FriendContactItemViewModel(
        Guid memberId,
        string displayName,
        string email,
        int colorIndex,
        byte[]? avatarBytes,
        LocalizationService localization,
        Func<Guid, Task> onOpenChat,
        Func<Guid, Task> onViewProfile,
        Func<Guid, Task> onRemoveFriend)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(onOpenChat);
        ArgumentNullException.ThrowIfNull(onViewProfile);
        ArgumentNullException.ThrowIfNull(onRemoveFriend);

        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.Email = email;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = colorIndex;
        this.AvatarBytes = avatarBytes;
        this.L = localization;
        _onOpenChat = onOpenChat;
        _onViewProfile = onViewProfile;
        _onRemoveFriend = onRemoveFriend;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>Friend member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Display name.</summary>
    public string DisplayName { get; }

    /// <summary>Organization email.</summary>
    public string Email { get; }

    /// <summary>Avatar initials fallback.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>Cached avatar image bytes.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Opens a 1-1 direct chat with this friend.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task OpenChatAsync() => _onOpenChat(this.MemberId);

    /// <summary>Opens this friend's profile dialog.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task ViewProfileAsync() => _onViewProfile(this.MemberId);

    /// <summary>Removes this friend from the contact list.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task RemoveFriendAsync() => _onRemoveFriend(this.MemberId);
}
