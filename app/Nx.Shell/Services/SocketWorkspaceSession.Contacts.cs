// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Chat;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public event Action? ContactsChanged;

    /// <inheritdoc />
    public async Task<ContactsSnapshot> LoadContactsAsync(CancellationToken ct = default)
    {
        SyncContactsOutcome outcome = await _socket.SyncContactsAsync(ct).ConfigureAwait(false);
        return outcome.IsOk ? WorkspaceModelMapper.MapContacts(outcome) : ContactsSnapshot.Empty;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, Guid RequestId, bool AutoAccepted)> SendFriendRequestAsync(
        Guid targetMemberId,
        string greeting,
        string source,
        CancellationToken ct = default)
    {
        SendFriendRequestOutcome outcome = await _socket
            .SendFriendRequestAsync(targetMemberId, greeting, source, ct)
            .ConfigureAwait(false);

        if (outcome.IsOk)
        {
            this.ContactsChanged?.Invoke();
        }

        return (outcome.Status, outcome.RequestId, outcome.AutoAccepted);
    }

    /// <inheritdoc />
    public async Task<OpStatus> RespondFriendRequestAsync(Guid requestId, bool accept, CancellationToken ct = default)
    {
        OpStatus status = await _socket.RespondFriendRequestAsync(requestId, accept, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            this.ContactsChanged?.Invoke();
        }

        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> CancelFriendRequestAsync(Guid requestId, CancellationToken ct = default)
    {
        OpStatus status = await _socket.CancelFriendRequestAsync(requestId, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            this.ContactsChanged?.Invoke();
        }

        return status;
    }

    /// <inheritdoc />
    public async Task<OpStatus> RemoveFriendAsync(Guid peerMemberId, CancellationToken ct = default)
    {
        OpStatus status = await _socket.RemoveFriendAsync(peerMemberId, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            this.ContactsChanged?.Invoke();
        }

        return status;
    }

    /// <inheritdoc />
    public Task<OpStatus> SendRoomInvitationAsync(Guid roomId, Guid inviteeMemberId, CancellationToken ct = default)
        => _socket.SendRoomInvitationAsync(roomId, inviteeMemberId, ct);

    /// <inheritdoc />
    public async Task<OpStatus> RespondRoomInvitationAsync(Guid invitationId, bool accept, CancellationToken ct = default)
    {
        OpStatus status = await _socket.RespondRoomInvitationAsync(invitationId, accept, ct).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            this.ContactsChanged?.Invoke();
        }

        return status;
    }

    /// <inheritdoc />
    public Task<OpStatus> SetStrangerMessagingPrivacyAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _socket.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);

    private void OnContactsPush(ContactsChangedPush push)
    {
        _ = push;
        this.ContactsChanged?.Invoke();
    }
}
