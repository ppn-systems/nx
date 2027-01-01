// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Storage;

/// <summary>
/// The file library: the committed files of the organization, without those only a recalled, expired or cleared message holds.
/// The list has one statement for each shape that needs another index, never a parameter that may be null.
/// </summary>
internal static class FileLibrarySql
{
    // The kind of the file o, by its declared type.
    private const string Kind = $"""
        CASE WHEN o.content_type LIKE 'image/%' THEN {LibraryFileKindPicture}
                 WHEN o.content_type LIKE 'video/%' THEN {LibraryFileKindVideo}
                 WHEN o.content_type LIKE 'audio/%' THEN {LibraryFileKindAudio}
                 ELSE {LibraryFileKindDocument} END
        """;

    // Who holds the file o of a message: the chat message and the customer message that can still be seen come first.
    // $1 organization, $2 now.
    private const string Holders = $"""
        LEFT JOIN LATERAL (
            SELECT m.id, m.room_id, m.sender_id, COALESCE(m.body, '') <> '' AS has_text, m.attachment_file_name AS file_name,
                   r.kind AS room_kind, r.sharing_blocked,
                   (m.recalled_at IS NULL AND (m.expires_at IS NULL OR m.expires_at > $2)
                    AND m.seq > r.cleared_for_all_seq AND m.attachment_removed_at IS NULL) AS visible
            FROM message AS m JOIN room AS r ON r.organization_id = $1 AND r.id = m.room_id
            WHERE m.organization_id = $1 AND m.attachment_object_id = o.id
              AND o.purpose IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia})
            ORDER BY visible DESC, m.created_at LIMIT 1) AS msg ON true
        LEFT JOIN LATERAL (
            SELECT x.id, x.conversation_id, x.sender_member_id, x.direction, COALESCE(x.body, '') <> '' AS has_text,
                   x.attachment_file_name AS file_name,
                   x.recalled_at IS NULL AND x.attachment_removed_at IS NULL AS visible, x.sender_display_name AS member_name,
                   x.sender_provider_user_id IS NOT NULL AND EXISTS (
                       SELECT 1 FROM omni_conversation AS g
                       WHERE g.organization_id = $1 AND g.id = x.conversation_id AND g.kind = {ChannelConversationKindGroup}) AS by_member
            FROM omni_message AS x
            WHERE x.organization_id = $1 AND x.attachment_object_id = o.id AND msg.visible IS NOT TRUE
              AND o.purpose IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia})
            ORDER BY visible DESC, x.created_at LIMIT 1) AS om ON true
        """;

    // Where the file o is kept; "any" stands for a file no one may see, which no list of places holds.
    private const string Place = $"""
        CROSS JOIN LATERAL (SELECT CASE
                WHEN o.purpose = {StorageObjectPurposeDataExport} THEN {LibraryPlaceDataExport}
                WHEN o.purpose = {StorageObjectPurposeStaffRecordFile} THEN {LibraryPlaceStaffRecord}
                WHEN o.purpose IN ({StorageObjectPurposeUserAvatar}, {StorageObjectPurposeUserCover}) THEN
                    CASE WHEN EXISTS (SELECT 1 FROM member AS u WHERE u.organization_id = $1
                                      AND (u.avatar_object_id = o.id OR u.cover_object_id = o.id))
                         THEN {LibraryPlaceProfile} ELSE {LibraryPlaceUnused} END
                WHEN o.purpose = {StorageObjectPurposeRoomAvatar} THEN
                    CASE WHEN EXISTS (SELECT 1 FROM room AS a WHERE a.organization_id = $1 AND a.avatar_object_id = o.id)
                         THEN {LibraryPlaceProfile} ELSE {LibraryPlaceUnused} END
                WHEN o.purpose = {StorageObjectPurposeOrganizationLogo} THEN
                    CASE WHEN EXISTS (SELECT 1 FROM organization AS g WHERE g.id = $1 AND g.logo_object_id = o.id)
                         THEN {LibraryPlaceProfile} ELSE {LibraryPlaceUnused} END
                WHEN msg.visible THEN
                    CASE WHEN msg.room_kind = {RoomKindDirect} THEN {LibraryPlaceDirect} ELSE {LibraryPlaceChannel} END
                WHEN om.visible THEN {LibraryPlaceCustomer}
                WHEN msg.id IS NOT NULL OR om.id IS NOT NULL THEN {LibraryPlaceAny}
                WHEN EXISTS (SELECT 1 FROM omni_quick_reply AS q
                             WHERE q.organization_id = $1 AND q.attachment_object_ids @> ARRAY[o.id])
                  OR EXISTS (SELECT 1 FROM omni_contact AS c WHERE c.organization_id = $1 AND c.avatar_object_id = o.id)
                    THEN {LibraryPlaceCustomer}
                ELSE {LibraryPlaceUnused} END AS place) AS k
        """;

