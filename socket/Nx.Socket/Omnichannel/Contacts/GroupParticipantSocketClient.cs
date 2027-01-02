// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Abstractions;

namespace Nx.Socket.Omnichannel.Contacts;

/// <summary>Channel group participants.</summary>
internal sealed class GroupParticipantSocketClient : IGroupParticipantSocketClient
{
    private readonly ISocketRequestChannel _channel;

    public GroupParticipantSocketClient(ISocketRequestChannel channel) => _channel = channel;

    /// <inheritdoc />
    public Task<GroupParticipantsOutcome> GetGroupParticipantsAsync(Guid conversationId, CancellationToken ct = default)
        => _channel.RequestPooledAsync<GetGroupParticipants, GetGroupParticipantsReply, GroupParticipantsOutcome>(
            req => PopulateGetGroupParticipants(req, conversationId),
            static reply => CopyGroupParticipants(reply),
            ct,
            RequestRetryMode.Idempotent);

    internal static void PopulateGetGroupParticipants(GetGroupParticipants req, Guid conversationId)
        => req.ConversationId = conversationId;

    internal static GroupParticipantsOutcome CopyGroupParticipants(GetGroupParticipantsReply reply)
    {
        GroupParticipantSnapshot[] items = reply.Participants is null
            ? []
            : [.. reply.Participants.Select(static w => new GroupParticipantSnapshot(
                w.ProviderUserId ?? string.Empty,
                w.DisplayName ?? string.Empty,
                w.LastMessageAtUnixMs))];
        return new GroupParticipantsOutcome(reply.Status, reply.GroupMemberCount, reply.Truncated, items);
    }
}
