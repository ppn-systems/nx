// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Nx.Application.Tests.Persistence.Migrations;
using Nx.Infrastructure.Persistence.Chat.Messages;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Retention;
using Xunit;

namespace Nx.Application.Tests.Persistence;

/// <summary>
/// Every column of the two message tables is either blanked when the content of a message is removed, or listed here as
/// holding no content. A new column fails until it is put on one side.
/// </summary>
public sealed partial class MessageBlankingColumnsTests
{
    // Who removed a file and when. A recall after an administrator had removed the file keeps them; retention clears them.
    private static readonly string[] s_fileRemoval = ["attachment_removed_at", "attachment_removed_by"];

    // search_tsv is generated from body, so it is emptied with it.
    private static readonly string[] s_messageWithoutContent =
    [
        "client_msg_id", "created_at", "edited_at", "expires_at", "id", "kind", "mention_all", "mod_seq", "organization_id",
        "pinned_at", "pinned_by", "recalled_at", "recalled_by", "reply_to_message_id", "room_id", "search_tsv", "sender_id", "seq",
    ];

    // The sender columns name a person, not what was said; erasure of a group sender rewrites them in its own statement.
    private static readonly string[] s_channelMessageWithoutContent =
    [
        "agent_reaction", "client_message_id", "conversation_id", "created_at", "customer_reaction", "delivery_state", "direction",
        "failure_reason", "id", "organization_id", "provider_cli_message_id", "provider_message_id", "quoted_message_id",
        "recalled_at", "sender_display_name", "sender_member_id", "sender_provider_user_id", "seq",
    ];

    [Fact]
    public void Recall_BlanksEveryContentColumn_AndKeepsWhoRemovedTheFile()
    {
        string[] set = AssertPartition("message", MessageMutationSql.ApplyMessageRecall, [.. s_messageWithoutContent, .. s_fileRemoval]);

        Assert.Empty(set.Intersect(s_fileRemoval));
    }

    [Theory]
    [InlineData(nameof(RetentionSql.TombstoneExpiredMessages))]
    [InlineData(nameof(RetentionSql.TombstoneClearedMessages))]
    public void Retention_BlanksEveryContentColumn_AndTheFileRemoval(string statement)
    {
        string[] set = AssertPartition(
            "message",
            statement == nameof(RetentionSql.TombstoneExpiredMessages) ? RetentionSql.TombstoneExpiredMessages : RetentionSql.TombstoneClearedMessages,
            s_messageWithoutContent);

        Assert.Subset(set.ToHashSet(StringComparer.Ordinal), s_fileRemoval.ToHashSet(StringComparer.Ordinal));
    }

    [Fact]
    public void ChannelErasure_BlanksEveryContentColumn()
        => _ = AssertPartition("omni_message", DataSubjectSql.BlankInboundMessages, s_channelMessageWithoutContent);

    // Every column is blanked by the statement or is on the other list, and the two never overlap.
    private static string[] AssertPartition(string table, string sql, IReadOnlyList<string> notBlanked)
    {
        string prefix = "column | " + table + ".";
        string[] columns = [.. SchemaCatalogDump.ReadGolden()
            .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
            .Select(line => line[prefix.Length..].Split(' ')[0])];
        Match set = Regex.Match(sql, $@"UPDATE {table}(?: \w)?\s+SET\s(.*?)\s(?:FROM|WHERE)\s", RegexOptions.Singleline);
        Assert.True(set.Success, "no UPDATE of " + table);
        string[] blanked = [.. Assignment().Matches(set.Groups[1].Value).Select(static m => m.Groups[1].Value)];

        // A recall also marks the row (when, who, pin, position); those are not content.
        string[] content = [.. blanked.Where(c => !notBlanked.Contains(c))];

        Assert.NotEmpty(columns);
        Assert.Empty(columns.Except(content).Except(notBlanked));
        Assert.Empty(content.Except(columns));
        Assert.Empty(notBlanked.Except(columns));
        return blanked;
    }

    [GeneratedRegex(@"(\w+)\s*=")]
    private static partial Regex Assignment();
}
