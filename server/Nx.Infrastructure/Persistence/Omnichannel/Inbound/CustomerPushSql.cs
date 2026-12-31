// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Push;
using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbound;

/// <summary>
/// Hand-written PostgreSQL statements for the push rows about a customer conversation. Only single customers and only
/// members that are active, not erased and have a push device; a row holds ids and a reason. The two recipient lists are candidates: with
/// each comes the stored role summary, and the caller keeps only those who may read the conversation.
/// </summary>
internal static class CustomerPushSql
{
    // $2 conversation, $3 now, $4 a row sent after this still holds the next one back. Run after the conversation row is
    // locked, so that two messages cannot both find no row.
    internal const string ListMessageRecipients = $"""
        SELECT m.id, m.organization_role, m.capabilities
        FROM omni_conversation AS c
        JOIN member AS m ON m.organization_id = $1 AND m.id = ANY(c.assignee_member_ids)
        WHERE c.organization_id = $1 AND c.id = $2 AND c.kind = {ChannelConversationKindDirect}
          AND m.status = {MemberStatusActive} AND m.erased_at IS NULL
          AND EXISTS ({PushDeviceSqlFragments.ActiveDeviceOfMember} m.id)
          AND NOT EXISTS (
                SELECT 1
                FROM omni_conversation_marker AS k
                WHERE k.organization_id = $1 AND k.conversation_id = $2 AND k.muted_until > $3)
          AND NOT EXISTS (
                SELECT 1
                FROM notification_outbox AS o
                WHERE o.organization_id = $1 AND o.conversation_id = $2 AND o.member_id = m.id
                  AND (o.state IN ({PushDeliveryStatePending}, {PushDeliveryStateSending})
                       OR (o.state = {PushDeliveryStateSent} AND o.sent_at > $4)));
        """;

    // $2 conversation, $3 the members just added. A mute does not hold an assignment back.
    internal const string ListAssignmentRecipients = $"""
        SELECT m.id, m.organization_role, m.capabilities
        FROM omni_conversation AS c
        JOIN member AS m ON m.organization_id = $1 AND m.id = ANY($3::uuid[])
        WHERE c.organization_id = $1 AND c.id = $2 AND c.kind = {ChannelConversationKindDirect}
          AND m.status = {MemberStatusActive} AND m.erased_at IS NULL
          AND EXISTS ({PushDeviceSqlFragments.ActiveDeviceOfMember} m.id);
        """;

    // $2 contact, $3 now, $4 row id, $5 member, $6 reason. About a customer without a conversation.
    internal const string InsertContactPush = """
        INSERT INTO notification_outbox (organization_id, id, member_id, contact_id, reason, attempts, due_at)
        VALUES ($1, $4, $5, $2, $6, 0, $3);
        """;

    // $2 conversation, $3 now, $4 row ids, $5 members, $6 reason.
    internal const string InsertPush = """
        INSERT INTO notification_outbox (organization_id, id, member_id, conversation_id, reason, attempts, due_at)
        SELECT $1, u.id, u.member_id, $2, $6, 0, $3
        FROM unnest($4::uuid[], $5::uuid[]) AS u(id, member_id);
        """;
}
