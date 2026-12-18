// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Omnichannel;
using Xunit;

namespace Nx.Application.Tests;

public sealed class SqlTenantIsolationGuardTests
{
    private static readonly Dictionary<string, string> s_globalSqlAllowlist = new(StringComparer.Ordinal)
    {
        ["TenancySql.SetTenantOrganizationContext"] = "Sets transaction-local nx.organization_id RLS GUC.",
        ["IdentitySql.UpsertOrganization"] = "Global allowlisted organization tenant registry table.",
        ["IdentitySql.GetOrganizationById"] = "Global allowlisted organization tenant registry table.",
        ["IdentitySql.GetOrganizationBySlug"] = "Global pre-auth organization lookup by slug.",
        ["OmnichannelSql.ListRegisteredChannelAccounts"] = "Global omni_channel_account_registry read (ids only, no PII) so satellites can discover accounts before entering an organization session.",
        ["OmnichannelSql.ListOrganizationIds"] = "Global organization registry read used by satellite fallback sweeps; returns ids only.",
        ["PushSql.ListOrganizationIds"] = "Global organization registry read used by the Nx.FCM push sweep; returns ids only (notification_outbox is RLS-forced and needs a tenant GUC).",
        ["OmniRoutingSql.AdvisoryLock"] = "Transaction-scoped advisory lock keyed by organization and channel account ids; it reads and writes no tenant rows.",
        ["OmnichannelSql.InsertRegistryRow"] = "Global omni_channel_account_registry insert (ids only) written in the same transaction as the tenant account row.",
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
            nameof(OmnichannelSql.SetConversationState),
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
    public void OmniInboxQueryStatements_AreScopedByOrganization_NotAllowlisted_AndTakeSearchTextOnlyAsAParameter()
    {
        (Type Owner, string Name)[] inboxStatements =
        [
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.QueryByLastMessage)),
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.QueryByWaiting)),
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.GetRows)),
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.ResolveContact)),
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.GetContact)),
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.ListContactIdentities)),
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.ListContactConversationIds)),
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.UpdateContact)),
            (typeof(OmniInboxQuerySql), nameof(OmniInboxQuerySql.BulkMarkRead)),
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

        // The search text reaches SQL only as parameter $15 (folded and LIKE-escaped by the database).
        Assert.Contains("$15::text", OmniInboxQuerySql.QueryByLastMessage, StringComparison.Ordinal);
        Assert.Contains("$15::text", OmniInboxQuerySql.QueryByWaiting, StringComparison.Ordinal);
        Assert.DoesNotContain("OFFSET", OmniInboxQuerySql.QueryByLastMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OFFSET", OmniInboxQuerySql.QueryByWaiting, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OmniRoutingStatements_AreScopedByOrganizationAndNotAllowlistedExceptTheLockKey()
    {
        string[] routingStatements =
        [
            nameof(OmniRoutingSql.GetSettings),
            nameof(OmniRoutingSql.UpsertSettings),
            nameof(OmniRoutingSql.GetAgents),
            nameof(OmniRoutingSql.DeleteRemovedAgents),
            nameof(OmniRoutingSql.UpsertAgent),
            nameof(OmniRoutingSql.DeleteCycle),
            nameof(OmniRoutingSql.GetCycle),
            nameof(OmniRoutingSql.InsertCycleSlot),
            nameof(OmniRoutingSql.ConsumeCycleSlot),
            nameof(OmniRoutingSql.GetAvailability),
            nameof(OmniRoutingSql.UpsertAvailability),
            nameof(OmniRoutingSql.ListAvailability),
            nameof(OmniRoutingSql.GetLoads),
            nameof(OmniRoutingSql.LockConversationForRouting),
            nameof(OmniRoutingSql.AssignConversation),
            nameof(OmniRoutingSql.AddEscalationAssignee),
            nameof(OmniRoutingSql.ListQueuedConversations),
            nameof(OmniRoutingSql.ListAutoRoutedAccounts),
            nameof(OmniRoutingSql.ListEscalationCandidates),
        ];

        foreach (string name in routingStatements)
        {
            FieldInfo? field = typeof(OmniRoutingSql).GetField(name, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.NotNull(field);
            string sql = (string)field.GetValue(null)!;

            Assert.False(s_globalSqlAllowlist.ContainsKey($"OmniRoutingSql.{name}"), $"{name} must not be allowlisted.");
            Assert.Contains("organization_id", sql, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("$1", sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OmniTagAndQuickReplyStatements_AreScopedByOrganizationAndNeverAllowlisted()
    {
        foreach (Type sqlType in new[] { typeof(OmniTagSql), typeof(OmniQuickReplySql) })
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
