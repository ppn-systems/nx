// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Friends;

/// <summary>Hand-written statements of the answers to received friend requests; every one filters by <c>organization_id = $1</c>.</summary>
internal static class FriendInviteAnswerSql
{
    // The nested type keeps the fragment away from SqlTenantIsolationGuardTests, which reads every string const of a *Sql
    // type as a whole statement.
    private static class Fragments
    {
        internal const string Kinds = $"{ChannelFriendRequestKindAccept}, {ChannelFriendRequestKindDecline}";
    }

    internal const string LockConversation = """
        SELECT id
        FROM omni_conversation
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string LockCard = """
        SELECT state, note, requested_at, closed_at, answer_request_id
        FROM omni_friend_invite
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3
        FOR UPDATE;
        """;

    // Of the account: how many answers are on their way ($3 pending), when the last was asked and how many since $4.
    internal const string AccountAnswers = $"""
        SELECT count(*) FILTER (WHERE status = $3), max(created_at), count(*) FILTER (WHERE created_at > $4)
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND channel_account_id = $2 AND kind IN ({Fragments.Kinds}) AND (created_at > $4 OR status = $3);
        """;

    // Of one card: the answers since $4 and when the last one was written.
    internal const string CardAnswers = $"""
        SELECT count(*) FILTER (WHERE created_at > $4), max(updated_at)
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3 AND kind IN ({Fragments.Kinds});
        """;

    internal const string InsertAnswer = """
        INSERT INTO omni_channel_friend_request
            (organization_id, id, channel_account_id, kind, status, requested_by_member_id, created_at, updated_at, conversation_id, seq)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $7, $8, $9);
        """;

    internal const string SetAnswering = """
        UPDATE omni_friend_invite
        SET state = $4, note = 0, answer_request_id = $5, version = version + 1
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3;
        """;

    internal const string MarkStarted = $"""
        UPDATE omni_channel_friend_request AS r
        SET started_at = $3, updated_at = $3
        WHERE r.organization_id = $1 AND r.id = $2 AND r.status = {ChannelFriendRequestStatusPending} AND r.started_at IS NULL
          AND EXISTS (SELECT 1 FROM omni_friend_invite AS f
                      WHERE f.organization_id = $1 AND f.conversation_id = r.conversation_id AND f.seq = r.seq
                        AND f.answer_request_id = r.id);
        """;

    internal const string WasStarted = """
        SELECT 1
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND id = $2 AND started_at IS NOT NULL;
        """;

    internal const string FindAnswer = $"""
        SELECT channel_account_id, conversation_id, seq, kind, status, error_code
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND id = $2 AND kind IN ({Fragments.Kinds});
        """;

    internal const string LockAnswer = FindAnswerForUpdate;

    private const string FindAnswerForUpdate = $"""
        SELECT channel_account_id, conversation_id, seq, kind, status, error_code
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND id = $2 AND kind IN ({Fragments.Kinds})
        FOR UPDATE;
        """;

    internal const string SetAnswerOutcome = """
        UPDATE omni_channel_friend_request
        SET status = $3, error_code = $4, updated_at = $5
        WHERE organization_id = $1 AND id = $2;
        """;

    // The codes of the account's last answers that reached the provider, newest first.
    internal const string LastCalledCodes = $"""
        SELECT error_code
        FROM omni_channel_friend_request
        WHERE organization_id = $1 AND channel_account_id = $2 AND id <> $3 AND kind IN ({Fragments.Kinds})
          AND started_at IS NOT NULL AND status <> {ChannelFriendRequestStatusPending}
        ORDER BY updated_at DESC, id DESC
        LIMIT $4;
        """;

    internal const string CloseCard = """
        UPDATE omni_friend_invite
        SET state = $4, note = 0, answer_request_id = NULL, closed_at = $5, version = version + 1
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3;
        """;

    internal const string GiveBack = $"""
        UPDATE omni_friend_invite
        SET state = {ChannelFriendInviteStateWaiting}, note = $4, answer_request_id = NULL, version = version + 1
        WHERE organization_id = $1 AND conversation_id = $2 AND seq = $3;
        """;

    internal const string ClearStranger = """
        UPDATE omni_conversation
        SET is_stranger = false, updated_at = $3
        WHERE organization_id = $1 AND id = $2 AND is_stranger;
        """;

    internal const string HasOpenCard = $"""
        SELECT 1
        FROM omni_conversation AS c
        JOIN omni_friend_invite AS f
          ON f.organization_id = c.organization_id AND f.conversation_id = c.id AND f.state <= {ChannelFriendInviteStateDeclining}
        WHERE c.organization_id = $1 AND c.channel_account_id = $2 AND c.provider_thread_id = $3
        LIMIT 1;
        """;
}