    // What a row of the list takes from the file and its holder. A staff record's file and an export name nobody.
    private const string Picked = $"""
        o.id, o.object_key, o.created_at, o.size_bytes, o.image_width, o.image_height, o.content_type,
                   CASE WHEN k.place IN ({LibraryPlaceStaffRecord}, {LibraryPlaceDataExport}) THEN ''
                        ELSE COALESCE(NULLIF(CASE WHEN msg.visible THEN msg.file_name ELSE om.file_name END, ''),
                                      o.original_file_name) END AS file_name,
                   k.place, {Kind} AS file_kind,
                   CASE WHEN msg.visible THEN msg.id WHEN om.visible THEN om.id END AS message_id,
                   CASE WHEN msg.visible THEN msg.room_id
                        WHEN o.purpose = {StorageObjectPurposeRoomAvatar} THEN
                            (SELECT a.id FROM room AS a WHERE a.organization_id = $1 AND a.avatar_object_id = o.id LIMIT 1)
                        END AS room_id,
                   CASE WHEN msg.visible IS NOT TRUE AND om.visible THEN om.conversation_id END AS conversation_id,
                   CASE WHEN k.place IN ({LibraryPlaceStaffRecord}, {LibraryPlaceDataExport}) THEN NULL
                        WHEN msg.visible THEN msg.sender_id
                        WHEN om.visible THEN om.sender_member_id
                        ELSE o.uploader_id END AS member_id,
                   COALESCE(msg.visible IS NOT TRUE AND om.visible AND om.direction = {MessageDirectionInbound}
                            AND NOT om.by_member, false) AS from_customer,
                   COALESCE(msg.visible IS NOT TRUE AND om.visible AND om.direction = {MessageDirectionInbound}
                            AND om.by_member, false) AS from_member, o.purpose,
                   CASE WHEN msg.visible IS NOT TRUE AND om.visible AND om.by_member THEN om.member_name END AS member_name,
                   COALESCE(CASE WHEN msg.visible THEN msg.has_text ELSE om.has_text END, false) AS has_text
        """;

    // $3 from, $4 before, $5 least size, $6 the places, $7 the kinds, $8 and $9 the row after which the page starts, $10 rows,
    // $11 the room, the sender, the conversation or the contact, $12 the sender beside the room. A file that names nobody is
    // of no room, sender, conversation or contact.
    // Conditions of the partial indexes are written as the indexes write them. A bound inside CASE is one the
    // planner neither searches an index for nor counts on: a generic plan takes a bound for a handful of rows and would then
    // read and sort every file, so each order offers the bounds of its own column only.
    private const string HeldNewest = $"""
        o.organization_id = $1 AND o.status = {StorageObjectStatusCommitted}
              AND o.created_at >= $3 AND o.created_at < $4 AND CASE WHEN o.size_bytes >= $5 THEN true ELSE false END
              AND k.place = ANY($6) AND CASE WHEN {Kind} = ANY($7) THEN true ELSE false END
        """;

    private const string HeldBiggest = $"""
        o.organization_id = $1 AND o.status = {StorageObjectStatusCommitted}
              AND CASE WHEN o.created_at >= $3 AND o.created_at < $4 THEN true ELSE false END AND o.size_bytes >= $5
              AND k.place = ANY($6) AND CASE WHEN {Kind} = ANY($7) THEN true ELSE false END
        """;

