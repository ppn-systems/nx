// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence;

/// <summary>
/// The picture library: committed pictures of messages that are not recalled, expired or cleared for everyone. The list has one
/// statement for each shape that needs another index, never a parameter that may be null.
/// </summary>
internal static class PictureLibrarySql
{
    // The rows of the library, with m the message, r its room and s the stored object. $1 organization, $2 now. The first
    // two conditions are those of the partial indexes, written as they are there.
    private const string Held = $"""
        m.attachment_object_id IS NOT NULL AND m.attachment_content_type LIKE 'image/%'
              AND m.organization_id = $1
              AND m.recalled_at IS NULL
              AND (m.expires_at IS NULL OR m.expires_at > $2)
              AND m.seq > r.cleared_for_all_seq
              AND s.status = {StorageObjectStatusCommitted}
              AND s.purpose = {StorageObjectPurposeChatAttachment}
        """;

    private const string Object = """
        JOIN storage_object AS s ON s.organization_id = $1 AND s.id = m.attachment_object_id
        """;

    private const string Room = """
        JOIN room AS r ON r.organization_id = $1 AND r.id = m.room_id
        """;

    private const string Picked = """
        m.id, m.room_id, m.sender_id, m.created_at, m.attachment_size_bytes AS size_bytes, m.attachment_width AS width,
                   m.attachment_height AS height, m.attachment_content_type AS content_type,
                   COALESCE(m.body, '') <> '' AS has_text, s.id AS object_id, s.object_key
        """;

    // $3 from, $4 before, $5 least size, $6 the room kinds, $7 and $8 the row after which the page starts, $9 rows.
    private const string Bounds = """
        AND m.created_at >= $3 AND m.created_at < $4 AND m.attachment_size_bytes >= $5 AND r.kind = ANY($6)
        """;

    private const string AfterNewest = "AND (m.created_at, m.id) < ($7::timestamptz, $8::uuid)";
    private const string AfterBiggest = "AND (m.attachment_size_bytes, m.id) < ($7::bigint, $8::uuid)";
    private const string Newest = "m.created_at DESC, m.id DESC";
    private const string Biggest = "m.attachment_size_bytes DESC, m.id DESC";

    // $10 the room or the sender, $11 the sender beside the room.
    private const string OfRoom = "AND m.room_id = $10";
    private const string OfSender = "AND m.sender_id = $10";
    private const string OfRoomAndSender = "AND m.room_id = $10 AND m.sender_id = $11";

    private const string PickNewest = $"""
        SELECT {Picked} FROM message AS m {Room} {Object}
            WHERE {Held} {Bounds} {AfterNewest}
            ORDER BY {Newest} LIMIT $9
        """;

    private const string PickBiggest = $"""
        SELECT {Picked} FROM message AS m {Room} {Object}
            WHERE {Held} {Bounds} {AfterBiggest}
            ORDER BY {Biggest} LIMIT $9
        """;

    // Channels are few beside 1-1 conversations: the first rows of each channel, merged, instead of a walk past every
    // 1-1 picture.
    private const string PickNewestOfChannels = $"""
        SELECT x.* FROM room AS r CROSS JOIN LATERAL (
                SELECT {Picked} FROM message AS m {Object}
                WHERE {Held} AND m.room_id = r.id {Bounds} {AfterNewest}
                ORDER BY {Newest} LIMIT $9) AS x
            WHERE r.organization_id = $1 AND r.kind = ANY($6)
            ORDER BY x.created_at DESC, x.id DESC LIMIT $9
        """;

    private const string PickBiggestOfChannels = $"""
        SELECT x.* FROM room AS r CROSS JOIN LATERAL (
                SELECT {Picked} FROM message AS m {Object}
                WHERE {Held} AND m.room_id = r.id {Bounds} {AfterBiggest}
                ORDER BY {Biggest} LIMIT $9) AS x
            WHERE r.organization_id = $1 AND r.kind = ANY($6)
            ORDER BY x.size_bytes DESC, x.id DESC LIMIT $9
        """;

