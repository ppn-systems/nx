// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Friends;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.FriendRequests.C2S;
using Nx.Contracts.Omnichannel.FriendRequests.S2C;
using Nx.Handlers.Internal;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles the manual Zalo friend lookup and friend request packets (<c>0x4070–0x4075</c>). These typed-reply handlers carry no
/// <c>[RequirePermission]</c>: the service enforces <c>omnichannel.friend_request.send</c> and the reply carries <c>Forbidden</c>.
/// A phone number, a greeting and a provider user id are never logged, echoed in a reply or stored by a handler; every reply goes to
/// the asking connection only.
/// </summary>
[PacketHandler("Nx.OmnichannelFriendRequest")]
public sealed class OmnichannelFriendRequestHandlers
{
    private readonly IChannelFriendRequestService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelFriendRequestHandlers(IChannelFriendRequestService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4070</c>. Queues one lookup of one user by phone.</summary>
    [PacketOpcode(OmnichannelOpCode.FindChannelFriendByPhone)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleFindChannelFriendByPhoneAsync(IPacketContext<FindChannelFriendByPhone> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid channelAccountId = context.Packet.ChannelAccountId;
        string phone = context.Packet.Phone ?? string.Empty;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, channelAccountId, phone),
            static (rc, state, ct) => state._service.StartFindByPhoneAsync(rc, state.channelAccountId, state.phone, ct),
            static (ChannelFriendRequestStartedReply reply, ChannelFriendRequestStarted state) =>
            {
                reply.Status = state.Status;
                reply.Refusal = state.Refusal;
                reply.RequestId = state.RequestId;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4072</c>. Queues one friend request to the user found by the caller's own lookup.</summary>
    [PacketOpcode(OmnichannelOpCode.SendChannelFriendRequest)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleSendChannelFriendRequestAsync(IPacketContext<SendChannelFriendRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid channelAccountId = context.Packet.ChannelAccountId;
        Guid lookupRequestId = context.Packet.LookupRequestId;
        string greeting = context.Packet.Greeting ?? string.Empty;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, channelAccountId, lookupRequestId, greeting),
            static (rc, state, ct) => state._service.StartSendAsync(rc, state.channelAccountId, state.lookupRequestId, state.greeting, ct),
            static (ChannelFriendRequestStartedReply reply, ChannelFriendRequestStarted state) =>
            {
                reply.Status = state.Status;
                reply.Refusal = state.Refusal;
                reply.RequestId = state.RequestId;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4073</c>. Queues one withdrawal of one friend request the channel account sent.</summary>
    [PacketOpcode(OmnichannelOpCode.UndoChannelFriendRequest)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleUndoChannelFriendRequestAsync(IPacketContext<UndoChannelFriendRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid channelAccountId = context.Packet.ChannelAccountId;
        Guid sendRequestId = context.Packet.SendRequestId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, channelAccountId, sendRequestId),
            static (rc, state, ct) => state._service.StartUndoAsync(rc, state.channelAccountId, state.sendRequestId, ct),
            static (ChannelFriendRequestStartedReply reply, ChannelFriendRequestStarted state) =>
            {
                reply.Status = state.Status;
                reply.Refusal = state.Refusal;
                reply.RequestId = state.RequestId;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4074</c>. Reads the status of a request started by the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.GetChannelFriendRequest)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    public ValueTask HandleGetChannelFriendRequestAsync(IPacketContext<GetChannelFriendRequest> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid requestId = context.Packet.RequestId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, requestId),
            static (rc, state, ct) => state._service.GetOutcomeAsync(rc, state.requestId, ct),
            static (GetChannelFriendRequestReply reply, ChannelFriendRequestOutcome state) =>
            {
                reply.Status = state.Status;
                reply.RequestStatus = state.RequestStatus;
                reply.DisplayName = state.DisplayName;
                reply.ErrorCode = state.ErrorCode;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }
}
