// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Structural guards for forwarding a stored attachment by cloning its object row (no line counts).</summary>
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
    public void Policy_IsPure()
    {
        string source = Read("server", "Nx.Domain", "Storage", "AttachmentForwardPolicy.cs");

        foreach (string forbidden in new[] { "Task", "async", "Nx.Abstractions", "Nx.Infrastructure", "TimeProvider" })
        {
            Assert.DoesNotContain(forbidden, source, StringComparison.Ordinal);
        }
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

    [Fact]
    public void RetentionPurge_BlobDeleteIsGuardedByBlobShared()
    {
        string source = Read("server", "Nx.Application", "Retention", "RetentionPurgeService.cs");

        Assert.Contains("item.BlobShared\n                    || await _inspector.DeleteAsync(", source.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void ForwardPath_IsNotTextOnlyAndServiceUsesPolicy()
    {
        string timeline = Read("ui", "Nx.UI.ViewModels", "Workspace", "WorkspaceViewModel.Timeline.cs");
        string resolver = Read("server", "Nx.Application", "Chat", "MessageAttachmentResolver.cs");

        Assert.DoesNotContain("sourceMessage.Attachment?.FileName ?? string.Empty", timeline, StringComparison.Ordinal);
        Assert.Contains("ForwardAttachmentMessageAsync", timeline, StringComparison.Ordinal);
        Assert.Contains("AttachmentForwardPolicy.Evaluate", resolver, StringComparison.Ordinal);
    }

    [Fact]
    public void Migration_0023_CreatesTheObjectKeyIndex()
    {
        string source = Read("server", "Nx.Infrastructure", "Migrations", "Scripts", "0023_storage_object_key_index.sql");

        Assert.Contains("CREATE INDEX IF NOT EXISTS", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SocketWorkspaceSession_HasNoForwardPartial()
    {
        string folder = Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell", "Services");

        Assert.Empty(Directory.GetFiles(folder, "SocketWorkspaceSession.Forward*.cs"));
        Assert.Contains(Directory.GetFiles(folder, "SocketWorkspaceSession*.cs"), static f => f.EndsWith("Management.cs", StringComparison.Ordinal));
    }
}
