// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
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
}
