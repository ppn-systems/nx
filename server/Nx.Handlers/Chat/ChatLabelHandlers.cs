// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.C2S;
using Nx.Contracts.Chat.S2C;
using Nx.Contracts.Common;
using Nx.Abstractions.Context;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Handlers.Internal;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles personal conversation label packets.</summary>
[PacketHandler("Nx.Chat.Labels")]
public sealed class ChatLabelHandlers
{
    private readonly IConversationLabelService _labels;
    private readonly ConnectionRegistry _registry;

    internal ChatLabelHandlers(IConversationLabelService labels, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(registry);
        _labels = labels;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2030</c>. Synchronizes the caller's personal conversation labels.</summary>
    [PacketOpcode(ChatOpCode.SyncConversationLabels)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleSyncConversationLabelsAsync(IPacketContext<SyncConversationLabels> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendSyncLabelsErrorAsync(sender, OpStatus.Unauthorized, ct).ConfigureAwait(false);
            return;
        }

        SyncConversationLabelsResult result = await _labels.SyncLabelsAsync(rc, ct).ConfigureAwait(false);
        ConversationLabelWire[] wireLabels = result.Status == OpStatus.Ok
            ? ChatWireMapper.ToWireLabels(result.Labels)
            : [];

        await PacketReplies.ReplyAsync<SyncConversationLabelsReply, (OpStatus Status, ConversationLabelWire[] Labels)>(
            sender,
            (result.Status, wireLabels),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Labels = state.Labels;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2032</c>. Creates or updates a personal conversation label.</summary>
    [PacketOpcode(ChatOpCode.UpsertConversationLabel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public async ValueTask HandleUpsertConversationLabelAsync(IPacketContext<UpsertConversationLabel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        IConnection connection = context.Connection;
        IPacketSender sender = context.Sender;
        CancellationToken ct = context.CancellationToken;

        UpsertConversationLabelCommand command = ChatWireMapper.ToUpsertConversationLabelCommand(context.Packet);

        if (!_registry.TryBuildRequestContext(connection, ct, out RequestContext rc))
        {
            await SendUpsertLabelErrorAsync(sender, OpStatus.Unauthorized, ct).ConfigureAwait(false);
            return;
        }

        UpsertConversationLabelResult result = await _labels.UpsertLabelAsync(rc, command, ct).ConfigureAwait(false);
        ConversationLabelWire wireLabel = result.Status == OpStatus.Ok && result.Label is not null
            ? ChatWireMapper.ToWireLabel(result.Label)
            : ConversationLabelWire.Create();

        await PacketReplies.ReplyAsync<UpsertConversationLabelReply, (OpStatus Status, ConversationLabelWire Label)>(
            sender,
            (result.Status, wireLabel),
            static (reply, state) =>
            {
                reply.Status = state.Status;
                reply.Label = state.Label;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>Opcode <c>0x2034</c>. Deletes a personal conversation label.</summary>
    [PacketOpcode(ChatOpCode.DeleteConversationLabel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleDeleteConversationLabelAsync(IPacketContext<DeleteConversationLabel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        LabelId labelId = new(context.Packet.LabelId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_labels, labelId),
            static (rc, state, ct) => state._labels.DeleteLabelAsync(rc, state.labelId, ct));
    }

    /// <summary>Opcode <c>0x2036</c>. Replaces the personal labels assigned to a room.</summary>
    [PacketOpcode(ChatOpCode.SetRoomConversationLabels)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleSetRoomConversationLabelsAsync(IPacketContext<SetRoomConversationLabels> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        LabelId[] labelIds = ChatWireMapper.ToLabelIds(context.Packet.LabelIds);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_labels, roomId, labelIds),
            static (rc, state, ct) => state._labels.SetRoomLabelsAsync(rc, state.roomId, state.labelIds, ct));
    }

    private static ValueTask SendSyncLabelsErrorAsync(IPacketSender sender, OpStatus status, CancellationToken ct)
        => PacketReplies.ReplyAsync<SyncConversationLabelsReply, OpStatus>(
            sender,
            status,
            static (reply, s) =>
            {
                reply.Status = s;
                reply.Labels = [];
            },
            ct);

    private static ValueTask SendUpsertLabelErrorAsync(IPacketSender sender, OpStatus status, CancellationToken ct)
        => PacketReplies.ReplyAsync<UpsertConversationLabelReply, OpStatus>(
            sender,
            status,
            static (reply, s) =>
            {
                reply.Status = s;
                reply.Label = ConversationLabelWire.Create();
            },
            ct);
}
