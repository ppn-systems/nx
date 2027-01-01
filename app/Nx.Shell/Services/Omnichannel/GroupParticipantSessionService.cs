// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Shell.Services.Session;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>
/// Adapts the group participants socket call to <see cref="IGroupParticipantClient"/>. Stateless: it holds only the
/// socket and keeps, logs and persists no name.
/// </summary>
internal sealed class GroupParticipantSessionService : IGroupParticipantClient
{
    private readonly IGroupParticipantSocketClient _socket;

    public GroupParticipantSessionService(IGroupParticipantSocketClient socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        _socket = socket;
    }

    /// <inheritdoc />
    public async Task<GroupParticipantList> GetAsync(Guid conversationId, CancellationToken ct = default)
    {
        GroupParticipantsOutcome outcome = await SocketCallGuard.OutcomeAsync(
            () => _socket.GetGroupParticipantsAsync(conversationId, ct),
            new GroupParticipantsOutcome(OpStatus.Fault, 0, false, [])).ConfigureAwait(false);

        List<GroupParticipantItem> items = new(outcome.Participants.Count);
        if (outcome.IsOk)
        {
            foreach (GroupParticipantSnapshot snapshot in outcome.Participants)
            {
                if (string.IsNullOrWhiteSpace(snapshot.DisplayName))
                {
                    continue;
                }

                items.Add(new GroupParticipantItem(
                    snapshot.ProviderUserId,
                    snapshot.DisplayName,
                    DateTimeOffset.FromUnixTimeMilliseconds(snapshot.LastMessageAtUnixMs)));
            }
        }

        return new GroupParticipantList(outcome.Status, outcome.GroupMemberCount, outcome.Truncated, items);
    }
}
