// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Polls;
using Nx.Contracts.Chat.Polls.C2S;
using Nx.Contracts.Chat.Polls.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles poll packets.</summary>
[PacketHandler("Nx.Chat.Polls")]
public sealed class ChatPollHandlers
{
    private readonly IRoomPollService _polls;
    private readonly ConnectionRegistry _registry;

    internal ChatPollHandlers(IRoomPollService polls, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(polls);
        ArgumentNullException.ThrowIfNull(registry);
        _polls = polls;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x20B2</c>. Creates a poll as a message, idempotently.</summary>
    [PacketOpcode(ChatOpCode.CreatePoll)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 5)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.ChatMessagePost)]
    public ValueTask HandleCreatePollAsync(IPacketContext<CreatePoll> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CreatePollCommand command = ChatWireMapper.ToCreatePollCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<CreatePoll, CreatePollReply, (IRoomPollService Polls, CreatePollCommand Command), SendMessageResult>(
            context,
            _registry,
            (_polls, command),
            static (rc, state, ct) => state.Polls.CreatePollAsync(rc, state.Command, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.Messages = result.Message is { } message ? [ChatWireMapper.ToWireMessage(message)] : [];
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Messages = [];
            });
    }

    /// <summary>Opcode <c>0x20B4</c>. Replaces or withdraws the caller's vote.</summary>
    [PacketOpcode(ChatOpCode.VotePoll)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleVotePollAsync(IPacketContext<VotePoll> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        int mask = context.Packet.OptionMask;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<VotePoll, VotePollReply, (IRoomPollService Polls, RoomId RoomId, MessageId MessageId, int Mask), PollResult>(
            context,
            _registry,
            (_polls, roomId, messageId, mask),
            static (rc, state, ct) => state.Polls.VoteAsync(rc, state.RoomId, state.MessageId, state.Mask, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.Polls = result.Poll is { } poll ? [ChatWireMapper.ToWirePoll(poll)] : [];
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Polls = [];
            });
    }

    /// <summary>Opcode <c>0x20B6</c>. Closes a poll.</summary>
    [PacketOpcode(ChatOpCode.ClosePoll)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 5)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleClosePollAsync(IPacketContext<ClosePoll> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        MessageId messageId = new(context.Packet.MessageId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_polls, roomId, messageId),
            static (rc, state, ct) => state._polls.ClosePollAsync(rc, state.roomId, state.messageId, ct));
    }

    /// <summary>Opcode <c>0x20B8</c>. Reads the current state of polls the caller holds.</summary>
    [PacketOpcode(ChatOpCode.GetPolls)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleGetPollsAsync(IPacketContext<GetPolls> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        Guid[] ids = context.Packet.MessageIds;
        MessageId[] messageIds = new MessageId[ids.Length];
        for (int i = 0; i < ids.Length; i++)
        {
            messageIds[i] = new MessageId(ids[i]);
        }

        return PacketReplies.ExecuteAuthenticatedReplyAsync<GetPolls, GetPollsReply, (IRoomPollService Polls, RoomId RoomId, MessageId[] MessageIds), PollListResult>(
            context,
            _registry,
            (_polls, roomId, messageIds),
            static (rc, state, ct) => state.Polls.GetPollsAsync(rc, state.RoomId, state.MessageIds, ct),
            static (reply, result) =>
            {
                Guid[] answered = new Guid[result.Polls.Count];
                PollWire[] polls = new PollWire[result.Polls.Count];
                for (int i = 0; i < answered.Length; i++)
                {
                    answered[i] = result.Polls[i].MessageId.Value;
                    polls[i] = ChatWireMapper.ToWirePoll(result.Polls[i].Poll);
                }

                reply.Status = result.Status;
                reply.MessageIds = answered;
                reply.Polls = polls;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.MessageIds = [];
                reply.Polls = [];
            });
    }

    /// <summary>Opcode <c>0x20BA</c>. Lists who voted for an option of a poll with names.</summary>
    [PacketOpcode(ChatOpCode.ListPollVoters)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleListPollVotersAsync(IPacketContext<ListPollVoters> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        (IRoomPollService Polls, RoomId RoomId, MessageId MessageId, int Option, Guid After, int Limit) state = (
            _polls,
            new RoomId(context.Packet.RoomId),
            new MessageId(context.Packet.MessageId),
            context.Packet.Option,
            context.Packet.AfterMemberId,
            context.Packet.Limit);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListPollVoters, ListPollVotersReply, (IRoomPollService Polls, RoomId RoomId, MessageId MessageId, int Option, Guid After, int Limit), PollVoterListResult>(
            context,
            _registry,
            state,
            static (rc, s, ct) => s.Polls.ListVotersAsync(rc, s.RoomId, s.MessageId, s.Option, s.After, s.Limit, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.Voters = ToWireVoters(result.Voters);
                reply.HasMore = result.HasMore;
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Voters = [];
                reply.HasMore = false;
            });
    }

    private static PollVoterWire[] ToWireVoters(IReadOnlyList<PollVoterRecord> voters)
    {
        PollVoterWire[] wires = new PollVoterWire[voters.Count];
        for (int i = 0; i < wires.Length; i++)
        {
            wires[i] = new PollVoterWire
            {
                MemberId = voters[i].MemberId.Value,
                DisplayName = voters[i].DisplayName,
                Erased = voters[i].Erased,
            };
        }

        return wires;
    }
}
