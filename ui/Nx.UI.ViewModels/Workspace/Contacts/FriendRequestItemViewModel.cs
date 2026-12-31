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
/// Card item representing a pending incoming or outgoing friend request.
/// </summary>
public sealed partial class FriendRequestItemViewModel : ObservableObject
{
    private readonly Func<Guid, bool, Task>? _onRespond;
    private readonly Func<Guid, Task>? _onCancel;
    private readonly Func<Guid, Task>? _onOpenChat;

    /// <summary>Initializes a new <see cref="FriendRequestItemViewModel"/>.</summary>
    public FriendRequestItemViewModel(
        Guid requestId,
        Guid peerMemberId,
        string displayName,
        string dateAndSourceText,
        string greetingText,
        int colorIndex,
        LocalizationService localization,
        Func<Guid, bool, Task>? onRespond = null,
        Func<Guid, Task>? onCancel = null,
        Func<Guid, Task>? onOpenChat = null)
    {
        ArgumentNullException.ThrowIfNull(localization);

        this.RequestId = requestId;
        this.PeerMemberId = peerMemberId;
        this.DisplayName = displayName;
        this.DateAndSourceText = dateAndSourceText;
        this.GreetingText = greetingText;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = colorIndex;
        this.L = localization;
        _onRespond = onRespond;
        _onCancel = onCancel;
        _onOpenChat = onOpenChat;
    }

    /// <summary>Localized resource accessor.</summary>
    public LocalizationService L { get; }

    /// <summary>Friend request identifier.</summary>
    public Guid RequestId { get; }

    /// <summary>Counterpart member identifier.</summary>
    public Guid PeerMemberId { get; }

    /// <summary>Counterpart display name.</summary>
    public string DisplayName { get; }

    /// <summary>Formatted date and origin subtitle.</summary>
    public string DateAndSourceText { get; }

    /// <summary>Optional greeting message.</summary>
    public string GreetingText { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index.</summary>
    public int ColorIndex { get; }

    /// <summary>Picture, or <see langword="null"/> while there is none: the initials stand then.</summary>
    [ObservableProperty]
    public partial byte[]? AvatarBytes { get; set; }

    /// <summary>Accepts the incoming friend request.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task AcceptAsync() => _onRespond is null ? Task.CompletedTask : _onRespond(this.RequestId, true);

    /// <summary>Rejects the incoming friend request.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task RejectAsync() => _onRespond is null ? Task.CompletedTask : _onRespond(this.RequestId, false);

    /// <summary>Cancels the outgoing friend request.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task CancelAsync() => _onCancel is null ? Task.CompletedTask : _onCancel(this.RequestId);

    /// <summary>Opens a 1-1 direct chat with the counterpart.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task OpenChatAsync() => _onOpenChat is null ? Task.CompletedTask : _onOpenChat(this.PeerMemberId);
}
