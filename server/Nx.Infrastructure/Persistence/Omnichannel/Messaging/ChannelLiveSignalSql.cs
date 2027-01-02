// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Messaging;

/// <summary>Hand-written PostgreSQL statement for emitting transient live signals.</summary>
internal static class ChannelLiveSignalSql
{
    internal const string PublishLiveSignal = $"""
        SELECT pg_notify(
            '{NotificationChannels.LiveSignal}',
            $1::uuid::text || ':' || $2::uuid::text || ':' || COALESCE(c.id::text, '') || ':' || $4::int::text || ':' || $5::text || ':' || $6::bigint::text)
        FROM omni_channel_account AS a
        LEFT JOIN omni_conversation AS c
            ON c.organization_id = a.organization_id
           AND c.channel_account_id = a.id
           AND c.provider_thread_id = $3
        WHERE a.organization_id = $1 AND a.id = $2
        LIMIT 1;
        """;
}