    private const string PickNewestOfRoom = $"""
        SELECT {Picked} FROM message AS m {Room} {Object}
            WHERE {Held} {Bounds} {AfterNewest} {OfRoom}
            ORDER BY {Newest} LIMIT $9
        """;

    private const string PickBiggestOfRoom = $"""
        SELECT {Picked} FROM message AS m {Room} {Object}
            WHERE {Held} {Bounds} {AfterBiggest} {OfRoom}
            ORDER BY {Biggest} LIMIT $9
        """;

    private const string PickNewestOfSender = $"""
        SELECT {Picked} FROM message AS m {Room} {Object}
            WHERE {Held} {Bounds} {AfterNewest} {OfSender}
            ORDER BY {Newest} LIMIT $9
        """;

    private const string PickBiggestOfSender = $"""
        SELECT {Picked} FROM message AS m {Room} {Object}
            WHERE {Held} {Bounds} {AfterBiggest} {OfSender}
            ORDER BY {Biggest} LIMIT $9
        """;

    private const string PickNewestOfRoomAndSender = $"""
        SELECT {Picked} FROM message AS m {Room} {Object}
            WHERE {Held} {Bounds} {AfterNewest} {OfRoomAndSender}
            ORDER BY {Newest} LIMIT $9
        """;

    private const string PickBiggestOfRoomAndSender = $"""
        SELECT {Picked} FROM message AS m {Room} {Object}
            WHERE {Held} {Bounds} {AfterBiggest} {OfRoomAndSender}
            ORDER BY {Biggest} LIMIT $9
        """;

    // Names, places and whether the same file is held by another row, for the rows of one page only.
    private const string PageHead = $"""
        SELECT p.id, p.object_id, p.room_id, r.kind = {RoomKindDirect},
               CASE WHEN r.kind = {RoomKindDirect} THEN COALESCE(peer.display_name, '') ELSE COALESCE(r.name, '') END,
               r.closed_at IS NOT NULL, r.archived_at IS NOT NULL, p.sender_id, COALESCE(sender.display_name, ''),
               sender.erased_at IS NOT NULL, p.created_at, p.size_bytes, p.width, p.height, p.content_type, p.has_text,
               EXISTS (SELECT 1 FROM storage_object AS o
                       WHERE o.organization_id = $1 AND o.object_key = p.object_key AND o.id <> p.object_id
                         AND o.status = {StorageObjectStatusCommitted})
        FROM (
        """;

    private const string PageTail = """
        ) AS p
        JOIN room AS r ON r.organization_id = $1 AND r.id = p.room_id
        JOIN member AS sender ON sender.organization_id = $1 AND sender.id = p.sender_id
        LEFT JOIN member AS peer ON peer.organization_id = $1
            AND peer.id = CASE WHEN r.dm_low = p.sender_id THEN r.dm_high ELSE r.dm_low END
        """;

    private const string PageNewest = "ORDER BY p.created_at DESC, p.id DESC;";
    private const string PageBiggest = "ORDER BY p.size_bytes DESC, p.id DESC;";

    internal const string ListNewest = $"""
        {PageHead}
            {PickNewest}
        {PageTail}
        {PageNewest}
        """;

    internal const string ListNewestOfChannels = $"""
        {PageHead}
            {PickNewestOfChannels}
        {PageTail}
        {PageNewest}
        """;

    internal const string ListNewestOfRoom = $"""
        {PageHead}
            {PickNewestOfRoom}
        {PageTail}
        {PageNewest}
        """;

    internal const string ListNewestOfSender = $"""
        {PageHead}
            {PickNewestOfSender}
        {PageTail}
        {PageNewest}
        """;