    // Names, places and whether the same file is held by another row, for the rows of one page only.
    private const string PageHead = $"""
        SELECT p.id, p.message_id, p.place, p.file_kind, COALESCE(p.room_id, p.conversation_id),
               CASE WHEN p.conversation_id IS NOT NULL THEN COALESCE(ct.display_name, '')
                    WHEN r.kind = {RoomKindDirect} THEN ''
                    ELSE COALESCE(r.name, '') END,
               r.closed_at IS NOT NULL, r.archived_at IS NOT NULL, p.member_id,
               CASE WHEN p.from_customer THEN COALESCE(ct.display_name, '')
                    WHEN p.from_member THEN '' ELSE COALESCE(sender.display_name, '') END,
               sender.erased_at IS NOT NULL, p.from_customer, p.created_at, p.size_bytes, p.image_width, p.image_height,
               p.content_type, p.file_name, p.has_text,
               EXISTS (SELECT 1 FROM storage_object AS e
                       WHERE e.organization_id = $1 AND e.object_key = p.object_key AND e.id <> p.id
                         AND e.status = {StorageObjectStatusCommitted}),
               COALESCE(r.kind, 0)::int, p.purpose::int, p.from_member
        FROM (
        """;

    private const string PageTail = """
        ) AS p
        LEFT JOIN room AS r ON r.organization_id = $1 AND r.id = p.room_id
        LEFT JOIN member AS sender ON sender.organization_id = $1 AND sender.id = p.member_id
        LEFT JOIN omni_conversation AS cv ON cv.organization_id = $1 AND cv.id = p.conversation_id
        LEFT JOIN omni_contact AS ct ON ct.organization_id = $1 AND ct.id = cv.contact_id
        """;

