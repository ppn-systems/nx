// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the set-based contact merge, the single-statement profile read and the single caller gate.</summary>
public sealed class OmnichannelContactAndGateStructureTests
{
    private const BindingFlags AllMembers = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static string PersistenceRoot
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Omnichannel");

    private static string OmnichannelRoot
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Omnichannel");

    private static Assembly Infrastructure
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Infrastructure").Assembly;

    [Fact]
    public void InboxQuerySql_HasNoPerSourceMoveOrLogStatements_AndNoDeadProfileStatements()
    {
        Type owner = Infrastructure.GetType("Nx.Infrastructure.Persistence.Omnichannel.InboxQuerySql", throwOnError: true)!;
        foreach (string removed in new[] { "MoveIdentitiesToSurvivor", "MoveConversationsToSurvivor", "InsertMergeLog", "GetContact", "ListContactConversationIds" })
        {
            Assert.Null(owner.GetField(removed, AllMembers));
        }

        string sql = Constant("InboxQuerySql", "MoveSourcesToSurvivor");
        foreach (string required in new[] { "unnest(", "organization_id = $1", "INSERT INTO omni_contact_merge_log", "omni_channel_identity", "omni_conversation" })
        {
            Assert.Contains(required, sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TryMergeAsync_MovesAndLogsInOneStatementForAllSources()
    {
        string source = File.ReadAllText(Path.Combine(PersistenceRoot, "PostgresInboxQueryStore.cs"));
        string body = Body(source, "TryMergeAsync");

        Assert.Equal(1, Count(body, "InboxQuerySql.MoveSourcesToSurvivor"));
        Assert.DoesNotContain("foreach (Guid sourceRoot", body, StringComparison.Ordinal);
        Assert.DoesNotContain("MoveAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InsertMergeLog", body, StringComparison.Ordinal);
        Assert.DoesNotContain("private static async Task<List<Guid>> MoveAsync", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadProfileAsync_IsOneStatement()
    {
        string source = File.ReadAllText(Path.Combine(PersistenceRoot, "PostgresInboxQueryStore.cs"));
        string body = Body(source, "ReadProfileAsync");

        Assert.Contains("InboxQuerySql.GetContactProfile", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ResolveAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ListContactConversationIds", body, StringComparison.Ordinal);
        Assert.DoesNotContain("InboxQuerySql.GetContact,", body, StringComparison.Ordinal);

        string update = Body(source, "UpdateContactAsync");
        Assert.Contains("ReadProfileAsync(", update, StringComparison.Ordinal);
        Assert.Contains("ResolveAsync(", update, StringComparison.Ordinal);
    }

    [Fact]
    public void CallerGate_HasOneImplementation()
    {
        string gate = Path.Combine("Tags", "ConversationAccess.cs");
        foreach (string file in Directory.EnumerateFiles(OmnichannelRoot, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(OmnichannelRoot, file);
            bool contains = File.ReadAllText(file).Contains("GetActiveCallerAsync(", StringComparison.Ordinal);
            Assert.Equal(string.Equals(relative, gate, StringComparison.Ordinal), contains);
        }

        foreach (string guard in new[] { "CallerAccessGuard.cs", Path.Combine("Routing", "RoutingAccessGuard.cs") })
        {
            string text = File.ReadAllText(Path.Combine(OmnichannelRoot, guard));
            Assert.Contains("ConversationAccess.GateAsync(", text, StringComparison.Ordinal);
            Assert.DoesNotContain("HasPermission(permission)", text, StringComparison.Ordinal);
        }
    }

    private static int Count(string text, string value)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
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
