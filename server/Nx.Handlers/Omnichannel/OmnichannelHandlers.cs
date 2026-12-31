// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Accounts.C2S;
using Nx.Contracts.Omnichannel.Accounts.S2C;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Linking.C2S;
using Nx.Contracts.Omnichannel.Linking.S2C;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Omnichannel;

/// <summary>
/// Handles omnichannel account, conversation sync, reply, note, assignment and read packets (<c>0x4000–0x4FFF</c>).
/// Every request is authorized by <see cref="RequirePermissionAttribute"/> and re-checked by the service.
/// </summary>
[PacketHandler("Nx.Omnichannel")]
public sealed class OmnichannelHandlers
{
    private readonly IOmnichannelService _service;
    private readonly ConnectionRegistry _registry;

    internal OmnichannelHandlers(IOmnichannelService service, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(registry);
        _service = service;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x4000</c>. Starts a QR login for the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.StartQrLogin)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleStartQrLoginAsync(IPacketContext<StartQrLogin> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ChannelKind kind = context.Packet.Kind;
        Guid channelAccountId = context.Packet.ChannelAccountId;
        Guid proxyId = context.Packet.ProxyId;
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            (_service, kind, channelAccountId, proxyId),
            static (rc, state, ct) => state._service.StartQrLoginAsync(rc, state.kind, state.channelAccountId, state.proxyId, ct),
            static (StartQrLoginReply reply, StartQrLoginResult state) =>
            {
                reply.Status = state.Status;
                reply.LoginId = state.LoginId;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4002</c>. Cancels a pending QR login owned by the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.CancelQrLogin)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleCancelQrLoginAsync(IPacketContext<CancelQrLogin> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid loginId = context.Packet.LoginId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, loginId),
            static (rc, state, ct) => state._service.CancelQrLoginAsync(rc, state.loginId, ct));
    }

    /// <summary>Opcode <c>0x4004</c>. Lists the organization's channel accounts; the state reason is cleared unless the caller can manage them.</summary>
    [PacketOpcode(OmnichannelOpCode.ListChannelAccounts)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public ValueTask HandleListChannelAccountsAsync(IPacketContext<ListChannelAccounts> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return PacketReplies.ExecuteAuthenticatedReplyAsync(
            context,
            _registry,
            _service,
            static (rc, state, ct) => state.ListChannelAccountsAsync(rc, ct),
            static (ListChannelAccountsReply reply, ListChannelAccountsResult state) =>
            {
                reply.Status = state.Status;
                reply.Accounts = state.Status == OpStatus.Ok
                    ? OmnichannelWireMapper.ToWire(state.Accounts)
                    : [];
                reply.CallerCanManage = state.Status == OpStatus.Ok && state.CallerCanManage;
                reply.PollFeatures = state.Status == OpStatus.Ok ? state.PollFeatures : ChannelPollFeatures.None;
                reply.FriendAnswersEnabled = state.Status == OpStatus.Ok && state.FriendAnswersEnabled;
            },
            static (reply, _) => reply.Status = OpStatus.Unauthorized);
    }

    /// <summary>Opcode <c>0x4006</c>. Disconnects a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.DisconnectChannelAccount)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleDisconnectChannelAccountAsync(IPacketContext<DisconnectChannelAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid accountId = context.Packet.ChannelAccountId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, accountId),
            static (rc, state, ct) => state._service.DisconnectChannelAccountAsync(rc, state.accountId, ct));
    }

    /// <summary>Opcode <c>0x4008</c>. Requests a reconnect of a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.ReconnectChannelAccount)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleReconnectChannelAccountAsync(IPacketContext<ReconnectChannelAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid accountId = context.Packet.ChannelAccountId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, accountId),
            static (rc, state, ct) => state._service.ReconnectChannelAccountAsync(rc, state.accountId, ct));
    }

    /// <summary>Opcode <c>0x400A</c>. Appoints, replaces or clears the manager of a channel account.</summary>
    [PacketOpcode(OmnichannelOpCode.SetChannelAccountManager)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleSetChannelAccountManagerAsync(IPacketContext<SetChannelAccountManager> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid accountId = context.Packet.ChannelAccountId;
        Guid managerId = context.Packet.ManagerMemberId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, accountId, managerId),
            static (rc, state, ct) => state._service.SetChannelAccountManagerAsync(rc, state.accountId, state.managerId, ct));
    }

    /// <summary>Opcode <c>0x400C</c>. Connects a channel account linked by access token with its write-only token.</summary>
    [PacketOpcode(OmnichannelOpCode.ConnectAccessTokenAccount)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleConnectAccessTokenAccountAsync(IPacketContext<ConnectAccessTokenAccount> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ChannelKind kind = context.Packet.Kind;
        Guid accountId = context.Packet.ChannelAccountId;
        string externalAccountId = context.Packet.ExternalAccountId;
        string displayName = context.Packet.DisplayName;
        string token = context.Packet.AccessToken;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, kind, accountId, externalAccountId, displayName, token),
            static (rc, state, ct) => state._service.ConnectAccessTokenAccountAsync(rc, state.kind, state.accountId, state.externalAccountId, state.displayName, state.token, ct));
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
            (_service, limit),
            static (rc, state, ct) => state._service.SyncConversationsAsync(rc, state.limit, ct),
            static (SyncConversationsReply reply, SyncConversationsResult state) =>
            {
                reply.Status = state.Status;
                reply.Conversations = state.Status == OpStatus.Ok
                    ? OmnichannelWireMapper.ToWire(state.Conversations)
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
            (_service, conversationId),
            static (rc, state, ct) => state._service.GetConversationAsync(rc, state.conversationId, ct),
            static (GetConversationReply reply, GetConversationResult state) =>
            {
                reply.Status = state.Status;
                reply.Conversation = OmnichannelWireMapper.ToWireOrEmpty(state.Conversation);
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
            (_service, conversationId, afterModSeq, limit),
            static (rc, state, ct) => state._service.SyncConversationAsync(rc, state.conversationId, state.afterModSeq, state.limit, ct),
            static (SyncConversationReply reply, SyncConversationResult state) =>
            {
                reply.Status = state.Status;
                reply.HasMore = state.HasMore;
                reply.Cursor = state.Cursor;
                reply.Messages = state.Status == OpStatus.Ok
                    ? OmnichannelWireMapper.ToWire(state.Messages)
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
        SendChannelMessageCommand command = OmnichannelWireMapper.ToSendChannelMessageCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<SendChannelMessage, SendChannelMessageReply, (IOmnichannelService Service, SendChannelMessageCommand Command), AppendMessageResult>(
            context,
            _registry,
            (_service, command),
            static (rc, state, ct) => state.Service.SendChannelMessageAsync(rc, state.Command, ct),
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
        return PacketReplies.ExecuteAuthenticatedReplyAsync<AddInternalNote, SendChannelMessageReply, (IOmnichannelService Service, Guid ConversationId, Guid ClientMessageId, string Body), AppendMessageResult>(
            context,
            _registry,
            (_service, conversationId, clientMessageId, body),
            static (rc, state, ct) => state.Service.AddInternalNoteAsync(rc, state.ConversationId, state.ClientMessageId, state.Body, ct),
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
            (_service, conversationId, assignees),
            static (rc, state, ct) => state._service.SetAssigneesAsync(rc, state.conversationId, state.assignees, ct));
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
            (_service, conversationId, wellFormed, change),
            static (rc, state, ct) => state.wellFormed
                ? state._service.SetConversationMarkerAsync(rc, state.conversationId, state.change, ct)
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
            (_service, conversationId, upToSeq),
            static (rc, state, ct) => state._service.MarkReadAsync(rc, state.conversationId, state.upToSeq, ct));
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
