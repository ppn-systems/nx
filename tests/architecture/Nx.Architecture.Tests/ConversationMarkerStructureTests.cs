// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for Zalo conversation pin, mute and unread marker sync (prompt 322): forced RLS, ids-only notify, scoped SQL, puller only behind the kill switch.</summary>
public sealed class ConversationMarkerStructureTests
{
    private const string Migration = "server/Nx.Infrastructure/Migrations/Scripts/0027_conversation_markers.sql";
    private const string Sql = "server/Nx.Infrastructure/Persistence/Omnichannel/ConversationMarkerSql.cs";
    private const string PullSql = "server/Nx.Infrastructure/Persistence/Omnichannel/ConversationMarkerPullSql.cs";
    private const string Program = "satellites/Nx.Connector.Zalo/Program.cs";

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    [Fact]
    public void MigrationHasForcedRlsAndPolicyForBothTables()
    {
        string sql = Read(Migration);
        foreach (string table in new[] { "omni_conversation_marker", "omni_conversation_marker_push" })
        {
            Assert.Contains("ALTER TABLE " + table + " ENABLE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);
            Assert.Contains("ALTER TABLE " + table + " FORCE ROW LEVEL SECURITY", sql, StringComparison.Ordinal);
            Assert.Contains("CREATE POLICY nx_" + table + "_organization_isolation ON " + table, sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MigrationNotifyPayloadHasIdsOnly()
    {
        string sql = Read(Migration);
        Match notify = Regex.Match(sql, @"pg_notify\((?<body>.*?)\);", RegexOptions.Singleline, TimeSpan.FromSeconds(2));
        Assert.True(notify.Success);
        string body = notify.Groups["body"].Value;
        Assert.Contains("'nx_omni_marker'", body, StringComparison.Ordinal);
        Assert.Contains("NEW.organization_id::text", body, StringComparison.Ordinal);
        Assert.Contains("NEW.conversation_id::text", body, StringComparison.Ordinal);
        Assert.Contains("NEW.channel_account_id::text", body, StringComparison.Ordinal);
        Assert.DoesNotContain("provider", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("uid", body.Replace("channel_account_id", string.Empty, StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EveryMarkerSqlStatementFiltersOrganizationId()
    {
        string source = Read(Sql);
        MatchCollection statements = Regex.Matches(source, "const string (?<name>\\w+) =\\s*\\$?\"\"\"(?<sql>.*?)\"\"\";", RegexOptions.Singleline, TimeSpan.FromSeconds(2));
        Assert.Equal(11, statements.Count);
        foreach (Match statement in statements)
        {
            Assert.True(
                statement.Groups["sql"].Value.Contains("organization_id", StringComparison.Ordinal),
                statement.Groups["name"].Value + " must scope by organization_id");
        }
    }

    [Fact]
    public void EveryPullSqlStatementFiltersOrganizationId()
    {
        string source = Read(PullSql);
        MatchCollection statements = Regex.Matches(source, "const string (?<name>\\w+) =\\s*\\$?\"\"\"(?<sql>.*?)\"\"\";", RegexOptions.Singleline, TimeSpan.FromSeconds(2));
        Assert.NotEmpty(statements);
        foreach (Match statement in statements)
        {
            Assert.True(
                Regex.IsMatch(statement.Groups["sql"].Value, @"organization_id\s*=\s*\$1", RegexOptions.None, TimeSpan.FromSeconds(2)),
                statement.Groups["name"].Value + " must scope by organization_id = $1");
        }
    }

    [Fact]
    public void PullNotifyPayloadHasIdsOnly()
    {
        string sql = Read(PullSql);
        MatchCollection notifies = Regex.Matches(sql, @"pg_notify\((?<body>[^;]*?)\) FROM applied;", RegexOptions.Singleline, TimeSpan.FromSeconds(2));
        Match notify = Assert.Single(notifies);
        string body = notify.Groups["body"].Value;
        Assert.Contains("'nx_omni_marker_changed'", body, StringComparison.Ordinal);
        Assert.Contains("organization_id::text", body, StringComparison.Ordinal);
        Assert.Contains("conversation_id::text", body, StringComparison.Ordinal);
        Assert.DoesNotContain("provider", body, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, Regex.Count(sql, "pg_notify", RegexOptions.None, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void PullerIsOnlyBuiltBehindTheKillSwitch()
    {
        string program = Read(Program).Replace("\r\n", "\n", StringComparison.Ordinal);
        int guard = program.IndexOf("if (options.ConversationMarkerSyncEnabled)", StringComparison.Ordinal);
        int flusher = program.IndexOf("new ZaloConversationMarkerFlusher(", StringComparison.Ordinal);
        int puller = program.IndexOf("new ZaloConversationMarkerPuller(", StringComparison.Ordinal);
        Assert.True(guard >= 0 && flusher > guard && puller > guard);
        Assert.Equal(program.LastIndexOf("new ZaloConversationMarkerPuller(", StringComparison.Ordinal), puller);
        int close = program.IndexOf("\n                }\n", guard, StringComparison.Ordinal);
        Assert.True(close > puller, "the puller must be constructed inside the kill-switch block");
    }
}
