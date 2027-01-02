// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Edits and loads the external customer contact behind an omnichannel room and applies contact pushes to the rooms.</summary>
internal sealed class ChannelContactSessionService : ICustomerContactWorkspaceSession
{
    private readonly IChannelContactSocketClient _socket;
    private readonly IWorkspaceSessionState _state;
    private readonly ChannelRoomStore _rooms;

    public ChannelContactSessionService(IChannelContactSocketClient socket, IWorkspaceSessionState state, ChannelRoomStore rooms)
    {
        ArgumentNullException.ThrowIfNull(socket);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(rooms);
        _socket = socket;
        _state = state;
        _rooms = rooms;
    }

    /// <summary>Renames the customer and stores the phone; the gates run in the order forbidden, invalid, not found.</summary>
    public async Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerPhone,
        CancellationToken ct = default)
    {
        if (!_state.OmnichannelPermissions.CanHandle)
        {
            return OpStatus.Forbidden;
        }

        // An empty name clears the server override, so it is sent only for a contact that has no name to lose.
        string trimmedName = (customerName ?? string.Empty).Trim();
        bool found = _rooms.TryGet(roomId, out ConversationRoomItem? room);
        if (trimmedName.Length == 0 && !(found && room!.ContactName.Length == 0))
        {
            return OpStatus.Invalid;
        }

        if (!found || room!.ChannelContactId == Guid.Empty)
        {
            return OpStatus.NotFound;
        }

        string trimmedPhone = (customerPhone ?? string.Empty).Trim();
        Guid contactId = room.ChannelContactId;
        OpStatus status = await SocketCallGuard.RefusableAsync(
            () => _socket.UpdateChannelContactAsync(contactId, trimmedName, trimmedPhone, ct), static refused => refused).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await _rooms.UpdateAsync(
                roomId,
                r => r.ChannelContactId != contactId
                    ? r
                    : r with
                    {
                        Title = trimmedName.Length > 0 ? trimmedName : r.Title,
                        ContactName = trimmedName,
                        CustomerHandle = trimmedPhone,
                    },
                ct).ConfigureAwait(false);
        }
        else if (status == OpStatus.Conflict)
        {
            await this.FollowMergeAsync(contactId, ct).ConfigureAwait(false);
        }

        return status;
    }

    /// <summary>Loads the customer phone from the server and remembers it on the room.</summary>
    public async Task<(OpStatus Status, string Phone)> LoadCustomerPhoneAsync(Guid roomId, CancellationToken ct = default)
    {
        if (!_rooms.TryGet(roomId, out ConversationRoomItem? room) || room.ChannelContactId == Guid.Empty)
        {
            return (OpStatus.NotFound, string.Empty);
        }

        Guid contactId = room.ChannelContactId;
        GetChannelContactOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.GetChannelContactAsync(contactId, ct),
            new GetChannelContactOutcome(OpStatus.Fault, null)).ConfigureAwait(false);
        if (!outcome.IsOk || outcome.Contact is null)
        {
            return (outcome.IsOk ? OpStatus.NotFound : outcome.Status, string.Empty);
        }

        string phone = outcome.Contact.Phone;
        bool moved = false;
        await _rooms.UpdateAsync(
            roomId,
            r =>
            {
                moved = r.ChannelContactId != contactId;
                return moved ? r : r with { CustomerHandle = phone };
            },
            ct).ConfigureAwait(false);

        // A merge while the request was out: this is the phone of the contact the conversation had before.
        return moved ? (OpStatus.Conflict, string.Empty) : (OpStatus.Ok, phone);
    }

    /// <summary>The other customers with a contact's phone number; none when the server gave no answer.</summary>
    public async Task<IReadOnlyList<PhoneDuplicateItem>> ListPhoneDuplicatesAsync(Guid contactId, CancellationToken ct = default)
    {
        ListPhoneDuplicatesOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.ListPhoneDuplicatesAsync(contactId, ct),
            new ListPhoneDuplicatesOutcome(OpStatus.Fault, [])).ConfigureAwait(false);
        return outcome.Status == OpStatus.Ok
            ? [.. outcome.Duplicates.Select(static d => new PhoneDuplicateItem(d.ContactId, d.DisplayName, d.ConversationId, d.ChannelAccountId, d.ChannelKind))]
            : [];
    }

    /// <summary>The room's contact is the survivor; the gates run in the order forbidden, invalid, not found.</summary>
    public async Task<OpStatus> MergeOmnichannelCustomersAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
    {
        if (!_state.OmnichannelPermissions.CanHandle)
        {
            return OpStatus.Forbidden;
        }

        if (sourceContactIds is null || sourceContactIds.Count is 0 or > MergeContacts.MaxSourceContactIds)
        {
            return OpStatus.Invalid;
        }

        if (!_rooms.TryGet(roomId, out ConversationRoomItem? room) || room.ChannelContactId == Guid.Empty)
        {
            return OpStatus.NotFound;
        }

        Guid target = room.ChannelContactId;
        Guid[] sources = [.. sourceContactIds];
        return await SocketCallGuard.RefusableAsync(() => _socket.MergeChannelContactsAsync(target, sources, ct), static status => status).ConfigureAwait(false);
    }

    /// <summary>Applies a contact push to every room of that contact: write, persist, raise, in that order.</summary>
    internal void OnPush(ChannelContactSnapshot contact)
    {
        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in _rooms.Entries)
        {
            if (pair.Value.ChannelContactId != contact.ContactId)
            {
                continue;
            }

            this.ApplyContact(pair.Key, contact.ContactId, contact);
        }
    }

    // The server refused the save because the customer was merged: reading it leads to the customer that stays, which
    // every conversation of the merged one now belongs to. A read that fails changes nothing; the push still comes.
    private async Task FollowMergeAsync(Guid mergedId, CancellationToken ct)
    {
        GetChannelContactOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.GetChannelContactAsync(mergedId, ct),
            new GetChannelContactOutcome(OpStatus.Fault, null)).ConfigureAwait(false);
        if (!outcome.IsOk || outcome.Contact is not { } stays)
        {
            return;
        }

        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in _rooms.Entries)
        {
            if (pair.Value.ChannelContactId == mergedId)
            {
                this.ApplyContact(pair.Key, mergedId, stays);
            }
        }
    }

    // Another thread may move the room to another contact at any time, so the contact it names is checked in the write.
    private void ApplyContact(Guid roomId, Guid heldContact, ChannelContactSnapshot contact)
    {
        bool applied = false;
        ConversationRoomItem? updated = _rooms.Update(
            roomId,
            r =>
            {
                applied = r.ChannelContactId == heldContact;
                return !applied
                    ? r
                    : r with
                    {
                        ChannelContactId = contact.ContactId,
                        Title = string.IsNullOrWhiteSpace(contact.DisplayName) ? r.Title : contact.DisplayName,
                        ContactName = contact.DisplayName,
                        CustomerHandle = contact.Phone,
                    };
            });
        if (!applied || updated is null)
        {
            return;
        }

        _ = _rooms.PersistAsync(updated);
        _rooms.RaiseRoomChanged(updated);
    }
}
