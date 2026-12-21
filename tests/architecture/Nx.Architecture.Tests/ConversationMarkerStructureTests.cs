// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for Zalo conversation pin, mute and unread marker sync (prompt 322): forced RLS, ids-only notify, scoped SQL, capability-driven, no outbound ledger, kill switch off by default.</summary>
public sealed class ConversationMarkerStructureTests
{
    private const string Migration = "server/Nx.Infrastructure/Migrations/Scripts/0027_conversation_markers.sql";
    private const string Sql = "server/Nx.Infrastructure/Persistence/Omnichannel/ConversationMarkerSql.cs";
    private const string Flusher = "satellites/Nx.Connector.Zalo/Runtime/ZaloConversationMarkerFlusher.cs";
    private const string Service = "server/Nx.Application/Omnichannel/Conversations/ConversationMarkerService.cs";
    private const string PullSql = "server/Nx.Infrastructure/Persistence/Omnichannel/ConversationMarkerPullSql.cs";
    private const string Puller = "satellites/Nx.Connector.Zalo/Runtime/ZaloConversationMarkerPuller.cs";
    private const string Program = "satellites/Nx.Connector.Zalo/Program.cs";
    private const string Options = "satellites/Nx.Connector.Zalo/Configuration/ZaloConnectorOptions.cs";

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
    public void MarkerPortsStayUnderMethodCap_AndAreSeparate()
    {
        Type[] ports = [typeof(IConversationMarkerStore), typeof(IConversationMarkerPushStore)];
        foreach (Type port in ports)
        {
            MethodInfo[] methods = port.GetMethods();
            Assert.InRange(methods.Length, 1, 6);
            Assert.All(methods, m => Assert.True(typeof(Task).IsAssignableFrom(m.ReturnType), port.Name + "." + m.Name));
        }

        Assert.False(typeof(IConversationMarkerStore).IsAssignableFrom(typeof(IConversationMarkerPushStore)));
        Assert.False(typeof(IConversationMarkerPushStore).IsAssignableFrom(typeof(IConversationMarkerStore)));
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
    public void PullPortIsSeparate_AndSmall()
    {
        MethodInfo[] methods = typeof(IConversationMarkerPullStore).GetMethods();
        Assert.InRange(methods.Length, 1, 6);
        Assert.All(methods, m => Assert.True(typeof(Task).IsAssignableFrom(m.ReturnType), m.Name));
        Assert.False(typeof(IConversationMarkerPullStore).IsAssignableFrom(typeof(IConversationMarkerStore)));
        Assert.False(typeof(IConversationMarkerPullStore).IsAssignableFrom(typeof(IConversationMarkerPushStore)));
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

    [Fact]
    public void FlusherNoLongerOwnsBlockState_ThrottleIsShared()
    {
        string flusher = Read(Flusher);
        Assert.DoesNotContain("BlockState", flusher, StringComparison.Ordinal);
        Assert.DoesNotContain("private static bool LooksLikeBlock", flusher, StringComparison.Ordinal);
        Assert.Contains("ZaloMarkerAccountThrottle", flusher, StringComparison.Ordinal);
        Assert.Contains("ZaloMarkerAccountThrottle", Read(Puller), StringComparison.Ordinal);
    }

    [Fact]
    public void BlockDetectionHasNoThrottleTextMatches()
    {
        foreach (string file in new[] { "satellites/Nx.Connector.Zalo/Runtime/ZaloMarkerAccountThrottle.cs", "satellites/Nx.Connector.Zalo/Commands/ZaloFriendErrorMap.cs" })
        {
            string code = string.Join(
                '\n',
                Read(file).Split('\n').Where(static l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            Assert.DoesNotContain("too many request", code, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("rate limit", code, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void PullerResetsEmptyConfirmationOnFailure()
    {
        string puller = Read(Puller);
        string[] counters = ["EmptyPinnedReads", "EmptyMutedReads", "EmptyUnreadReads"];
        int start = puller.IndexOf("catch (Exception ex)", StringComparison.Ordinal);
        Assert.True(start > 0);
        int end = puller.IndexOf("private async Task<T> CallAsync", start, StringComparison.Ordinal);
        Assert.True(end > start);
        string block = puller[start..end];
        foreach (string counter in counters)
        {
            Assert.Contains(counter, puller, StringComparison.Ordinal);
            Assert.Contains(counter + " = 0", block, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PullerDoesNotBranchOnChannelKind()
    {
        string puller = Read(Puller);
        Assert.DoesNotContain("ChannelKind.", puller, StringComparison.Ordinal);
        Assert.Contains("ChannelCapabilitiesTable.For(account.Kind)", puller, StringComparison.Ordinal);
    }

    [Fact]
    public void FlusherMapsThreadTypeThroughSingleMapper_AndNeverNamesDirect()
    {
        string flusher = Read(Flusher);
        Assert.Contains("ZaloThreadTypes.ForKind(", flusher, StringComparison.Ordinal);
        Assert.Contains("ConversationMarkerPolicy.AcceptsConversation(", flusher, StringComparison.Ordinal);
        Assert.DoesNotContain("ZaloThreadTypes.Direct", flusher, StringComparison.Ordinal);
        Assert.DoesNotContain("ZaloThreadType.User", flusher, StringComparison.Ordinal);
        Assert.DoesNotContain("ChannelKind.", flusher, StringComparison.Ordinal);
    }

    [Fact]
    public void FlusherDoesNotUseOutboundJobStoreOrSendLedger()
    {
        string flusher = Read(Flusher);
        Assert.DoesNotContain("IOutboundJobStore", flusher, StringComparison.Ordinal);
        Assert.DoesNotContain("OutboundJob", flusher, StringComparison.Ordinal);
        Assert.DoesNotContain("SendLedger", flusher, StringComparison.Ordinal);
        Assert.DoesNotContain("IMessageStateStore", flusher, StringComparison.Ordinal);
    }

    [Fact]
    public void OptionsSwitchIsDefaultOff()
    {
        string options = Read(Options);
        Assert.Contains("NX_ZALO_CONVERSATION_MARKER_SYNC", options, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"public bool ConversationMarkerSyncEnabled \{ get; init; \}\s*\n", RegexOptions.None, TimeSpan.FromSeconds(2)), options);
        Assert.Contains("ConversationMarkerSyncEnabled = ParseFlag(", options, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplicationServiceUsesCapabilityPolicyNotKindNames()
    {
        string service = Read(Service);
        Assert.Contains("ConversationMarkerPolicy.AcceptsConversation(", service, StringComparison.Ordinal);
        Assert.Contains("ChannelCapabilitiesTable.For(", service, StringComparison.Ordinal);
        Assert.DoesNotContain("ChannelKind.", service, StringComparison.Ordinal);
        Assert.DoesNotContain("ZaloPersonal", service, StringComparison.Ordinal);
    }

    [Fact]
    public void DomainMarkerTypesAreSynchronous()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "server/Nx.Domain/Omnichannel");
        foreach (string path in Directory.EnumerateFiles(dir, "ConversationMarker*.cs"))
        {
            string text = File.ReadAllText(path);
            Assert.DoesNotContain("Task", text, StringComparison.Ordinal);
            Assert.DoesNotContain("async ", text, StringComparison.Ordinal);
        }
    }
}
