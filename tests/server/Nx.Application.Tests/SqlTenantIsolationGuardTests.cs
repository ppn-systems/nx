// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence.Omnichannel;
using Xunit;

namespace Nx.Application.Tests;

public sealed class SqlTenantIsolationGuardTests
{
    private static readonly Dictionary<string, string> s_globalSqlAllowlist = new(StringComparer.Ordinal)
    {
        ["TenancySql.SetTenantOrganizationContext"] = "Sets transaction-local nx.organization_id RLS GUC.",
        ["IdentitySql.UpsertOrganization"] = "Global allowlisted organization table.",
        ["IdentitySql.GetOrganizationById"] = "Global allowlisted organization table.",
        ["IdentitySql.SetOrganizationChatReceipts"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["IdentitySql.OrganizationExists"] = "Global organization table (no organization_id column); filtered by id taken from the session context.",
        ["IdentitySql.GetOrganizationBySlug"] = "Global pre-auth organization lookup by slug.",
        ["OmnichannelSql.ListRegisteredChannelAccounts"] = "Global omni_channel_account_registry read (ids only, no PII) so satellites can discover accounts before entering an organization session.",
        ["OmnichannelSql.ListOrganizationIds"] = "Global organization registry read used by satellite fallback sweeps; returns ids only.",
        ["PushSql.ListOrganizationIds"] = "Global organization registry read used by the Nx.FCM push sweep; returns ids only (notification_outbox is RLS-forced and needs a tenant GUC).",
        ["StorageSql.ListOrganizationIds"] = "Global organization registry read used by the storage pending-object sweep; returns ids only (storage_object is RLS-forced and needs a tenant GUC).",
        ["RetentionSql.ListOrganizationRetentionState"] = "Global organization registry read returning ids and the hold flag only; organization has no organization_id column.",
        ["DataSubjectSql.GetOrganizationLegalHold"] = "Global organization table (no organization_id column): reads only the legal-hold flag of the caller's own organization id.",
        ["RetentionSql.PurgeAuditLog"] = "Calls the SECURITY DEFINER function that itself enforces organization_id equals the transaction GUC.",
        ["RetentionSql.SetStatementTimeout"] = "Transaction-local statement timeout; reads and writes no tenant rows.",
        ["RoutingSql.AdvisoryLock"] = "Transaction-scoped advisory lock keyed by organization and channel account ids; it reads and writes no tenant rows.",
        ["OmnichannelSql.InsertRegistryRow"] = "Global omni_channel_account_registry insert (ids only) written in the same transaction as the tenant account row.",
        ["OmnichannelSql.AwaitsMedia"] = "Predicate fragment, not a statement: every statement embedding it is scoped by organization_id and is checked here.",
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

    [Fact]
    public void OmnichannelInboxStatements_AreRegisteredAndScopedByOrganization()
    {
        string[] inboxStatements =
        [
            nameof(OmnichannelSql.ListConversationsForMember),
            nameof(OmnichannelSql.GetConversationSummary),
            nameof(OmnichannelSql.MarkConversationRead),
            nameof(OmnichannelSql.SetConversationAssignees),
            nameof(OmnichannelSql.GetMessageBySeq),
        ];

        foreach (string name in inboxStatements)
        {
            FieldInfo? field = typeof(OmnichannelSql).GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(field);
            string sql = (string)field.GetValue(null)!;

            Assert.False(s_globalSqlAllowlist.ContainsKey($"OmnichannelSql.{name}"), $"{name} must not be allowlisted.");
            Assert.Contains("organization_id = $1", sql, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void GetContactProfile_EveryTableReadIsOrganizationScoped()
    {
        string sql = InboxQuerySql.GetContactProfile;

        Assert.Contains("omni_conversation AS v WHERE v.organization_id = $1", sql, StringComparison.Ordinal);
        Assert.Contains("ON ct.organization_id = $1", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void ContactMergeChain_RecursiveStepIsOrganizationScoped_InResolveContactAndGetContactProfile()
    {
        const string RecursiveJoin = "JOIN chain ON n.organization_id = $1 AND n.id = chain.merged_into_id";
        const string RecursiveSeed = "WHERE c.organization_id = $1 AND c.id = $2";
        const string SetSeed = "WHERE c.organization_id = $1 AND c.id = ANY($2::uuid[])";

        foreach ((string name, string sql, string seed) in new[]
        {
            (nameof(InboxQuerySql.ResolveContact), InboxQuerySql.ResolveContact, RecursiveSeed),
            (nameof(InboxQuerySql.GetContactProfile), InboxQuerySql.GetContactProfile, RecursiveSeed),
            (nameof(InboxQuerySql.ResolveContacts), InboxQuerySql.ResolveContacts, SetSeed),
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
            (typeof(InboxQuerySql), nameof(InboxQuerySql.GetRows)),
            (typeof(InboxQuerySql), nameof(InboxQuerySql.ResolveContact)),
            (typeof(InboxQuerySql), nameof(InboxQuerySql.ResolveContacts)),
            (typeof(InboxQuerySql), nameof(InboxQuerySql.MoveSourcesToSurvivor)),
            (typeof(InboxQuerySql), nameof(InboxQuerySql.GetContactProfile)),
            (typeof(InboxQuerySql), nameof(InboxQuerySql.UpdateContact)),
            (typeof(OmnichannelSql), nameof(OmnichannelSql.UpdateContactProviderName)),
            (typeof(OmnichannelSql), nameof(OmnichannelSql.SetDetectedPhone)),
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
            nameof(RoutingSql.AddEscalationAssignee),
            nameof(RoutingSql.ListQueuedConversations),
            nameof(RoutingSql.ListAutoRoutedAccounts),
            nameof(RoutingSql.ListEscalationCandidates),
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
}
