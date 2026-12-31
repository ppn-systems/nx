// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Chat.Contacts;

/// <summary>Whether a member takes direct messages from strangers.</summary>
internal static class DirectMessagePolicySql
{
    internal const string GetAllowStrangerMessages = """
        SELECT allow_stranger_messages
        FROM member
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string SetAllowStrangerMessages = """
        UPDATE member
        SET allow_stranger_messages = $3
        WHERE organization_id = $1 AND id = $2;
        """;
}
