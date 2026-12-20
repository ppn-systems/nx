// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the set-based shape of the escalation sweep, the contact merge resolve and the cycle refill.</summary>
public sealed partial class OmnichannelRoundTripStructureTests
{
    private const BindingFlags AllMembers = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [GeneratedRegex(@"\bInsertCycleSlot\b")]
    private static partial Regex PerSlotInsert();

    [GeneratedRegex(@"\bfor\s*\(")]
    private static partial Regex ForStatement();

    [GeneratedRegex(@"depth\s*<\s*\d")]
    private static partial Regex NumericDepthCap();

    private static string PersistenceRoot
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Omnichannel");

    private static Assembly Infrastructure
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly;

    [Fact]
    public void EscalationCandidate_CarriesAssignees_AndEscalateAsyncDoesNotReadConversations()
    {
        Assembly domain = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Domain").Assembly;
        Type candidate = domain.GetType("Nx.Domain.Omnichannel.Routing.EscalationCandidate", throwOnError: true)!;
        Assert.NotNull(candidate.GetProperty("AssigneeMemberIds", BindingFlags.Public | BindingFlags.Instance));

        string engine = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel", "Routing", "RoutingEngine.cs"));
        string body = Body(engine, "EscalateAsync");
        Assert.Contains("candidate.AssigneeMemberIds", body, StringComparison.Ordinal);
        Assert.DoesNotContain("GetConversationAsync", body, StringComparison.Ordinal);
        Assert.DoesNotContain("_conversations", body, StringComparison.Ordinal);

        string sql = Constant("RoutingSql", "ListEscalationCandidates");
        foreach (string required in new[] { "c.assignee_member_ids", "organization_id = $1", "c.state =", "cardinality(c.assignee_member_ids) > 0" })
        {
            Assert.Contains(required, sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ContactMerge_ResolvesInOneSetBasedStatement()
    {
        string source = File.ReadAllText(Path.Combine(PersistenceRoot, "PostgresInboxQueryStore.cs"));
        string body = Body(source, "TryMergeAsync");
        Assert.Equal(2, Regex.Count(body, Regex.Escape("ResolveManyAsync(")));
        Assert.DoesNotContain("ResolveAsync(", body, StringComparison.Ordinal);
        Assert.Contains("ReadProfileAsync(", body, StringComparison.Ordinal);

        Assembly domain = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Domain").Assembly;
        Type policy = domain.GetType("Nx.Domain.Omnichannel.Inbox.ContactMergeChainPolicy", throwOnError: true)!;
        object cap = policy.GetField("MaxHops")!.GetRawConstantValue()!;

        string sql = Constant("InboxQuerySql", "ResolveContacts");
        foreach (string required in new[] { "ANY($2::uuid[])", "organization_id = $1", "chain.start_id", "chain.depth < " + cap })
        {
            Assert.Contains(required, sql, StringComparison.Ordinal);
        }

        Assert.False(NumericDepthCap().IsMatch(File.ReadAllText(Path.Combine(PersistenceRoot, "InboxQuerySql.cs"))), "InboxQuerySql.cs must derive its cap from ContactMergeChainPolicy.MaxHops.");
    }

    [Fact]
    public void RoutingSql_HasNoPerSlotCycleInsert_AndRefillUsesOneStatement()
    {
        Type routingSql = Infrastructure.GetType("Nx.Infrastructure.Persistence.Omnichannel.RoutingSql", throwOnError: true)!;
        Assert.Null(routingSql.GetField("InsertCycleSlot", AllMembers));

        string insert = Constant("RoutingSql", "InsertCycleSlots");
        Assert.Contains("unnest(", insert, StringComparison.Ordinal);
        Assert.Contains("organization_id", insert, StringComparison.Ordinal);

        string body = Body(File.ReadAllText(Path.Combine(PersistenceRoot, "PostgresAutoAssignStore.cs")), "PickAsync");
        Assert.Contains("RoutingSql.InsertCycleSlots", body, StringComparison.Ordinal);
        Assert.False(PerSlotInsert().IsMatch(body), "PickAsync must not insert cycle slots one by one.");

        foreach (Match match in ForStatement().Matches(body))
        {
            int open = body.IndexOf('{', match.Index);
            int depth = 0;
            int end = open;
            for (; end < body.Length; end++)
            {
                depth += body[end] == '{' ? 1 : body[end] == '}' ? -1 : 0;
                if (depth == 0)
                {
                    break;
                }
            }

            Assert.DoesNotContain("ExecuteAsync(", body[open..end], StringComparison.Ordinal);
        }
    }

    private static string Constant(string type, string name)
    {
        Type owner = Infrastructure.GetType("Nx.Infrastructure.Persistence.Omnichannel." + type, throwOnError: true)!;
        FieldInfo field = owner.GetField(name, AllMembers) ?? throw new InvalidOperationException($"{type}.{name} not found.");
        return (string)field.GetRawConstantValue()!;
    }

    private static bool IsMemberStart(string line)
        => line.StartsWith("    public ", StringComparison.Ordinal)
            || line.StartsWith("    private ", StringComparison.Ordinal)
            || line.StartsWith("    internal ", StringComparison.Ordinal);

    private static string Body(string source, string method)
    {
        string[] lines = source.Split('\n');
        int start = Array.FindIndex(lines, l => IsMemberStart(l) && l.Contains(method + "(", StringComparison.Ordinal));
        if (start < 0)
        {
            throw new InvalidOperationException($"Method {method} not found.");
        }

        int end = Array.FindIndex(lines, start + 1, IsMemberStart);
        return string.Join('\n', end < 0 ? lines[start..] : lines[start..end]);
    }
}
