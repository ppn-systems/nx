// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Shell.Services.Abstractions;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Folds other customers into the customer behind an omnichannel room.</summary>
internal sealed class ChannelContactMergeService(IChannelContactSocketClient socket, IWorkspaceSessionState state, ChannelRoomStore rooms)
{
    /// <summary>The room's contact is the survivor; the gates run in the order forbidden, invalid, not found.</summary>
    public async Task<OpStatus> MergeAsync(Guid roomId, IReadOnlyList<Guid> sourceContactIds, CancellationToken ct = default)
    {
        if (!state.OmnichannelPermissions.CanHandle)
        {
            return OpStatus.Forbidden;
        }

        if (sourceContactIds is null || sourceContactIds.Count is 0 or > MergeContacts.MaxSourceContactIds)
        {
            return OpStatus.Invalid;
        }

        if (!rooms.TryGet(roomId, out ConversationRoomItem? room) || room.ChannelContactId == Guid.Empty)
        {
            return OpStatus.NotFound;
        }

        Guid target = room.ChannelContactId;
        Guid[] sources = [.. sourceContactIds];
        return await SocketCallGuard.RefusableAsync(() => socket.MergeChannelContactsAsync(target, sources, ct), static status => status).ConfigureAwait(false);
    }
}
