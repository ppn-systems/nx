// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Chat.Messages;

/// <summary>Checks made before a send takes the room lock.</summary>
internal static class RoomSendPrecheckSql
{
    internal const string GetDirectMessageAllowedForRoom = $"""
        SELECT (EXISTS (
                    SELECT 1
                    FROM friendship f
                    WHERE f.organization_id = r.organization_id
                      AND f.member_low_id = LEAST($3::uuid, p.peer)
                      AND f.member_high_id = GREATEST($3::uuid, p.peer)
                ) OR COALESCE((
                    SELECT m.allow_stranger_messages
                    FROM member m
                    WHERE m.organization_id = r.organization_id AND m.id = p.peer
                ), false))
        FROM room r
        CROSS JOIN LATERAL (SELECT CASE WHEN r.dm_low = $3::uuid THEN r.dm_high ELSE r.dm_low END AS peer) p
        WHERE r.organization_id = $1 AND r.id = $2 AND r.kind = {RoomKindDirect};
        """;
}
