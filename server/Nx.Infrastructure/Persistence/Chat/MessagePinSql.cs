// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.Chat.ChatSqlColumns;

namespace Nx.Infrastructure.Persistence.Chat;

/// <summary>Pinned messages.</summary>
internal static class MessagePinSql
{
    internal const string SetMessagePinned = $"""
        UPDATE message
        SET pinned_at = $4,
            pinned_by = $5,
            mod_seq = $6
        WHERE organization_id = $1 AND room_id = $2 AND id = $3 AND recalled_at IS NULL
          AND (expires_at IS NULL OR expires_at > now())
        RETURNING {MessageColumns};
        """;
}
