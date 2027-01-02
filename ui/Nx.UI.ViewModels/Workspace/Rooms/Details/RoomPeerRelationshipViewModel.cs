// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace.Notices;

namespace Nx.UI.ViewModels.Workspace.Rooms.Details;

/// <summary>
/// The relationship with the other person of the active internal 1-1 chat: the friend request state and the stranger banner
/// with its actions.
/// </summary>
public sealed partial class RoomPeerRelationshipViewModel : ObservableObject
{
    private readonly IWorkspaceSession _session;
    private readonly LocalizationService _loc;
    private readonly Func<ConversationRoomItem?> _activeRoom;
    private readonly Func<bool> _isDirectChatOpen;
    private readonly Func<Guid, (ContactRelationshipKind Kind, Guid? RequestId)> _getRelationship;
    private readonly Func<CancellationToken, Task> _refreshContacts;
    private bool _messageBlocked;
    private Guid? _pendingRequestId;
    private Guid _noticeRoomId;

    /// <summary>Initializes a new <see cref="RoomPeerRelationshipViewModel"/>.</summary>
    /// <param name="session">Sends, answers and cancels friend requests.</param>
    /// <param name="localization">Banner texts and the default greeting.</param>
    /// <param name="activeRoom">Returns the open room, if any.</param>
    /// <param name="isDirectChatOpen">True while the open room is an internal 1-1 chat.</param>
    /// <param name="getRelationship">Returns the relationship with a member and the pending request, if any.</param>
    /// <param name="refreshContacts">Reloads the contacts after a friend request changed.</param>
    public RoomPeerRelationshipViewModel(
        IWorkspaceSession session,
        LocalizationService localization,
        Func<ConversationRoomItem?> activeRoom,
        Func<bool> isDirectChatOpen,
        Func<Guid, (ContactRelationshipKind Kind, Guid? RequestId)> getRelationship,
        Func<CancellationToken, Task> refreshContacts)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(activeRoom);
        ArgumentNullException.ThrowIfNull(isDirectChatOpen);
        ArgumentNullException.ThrowIfNull(getRelationship);
        ArgumentNullException.ThrowIfNull(refreshContacts);

