// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Abstractions;
using Nx.Socket.Chat.Contacts;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Contacts.Abstractions;
using Nx.UI.Core.Storage.Abstractions;

namespace Nx.Shell.Services.Contacts;

/// <summary>Contacts, friend requests, room invitations and stranger-messaging privacy over the socket.</summary>
internal sealed class ContactSessionService : IContactWorkspaceSession
{
    private readonly IContactSocketClient _socket;

    private readonly ILocalWorkspaceStore? _store;

    private readonly IWorkspaceSessionState? _state;

    public ContactSessionService(IContactSocketClient socket, ILocalWorkspaceStore? store = null, IWorkspaceSessionState? state = null)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _socket = socket;
        _store = store;
        _state = state;
    }

    public event Action? ContactsChanged;

    public async Task<ContactsSnapshot> LoadContactsAsync(CancellationToken ct = default)
    {
        SyncContactsOutcome outcome = await _socket.SyncContactsAsync(ct).ConfigureAwait(false);
        if (!outcome.IsOk)
        {
            return ContactsSnapshot.Empty;
        }

        ContactsSnapshot snapshot = WorkspaceModelMapper.MapContacts(outcome);
        await this.StoreStrangerFlagsAsync(snapshot.Friends, ct).ConfigureAwait(false);
        return snapshot;
    }

    // Kept with the stored room, so that after a restart a stranger is out of the main list before the contacts answer.
    private async Task StoreStrangerFlagsAsync(IReadOnlyList<FriendContactItem> friends, CancellationToken ct)
    {
        // A read that ends after the account was closed or signed out writes nothing.
        if (_store is null || _state?.IsDisposed == true)
        {
            return;
        }

        try
        {
            await _store.SetStrangerFlagsAsync(friends.Select(static f => f.MemberId).ToHashSet(), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The store is a cache: the server's contacts are shown all the same.
        }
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

    internal void OnContactsChanged() => this.ContactsChanged?.Invoke();

    // The session says that the room list is stale; those who listen here load the contacts and the rooms again.
    internal void OnRoomListStale() => this.ContactsChanged?.Invoke();
}
