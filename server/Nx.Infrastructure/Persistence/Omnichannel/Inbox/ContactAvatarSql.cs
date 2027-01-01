// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Inbox;

/// <summary>Hand-written PostgreSQL statements for contact avatars.</summary>
internal static class ContactAvatarSql
{
    internal const string GetContactAvatarState = """
        SELECT c.id, c.avatar_source_hash
        FROM omni_channel_identity AS i
        JOIN omni_contact AS c
          ON c.organization_id = i.organization_id AND c.id = i.contact_id
        WHERE i.organization_id = $1 AND i.channel_account_id = $2 AND i.provider_user_id = $3;
        """;

    // Lock order of every writer of a picture id: the row that holds the id first, then the storage object.
    internal const string LockContactAvatar = """
        SELECT avatar_object_id
        FROM omni_contact
        WHERE organization_id = $1 AND id = $2
        FOR NO KEY UPDATE;
        """;

    // The notification is delivered at commit and is part of the statement, so a picture that is not stored announces nothing.
    // An erased contact never gets a picture back from a check that was queued before the erasure.
    internal const string SetContactAvatar = $"""
        UPDATE omni_contact AS c
        SET avatar_object_id = o.id, avatar_source_hash = $4, updated_at = now()
        FROM storage_object AS o
        WHERE c.organization_id = $1 AND c.id = $2 AND c.erased_at IS NULL
          AND o.organization_id = c.organization_id AND o.id = $3 AND o.purpose = {StorageObjectPurposeOmniMedia} AND o.status = {StorageObjectStatusCommitted}
        RETURNING c.id, pg_notify('{NotificationChannels.Contact}', c.organization_id::text || ':' || c.id::text);
        """;

    // The name of a provider profile, only for a contact that still has none: empty, or the thread id (the provider user id) of
    // one of its identities. An agent's name and a name from the customer's messages stay. Announced like a picture.
    internal const string SetContactProfileName = $"""
        UPDATE omni_contact AS c
        SET provider_display_name = $3, display_name = $3, updated_at = now()
        WHERE c.organization_id = $1 AND c.id = $2 AND c.erased_at IS NULL AND c.merged_into_id IS NULL
          AND c.display_name_override IS NULL AND c.provider_display_name <> $3
          AND (c.provider_display_name = ''
               OR EXISTS (SELECT 1
                          FROM omni_channel_identity AS i
                          WHERE i.organization_id = $1 AND i.contact_id = c.id AND i.provider_user_id = c.provider_display_name))
        RETURNING c.id, pg_notify('{NotificationChannels.Contact}', c.organization_id::text || ':' || c.id::text);
        """;
}
