// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel;
using Nx.Infrastructure.Persistence.Omnichannel.Conversations;
using Nx.Infrastructure.Persistence.Omnichannel.Inbound;
using Nx.Infrastructure.Persistence.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel.Messaging;
using Nx.Infrastructure.Persistence.Omnichannel.Routing;
using Xunit;

namespace Nx.Application.Tests.Persistence;

public sealed partial class SqlTenantIsolationGuardTests
{
    private static readonly Dictionary<string, string> s_globalSqlAllowlist = new(StringComparer.Ordinal)
    {
        ["TenancySql.SetTenantOrganizationContext"] = "Sets transaction-local nx.organization_id RLS GUC.",
        ["OrganizationSql.UpsertOrganization"] = "Global allowlisted organization table.",
        ["OrganizationSql.GetOrganizationById"] = "Global allowlisted organization table.",
        ["OrganizationSql.SetOrganizationChatReceipts"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["OrganizationSql.LockSignInRules"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["OrganizationSql.UpdateSignInRules"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["OrganizationSql.SetOrganizationName"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["OrganizationSql.LockOrganizationProfile"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["OrganizationSql.SetOrganizationLogo"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["OrganizationSql.OrganizationExists"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["OrganizationSql.GetOrganizationBySlug"] = "Global pre-auth organization lookup by slug.",
        ["ChannelRegistrySql.ListRegisteredChannelAccounts"] = "Global omni_channel_account_registry read (ids only, no PII) so satellites can discover accounts before entering an organization session.",
        ["ChannelRegistrySql.ListOrganizationIds"] = "Global organization registry read used by satellite fallback sweeps; returns ids only.",
        ["PushSql.ListOrganizationIds"] = "Global organization registry read used by the Nx.FCM push sweep; returns ids only (notification_outbox is RLS-forced and needs a tenant GUC).",
        ["StorageSql.ListOrganizationIds"] = "Global organization registry read used by the storage pending-object sweep; returns ids only (storage_object is RLS-forced and needs a tenant GUC).",
        ["RetentionSql.ListOrganizationRetentionState"] = "Global organization registry read returning ids and the hold flag only; organization has no organization_id column.",
        ["DataSubjectSql.GetOrganizationLegalHold"] = "Global organization table (no organization_id column): reads only the legal-hold flag of the caller's own organization id.",
        ["RetentionSql.PurgeAuditLog"] = "Calls the SECURITY DEFINER function that itself enforces organization_id equals the transaction GUC.",
        ["RetentionSql.SetStatementTimeout"] = "Transaction-local statement timeout; reads and writes no tenant rows.",
        ["OrganizationRoleSql.LockPermissionWrites"] = "Transaction-scoped advisory lock keyed by the organization id; it reads and writes no tenant rows.",
        ["EgressProxySql.LockEgressProxyCreation"] = "Transaction-scoped advisory lock keyed by the organization id; it reads and writes no tenant rows.",
        ["AnnouncementSql.LockOrganization"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["RoutingSql.AdvisoryLock"] = "Transaction-scoped advisory lock keyed by organization and channel account ids; it reads and writes no tenant rows.",
        ["ChannelRegistrySql.InsertRegistryRow"] = "Global omni_channel_account_registry insert (ids only) written in the same transaction as the tenant account row.",
        ["StorageUsageSql.GetLimit"] = "Global organization table (no organization_id column): reads the storage limit of the caller's own organization id.",
        ["StorageUsageSql.LockLimit"] = "Global organization table (no organization_id column): locks the storage limit of the caller's own organization id.",
        ["StorageUsageSql.SetLimit"] = "Global organization table (no organization_id column): writes the storage limit of the caller's own organization id.",
        ["InboundEventSql.AwaitsMedia"] = "Predicate fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["RetentionSql.NotHeldByAny"] = "Predicate fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["RetentionSql.AsListed"] = "Predicate fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["FollowUpSql.Columns"] = "Column list, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["AuditLogSql.OnlyTiesAnAccount"] = "A JSON value compared inside the audit list statement, which is scoped by organization_id and is checked here.",
        ["RoomAdministrationSql.FoldedName"] = "Expression fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["StaffRecordSql.SearchPattern"] = "Predicate fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["StaffRecordSql.LeftExpression"] = "Predicate fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["FollowUpSql.IsOpen"] = "Predicate fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["FileLibrarySql.SetFiguresMemory"] = "Transaction-local memory limit; reads and writes no tenant rows.",
        ["FileLibrarySql.Kind"] = "Expression fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["FileLibrarySql.Picked"] = "Column list, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["FileDeletionSql.Seen"] = "Predicate fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
        ["FileDeletionSql.LockOrganizationHold"] = "Global organization table (no organization_id column): locks the hold flag of the caller's own organization id.",
    };

    [Fact]
    public void AllSqlConstants_ContainOrganizationIdOrAreExplicitlyAllowlisted()
    {
        Assembly infraAssembly = typeof(PostgresOrganizationStore).Assembly;
        IEnumerable<Type> sqlTypes = infraAssembly.GetTypes()
            .Where(static t => t.IsClass && t.IsAbstract && t.IsSealed && t.Name.EndsWith("Sql", StringComparison.Ordinal));

        List<string> checkedStatements = [];
        List<string> violations = [];

        foreach (Type sqlType in sqlTypes)
        {
            foreach (FieldInfo field in sqlType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!field.IsLiteral || field.FieldType != typeof(string))
                {
                    continue;
                }

                string fullName = $"{sqlType.Name}.{field.Name}";
                string sql = (string)field.GetValue(null)!;
                checkedStatements.Add(fullName);

                if (s_globalSqlAllowlist.ContainsKey(fullName))
                {
                    continue;
                }

                if (!sql.Contains("organization_id", StringComparison.OrdinalIgnoreCase))
                {
                    violations.Add(fullName);
                }
            }
        }

        Assert.NotEmpty(checkedStatements);
        Assert.True(
            violations.Count == 0,
            $"SQL statements missing organization_id scope or allowlist justification: {string.Join(", ", violations)}");
    }

    // The account registry is a global id-only lookup that satellites read before any organization is known.
    private static readonly HashSet<string> s_preTenantTables = new(StringComparer.Ordinal)
    {
        "omni_channel_account_registry",
    };

    private const string CtidDelete =
        "The outer DELETE only removes the ctids returned by its own subquery, which filters the same table by organization_id = $1.";

    // Key: "Class.Constant|table".
    private static readonly Dictionary<string, string> s_tenantReferenceExceptions = new(StringComparer.Ordinal)
    {
        ["DeviceSessionSql.ResolveSessionByTokenHash|device_session_token_lookup"] = "Pre-authentication lookup: the organization is its result.",
        ["DataSubjectSql.DeleteMemberFriendships|friendship"] = CtidDelete,
        ["DataSubjectSql.DeleteMemberFriendRequests|friend_request"] = CtidDelete,
        ["DataSubjectSql.DeleteMemberRoomInvitations|room_invitation"] = CtidDelete,
        ["DataSubjectSql.DeleteMemberConversationLabels|conversation_label"] = CtidDelete,
        ["DataSubjectSql.DeleteMemberNotificationOutbox|notification_outbox"] = CtidDelete,
    };

    private static readonly HashSet<string> s_notAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "where", "on", "set", "left", "right", "inner", "join", "group", "order", "limit", "for", "returning", "values",
        "select", "using", "union", "and", "as", "cross", "lateral", "full", "do", "offset", "having", "window",
    };

    [Fact]
    public void AllSqlConstants_EveryTenantTableReference_CarriesItsOwnOrganizationPredicate()
    {
        HashSet<string> tenantTables = LoadTenantTables();
        Assert.Contains("omni_conversation_marker", tenantTables);
        Assert.Contains("organization_unit_member", tenantTables);
        Assert.Contains("device_session_token_lookup", tenantTables);

        HashSet<string> found = new(StringComparer.Ordinal);
        foreach (Type sqlType in typeof(PostgresOrganizationStore).Assembly.GetTypes()
            .Where(static t => t.IsClass && t.IsAbstract && t.IsSealed && t.Name.EndsWith("Sql", StringComparison.Ordinal)))
        {
            foreach (FieldInfo field in sqlType.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (!field.IsLiteral || field.FieldType != typeof(string))
                {
                    continue;
                }

                string fullName = $"{sqlType.Name}.{field.Name}";
                if (s_globalSqlAllowlist.ContainsKey(fullName))
                {
                    continue;
                }

                foreach (string table in UnscopedTables((string)field.GetValue(null)!, tenantTables))
                {
                    _ = found.Add($"{fullName}|{table}");
                }
            }
        }

        string[] violations = [.. found.Where(static v => !s_tenantReferenceExceptions.ContainsKey(v)).Order(StringComparer.Ordinal)];
        Assert.True(violations.Length == 0, $"Tenant tables joined or queried without their own organization_id predicate: {string.Join(", ", violations)}");
        string[] stale = [.. s_tenantReferenceExceptions.Keys.Where(k => !found.Contains(k))];
        Assert.True(stale.Length == 0, $"Exceptions that no longer apply: {string.Join(", ", stale)}");
    }

    [Theory]
    [InlineData("SELECT 1 FROM omni_conversation AS c LEFT JOIN omni_conversation_marker AS mk ON mk.conversation_id = c.id WHERE c.organization_id = $1", "omni_conversation_marker")]
    [InlineData("SELECT 1 FROM room AS r WHERE r.organization_id = $1 AND EXISTS (SELECT 1 FROM room_member AS m WHERE m.room_id = r.id)", "room_member")]
    public void UnscopedTables_ReferenceWithoutItsOwnPredicate_IsReported(string sql, string expected)
    {
        string table = Assert.Single(UnscopedTables(sql, LoadTenantTables()));

        Assert.Equal(expected, table);
    }

    private static HashSet<string> LoadTenantTables()
    {
        Assembly assembly = typeof(PostgresOrganizationStore).Assembly;
        StringBuilder all = new();
        foreach (string name in assembly.GetManifestResourceNames().Where(static n => n.EndsWith(".sql", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using StreamReader reader = new(assembly.GetManifestResourceStream(name)!);
            _ = all.AppendLine(reader.ReadToEnd());
        }

        string script = LineComment().Replace(all.ToString(), string.Empty);
        HashSet<string> tables = new(StringComparer.Ordinal);
        foreach (Match match in CreateTable().Matches(script))
        {
            if (OrganizationColumn().IsMatch(match.Groups[2].Value) && !s_preTenantTables.Contains(match.Groups[1].Value))
            {
                _ = tables.Add(match.Groups[1].Value);
            }
        }

        foreach (Match match in RenameTable().Matches(script))
        {
            if (tables.Remove(match.Groups[1].Value))
            {
                _ = tables.Add(match.Groups[2].Value);
            }
        }

        return tables;
    }

    private static List<string> UnscopedTables(string sql, HashSet<string> tenantTables)
    {
        string text = StringLiteral().Replace(LineComment().Replace(sql, string.Empty), "''");
        List<string> scopes = [];
        int position = 0;
        scopes.Add(ReadScope(text, ref position, scopes));

        List<string> unscoped = [];
        foreach (string scope in scopes.SelectMany(static s => StatementSeparator().Split(s)))
        {
            foreach (Match match in TableReference().Matches(scope))
            {
                string table = match.Groups[1].Value;
                if (!tenantTables.Contains(table))
                {
                    continue;
                }

                string alias = match.Groups[2].Value;
                string column = alias.Length == 0 || s_notAliases.Contains(alias)
                    ? $@"(?:(?<![\w.])|\b{table}\.)organization_id"
                    : $@"\b{alias}\.organization_id";
                string predicate = $@"{column}\b(\s*::\s*uuid)?\s*(=|IN\b)|=\s*{column}\b|\(\s*{column}\b[^()]*\)\s*(=|IN\b)";
                if (!Regex.IsMatch(scope, predicate, RegexOptions.IgnoreCase))
                {
                    unscoped.Add(table);
                }
            }
        }

        return unscoped;
    }

    // Returns the text of one query level; every parenthesised subquery becomes its own entry in scopes.
    private static string ReadScope(string sql, ref int position, List<string> scopes)
    {
        StringBuilder own = new();
        while (position < sql.Length)
        {
            char c = sql[position++];
            if (c == ')')
            {
                break;
            }

            if (c != '(')
            {
                _ = own.Append(c);
                continue;
            }

            bool isQuery = QueryStart().IsMatch(sql[position..]);
            string inner = ReadScope(sql, ref position, scopes);
            if (isQuery)
            {
                scopes.Add(inner);
                _ = own.Append("(subquery)");
            }
            else
            {
                _ = own.Append('(').Append(inner).Append(')');
            }
        }

        return own.ToString();
    }

    [Fact]
    public void OmnichannelInboxStatements_AreRegisteredAndScopedByOrganization()
    {
        (Type Owner, string Name)[] inboxStatements =
        [
            (typeof(ConversationSql), nameof(ConversationSql.ListConversationsForMember)),
            (typeof(ConversationSql), nameof(ConversationSql.GetConversationSummary)),
            (typeof(ConversationSql), nameof(ConversationSql.MarkConversationRead)),
            (typeof(ConversationSql), nameof(ConversationSql.SetConversationAssignees)),
            (typeof(ChannelMessageSql), nameof(ChannelMessageSql.GetMessageBySeq)),
        ];

        foreach ((Type owner, string name) in inboxStatements)
        {
            FieldInfo? field = owner.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(field);
            string sql = (string)field.GetValue(null)!;

            Assert.False(s_globalSqlAllowlist.ContainsKey($"{owner.Name}.{name}"), $"{name} must not be allowlisted.");
            Assert.Contains("organization_id = $1", sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void ListPhoneDuplicates_EveryTableReadIsOrganizationScoped()
    {
        // The joins behind the first one carry ids of rows already scoped, so no seeded data can tell a missing predicate.
        string sql = InboxSql.ListPhoneDuplicates;

        Assert.Contains("me.organization_id = $1", sql, StringComparison.Ordinal);
        Assert.Contains("ON ct.organization_id = $1", sql, StringComparison.Ordinal);
        Assert.Contains("c.organization_id = $1", sql, StringComparison.Ordinal);
        Assert.Contains("ON a.organization_id = $1", sql, StringComparison.Ordinal);
        Assert.Contains("g.organization_id = $1", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void GetContactProfile_EveryTableReadIsOrganizationScoped()
    {
        string sql = InboxSql.GetContactProfile;

        Assert.Contains("omni_conversation AS v WHERE v.organization_id = $1", sql, StringComparison.Ordinal);
        Assert.Contains("ON ct.organization_id = $1", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void ContactMergeChain_RecursiveStepIsOrganizationScoped_InGetContactProfileAndResolveContacts()
    {
        const string RecursiveJoin = "JOIN chain ON n.organization_id = $1 AND n.id = chain.merged_into_id";
        const string RecursiveSeed = "WHERE c.organization_id = $1 AND c.id = $2";
        const string SetSeed = "WHERE c.organization_id = $1 AND c.id = ANY($2::uuid[])";

        foreach ((string name, string sql, string seed) in new[]
        {
            (nameof(InboxSql.GetContactProfile), InboxSql.GetContactProfile, RecursiveSeed),
            (nameof(InboxSql.ResolveContacts), InboxSql.ResolveContacts, SetSeed),
        })
        {
            Assert.True(sql.Contains(RecursiveJoin, StringComparison.Ordinal), $"{name} recursive step must join on n.organization_id = $1.");
            Assert.True(sql.Contains(seed, StringComparison.Ordinal), $"{name} chain seed must be scoped by organization_id = $1.");
        }
    }

    [Fact]
    public void OmniInboxQueryStatements_AreScopedByOrganization_AndNotAllowlisted()
    {
        (Type Owner, string Name)[] inboxStatements =
        [
            (typeof(InboxSql), nameof(InboxSql.GetRows)),
            (typeof(InboxSql), nameof(InboxSql.GetEventRows)),
            (typeof(InboxSql), nameof(InboxSql.IsContactMerged)),
            (typeof(InboxSql), nameof(InboxSql.ResolveContacts)),
            (typeof(InboxSql), nameof(InboxSql.MoveSourcesToSurvivor)),
            (typeof(InboxSql), nameof(InboxSql.GetContactProfile)),
            (typeof(InboxSql), nameof(InboxSql.UpdateContact)),
            (typeof(InboundMessageSql), nameof(InboundMessageSql.UpdateContactProviderName)),
            (typeof(InboundMessageSql), nameof(InboundMessageSql.SetDetectedPhone)),
        ];

        foreach ((Type owner, string name) in inboxStatements)
        {
            FieldInfo? field = owner.GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(field);
            string sql = (string)field.GetValue(null)!;

            Assert.False(s_globalSqlAllowlist.ContainsKey($"{owner.Name}.{name}"), $"{name} must not be allowlisted.");
            Assert.Contains("organization_id", sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void OmniRoutingStatements_AreScopedByOrganizationAndNotAllowlistedExceptTheLockKey()
    {
        string[] routingStatements =
        [
            nameof(RoutingSql.GetSettings),
            nameof(RoutingSql.UpsertSettings),
            nameof(RoutingSql.GetAgents),
            nameof(RoutingSql.ListPoolMemberIds),
            nameof(RoutingSql.DeleteRemovedAgents),
            nameof(RoutingSql.UpsertAgent),
            nameof(RoutingSql.DeleteCycle),
            nameof(RoutingSql.GetCycle),
            nameof(RoutingSql.InsertCycleSlots),
            nameof(RoutingSql.ConsumeCycleSlot),
            nameof(RoutingSql.GetAvailability),
            nameof(RoutingSql.UpsertAvailability),
            nameof(RoutingSql.ListAvailability),
            nameof(RoutingSql.GetLoads),
            nameof(RoutingSql.LockConversationForRouting),
            nameof(RoutingSql.AssignConversation),
            nameof(RoutingSql.ListQueuedConversations),
            nameof(RoutingSql.ListAutoRoutedAccounts),
        ];

        foreach (string name in routingStatements)
        {
            FieldInfo? field = typeof(RoutingSql).GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(field);
            string sql = (string)field.GetValue(null)!;

            Assert.False(s_globalSqlAllowlist.ContainsKey($"RoutingSql.{name}"), $"{name} must not be allowlisted.");
            Assert.Contains("organization_id", sql, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("$1", sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OmniTagAndQuickReplyStatements_AreScopedByOrganizationAndNeverAllowlisted()
    {
        foreach (Type sqlType in new[] { typeof(TagSql), typeof(QuickReplySql) })
        {
            FieldInfo[] statements = [.. sqlType.GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(string))];
            Assert.NotEmpty(statements);

            foreach (FieldInfo field in statements)
            {
                string sql = (string)field.GetValue(null)!;

                Assert.False(s_globalSqlAllowlist.ContainsKey($"{sqlType.Name}.{field.Name}"), $"{sqlType.Name}.{field.Name} must not be allowlisted.");
                Assert.Contains("organization_id", sql, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("$1", sql, StringComparison.Ordinal);
            }
        }
    }

    [GeneratedRegex(@"\b(?:FROM|JOIN|UPDATE|USING)\s+(?:ONLY\s+)?(\w+)(?:\s+(?:AS\s+)?(\w+))?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TableReference();

    [GeneratedRegex(@"--[^\n]*", RegexOptions.CultureInvariant)]
    private static partial Regex LineComment();

    [GeneratedRegex(@"CREATE TABLE (?:IF NOT EXISTS )?(\w+)\s*\((.*?)\n\s*\)[^;]*;", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CreateTable();

    [GeneratedRegex(@"\borganization_id\b", RegexOptions.CultureInvariant)]
    private static partial Regex OrganizationColumn();

    [GeneratedRegex(@"ALTER TABLE (?:IF EXISTS )?(\w+)\s+RENAME TO (\w+)", RegexOptions.CultureInvariant)]
    private static partial Regex RenameTable();

    [GeneratedRegex(@"'(?:[^']|'')*'", RegexOptions.CultureInvariant)]
    private static partial Regex StringLiteral();

    [GeneratedRegex(@";|\bUNION(?:\s+ALL)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StatementSeparator();

    [GeneratedRegex(@"^\s*(SELECT|WITH|DELETE|UPDATE|INSERT)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QueryStart();
}
