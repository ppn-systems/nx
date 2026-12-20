// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for the storage delete queue and pending-upload sweep (shape only, no line counts).</summary>
public sealed class StorageQueueStructureTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    private static string SqlConstant(string name)
    {
        string source = Read("server", "Nx.Infrastructure", "Persistence", "StorageSql.cs");
        Match m = Regex.Match(source, @"const string " + name + @" = \$?""""""(.*?)""""""", RegexOptions.Singleline);
        Assert.True(m.Success, name + " not found");
        return m.Groups[1].Value;
    }

    private static string Body(string source, string method)
    {
        Match declaration = Regex.Match(source, @"Task(<.*>)?\s+" + method + @"\(");
        Assert.True(declaration.Success, method + " not found");
        int start = declaration.Index;
        int open = source.IndexOf('{', start);
        int depth = 0;
        for (int i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}' && --depth == 0)
            {
                return source[start..(i + 1)];
            }
        }

        throw new InvalidOperationException(method + " has no closing brace");
    }

    private static int Count(string text, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    [Fact]
    public void StorageObjectStorePort_HasNoMemberWithADefaultBody()
    {
        Assembly abstractions = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Abstractions").Assembly;
        Type port = abstractions.GetType("Nx.Abstractions.Storage.IStorageObjectStore", throwOnError: true)!;

        foreach (MethodInfo method in port.GetMethods())
        {
            Assert.True(method.IsAbstract, method.Name + " has a default body");
        }

        string[] old = ["CompleteObjectDeletionAsync", "RecordObjectDeletionFailureAsync", "DeleteExpiredPendingObjectAsync"];
        Assert.DoesNotContain(port.GetMethods(), m => old.Contains(m.Name));
    }

    [Fact]
    public void AbstractionsSource_NeverThrowsNotSupportedFromAPortDefault()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Abstractions");
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("NotSupportedException", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RetentionPurge_SettlesTheQueueInTwoStatements()
    {
        string source = Read("server", "Nx.Application", "Retention", "RetentionPurgeService.cs");
        string body = Body(source, "DeleteQueuedObjectsAsync");

        Assert.Equal(1, Count(body, "CompleteObjectDeletionsAsync("));
        Assert.Equal(1, Count(body, "RecordObjectDeletionFailuresAsync("));
        Assert.DoesNotContain("CompleteObjectDeletionAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("RecordObjectDeletionFailureAsync(", body, StringComparison.Ordinal);
        Assert.Contains("item.BlobShared", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Math.Pow", source, StringComparison.Ordinal);
        Assert.DoesNotContain("s_maxObjectBackoff", source, StringComparison.Ordinal);
        Assert.Contains("ObjectDeletionBackoff.Delay(", source, StringComparison.Ordinal);
    }

    [Fact]
    public void PendingSweeper_ClaimsInOneStatement()
    {
        string body = Body(Read("server", "Nx.Application", "Storage", "StoragePendingObjectSweeper.cs"), "SweepOrganizationAsync");

        Assert.Equal(1, Count(body, "DeleteExpiredPendingObjectsAsync("));
        Assert.DoesNotContain("DeleteExpiredPendingObjectAsync(", body, StringComparison.Ordinal);
        Assert.True(
            body.IndexOf("DeleteExpiredPendingObjectsAsync(", StringComparison.Ordinal) < body.IndexOf("_inspector.DeleteAsync(", StringComparison.Ordinal),
            "the claim must run before the blob delete");
    }

    [Fact]
    public void StorageSql_QueueStatements_AreSetBasedAndOrganizationScoped()
    {
        string complete = SqlConstant("CompleteObjectDeletions");
        string sweep = SqlConstant("DeleteExpiredPendingObjects");
        string failures = SqlConstant("RecordObjectDeletionFailures");

        foreach (string sql in new[] { complete, sweep })
        {
            Assert.Contains("organization_id = $1::uuid", sql, StringComparison.Ordinal);
            Assert.Contains("ANY($2::uuid[])", sql, StringComparison.Ordinal);
            Assert.Contains("RETURNING id", sql, StringComparison.Ordinal);
        }

        Assert.Contains("organization_id = $1::uuid", failures, StringComparison.Ordinal);
        Assert.Contains("unnest($2::uuid[], $3::timestamptz[])", failures, StringComparison.Ordinal);
        Assert.Contains("purge_attempts = s.purge_attempts + 1", failures, StringComparison.Ordinal);
        Assert.Contains("status = {StorageObjectStatusPendingDelete}", complete, StringComparison.Ordinal);
        Assert.Contains("status = {StorageObjectStatusPendingDelete}", failures, StringComparison.Ordinal);
        Assert.Contains("status = {StorageObjectStatusPending}", sweep, StringComparison.Ordinal);
        Assert.Contains("created_at < $3::timestamptz", sweep, StringComparison.Ordinal);

        string source = Read("server", "Nx.Infrastructure", "Persistence", "StorageSql.cs");
        foreach (string old in new[] { "CompleteObjectDeletion", "RecordObjectDeletionFailure", "DeleteExpiredPendingObject" })
        {
            Assert.DoesNotMatch(new Regex(@"\b" + old + @" ="), source);
        }
    }

    [Fact]
    public void ObjectDeletionBackoff_IsPureDomainPolicy()
    {
        string source = Read("server", "Nx.Domain", "Retention", "ObjectDeletionBackoff.cs");

        foreach (string forbidden in new[] { "Task", "async", "Nx.Abstractions", "Nx.Infrastructure", "TimeProvider" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
    }
}
