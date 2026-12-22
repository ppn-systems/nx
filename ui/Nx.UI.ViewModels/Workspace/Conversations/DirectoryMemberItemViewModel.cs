// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.Conversations;

/// <summary>
/// Colleague row inside the New 1-1 Direct Chat and Add Friend directory modal.
/// </summary>
public sealed partial class DirectoryMemberItemViewModel : ObservableObject
{
    private readonly Func<Guid, Task> _onStartChat;
    private readonly Func<Guid, Task>? _onAddFriend;
    private readonly Func<Guid, Task>? _onAcceptRequest;
    private readonly Func<Guid, Task>? _onCancelRequest;

    /// <summary>Initializes a new <see cref="DirectoryMemberItemViewModel"/>.</summary>
    public DirectoryMemberItemViewModel(
        Guid memberId,
        string displayName,
        string subtitle,
        int colorIndex,
        bool isOnline,
        Func<Guid, Task> onStartChat,
        ContactRelationshipKind relationship = ContactRelationshipKind.None,
        Guid? pendingRequestId = null,
        LocalizationService? localization = null,
        Func<Guid, Task>? onAddFriend = null,
        Func<Guid, Task>? onAcceptRequest = null,
        Func<Guid, Task>? onCancelRequest = null)
    {
        ArgumentNullException.ThrowIfNull(onStartChat);

        this.MemberId = memberId;
        this.DisplayName = displayName;
        this.Subtitle = subtitle;
        this.Initials = VietnameseTextFolder.ExtractInitials(displayName);
        this.ColorIndex = colorIndex;
        this.IsOnline = isOnline;
        this.Relationship = relationship;
        this.PendingRequestId = pendingRequestId;
        this.L = localization;
        _onStartChat = onStartChat;
        _onAddFriend = onAddFriend;
        _onAcceptRequest = onAcceptRequest;
        _onCancelRequest = onCancelRequest;
    }

    /// <summary>Optional localized resource accessor.</summary>
    public LocalizationService? L { get; }

    /// <summary>Colleague member identifier.</summary>
    public Guid MemberId { get; }

    /// <summary>Colleague display name.</summary>
    public string DisplayName { get; }

    /// <summary>Email or role subtitle.</summary>
    public string Subtitle { get; }

    /// <summary>Avatar initials.</summary>
    public string Initials { get; }

    /// <summary>Avatar palette index (<c>0..5</c>).</summary>
    public int ColorIndex { get; }

    /// <summary>Whether the colleague is online.</summary>
    public bool IsOnline { get; }

    /// <summary>Current friendship/request state with this colleague.</summary>
    public ContactRelationshipKind Relationship { get; }

    /// <summary>Pending request identifier, if applicable.</summary>
    public Guid? PendingRequestId { get; }

    /// <summary>True when this colleague is already an accepted friend.</summary>
    public bool IsFriend => this.Relationship == ContactRelationshipKind.Friend;

    /// <summary>True when this colleague has no friendship or pending request.</summary>
    public bool CanAddFriend => this.Relationship == ContactRelationshipKind.None && _onAddFriend is not null;

    /// <summary>True when this colleague sent us a pending friend request.</summary>
    public bool IsPendingIncoming => this.Relationship == ContactRelationshipKind.PendingIncoming && this.PendingRequestId is not null;

    /// <summary>True when we sent a pending friend request to this colleague.</summary>
    public bool IsPendingOutgoing => this.Relationship == ContactRelationshipKind.PendingOutgoing && this.PendingRequestId is not null;

    /// <summary>Opens or creates a 1-1 direct chat with this colleague.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task StartChatAsync() => _onStartChat(this.MemberId);

    /// <summary>Sends a friend request to this colleague.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task AddFriendAsync() => _onAddFriend is null ? Task.CompletedTask : _onAddFriend(this.MemberId);

    /// <summary>Accepts the incoming friend request from this colleague.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task AcceptRequestAsync()
        => _onAcceptRequest is null || this.PendingRequestId is null
            ? Task.CompletedTask
            : _onAcceptRequest(this.PendingRequestId.Value);

    /// <summary>Cancels the outgoing friend request sent to this colleague.</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task CancelRequestAsync()
        => _onCancelRequest is null || this.PendingRequestId is null
            ? Task.CompletedTask
            : _onCancelRequest(this.PendingRequestId.Value);
}