    internal const string ListNewest = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid)
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    // A file a message holds is never unused: the two anti-joins drop those before the holders are read one by one.
    internal const string ListNewestUnheld = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid)
              AND NOT EXISTS (SELECT 1 FROM message AS held WHERE held.organization_id = $1 AND held.attachment_object_id = o.id)
              AND NOT EXISTS (SELECT 1 FROM omni_message AS sent WHERE sent.organization_id = $1 AND sent.attachment_object_id = o.id)
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListNewestNotPictures = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid) AND o.content_type NOT LIKE 'image/%'
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListNewestOutsideRooms = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid) AND o.room_id IS NULL AND o.purpose IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia})
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListNewestNotSent = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid) AND o.purpose NOT IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia})
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListNewestOfRoom = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid) AND o.room_id = $11
              AND o.purpose NOT IN ({StorageObjectPurposeDataExport}, {StorageObjectPurposeStaffRecordFile})
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListNewestOfSender = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid) AND o.uploader_id = $11
              AND o.purpose NOT IN ({StorageObjectPurposeDataExport}, {StorageObjectPurposeStaffRecordFile})
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListNewestOfRoomAndSender = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid) AND o.room_id = $11 AND o.uploader_id = $12
              AND o.purpose NOT IN ({StorageObjectPurposeDataExport}, {StorageObjectPurposeStaffRecordFile})
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListNewestOfChannels = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid)
              AND CASE WHEN o.room_id = ANY (ARRAY(SELECT c.id FROM room AS c WHERE c.organization_id = $1
                                                   AND c.kind IN ({RoomKindPublicChannel}, {RoomKindPrivateChannel})))
                       THEN true ELSE false END
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListBiggest = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid)
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    // A file a message holds is never unused: the two anti-joins drop those before the holders are read one by one.
    internal const string ListBiggestUnheld = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid)
              AND NOT EXISTS (SELECT 1 FROM message AS held WHERE held.organization_id = $1 AND held.attachment_object_id = o.id)
              AND NOT EXISTS (SELECT 1 FROM omni_message AS sent WHERE sent.organization_id = $1 AND sent.attachment_object_id = o.id)
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    internal const string ListBiggestNotPictures = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid) AND o.content_type NOT LIKE 'image/%'
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    internal const string ListBiggestOutsideRooms = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid) AND o.room_id IS NULL AND o.purpose IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia})
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    internal const string ListBiggestNotSent = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid) AND o.purpose NOT IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia})
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    internal const string ListBiggestOfRoom = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid) AND o.room_id = $11
              AND o.purpose NOT IN ({StorageObjectPurposeDataExport}, {StorageObjectPurposeStaffRecordFile})
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    internal const string ListBiggestOfSender = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid) AND o.uploader_id = $11
              AND o.purpose NOT IN ({StorageObjectPurposeDataExport}, {StorageObjectPurposeStaffRecordFile})
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    internal const string ListBiggestOfRoomAndSender = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid) AND o.room_id = $11 AND o.uploader_id = $12
              AND o.purpose NOT IN ({StorageObjectPurposeDataExport}, {StorageObjectPurposeStaffRecordFile})
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    internal const string ListBiggestOfChannels = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid)
              AND CASE WHEN o.room_id = ANY (ARRAY(SELECT c.id FROM room AS c WHERE c.organization_id = $1
                                                   AND c.kind IN ({RoomKindPublicChannel}, {RoomKindPrivateChannel})))
                       THEN true ELSE false END
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    // The files of one customer conversation, by the message the row shows. The array reads them by the primary key, and
    // only the files of the conversation, whatever the organization keeps.
    private const string OfConversation = """
        o.id = ANY (ARRAY(SELECT s.attachment_object_id FROM omni_message AS s
                          WHERE s.organization_id = $1 AND s.conversation_id = $11 AND s.attachment_object_id IS NOT NULL))
              AND om.visible AND om.conversation_id = $11
        """;

    // What one contact sent in their direct conversations, by the message the row shows.
    private const string OfContact = $"""
        o.id = ANY (ARRAY(SELECT s.attachment_object_id
                          FROM omni_conversation AS d
                          JOIN omni_message AS s ON s.organization_id = $1 AND s.conversation_id = d.id
                          WHERE d.organization_id = $1 AND d.contact_id = $11 AND d.kind = {ChannelConversationKindDirect}
                            AND s.direction = {MessageDirectionInbound} AND s.attachment_object_id IS NOT NULL))
              AND om.visible AND om.direction = {MessageDirectionInbound}
              AND EXISTS (SELECT 1 FROM omni_conversation AS d
                          WHERE d.organization_id = $1 AND d.id = om.conversation_id AND d.contact_id = $11
                            AND d.kind = {ChannelConversationKindDirect})
        """;

    internal const string ListNewestOfConversation = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid) AND {OfConversation}
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListBiggestOfConversation = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid) AND {OfConversation}
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    internal const string ListNewestOfContact = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldNewest} AND (o.created_at, o.id) < ($8::timestamptz, $9::uuid) AND {OfContact}
            ORDER BY o.created_at DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.created_at DESC, p.id DESC;
        """;

    internal const string ListBiggestOfContact = $"""
        {PageHead}
            SELECT {Picked} FROM storage_object AS o {Holders} {Place}
            WHERE {HeldBiggest} AND (o.size_bytes, o.id) < ($8::bigint, $9::uuid) AND {OfContact}
            ORDER BY o.size_bytes DESC, o.id DESC LIMIT $10
        {PageTail}
        ORDER BY p.size_bytes DESC, p.id DESC;
        """;

    // The exact time of the last row of a page: the wire carries milliseconds only.
    internal const string GetCursorTime = """
        SELECT created_at FROM storage_object WHERE organization_id = $1 AND id = $2;
        """;

    // $3 the files asked for.
    internal const string ListForLinks = $"""
        SELECT p.id, p.place, p.message_id, COALESCE(p.room_id, p.conversation_id), p.member_id, p.sharing_blocked,
               p.object_key, p.content_type, p.size_bytes, p.file_name, COALESCE(r.kind, 0)::int, p.purpose::int,
               COALESCE(p.member_name, '')
        FROM (
            SELECT {Picked}, COALESCE(msg.visible AND msg.sharing_blocked, false) AS sharing_blocked
            FROM storage_object AS o {Holders} {Place}
            WHERE o.organization_id = $1 AND o.status = {StorageObjectStatusCommitted} AND o.id = ANY($3)
              AND k.place <> {LibraryPlaceAny}
        ) AS p
        LEFT JOIN room AS r ON r.organization_id = $1 AND r.id = p.room_id;
        """;

    // For the transaction of the figures only.
    internal const string SetFiguresMemory = "SELECT set_config('work_mem', '64MB', true);";

    // A file is counted once, for its oldest row that may be seen. $3 senders, $4 places. Row kinds: 1 totals by place and
    // file kind, 2 sender, 3 room or conversation. The holders are joined as sets here: every file is read.
    internal const string GetFigures = $"""
        WITH avatar AS (
            SELECT avatar_object_id AS object_id FROM member WHERE organization_id = $1
            UNION SELECT cover_object_id FROM member WHERE organization_id = $1
            UNION SELECT avatar_object_id FROM room WHERE organization_id = $1
            UNION SELECT logo_object_id FROM organization WHERE id = $1
        ),
        kept AS (
            SELECT unnest(attachment_object_ids) AS object_id FROM omni_quick_reply WHERE organization_id = $1
            UNION SELECT avatar_object_id FROM omni_contact WHERE organization_id = $1
        ),
        placed AS (
            SELECT o.object_key, o.created_at, o.id, o.size_bytes, {Kind} AS file_kind,
                   CASE
                       WHEN o.purpose = {StorageObjectPurposeDataExport} THEN {LibraryPlaceDataExport}
                       WHEN o.purpose = {StorageObjectPurposeStaffRecordFile} THEN {LibraryPlaceStaffRecord}
                       WHEN o.purpose NOT IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia}) THEN
                           CASE WHEN a.object_id IS NOT NULL THEN {LibraryPlaceProfile} ELSE {LibraryPlaceUnused} END
                       WHEN msg.visible THEN
                           CASE WHEN msg.room_kind = {RoomKindDirect} THEN {LibraryPlaceDirect} ELSE {LibraryPlaceChannel} END
                       WHEN om.visible THEN {LibraryPlaceCustomer}
                       WHEN msg.object_id IS NOT NULL OR om.object_id IS NOT NULL THEN {LibraryPlaceAny}
                       WHEN q.object_id IS NOT NULL THEN {LibraryPlaceCustomer}
                       ELSE {LibraryPlaceUnused} END AS place,
                   -- All 1-1 rooms are one place: none of them is counted alone.
                   CASE WHEN msg.visible THEN CASE WHEN msg.room_kind <> {RoomKindDirect} THEN msg.room_id END
                        WHEN om.visible THEN om.conversation_id END AS place_id,
                   CASE WHEN o.purpose IN ({StorageObjectPurposeDataExport}, {StorageObjectPurposeStaffRecordFile}) THEN NULL
                        WHEN msg.visible THEN msg.sender_id
                        WHEN om.visible THEN om.sender_member_id
                        ELSE o.uploader_id END AS member_id,
                   CASE WHEN msg.visible IS NOT TRUE AND om.visible AND om.direction = {MessageDirectionInbound}
                        THEN om.conversation_id END AS customer_conversation_id,
                   COALESCE(msg.visible IS NOT TRUE AND om.visible AND om.by_member, false) AS from_member
            FROM storage_object AS o
            LEFT JOIN (
                SELECT m.attachment_object_id AS object_id, m.room_id, m.sender_id, r.kind AS room_kind,
                       (m.recalled_at IS NULL AND (m.expires_at IS NULL OR m.expires_at > $2)
                        AND m.seq > r.cleared_for_all_seq AND m.attachment_removed_at IS NULL) AS visible
                FROM message AS m JOIN room AS r ON r.organization_id = $1 AND r.id = m.room_id
                WHERE m.organization_id = $1 AND m.attachment_object_id IS NOT NULL) AS msg ON msg.object_id = o.id
            LEFT JOIN (
                SELECT x.attachment_object_id AS object_id, x.conversation_id, x.sender_member_id, x.direction,
                       x.recalled_at IS NULL AND x.attachment_removed_at IS NULL AS visible,
                       x.sender_provider_user_id IS NOT NULL AND g.kind = {ChannelConversationKindGroup} AS by_member
                FROM omni_message AS x
                JOIN omni_conversation AS g ON g.organization_id = $1 AND g.id = x.conversation_id
                WHERE x.organization_id = $1 AND x.attachment_object_id IS NOT NULL) AS om ON om.object_id = o.id
            LEFT JOIN avatar AS a ON a.object_id = o.id
            LEFT JOIN kept AS q ON q.object_id = o.id
            WHERE o.organization_id = $1 AND o.status = {StorageObjectStatusCommitted}
        ),
        file AS (
            SELECT DISTINCT ON (p.object_key) p.size_bytes, p.file_kind, p.place, p.place_id,
                   COALESCE(p.member_id, CASE WHEN p.from_member THEN p.customer_conversation_id ELSE cv.contact_id END) AS sender_id,
                   p.member_id IS NULL AND cv.contact_id IS NOT NULL AND NOT p.from_member AS from_customer, p.from_member
            FROM placed AS p
            LEFT JOIN omni_conversation AS cv ON cv.organization_id = $1 AND cv.id = p.customer_conversation_id
            WHERE p.place <> {LibraryPlaceAny}
            ORDER BY p.object_key, p.created_at, p.id
        ),
        sums AS (
            SELECT GROUPING(place, file_kind, sender_id, place_id) AS grouped, place, file_kind, sender_id, from_customer, from_member,
                   place_id, count(*) AS files, COALESCE(sum(size_bytes), 0)::bigint AS bytes
            FROM file
            GROUP BY GROUPING SETS ((place, file_kind), (sender_id, from_customer, from_member), (place_id, place))
        )
        SELECT 1 AS kind, NULL::uuid AS id, place, file_kind, ''::text AS name, 0 AS detail, false AS first_flag,
               false AS second_flag, files, bytes
        FROM sums WHERE grouped = 3
        UNION ALL
        SELECT 2, t.sender_id, 0, 0,
               COALESCE(CASE WHEN t.from_customer THEN c.display_name ELSE u.display_name END, ''),
               t.from_member::int, u.erased_at IS NOT NULL, t.from_customer, t.files, t.bytes
        FROM (SELECT sender_id, from_customer, from_member, files, bytes FROM sums WHERE grouped = 13 AND sender_id IS NOT NULL
              ORDER BY bytes DESC, sender_id LIMIT $3) AS t
        LEFT JOIN member AS u ON u.organization_id = $1 AND u.id = t.sender_id AND NOT t.from_customer AND NOT t.from_member
        LEFT JOIN omni_contact AS c ON c.organization_id = $1 AND c.id = t.sender_id AND t.from_customer
        UNION ALL
        SELECT 3, t.place_id, t.place, 0,
               CASE WHEN t.place = {LibraryPlaceCustomer} THEN COALESCE(c.display_name, '') ELSE COALESCE(r.name, '') END,
               COALESCE(r.kind, 0)::int, r.closed_at IS NOT NULL, r.archived_at IS NOT NULL, t.files, t.bytes
        FROM (SELECT place_id, place, files, bytes FROM sums
              WHERE grouped = 6 AND (place_id IS NOT NULL OR place = {LibraryPlaceDirect})
              ORDER BY bytes DESC, place_id LIMIT $4) AS t
        LEFT JOIN room AS r ON r.organization_id = $1 AND r.id = t.place_id
        LEFT JOIN omni_conversation AS cv ON cv.organization_id = $1 AND cv.id = t.place_id
        LEFT JOIN omni_contact AS c ON c.organization_id = $1 AND c.id = cv.contact_id
        ORDER BY kind, bytes DESC, id, place, file_kind;
        """;
}
