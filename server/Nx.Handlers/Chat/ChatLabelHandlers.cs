// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Contacts;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Labels;
using Nx.Contracts.Chat.Labels.C2S;
using Nx.Contracts.Chat.Labels.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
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
    public ValueTask HandleSyncConversationLabelsAsync(IPacketContext<SyncConversationLabels> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return PacketReplies.ExecuteAuthenticatedReplyAsync<SyncConversationLabels, SyncConversationLabelsReply, IConversationLabelService, SyncConversationLabelsResult>(
            context,
            _registry,
            _labels,
            static (rc, labels, ct) => labels.SyncLabelsAsync(rc, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.Labels = result.Status == OpStatus.Ok
                    ? ChatWireMapper.ToWireLabels(result.Labels)
                    : [];
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Labels = [];
            });
    }

    /// <summary>Opcode <c>0x2032</c>. Creates or updates a personal conversation label.</summary>
    [PacketOpcode(ChatOpCode.UpsertConversationLabel)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleUpsertConversationLabelAsync(IPacketContext<UpsertConversationLabel> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        UpsertConversationLabelCommand command = ChatWireMapper.ToUpsertConversationLabelCommand(context.Packet);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<UpsertConversationLabel, UpsertConversationLabelReply, (IConversationLabelService Labels, UpsertConversationLabelCommand Command), UpsertConversationLabelResult>(
            context,
            _registry,
            (_labels, command),
            static (rc, state, ct) => state.Labels.UpsertLabelAsync(rc, state.Command, ct),
            static (reply, result) =>
            {
                reply.Status = result.Status;
                reply.Label = result.Status == OpStatus.Ok && result.Label is not null
                    ? ChatWireMapper.ToWireLabel(result.Label)
                    : ConversationLabelWire.Create();
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Label = ConversationLabelWire.Create();
            });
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
}
