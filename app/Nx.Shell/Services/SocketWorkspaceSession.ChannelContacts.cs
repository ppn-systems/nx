// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;

namespace Nx.Shell.Services;

public sealed partial class SocketWorkspaceSession
{
    /// <inheritdoc />
    public async Task<OpStatus> UpdateOmnichannelCustomerInfoAsync(
        Guid roomId,
        string customerName,
        string customerPhone,
        CancellationToken ct = default)
    {
        if (!this.OmnichannelPermissions.CanHandle)
        {
            return OpStatus.Forbidden;
        }

        // An empty name would clear the server override, so it is refused here.
        string trimmedName = (customerName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName))
        {
            return OpStatus.Invalid;
        }

        if (!_channelRooms.TryGetValue(roomId, out ConversationRoomItem? room) || room.ChannelContactId == Guid.Empty)
        {
            return OpStatus.NotFound;
        }

        string trimmedPhone = (customerPhone ?? string.Empty).Trim();
        Guid contactId = room.ChannelContactId;
        OpStatus status = await GuardStatusAsync(
            () => _socket.UpdateChannelContactAsync(contactId, trimmedName, trimmedPhone, ct)).ConfigureAwait(false);
        if (status == OpStatus.Ok)
        {
            await this.UpdateChannelRoomAsync(
                roomId,
                r => r with { Title = trimmedName, CustomerHandle = trimmedPhone },
                ct).ConfigureAwait(false);
        }

        return status;
    }

    /// <inheritdoc />
    public async Task<(OpStatus Status, string Phone)> LoadOmnichannelContactAsync(Guid roomId, CancellationToken ct = default)
    {
        if (!_channelRooms.TryGetValue(roomId, out ConversationRoomItem? room) || room.ChannelContactId == Guid.Empty)
        {
            return (OpStatus.NotFound, string.Empty);
        }

        Guid contactId = room.ChannelContactId;
        GetChannelContactOutcome outcome = await GuardAsync(
            () => _socket.GetChannelContactAsync(contactId, ct),
            new GetChannelContactOutcome(OpStatus.Fault, null)).ConfigureAwait(false);
        if (!outcome.IsOk || outcome.Contact is null)
        {
            return (outcome.IsOk ? OpStatus.NotFound : outcome.Status, string.Empty);
        }

        string phone = outcome.Contact.Phone;
        await this.UpdateChannelRoomAsync(roomId, r => r with { CustomerHandle = phone }, ct).ConfigureAwait(false);
        return (OpStatus.Ok, phone);
    }

    private void OnChannelContactPush(ChannelContactSnapshot contact)
    {
        foreach (KeyValuePair<Guid, ConversationRoomItem> pair in _channelRooms)
        {
            if (pair.Value.ChannelContactId != contact.ContactId)
            {
                continue;
            }

            string title = string.IsNullOrWhiteSpace(contact.DisplayName) ? pair.Value.Title : contact.DisplayName;
            ConversationRoomItem updated = pair.Value with { Title = title, CustomerHandle = contact.Phone };
            _channelRooms[pair.Key] = updated;
            _ = this.PersistChannelRoomAsync(updated);
            this.OmnichannelConversationChanged?.Invoke(updated);
        }
    }
}
