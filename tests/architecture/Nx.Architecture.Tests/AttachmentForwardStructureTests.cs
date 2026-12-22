// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards that the SQL behind attachment forwarding stays organization-scoped and reference-aware.</summary>
public sealed class AttachmentForwardStructureTests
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
    public void Sql_CloneAndPendingDeletion_AreOrganizationScopedAndReferenceAware()
    {
        string clone = SqlConstant("CloneCommittedObject");
        string list = SqlConstant("ListObjectsPendingDeletion");

        Assert.Contains("organization_id", clone, StringComparison.Ordinal);
        Assert.Contains("status =", clone, StringComparison.Ordinal);
        Assert.Contains("purpose =", clone, StringComparison.Ordinal);
        Assert.Contains("organization_id", list, StringComparison.Ordinal);
        Assert.Contains("blob_shared", list, StringComparison.Ordinal);
        Assert.Contains("object_key", list, StringComparison.Ordinal);
    }
}
