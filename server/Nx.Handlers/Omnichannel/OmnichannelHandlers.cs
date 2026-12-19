// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Contracts.Omnichannel.S2C;
using Nx.Domain.Identity;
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

    /// <summary>Opcode <c>0x4000</c>. Starts a Zalo personal QR login for the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.StartZaloQrLogin)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public async ValueTask HandleStartZaloQrLoginAsync(IPacketContext<StartZaloQrLogin> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        Guid channelAccountId = context.Packet.ChannelAccountId;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<StartZaloQrLoginReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        StartZaloQrLoginResult result = await _service.StartZaloQrLoginAsync(rc, channelAccountId, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<StartZaloQrLoginReply, StartZaloQrLoginResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.LoginId = state.LoginId;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4002</c>. Cancels a pending Zalo QR login owned by the caller.</summary>
    [PacketOpcode(OmnichannelOpCode.CancelZaloQrLogin)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(10, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleCancelZaloQrLoginAsync(IPacketContext<CancelZaloQrLogin> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid loginId = context.Packet.LoginId;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, loginId),
            static (rc, state, ct) => state._service.CancelZaloQrLoginAsync(rc, state.loginId, ct));
    }

    /// <summary>Opcode <c>0x4004</c>. Lists the organization's channel accounts; the state reason is cleared unless the caller can manage them.</summary>
    [PacketOpcode(OmnichannelOpCode.ListChannelAccounts)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleListChannelAccountsAsync(IPacketContext<ListChannelAccounts> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<ListChannelAccountsReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        ListChannelAccountsResult result = await _service.ListChannelAccountsAsync(rc, ct).ConfigureAwait(false);
        await PacketReplies.ReplyAsync<ListChannelAccountsReply, ListChannelAccountsResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Accounts = state.Status == OpStatus.Ok
                    ? OmnichannelWireMapper.ToWire(state.Accounts)
                    : [];
                reply.CallerCanManage = state.Status == OpStatus.Ok && state.CallerCanManage;
            },
            ct).ConfigureAwait(false);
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

    /// <summary>Opcode <c>0x400C</c>. Connects a Facebook Page channel account with its write-only Page access token.</summary>
    [PacketOpcode(OmnichannelOpCode.ConnectFacebookPage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(5, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelChannelAccountManage)]
    public ValueTask HandleConnectFacebookPageAsync(IPacketContext<ConnectFacebookPage> context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Guid accountId = context.Packet.ChannelAccountId;
        string pageId = context.Packet.PageId;
        string displayName = context.Packet.DisplayName;
        string token = context.Packet.PageAccessToken;
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_service, accountId, pageId, displayName, token),
            static (rc, state, ct) => state._service.ConnectFacebookPageAsync(rc, state.accountId, state.pageId, state.displayName, state.token, ct));
    }

    /// <summary>Opcode <c>0x4010</c>. Returns the caller's visible conversation list.</summary>
    [PacketOpcode(OmnichannelOpCode.SyncConversations)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleSyncConversationsAsync(IPacketContext<SyncConversations> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<SyncConversationsReply, OpStatus>(
                sender,
                OpStatus.Unauthorized,
                static (reply, status) => reply.Status = status,
                ct).ConfigureAwait(false);
            return;
        }

        SyncConversationsResult result = await _service
            .SyncConversationsAsync(rc, context.Packet.Limit, ct)
            .ConfigureAwait(false);
        await PacketReplies.ReplyAsync<SyncConversationsReply, SyncConversationsResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Conversations = state.Status == OpStatus.Ok
                    ? OmnichannelWireMapper.ToWire(state.Conversations)
                    : [];
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4012</c>. Returns messages of one conversation after a sequence.</summary>
    [PacketOpcode(OmnichannelOpCode.SyncConversation)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(40, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationRead)]
    public async ValueTask HandleSyncConversationAsync(IPacketContext<SyncConversation> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        SyncConversation packet = context.Packet;
        Guid conversationId = packet.ConversationId;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            await PacketReplies.ReplyAsync<SyncConversationReply, (OpStatus Status, Guid ConversationId)>(
                sender,
                (OpStatus.Unauthorized, conversationId),
                static (reply, state) =>
                {
                    reply.Status = state.Status;
                    reply.ConversationId = state.ConversationId;
                },
                ct).ConfigureAwait(false);
            return;
        }

        SyncConversationResult result = await _service
            .SyncConversationAsync(rc, conversationId, packet.AfterSeq, packet.Limit, ct)
            .ConfigureAwait(false);
        await PacketReplies.ReplyAsync<SyncConversationReply, SyncConversationResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.ConversationId = state.ConversationId;
                reply.HeadSeq = state.HeadSeq;
                reply.HasMore = state.HasMore;
                reply.Messages = state.Status == OpStatus.Ok
                    ? OmnichannelWireMapper.ToWire(state.Messages)
                    : [];
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4014</c>. Sends an outbound message on a conversation.</summary>
    [PacketOpcode(OmnichannelOpCode.SendChannelMessage)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelConversationHandle)]
    public async ValueTask HandleSendChannelMessageAsync(IPacketContext<SendChannelMessage> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        SendChannelMessage packet = context.Packet;
        AppendMessageResult result;
        if (!_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            result = new AppendMessageResult(OpStatus.Unauthorized, Guid.Empty, 0, 0);
        }
        else
        {
            SendChannelMessageCommand command = OmnichannelWireMapper.ToSendChannelMessageCommand(packet);
            result = await _service.SendChannelMessageAsync(rc, command, ct).ConfigureAwait(false);
        }

        await PacketReplies.ReplyAsync<PostMessageReply, AppendMessageResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.MessageId = state.MessageId;
                reply.Seq = state.Seq;
                reply.CreatedAtUnixMs = state.CreatedAtUnixMs;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x4016</c>. Adds an internal note that is never delivered to the customer.</summary>
    [PacketOpcode(OmnichannelOpCode.AddInternalNote)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(30, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.OmnichannelNoteWrite)]
    public async ValueTask HandleAddInternalNoteAsync(IPacketContext<AddInternalNote> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;
        AddInternalNote packet = context.Packet;
        AppendMessageResult result;
        if (_registry.TryBuildRequestContext(context.Connection, ct, out RequestContext rc))
        {
            result = await _service
                .AddInternalNoteAsync(rc, packet.ConversationId, packet.ClientMessageId, packet.Body, ct)
                .ConfigureAwait(false);
        }
        else
        {
            result = new AppendMessageResult(OpStatus.Unauthorized, Guid.Empty, 0, 0);
        }

        await PacketReplies.ReplyAsync<PostMessageReply, AppendMessageResult>(
            sender,
            result,
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.MessageId = state.MessageId;
                reply.Seq = state.Seq;
                reply.CreatedAtUnixMs = state.CreatedAtUnixMs;
            },
            ct).ConfigureAwait(false);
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
}
