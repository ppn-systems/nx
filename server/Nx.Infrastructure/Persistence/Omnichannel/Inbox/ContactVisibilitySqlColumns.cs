// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Infrastructure.Persistence.Omnichannel.Conversations;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbox;

/// <summary>
/// The one SQL form of which contacts a member without the assign permission sees: a contact with a conversation they see,
/// and a contact without any conversation that they added. It reads <c>omni_contact</c> aliased <c>ct</c>, with the
/// organization in <c>$1</c> and the member in <c>$2</c>. <c>ConversationAccess.CanSeeContactAsync</c> is the same rule in code.
/// </summary>
/// <remarks>
/// The test of the conversations is a scalar subquery on purpose: an <c>EXISTS</c> beside an <c>OR</c> is planned as a hash of every
/// visible conversation of the organization, where a page needs a probe for each contact it reads.
/// </remarks>
internal static class ContactVisibilitySqlColumns
{
    internal const string VisibleContact = $"""
        ((ct.created_by_member_id = $2::uuid
          AND NOT EXISTS (SELECT 1 FROM omni_conversation AS h WHERE h.organization_id = $1 AND h.contact_id = ct.id))
         OR (SELECT true
             FROM omni_conversation AS c
             {ConversationVisibilitySqlColumns.RoutingJoin}
             WHERE c.organization_id = $1 AND c.contact_id = ct.id AND {ConversationVisibilitySqlColumns.VisibleToMember}
             LIMIT 1))
        """;
}
