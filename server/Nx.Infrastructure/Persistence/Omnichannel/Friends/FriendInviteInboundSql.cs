// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Friends;

/// <summary>Statements that apply a friend event: the card and the stranger mark. All run under the conversation lock.</summary>
internal static class FriendInviteInboundSql
{
    internal const string FindOpen = $"""
        SELECT seq, control_id, provider_at, requested_at
        FROM omni_friend_invite
        WHERE organization_id = $1 AND conversation_id = $2 AND state <= {ChannelFriendInviteStateDeclining}
        FOR UPDATE;
        """;

    internal const string FindLatestClosed = $"""
        SELECT state, closed_at
        FROM omni_friend_invite
        WHERE organization_id = $1 AND conversation_id = $2 AND state > {ChannelFriendInviteStateDeclining}
        ORDER BY seq DESC
        LIMIT 1;
        """;

    // A request that some card of the conversation already stands for.
    internal const string FindSame = """
        SELECT 1
        FROM omni_friend_invite
        WHERE organization_id = $1 AND conversation_id = $2 AND (control_id = $3::text OR provider_at = $4::timestamptz)
        LIMIT 1;
        """;

    internal const string IsStranger = """
        SELECT is_stranger
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string Insert = $"""
        INSERT INTO omni_friend_invite (organization_id, conversation_id, seq, state, control_id, provider_at, requested_at)
        VALUES ($1, $2, $3, {ChannelFriendInviteStateWaiting}, $4, $5, $6);
        """;

    internal const string Close = """
        UPDATE omni_friend_invite
        SET state = $4, note = 0, answer_request_id = NULL, closed_at = $5, version = version + 1
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3;
        """;

    internal const string SetStranger = """
        UPDATE omni_conversation
        SET is_stranger = $3, updated_at = $4
        WHERE organization_id = $1 AND id = $2 AND is_stranger <> $3;
        """;
}
