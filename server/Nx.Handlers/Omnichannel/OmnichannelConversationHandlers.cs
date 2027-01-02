// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles omnichannel conversation sync, reply, note, assignment, marker and read packets (<c>0x4010–0x401F</c>).
/// Every request is authorized by <see cref="RequirePermissionAttribute"/> and re-checked by the service.
/// </summary>
[PacketHandler("Nx.OmnichannelConversations")]
public sealed class OmnichannelConversationHandlers
{
    private readonly IConversationSyncService _sync;
    private readonly IOutboundMessageService _outbound;
    private readonly IConversationAssignmentService _assignment;
    private readonly IConversationMarkerService _markers;
    private readonly IChannelMessageActionService _messageActions;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelConversationHandlers(
        IConversationSyncService sync,
        IOutboundMessageService outbound,
        IConversationAssignmentService assignment,
        IConversationMarkerService markers,
        IChannelMessageActionService messageActions,
        ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(sync);
        ArgumentNullException.ThrowIfNull(outbound);
        ArgumentNullException.ThrowIfNull(assignment);
        ArgumentNullException.ThrowIfNull(markers);
        ArgumentNullException.ThrowIfNull(messageActions);
        ArgumentNullException.ThrowIfNull(registry);
        _sync = sync;
        _outbound = outbound;
        _assignment = assignment;
        _markers = markers;
        _messageActions = messageActions;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4010</c>. Returns the caller's visible conversation list.</summary>
    [PacketOpcode(OmnichannelOpCode.SyncConversations)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleSyncConversationsAsync(IPacketContext<SyncConversations> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        int limit = context.Packet.Limit;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_sync, limit),
            static (rc, state, ct) => state._sync.SyncConversationsAsync(rc, state.limit, ct),
            static (SyncConversationsReply reply, SyncConversationsResult state) =>
            {
                reply.Status = state.Status;
                reply.Conversations = state.Status == OpStatus.Ok
                    ? ConversationWireMapper.ToWire(state.Conversations)
                    : [];
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x401E</c>. Returns one conversation the caller may see.</summary>
    [PacketOpcode(OmnichannelOpCode.GetConversation)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleGetConversationAsync(IPacketContext<GetConversation> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_sync, conversationId),
            static (rc, state, ct) => state._sync.GetConversationAsync(rc, state.conversationId, ct),
            static (GetConversationReply reply, GetConversationResult state) =>
            {
                reply.Status = state.Status;
                reply.Conversation = ConversationWireMapper.ToWireOrEmpty(state.Conversation);
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4012</c>. Returns the messages of one conversation that changed after a cursor.</summary>
    [PacketOpcode(OmnichannelOpCode.SyncConversation)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(40, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleSyncConversationAsync(IPacketContext<SyncConversation> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SyncConversation packet = context.Packet;
        Guid conversationId = packet.ConversationId;
        long afterModSeq = packet.AfterModSeq;
        int limit = packet.Limit;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_sync, conversationId, afterModSeq, limit),
            static (rc, state, ct) => state._sync.SyncConversationAsync(rc, state.conversationId, state.afterModSeq, state.limit, ct),
            static (SyncConversationReply reply, SyncConversationResult state) =>
            {
                reply.Status = state.Status;
                reply.HasMore = state.HasMore;
                reply.Cursor = state.Cursor;
                reply.Messages = state.Status == OpStatus.Ok
                    ? ConversationWireMapper.ToWire(state.Messages)
                    : [];
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4014</c>. Sends an outbound message on a conversation.</summary>
    [PacketOpcode(OmnichannelOpCode.SendChannelMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public ValueTask HandleSendChannelMessageAsync(IPacketContext<SendChannelMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SendChannelMessageCommand command = ConversationWireMapper.ToSendChannelMessageCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<SendChannelMessage, SendChannelMessageReply, (IOutboundMessageService Outbound, SendChannelMessageCommand Command), AppendMessageResult>(
            context,
            _registry,
            (_outbound, command),
            static (rc, state, ct) => state.Outbound.SendChannelMessageAsync(rc, state.Command, ct),
            FillAppendReply,
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4016</c>. Adds an internal note that is never delivered to the customer.</summary>
    [PacketOpcode(OmnichannelOpCode.AddInternalNote)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelNoteWrite)]
    public ValueTask HandleAddInternalNoteAsync(IPacketContext<AddInternalNote> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        AddInternalNote packet = context.Packet;
        Guid conversationId = packet.ConversationId;
        Guid clientMessageId = packet.ClientMessageId;
        string body = packet.Body;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<AddInternalNote, SendChannelMessageReply, (IOutboundMessageService Outbound, Guid ConversationId, Guid ClientMessageId, string Body), AppendMessageResult>(
            context,
            _registry,
            (_outbound, conversationId, clientMessageId, body),
            static (rc, state, ct) => state.Outbound.AddInternalNoteAsync(rc, state.ConversationId, state.ClientMessageId, state.Body, ct),
            FillAppendReply,
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>
    /// Opcode <c>0x4018</c>. Replaces the assignee set of a conversation. The service decides: holders of
    /// <c>omnichannel.conversation.assign</c> or the appointed manager of the conversation's channel account.
    /// </summary>
    [PacketOpcode(OmnichannelOpCode.SetConversationAssignees)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleSetConversationAssigneesAsync(IPacketContext<SetConversationAssignees> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        Guid[] assignees = context.Packet.AssigneeMemberIds ?? [];
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_assignment, conversationId, assignees),
            static (rc, state, ct) => state._assignment.SetAssigneesAsync(rc, state.conversationId, state.assignees, ct));
    }

    /// <summary>
    /// Opcode <c>0x4019</c>. Sets the pin, mute or manual-unread marker of a conversation. The marker is shared by every staff
    /// member of the channel account: the service decides, holders of <c>omnichannel.conversation.assign</c> or the appointed
    /// manager of the conversation's channel account.
    /// </summary>
    [PacketOpcode(OmnichannelOpCode.SetConversationMarker)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleSetConversationMarkerAsync(IPacketContext<SetConversationMarker> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        bool wellFormed = ConversationMarkerChange.TryFromWire(
            context.Packet.Kind,
            context.Packet.Enabled,
            context.Packet.MuteUntilUnixMs,
            out ConversationMarkerChange change);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_markers, conversationId, wellFormed, change),
            static (rc, state, ct) => state.wellFormed
                ? state._markers.SetMarkerAsync(rc, state.conversationId, state.change, ct)
                : Task.FromResult(OpStatus.Invalid));
    }

    /// <summary>Opcode <c>0x401C</c>. Advances the caller's read cursor on a conversation.</summary>
    [PacketOpcode(OmnichannelOpCode.MarkConversationRead)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(60, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleMarkConversationReadAsync(IPacketContext<MarkConversationRead> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid conversationId = context.Packet.ConversationId;
        long upToSeq = context.Packet.UpToSeq;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_messageActions, conversationId, upToSeq),
            static (rc, state, ct) => state._messageActions.MarkReadAsync(rc, state.conversationId, state.upToSeq, ct));
    }

    private static void FillAppendReply(SendChannelMessageReply reply, AppendMessageResult result)
    {
        reply.Status = result.Status;
        reply.MessageId = result.MessageId;
        reply.Seq = result.Seq;
        reply.CreatedAtUnixMs = result.CreatedAtUnixMs;
        reply.ReplyWindowClosed = result.ReplyWindowClosed;
    }
}
