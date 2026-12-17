// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Chat;

/// <summary>
/// Wire opcodes for the Nx internal chat module (<c>0x2000–0x2FFF</c>).
/// Values are frozen once shipped; append only and never reuse retired opcodes.
/// </summary>
public static class ChatOpCode
{
    /// <summary>Client request to open or lazily create a 1-1 direct message room.</summary>
    public const ushort OpenDirectRoom = 0x2000;

    /// <summary>Server reply carrying the opened or created room summary metadata.</summary>
    public const ushort OpenRoomReply = 0x2001;

    /// <summary>Client request to create a public or private channel.</summary>
    public const ushort CreateChannel = 0x2002;

    /// <summary>Client request to join a public channel in the caller's organization.</summary>
    public const ushort JoinPublicChannel = 0x2004;

    /// <summary>Client request to add organization members to a channel.</summary>
    public const ushort AddRoomMembers = 0x2006;

    /// <summary>Client request to leave a channel.</summary>
    public const ushort LeaveRoom = 0x2008;

    /// <summary>Client request to send a message (or inline quote-reply) to a room.</summary>
    public const ushort SendMessage = 0x2010;

    /// <summary>Server reply acknowledging a durable message write with its assigned sequence.</summary>
    public const ushort SendMessageReply = 0x2011;

    /// <summary>Client request advancing the caller's monotonic read cursor in a room.</summary>
    public const ushort MarkRoomRead = 0x2012;

    /// <summary>Client request synchronizing the caller's authoritative room list and unread state.</summary>
    public const ushort SyncRooms = 0x2020;

    /// <summary>Server reply carrying the member's room summaries.</summary>
    public const ushort SyncRoomsReply = 0x2021;

    /// <summary>Client request synchronizing room state changes since a modification sequence cursor.</summary>
    public const ushort SyncRoom = 0x2022;

    /// <summary>Server reply carrying state-based delta messages and current room head sequence.</summary>
    public const ushort SyncRoomReply = 0x2023;

    /// <summary>Client request fetching older room messages before a given sequence (keyset backfill).</summary>
    public const ushort GetRoomHistory = 0x2024;

    /// <summary>Server reply carrying an older page of room messages.</summary>
    public const ushort GetRoomHistoryReply = 0x2025;

    /// <summary>Unsolicited server push delivering a committed room timeline change.</summary>
    public const ushort RoomTimelineEvent = 0x2800;

    /// <summary>Unsolicited server push notifying a member's devices of room-list or read-state changes.</summary>
    public const ushort RoomListChangedEvent = 0x2801;
}
