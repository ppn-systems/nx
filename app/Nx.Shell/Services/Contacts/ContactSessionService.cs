// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services.Contacts;

/// <summary>Contacts, friend requests, room invitations and stranger-messaging privacy over the socket.</summary>
internal sealed class ContactSessionService : IContactWorkspaceSession
{
    private readonly IContactSocketClient _socket;

    public ContactSessionService(IContactSocketClient socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _socket = socket;
    }

    public event Action? ContactsChanged;

    public async Task<ContactsSnapshot> LoadContactsAsync(CancellationToken ct = default)
    {
        SyncContactsOutcome outcome = await _socket.SyncContactsAsync(ct).ConfigureAwait(false);
        return outcome.IsOk ? WorkspaceModelMapper.MapContacts(outcome) : ContactsSnapshot.Empty;
    }

    public Task<(OpStatus Status, Guid RequestId, bool AutoAccepted)> SendFriendRequestAsync(
        Guid targetMemberId,
        string greeting,
        string source,
        CancellationToken ct = default)
        => SocketCallGuard.RefusableAsync(
            () => this.RequestFriendAsync(targetMemberId, greeting, source, ct),
            static status => (status, Guid.Empty, false));

    private async Task<(OpStatus Status, Guid RequestId, bool AutoAccepted)> RequestFriendAsync(
        Guid targetMemberId,
        string greeting,
        string source,
        CancellationToken ct)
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

    public async Task<OpStatus> RespondFriendRequestAsync(Guid requestId, bool accept, CancellationToken ct = default)
    {
        OpStatus status = await SocketCallGuard
            .RefusableAsync(() => _socket.RespondFriendRequestAsync(requestId, accept, ct), static refused => refused)
            .ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            this.ContactsChanged?.Invoke();
        }

        return status;
    }

    public async Task<OpStatus> CancelFriendRequestAsync(Guid requestId, CancellationToken ct = default)
    {
        OpStatus status = await SocketCallGuard
            .RefusableAsync(() => _socket.CancelFriendRequestAsync(requestId, ct), static refused => refused)
            .ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            this.ContactsChanged?.Invoke();
        }

        return status;
    }

    public async Task<OpStatus> RemoveFriendAsync(Guid peerMemberId, CancellationToken ct = default)
    {
        OpStatus status = await SocketCallGuard
            .RefusableAsync(() => _socket.RemoveFriendAsync(peerMemberId, ct), static refused => refused)
            .ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            this.ContactsChanged?.Invoke();
        }

        return status;
    }

    public Task<OpStatus> SendRoomInvitationAsync(Guid roomId, Guid inviteeMemberId, CancellationToken ct = default)
        => _socket.SendRoomInvitationAsync(roomId, inviteeMemberId, ct);

    public async Task<OpStatus> RespondRoomInvitationAsync(Guid invitationId, bool accept, CancellationToken ct = default)
    {
        OpStatus status = await SocketCallGuard
            .RefusableAsync(() => _socket.RespondRoomInvitationAsync(invitationId, accept, ct), static refused => refused)
            .ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            this.ContactsChanged?.Invoke();
        }

        return status;
    }

    public Task<OpStatus> SetStrangerMessagingPrivacyAsync(bool allowStrangerMessages, CancellationToken ct = default)
        => _socket.SetStrangerMessagingPrivacyAsync(allowStrangerMessages, ct);

    internal void OnPush(ContactsChangedPush push)
    {
        _ = push;
        this.ContactsChanged?.Invoke();
    }
}
