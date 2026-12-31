// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Push;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.FollowUps;

/// <summary>
/// Hand-written PostgreSQL statements for follow-ups. Every statement is scoped by <c>organization_id</c>. A writer locks
/// its conversations, in id order, then the contact, then follow-up rows: the order of a contact merge and of erasure. A
/// writer of a follow-up without a conversation starts at the contact.
/// </summary>
internal static class FollowUpSql
{
    private const string IsOpen = "done_at IS NULL AND cancelled_at IS NULL";

    // $2 contact.
    internal const string GetOpen = $"""
        SELECT {FollowUpSqlColumns.FollowUp} FROM omni_follow_up
        WHERE organization_id = $1 AND contact_id = $2 AND {IsOpen};
        """;

    // $2 contact, $3 limit.
    internal const string ListFinished = $"""
        SELECT {FollowUpSqlColumns.FollowUp} FROM omni_follow_up
        WHERE organization_id = $1 AND contact_id = $2 AND done_at IS NOT NULL
        ORDER BY done_at DESC, id DESC
        LIMIT $3;
        """;

    internal const string GetById = $"""
        SELECT {FollowUpSqlColumns.FollowUp} FROM omni_follow_up
        WHERE organization_id = $1 AND id = $2;
        """;

    // $2 conversation.
    internal const string LockConversation = $"""
        SELECT contact_id, kind = {ChannelConversationKindDirect}
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    // $2 a conversation the next follow-up points at. The lock its foreign key takes, taken before the contact's.
    internal const string HoldConversation = """
        SELECT 1
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2
        FOR KEY SHARE;
        """;

    // $2 contact. True when nothing may be written for it: merged away or erased.
    internal const string LockContact = """
        SELECT merged_into_id IS NOT NULL OR erased_at IS NOT NULL
        FROM omni_contact
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    // $2 contact. Run after LockContact, under which no conversation can join it.
    internal const string HasConversation = """
        SELECT EXISTS (SELECT 1 FROM omni_conversation WHERE organization_id = $1 AND contact_id = $2);
        """;

    // $2 contact, $3 now.
    internal const string CancelOpenOfContact = $"""
        UPDATE omni_follow_up
        SET cancelled_at = $3, version = version + 1
        WHERE organization_id = $1 AND contact_id = $2 AND {IsOpen};
        """;

    // $2 id, $3 contact, $4 conversation, $5 kind, $6 note, $7 due, $8 member, $9 creator, $10 now.
    internal const string Insert = $"""
        INSERT INTO omni_follow_up
            (organization_id, id, contact_id, conversation_id, kind, note, due_at, member_id, created_by_member_id, created_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)
        RETURNING {FollowUpSqlColumns.FollowUp};
        """;

    // $2 id, $3 version, $4 now, $5 member.
    internal const string Finish = $"""
        UPDATE omni_follow_up
        SET done_at = $4, done_by_member_id = $5, version = version + 1
        WHERE organization_id = $1 AND id = $2 AND version = $3 AND {IsOpen};
        """;

    // $2 id, $3 version, $4 now.
    internal const string Cancel = $"""
        UPDATE omni_follow_up
        SET cancelled_at = $4, version = version + 1
        WHERE organization_id = $1 AND id = $2 AND version = $3 AND {IsOpen};
        """;

    // $2 now, $3 and $4 the last one of the previous page (NULL = from the start), $5 limit.
    internal const string ListDue = $"""
        SELECT id, due_at FROM omni_follow_up
        WHERE organization_id = $1 AND {IsOpen} AND fired_at IS NULL AND due_at <= $2
          AND ($3::timestamptz IS NULL OR (due_at, id) > ($3::timestamptz, $4::uuid))
        ORDER BY due_at, id
        LIMIT $5;
        """;

    // $2 id, $3 now. Run after the conversation lock; a row another pass or a write took first is not returned.
    internal const string LockDue = $"""
        SELECT {FollowUpSqlColumns.FollowUp} FROM omni_follow_up
        WHERE organization_id = $1 AND id = $2 AND {IsOpen} AND fired_at IS NULL AND due_at <= $3
        FOR UPDATE;
        """;

    // $2 id, $3 now.
    internal const string MarkFired = """
        UPDATE omni_follow_up SET fired_at = $3 WHERE organization_id = $1 AND id = $2;
        """;

    // $2 conversation, $3 member. No row for a member who is not active. A mute does not hold a follow-up back.
    internal const string GetRecipient = $"""
        SELECT m.organization_role, m.capabilities, c.assignee_member_ids,
               COALESCE(rs.visibility, {VisibilityModeAll})::smallint,
               EXISTS ({PushDeviceSqlFragments.ActiveDeviceOfMember} m.id)
        FROM member AS m
        JOIN omni_conversation AS c ON c.organization_id = $1 AND c.id = $2
        LEFT JOIN omni_routing_settings AS rs
          ON rs.organization_id = c.organization_id AND rs.channel_account_id = c.channel_account_id
        WHERE m.organization_id = $1 AND m.id = $3 AND m.status = {MemberStatusActive} AND m.erased_at IS NULL;
        """;

    // $2 member, $3 contact. For a follow-up without a conversation: whether the member is active and sees the contact.
    internal const string GetContactRecipient = $"""
        SELECT m.organization_role, m.capabilities,
               COALESCE({ContactVisibilitySqlColumns.VisibleContact}, false),
               EXISTS ({PushDeviceSqlFragments.ActiveDeviceOfMember} m.id)
        FROM member AS m
        JOIN omni_contact AS ct ON ct.organization_id = $1 AND ct.id = $3
        WHERE m.organization_id = $1 AND m.id = $2 AND m.status = {MemberStatusActive} AND m.erased_at IS NULL;
        """;

    // Merge, after MoveOnMerge. $2 the member of the open follow-up, $3 survivor. One without a conversation takes the
    // newest direct conversation of the survivor that its member sees, else the newest.
    internal const string SetConversationForMerge = $"""
        UPDATE omni_follow_up AS f
        SET conversation_id = v.id, version = f.version + 1
        FROM (SELECT c.id
              FROM omni_conversation AS c
              {ConversationVisibilitySqlColumns.RoutingJoin}
              WHERE c.organization_id = $1 AND c.contact_id = $3 AND c.kind = {ChannelConversationKindDirect}
              ORDER BY {ConversationVisibilitySqlColumns.VisibleToMember} DESC, c.last_message_at DESC NULLS LAST, c.id
              LIMIT 1) AS v
        WHERE f.organization_id = $1 AND f.contact_id = $3 AND f.done_at IS NULL AND f.cancelled_at IS NULL
          AND f.conversation_id IS NULL;
        """;

    // Merge. $2 survivor and source roots, $3 now. Of the open ones only the earliest due stays.
    internal const string CancelLaterOpenOnMerge = $"""
        UPDATE omni_follow_up
        SET cancelled_at = $3, version = version + 1
        WHERE organization_id = $1 AND contact_id = ANY($2::uuid[]) AND {IsOpen}
          AND id <> (SELECT id FROM omni_follow_up
                     WHERE organization_id = $1 AND contact_id = ANY($2::uuid[]) AND {IsOpen}
                     ORDER BY due_at, id
                     LIMIT 1);
        """;

    // Merge. $2 source roots, $3 survivor.
    internal const string MoveOnMerge = """
        UPDATE omni_follow_up SET contact_id = $3 WHERE organization_id = $1 AND contact_id = ANY($2::uuid[]);
        """;
}
