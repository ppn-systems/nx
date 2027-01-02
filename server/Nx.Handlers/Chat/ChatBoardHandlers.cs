// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Security;
using Nx.Abstractions.Chat.Board;
using Nx.Contracts.Chat;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Board.C2S;
using Nx.Contracts.Chat.Board.S2C;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Board;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Handlers.Internal;
using Nx.Handlers.Mapping;
using Nx.Handlers.Security;
using Nx.Handlers.Session;

namespace Nx.Handlers.Chat;

/// <summary>Handles room board note and reminder packets.</summary>
[PacketHandler("Nx.Chat.Board")]
public sealed class ChatBoardHandlers
{
    private readonly IRoomBoardService _board;
    private readonly ConnectionRegistry _registry;

    internal ChatBoardHandlers(IRoomBoardService board, ConnectionRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(board);
        ArgumentNullException.ThrowIfNull(registry);
        _board = board;
        _registry = registry;
    }

    /// <summary>Opcode <c>0x2056</c>. Lists notes and reminders on a room's board.</summary>
    [PacketOpcode(ChatOpCode.ListRoomBoardItems)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleListRoomBoardItemsAsync(IPacketContext<ListRoomBoardItems> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        Guid roomGuid = context.Packet.RoomId;
        RoomId roomId = new(roomGuid);
        return PacketReplies.ExecuteAuthenticatedReplyAsync<ListRoomBoardItems, ListRoomBoardItemsReply, (IRoomBoardService Board, RoomId RoomId, Guid RoomGuid), (OpStatus Status, IReadOnlyList<RoomBoardItemRecord> Items, Guid RoomGuid)>(
            context,
            _registry,
            (_board, roomId, roomGuid),
            static async (rc, state, ct) =>
            {
                (OpStatus status, IReadOnlyList<RoomBoardItemRecord> items) = await state.Board
                    .ListRoomBoardItemsAsync(rc, state.RoomId, ct)
                    .ConfigureAwait(false);
                return (status, items, state.RoomGuid);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.RoomId = res.RoomGuid;
                reply.Items = res.Status == OpStatus.Ok ? ChatWireMapper.ToWireBoardItems(res.Items) : [];
            },
            static (reply, state) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.RoomId = state.RoomGuid;
                reply.Items = [];
            });
    }

    /// <summary>Opcode <c>0x2058</c>. Creates or updates a board note or reminder.</summary>
    [PacketOpcode(ChatOpCode.UpsertRoomBoardItem)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleUpsertRoomBoardItemAsync(IPacketContext<UpsertRoomBoardItem> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        BoardItemId? itemId = context.Packet.ItemId == Guid.Empty ? null : new BoardItemId(context.Packet.ItemId);
        RoomId roomId = new(context.Packet.RoomId);
        RoomBoardItemKind kind = context.Packet.Kind;
        string title = context.Packet.Title;
        string content = context.Packet.Content;
        bool isPinned = context.Packet.IsPinned;
        long dueAtUnixMs = context.Packet.DueAtUnixMs;
        return PacketReplies.ExecuteAuthenticatedReplyAsync<UpsertRoomBoardItem, UpsertRoomBoardItemReply, (IRoomBoardService Board, BoardItemId? ItemId, RoomId RoomId, RoomBoardItemKind Kind, string Title, string Content, bool IsPinned, long DueAtUnixMs), (OpStatus Status, RoomBoardItemRecord? Item)>(
            context,
            _registry,
            (_board, itemId, roomId, kind, title, content, isPinned, dueAtUnixMs),
            static async (rc, state, ct) =>
            {
                if (!WireTimestamp.TryFromOptionalUnixMs(state.DueAtUnixMs, out DateTimeOffset? dueAt))
                {
                    return (OpStatus.Invalid, null);
                }

                (OpStatus status, RoomBoardItemRecord? item) = await state.Board
                    .UpsertRoomBoardItemAsync(rc, state.ItemId, state.RoomId, state.Kind, state.Title, state.Content, dueAt, state.IsPinned, ct)
                    .ConfigureAwait(false);
                return (status, item);
            },
            static (reply, res) =>
            {
                reply.Status = res.Status;
                reply.Item = res.Status == OpStatus.Ok && res.Item is not null
                    ? ChatWireMapper.ToWireBoardItem(res.Item)
                    : RoomBoardItemWire.Create();
            },
            static (reply, _) =>
            {
                reply.Status = OpStatus.Unauthorized;
                reply.Item = RoomBoardItemWire.Create();
            });
    }

    /// <summary>Opcode <c>0x205A</c>. Deletes a board note or reminder.</summary>
    [PacketOpcode(ChatOpCode.DeleteRoomBoardItem)]
    [PacketPermission(PermissionLevel.GUEST)]
    [PacketEncryption(true)]
    [PacketRateLimit(20, 10)]
    [PacketTimeout(5_000)]
    [RequirePermission(Permissions.SessionManageOwn)]
    public ValueTask HandleDeleteRoomBoardItemAsync(IPacketContext<DeleteRoomBoardItem> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        RoomId roomId = new(context.Packet.RoomId);
        BoardItemId itemId = new(context.Packet.ItemId);
        return PacketReplies.ExecuteAuthenticatedMutationAsync(
            context,
            _registry,
            (_board, roomId, itemId),
            static (rc, state, ct) => state._board.DeleteRoomBoardItemAsync(rc, state.roomId, state.itemId, ct));
    }
}
