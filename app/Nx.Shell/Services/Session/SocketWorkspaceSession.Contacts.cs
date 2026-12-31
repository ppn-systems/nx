// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession
{
    // Raised where this session itself knows the room list changed; its listeners load contacts and rooms again.
    private Action? _roomListStale;

    /// <inheritdoc />
    public event Action? ContactsChanged
    {
        add
        {
            _contacts.ContactsChanged += value;
            _roomListStale += value;
        }

        remove
        {
            _contacts.ContactsChanged -= value;
            _roomListStale -= value;
        }
    }

    /// <inheritdoc />
    public Task<ContactsSnapshot> LoadContactsAsync(CancellationToken ct = default)
        => _contacts.LoadContactsAsync(ct);

    /// <inheritdoc />
    public Task<(OpStatus Status, Guid RequestId, bool AutoAccepted)> SendFriendRequestAsync(
        Guid targetMemberId,
        string greeting,
        string source,
        CancellationToken ct = default)
        => _contacts.SendFriendRequestAsync(targetMemberId, greeting, source, ct);

    /// <inheritdoc />
    public Task<OpStatus> RespondFriendRequestAsync(Guid requestId, bool accept, CancellationToken ct = default)
        => _contacts.RespondFriendRequestAsync(requestId, accept, ct);

    /// <inheritdoc />
    public Task<OpStatus> CancelFriendRequestAsync(Guid requestId, CancellationToken ct = default)
        => _contacts.CancelFriendRequestAsync(requestId, ct);

    /// <inheritdoc />
    public Task<OpStatus> RemoveFriendAsync(Guid peerMemberId, CancellationToken ct = default)
        => _contacts.RemoveFriendAsync(peerMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> SendRoomInvitationAsync(Guid roomId, Guid inviteeMemberId, CancellationToken ct = default)
        => _contacts.SendRoomInvitationAsync(roomId, inviteeMemberId, ct);

    /// <inheritdoc />
    public Task<OpStatus> RespondRoomInvitationAsync(Guid invitationId, bool accept, CancellationToken ct = default)
        => _contacts.RespondRoomInvitationAsync(invitationId, accept, ct);

    /// <inheritdoc />
    public Task<OpStatus> SetStrangerMessagingPrivacyAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _contacts.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);
}