    internal const string ListNewestOfRoomAndSender = $"""
        {PageHead}
            {PickNewestOfRoomAndSender}
        {PageTail}
        {PageNewest}
        """;

    internal const string ListBiggest = $"""
        {PageHead}
            {PickBiggest}
        {PageTail}
        {PageBiggest}
        """;

    internal const string ListBiggestOfChannels = $"""
        {PageHead}
            {PickBiggestOfChannels}
        {PageTail}
        {PageBiggest}
        """;

    internal const string ListBiggestOfRoom = $"""
        {PageHead}
            {PickBiggestOfRoom}
        {PageTail}
        {PageBiggest}
        """;

    internal const string ListBiggestOfSender = $"""
        {PageHead}
            {PickBiggestOfSender}
        {PageTail}
        {PageBiggest}
        """;

    internal const string ListBiggestOfRoomAndSender = $"""
        {PageHead}
            {PickBiggestOfRoomAndSender}
        {PageTail}
        {PageBiggest}
        """;

    // The exact time of the last row of a page: the wire carries milliseconds only.
    internal const string GetCursorTime = """
        SELECT created_at FROM message WHERE organization_id = $1 AND id = $2;
        """;

    // $3 the messages asked for.
    internal const string ListForLinks = $"""
        SELECT m.id, m.room_id, m.sender_id, r.sharing_blocked, s.id, s.object_key, s.content_type, s.size_bytes,
               m.attachment_file_name
        FROM message AS m {Room} {Object}
        WHERE {Held} AND m.id = ANY($3);
        """;

    // A file is counted once, for its oldest message of the library. $3 senders, $4 rooms. Row kinds: 1 totals by 1-1 or
    // not, 2 sender, 3 room.
    internal const string GetFigures = $"""
        WITH file AS (
            SELECT DISTINCT ON (s.object_key) s.size_bytes, m.sender_id, m.room_id, r.kind = {RoomKindDirect} AS direct
            FROM message AS m {Room} {Object}
            WHERE {Held}
            ORDER BY s.object_key, m.created_at, m.id
        ),
        sums AS (
            SELECT GROUPING(direct, sender_id, room_id) AS grouped, direct, sender_id, room_id,
                   count(*) AS pictures, COALESCE(sum(size_bytes), 0)::bigint AS bytes
            FROM file
            GROUP BY GROUPING SETS ((direct), (sender_id), (room_id))
        )
        SELECT 1 AS kind, NULL::uuid AS id, direct, ''::text AS name, ''::text AS other_name, false AS first_flag,
               false AS second_flag, pictures, bytes
        FROM sums WHERE grouped = 3
        UNION ALL
        SELECT 2, t.sender_id, false, COALESCE(u.display_name, ''), '', u.erased_at IS NOT NULL, false, t.pictures, t.bytes
        FROM (SELECT sender_id, pictures, bytes FROM sums WHERE grouped = 5 ORDER BY bytes DESC, sender_id LIMIT $3) AS t
        JOIN member AS u ON u.organization_id = $1 AND u.id = t.sender_id
        UNION ALL
        SELECT 3, t.room_id, r.kind = {RoomKindDirect},
               CASE WHEN r.kind = {RoomKindDirect} THEN COALESCE(low.display_name, '') ELSE COALESCE(r.name, '') END,
               COALESCE(high.display_name, ''), r.closed_at IS NOT NULL, r.archived_at IS NOT NULL, t.pictures, t.bytes
        FROM (SELECT room_id, pictures, bytes FROM sums WHERE grouped = 6 ORDER BY bytes DESC, room_id LIMIT $4) AS t
        JOIN room AS r ON r.organization_id = $1 AND r.id = t.room_id
        LEFT JOIN member AS low ON low.organization_id = $1 AND low.id = r.dm_low
        LEFT JOIN member AS high ON high.organization_id = $1 AND high.id = r.dm_high
        ORDER BY kind, bytes DESC, id;
        """;
}
