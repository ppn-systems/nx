// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>Hand-written PostgreSQL statements for the stored objects behind message media.</summary>
internal static class MediaObjectSql
{
    internal const string GetMediaObject = $"""
        SELECT organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes,
               image_width, image_height, status, created_at, committed_at
        FROM storage_object
        WHERE organization_id = $1 AND id = $2 AND purpose IN ({StorageObjectPurposeChatAttachment}, {StorageObjectPurposeOmniMedia}) AND status = {StorageObjectStatusCommitted};
        """;

    internal const string InsertOmniMediaObject = $"""
        INSERT INTO storage_object (
            organization_id, id, uploader_id, room_id, purpose, object_key, original_file_name, content_type, size_bytes,
            image_width, image_height, status, created_at, committed_at)
        VALUES ($1, $2, NULL, NULL, {StorageObjectPurposeOmniMedia}, $3, $4, $5, $6, $7, $8, {StorageObjectStatusCommitted}, $9, $9)
        ON CONFLICT (organization_id, id) DO NOTHING;
        """;

    internal const string GetOutboundAttachment = $"""
        SELECT o.object_key, o.original_file_name, o.content_type, o.size_bytes
        FROM omni_outbound_job AS j
        JOIN omni_message AS m
          ON m.organization_id = j.organization_id AND m.id = j.message_id
        JOIN storage_object AS o
          ON o.organization_id = m.organization_id AND o.id = m.attachment_object_id
        WHERE j.organization_id = $1 AND j.id = $2 AND o.status = {StorageObjectStatusCommitted};
        """;

    internal const string ListMediaReferences = """
        SELECT c.channel_account_id, c.assignee_member_ids
        FROM omni_message AS m
        JOIN omni_conversation AS c
          ON c.organization_id = m.organization_id AND c.id = m.conversation_id
        WHERE m.organization_id = $1 AND m.attachment_object_id = $2
        UNION
        SELECT c.channel_account_id, c.assignee_member_ids
        FROM omni_contact AS ct
        JOIN omni_conversation AS c
          ON c.organization_id = ct.organization_id AND c.contact_id = ct.id
        WHERE ct.organization_id = $1 AND ct.avatar_object_id = $2
        LIMIT 200;
        """;
}
