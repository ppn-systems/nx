// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.DataSubjects;

/// <summary>
/// Hand-written SQL for the export of one customer. Only direct conversations are read, and no statement reads a member
/// or a secret of a channel account.
/// </summary>
internal static partial class DataSubjectSql
{
    // $2 the contact, or one merged into it.
    internal const string ListExportContacts = """
        WITH root AS (
            SELECT COALESCE(merged_into_id, id) AS id
            FROM omni_contact
            WHERE organization_id = $1 AND id = $2)
        SELECT c.id, c.merged_into_id, c.display_name, c.display_name_override, c.provider_display_name, c.phone, c.phone_source,
               c.avatar_object_id IS NOT NULL, c.created_at, c.updated_at,
               c.birth_day, c.birth_month, c.birth_year, c.email, c.gender
        FROM omni_contact c, root
        WHERE c.organization_id = $1 AND (c.id = root.id OR c.merged_into_id = root.id)
        ORDER BY c.merged_into_id NULLS FIRST, c.id;
        """;

    internal const string ListExportContactIdentities = """
        SELECT i.contact_id, a.channel_kind, i.provider_user_id, i.display_name, i.avatar_url, i.created_at
        FROM omni_channel_identity i
        JOIN omni_channel_account a ON a.organization_id = i.organization_id AND a.id = i.channel_account_id
        WHERE i.organization_id = $1 AND a.organization_id = $1 AND i.contact_id = ANY($2::uuid[])
        ORDER BY i.created_at, i.id;
        """;

    internal const string ListExportContactConversations = $"""
        SELECT c.id, c.contact_id, a.channel_kind, c.created_at, c.last_message_at
        FROM omni_conversation c
        JOIN omni_channel_account a ON a.organization_id = c.organization_id AND a.id = c.channel_account_id
        WHERE c.organization_id = $1 AND a.organization_id = $1 AND c.contact_id = ANY($2::uuid[])
          AND c.kind = {ChannelConversationKindDirect}
        ORDER BY c.created_at, c.id;
        """;

    // $2 direct conversations, $3/$4 keyset position, $5 page size, $6 internal notes instead of messages.
    internal const string ListExportContactMessages = $"""
        SELECT conversation_id, seq, id, direction, created_at, recalled_at, body, customer_reaction
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = ANY($2::uuid[])
          AND (conversation_id, seq) > ($3::uuid, $4::bigint)
          AND (direction = {MessageDirectionInternalNote}) = $6
        ORDER BY conversation_id, seq
        LIMIT $5;
        """;

    internal const string ListExportContactAttachments = """
        SELECT conversation_id, seq, id, attachment_object_id, attachment_file_name, attachment_content_type, attachment_size_bytes,
               attachment_removed_at
        FROM omni_message
        WHERE organization_id = $1 AND conversation_id = ANY($2::uuid[])
          AND (conversation_id, seq) > ($3::uuid, $4::bigint)
          AND (attachment_object_id IS NOT NULL OR attachment_file_name <> '')
        ORDER BY conversation_id, seq
        LIMIT $5;
        """;

    internal const string ListExportContactTags = """
        SELECT ct.conversation_id, t.name, ct.added_at
        FROM omni_conversation_tag ct
        JOIN omni_tag t ON t.organization_id = ct.organization_id AND t.id = ct.tag_id
        WHERE ct.organization_id = $1 AND t.organization_id = $1 AND ct.conversation_id = ANY($2::uuid[])
        ORDER BY ct.conversation_id, ct.added_at, t.id;
        """;

    internal const string ListExportContactDeals = """
        SELECT d.id, d.contact_id, s.name, COALESCE(a.channel_kind, 0::smallint), d.need, d.amount, d.outcome, d.lost_reason,
               d.opened_at, d.changed_at, d.closed_at
        FROM omni_deal d
        JOIN omni_deal_stage s ON s.organization_id = d.organization_id AND s.id = d.stage_id
        LEFT JOIN omni_channel_account a
               ON a.organization_id = $1 AND a.organization_id = d.organization_id AND a.id = d.channel_account_id
        WHERE d.organization_id = $1 AND s.organization_id = $1
          AND d.contact_id = ANY($2::uuid[]) AND d.id > $3::uuid
        ORDER BY d.id
        LIMIT $4;
        """;

    internal const string ListExportContactFollowUps = """
        SELECT id, contact_id, COALESCE(conversation_id, '00000000-0000-0000-0000-000000000000'::uuid),
               kind, note, due_at, created_at, fired_at, done_at, cancelled_at
        FROM omni_follow_up
        WHERE organization_id = $1 AND contact_id = ANY($2::uuid[]) AND id > $3::uuid
        ORDER BY id
        LIMIT $4;
        """;

    internal const string ListExportContactFriendRequests = """
        SELECT conversation_id, seq, state, requested_at, closed_at
        FROM omni_friend_invite
        WHERE organization_id = $1 AND conversation_id = ANY($2::uuid[])
          AND (conversation_id, seq) > ($3::uuid, $4::bigint)
        ORDER BY conversation_id, seq
        LIMIT $5;
        """;

    // $3/$4 keyset position. Who moved a deal is not read.
    internal const string ListExportContactDealSteps = """
        SELECT p.deal_id, p.id, s.name, p.changed_at
        FROM omni_deal_step p
        JOIN omni_deal d ON d.organization_id = p.organization_id AND d.id = p.deal_id
        JOIN omni_deal_stage s ON s.organization_id = p.organization_id AND s.id = p.stage_id
        WHERE p.organization_id = $1 AND d.organization_id = $1 AND s.organization_id = $1
          AND d.contact_id = ANY($2::uuid[]) AND (p.deal_id, p.id) > ($3::uuid, $4::uuid)
        ORDER BY p.deal_id, p.id
        LIMIT $5;
        """;

    internal const string ListExportContactMerges = """
        SELECT survivor_id, merged_id, created_at
        FROM omni_contact_merge_log
        WHERE organization_id = $1 AND survivor_id = ANY($2::uuid[])
        ORDER BY created_at, id;
        """;

    // A request names the customer by contact, or, for a sender in a group, by account and provider user. $3 is the
    // request this file answers.
    internal const string ListExportContactRequests = """
        SELECT q.kind, q.status, q.requested_at, q.completed_at
        FROM data_subject_request q
        WHERE q.organization_id = $1 AND q.id <> $3
          AND (q.subject_contact_id = ANY($2::uuid[])
               OR EXISTS (SELECT 1 FROM omni_channel_identity i
                          WHERE i.organization_id = $1 AND i.contact_id = ANY($2::uuid[])
                            AND i.channel_account_id = q.subject_channel_account_id
                            AND i.provider_user_id = q.subject_provider_user_id))
        ORDER BY q.requested_at, q.id;
        """;
}
