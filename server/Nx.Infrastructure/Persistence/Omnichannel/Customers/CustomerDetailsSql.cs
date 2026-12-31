// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Customers;

/// <summary>Statements of what a member records about a customer. Every statement is scoped by <c>organization_id</c>.</summary>
internal static class CustomerDetailsSql
{
    private static class Returned
    {
        private const string Group = $"""
            EXISTS (SELECT 1 FROM omni_conversation AS g
                    WHERE g.organization_id = $1 AND g.contact_id = ct.id AND g.kind = {ChannelConversationKindGroup})
            """;

        internal const string Columns = $"""
            ct.details_version, ct.birth_day, ct.birth_month, ct.birth_year, ct.email, ct.gender, ct.merged_into_id IS NOT NULL,
            {Group}
            """;

        // A group is not a person: nothing is recorded about it.
        internal const string IsPerson = $"NOT {Group}";
    }

    internal const string Get = $"""
        SELECT {Returned.Columns}
        FROM omni_contact AS ct
        WHERE ct.organization_id = $1 AND ct.id = $2 AND ct.erased_at IS NULL;
        """;

    // $3 the version read, $4 to $8 the details, $9 now.
    internal const string Set = $"""
        UPDATE omni_contact AS ct
        SET birth_day = $4, birth_month = $5, birth_year = $6, email = $7, gender = $8,
            details_version = details_version + 1, updated_at = $9
        WHERE ct.organization_id = $1 AND ct.id = $2 AND ct.merged_into_id IS NULL AND ct.erased_at IS NULL AND ct.details_version = $3
          AND {Returned.IsPerson}
        RETURNING {Returned.Columns};
        """;

    // Held to the end of the transaction: two adds of one number run one after the other. $2 the digits of the number.
    internal const string LockPhone = """
        SELECT pg_advisory_xact_lock(hashtextextended(
            'omni_contact.organization_id.phone:' || ($1::uuid)::text || ':' || $2::text, 0));
        """;

    // $2 the digits of the number, $3 limit. Compared as phone_digits, the way numbers are stored and searched; a function in
    // the clause would keep the index from being used under row-level security.
    internal const string ListPhoneHolders = $"""
        SELECT ct.id
        FROM omni_contact AS ct
        WHERE ct.organization_id = $1 AND ct.phone_digits = $2::text
          AND ct.merged_into_id IS NULL AND ct.erased_at IS NULL
          AND NOT EXISTS (SELECT 1 FROM omni_conversation AS g
                          WHERE g.organization_id = $1 AND g.contact_id = ct.id AND g.kind = {ChannelConversationKindGroup})
        ORDER BY ct.created_at, ct.id
        LIMIT $3;
        """;

    // The name is also the override: no provider name replaces a name a member gave.
    internal const string Insert = $"""
        INSERT INTO omni_contact (
            organization_id, id, display_name, display_name_override, phone, phone_source, birth_day, birth_month, birth_year,
            email, gender, created_by_member_id, created_at, updated_at)
        VALUES ($1, $2, $3, $3, $4::text,
                CASE WHEN $4::text IS NULL THEN {ContactPhoneSourceNone} ELSE {ContactPhoneSourceAgent} END,
                $5, $6, $7, $8, $9, $10, $11, $11)
        ON CONFLICT (organization_id, id) DO NOTHING;
        """;

    // Who added the contact with this id, if there is one: an imported line brings its own id.
    internal const string GetCreator = """
        SELECT created_by_member_id FROM omni_contact WHERE organization_id = $1 AND id = $2;
        """;

    // The full numbers of an export, $2 its page. The one list that carries them (D17); it is audited.
    internal const string ListPhones = """
        SELECT ct.id, ct.phone
        FROM omni_contact AS ct
        WHERE ct.organization_id = $1 AND ct.id = ANY($2) AND ct.erased_at IS NULL AND ct.phone IS NOT NULL;
        """;
}
