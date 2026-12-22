// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Locks the split of the local workspace store: threading and database opening live outside the query class.
/// File-based on purpose: the architecture project does not reference the UI projects.
/// </summary>
public sealed class LocalStoreResponsibilityStructureTests
{
    private const string Folder = "ui/Nx.UI.Storage/LocalStore/";

    [Fact]
    public void SqliteStore_DelegatesThreadingAndOpening()
    {
        string store = Read("SqliteLocalWorkspaceStore.cs");
        Assert.DoesNotContain("new Thread(", store, StringComparison.Ordinal);
        Assert.DoesNotContain("Channel.CreateUnbounded", store, StringComparison.Ordinal);
        Assert.DoesNotContain("PRAGMA hexkey", store, StringComparison.Ordinal);
        Assert.DoesNotContain("PRAGMA hexrekey", store, StringComparison.Ordinal);

        string queue = Read("LocalStoreWorkQueue.cs")
            .Replace("nameof(SqliteLocalWorkspaceStore)", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("Sqlite", queue, StringComparison.Ordinal);

        string opener = Read("LocalStoreDatabaseOpener.cs");
        Assert.DoesNotContain("INSERT INTO", opener, StringComparison.Ordinal);
        Assert.DoesNotContain("LocalStoreMigrator", opener, StringComparison.Ordinal);
    }

    private static string Read(string fileName) =>
        File.ReadAllText(Path.Combine(RepositoryLayout.Root, Folder + fileName));
}