        _session = session;
        _loc = localization;
        _activeRoom = activeRoom;
        _isDirectChatOpen = isDirectChatOpen;
        _getRelationship = getRelationship;
        _refreshContacts = refreshContacts;
        this.Notice = new ActionNotice(localization);
    }

    /// <summary>Why the friend request of the banner was not sent, answered or cancelled.</summary>
    public ActionNotice Notice { get; }

    /// <summary>Relationship state of the active 1-1 direct conversation peer.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStrangerBanner))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerUnconnected))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerPendingIncoming))]
    [NotifyPropertyChangedFor(nameof(IsActivePeerPendingOutgoing))]
    [NotifyPropertyChangedFor(nameof(StrangerBannerText))]
    public partial ContactRelationshipKind ActivePeerRelationship { get; set; } = ContactRelationshipKind.Friend;

    /// <summary>True when the active room is an internal 1-1 direct chat with a non-friend colleague.</summary>
    public bool ShowStrangerBanner
        => _isDirectChatOpen() && this.ActivePeerRelationship != ContactRelationshipKind.Friend;

    /// <summary>True when the active stranger has no pending friend request.</summary>
    public bool IsActivePeerUnconnected => this.ActivePeerRelationship == ContactRelationshipKind.None;

    /// <summary>True when the active stranger sent us a pending friend request.</summary>
    public bool IsActivePeerPendingIncoming => this.ActivePeerRelationship == ContactRelationshipKind.PendingIncoming;

    /// <summary>True when we already sent a pending friend request to the active stranger.</summary>
    public bool IsActivePeerPendingOutgoing => this.ActivePeerRelationship == ContactRelationshipKind.PendingOutgoing;

    /// <summary>Localized banner message for the active 1-1 stranger conversation.</summary>
    public string StrangerBannerText
        => _messageBlocked
            ? _loc.StrangerMessageBlockedNotice
            : this.ActivePeerRelationship switch
            {
                ContactRelationshipKind.PendingIncoming => _loc.StrangerBannerIncomingRequest,
                ContactRelationshipKind.PendingOutgoing => _loc.StrangerBannerOutgoingRequest,
                ContactRelationshipKind.Friend or ContactRelationshipKind.None or _ => _loc.StrangerBannerNotInContacts,
            };

    /// <summary>Reads the relationship of the open room again and clears the refused-message notice.</summary>
    public void Refresh()
    {
        _messageBlocked = false;
        ConversationRoomItem? room = _activeRoom();
        if ((room?.RoomId ?? Guid.Empty) != _noticeRoomId)
        {
            _noticeRoomId = room?.RoomId ?? Guid.Empty;
            this.Notice.Clear();
        }

        if (room is null || room.Kind != ConversationKind.Direct || room.Section != WorkspaceSection.InternalChat)
        {
            _pendingRequestId = null;
            this.ActivePeerRelationship = ContactRelationshipKind.Friend;
            return;
        }

        (ContactRelationshipKind relationship, Guid? requestId) = _getRelationship(room.PeerMemberId);
        _pendingRequestId = requestId;

        // Until the contacts answer, only the stored flag says that the other person is a stranger.
        this.ActivePeerRelationship = relationship == ContactRelationshipKind.Friend && room.IsStranger
            ? ContactRelationshipKind.None
            : relationship;
        this.OnPropertyChanged(nameof(this.ShowStrangerBanner));
        this.OnPropertyChanged(nameof(this.StrangerBannerText));
    }

    /// <summary>Records that the server refused a message to a stranger.</summary>
    public void MarkMessageBlocked()
    {
        _messageBlocked = true;
        this.OnPropertyChanged(nameof(this.StrangerBannerText));
    }

    /// <summary>Raises the banner visibility again after the open room turned into or out of a 1-1 chat.</summary>
    internal void NotifyRoomKindChanged() => this.OnPropertyChanged(nameof(this.ShowStrangerBanner));

    /// <summary>Raises the localized banner text again.</summary>
    internal void NotifyLocaleChanged() => this.OnPropertyChanged(nameof(this.StrangerBannerText));

    /// <summary>
    /// Sends a friend request; an empty greeting is replaced by the default one. A failure shows in
    /// <paramref name="notice"/>, the place the member asked from.
    /// </summary>
    internal async Task SendFriendRequestToPeerAsync(
        ActionNotice notice,
        Guid targetMemberId,
        string? greeting,
        string source,
        CancellationToken ct = default)
    {
        string effectiveGreeting = string.IsNullOrWhiteSpace(greeting)
            ? _loc.Format(nameof(LocalizationService.ContactsDefaultGreetingFormat), _session.Account.DisplayName)
            : greeting.Trim();

        (bool done, _) = await notice
            .RunAsync(
                () => _session.Contacts.SendFriendRequestAsync(targetMemberId, effectiveGreeting, source, ct),
                static reply => reply.Status)
            .ConfigureAwait(true);

        await this.RefreshContactsAfterAsync(done, ct).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task SendStrangerFriendRequestAsync(CancellationToken ct)
    {
        ConversationRoomItem? room = _activeRoom();
        if (room is null || room.Kind != ConversationKind.Direct || room.PeerMemberId == Guid.Empty)
        {
            return;
        }

        await this.SendFriendRequestToPeerAsync(this.Notice, room.PeerMemberId, greeting: null, "chat", ct).ConfigureAwait(true);
    }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task AcceptStrangerRequestAsync(CancellationToken ct) => this.RespondAsync(accept: true, ct);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private Task RejectStrangerRequestAsync(CancellationToken ct) => this.RespondAsync(accept: false, ct);

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task CancelStrangerRequestAsync(CancellationToken ct)
    {
        if (_pendingRequestId is not { } requestId)
        {
            return;
        }

        bool done = await this.Notice.RunAsync(() => _session.Contacts.CancelFriendRequestAsync(requestId, ct)).ConfigureAwait(true);
        await this.RefreshContactsAfterAsync(done, ct).ConfigureAwait(true);
    }

    private async Task RespondAsync(bool accept, CancellationToken ct)
    {
        if (_pendingRequestId is not { } requestId)
        {
            return;
        }

        bool done = await this.Notice.RunAsync(() => _session.Contacts.RespondFriendRequestAsync(requestId, accept, ct)).ConfigureAwait(true);
        await this.RefreshContactsAfterAsync(done, ct).ConfigureAwait(true);
    }

    private async Task RefreshContactsAfterAsync(bool done, CancellationToken ct)
    {
        if (done)
        {
            _ = await SessionCallGuard
                .RunAsync(
                    async () =>
                    {
                        await _refreshContacts(ct).ConfigureAwait(true);
                        return true;
                    },
                    false)
                .ConfigureAwait(true);
        }
    }
}
