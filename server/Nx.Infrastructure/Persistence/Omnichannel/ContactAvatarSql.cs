// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel;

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

    internal const string SetContactAvatar = $"""
        UPDATE omni_contact AS c
        SET avatar_object_id = o.id, avatar_source_hash = $4, updated_at = now()
        FROM storage_object AS o
        WHERE c.organization_id = $1 AND c.id = $2
          AND o.organization_id = c.organization_id AND o.id = $3 AND o.purpose = {StorageObjectPurposeOmniMedia} AND o.status = {StorageObjectStatusCommitted}
        RETURNING c.id;
        """;
}
