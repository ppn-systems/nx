// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Storage.LocalStore.Database;
using Xunit;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>The sweep of earlier formats: it deletes their files in every account folder, and nothing else.</summary>
public sealed class StoreSweepTests : IDisposable
{
    private static readonly string[] s_old =
    [
        "workspace.db", "workspace.db-wal", "workspace.db-shm", "workspace.db.damaged", "workspace.db.new",
        "workspace.db.unreadable-7", "workspace.db.unreadable-7-wal", "workspace.db.lost-key", "workspace.db-wal.lost-key",
    ];

    private static readonly string[] s_oldFolders = ["store-0", "store-0.damaged", "store-0.unreadable"];

    private static readonly string[] s_kept = ["db.key", "db.key.lost-key", "db.key.unreadable-1", "push-device-id"];

    private static readonly string[] s_keptFolders = ["store-1.unreadable", "store-2", "media-of-something"];

    private readonly StoreFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task OldFilesGo_InEveryAccount_SignedInOrOut_AndTheKeyStays()
    {
        string signedIn = this.Seed("0123456789abcdef");
        string signedOut = this.Seed("fedcba9876543210");
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore
            .OpenAsync(StoreFolder.Scope, Path.Combine(signedIn, "store-1"), databaseKey: StoreFolder.Key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            await StoreFolder.FillAsync(store, 3).ConfigureAwait(true);

            OldStoreSweep.Run(_folder.Root);

            await StoreFolder.AssertDraftAndUnsentAsync(store).ConfigureAwait(true);
        }

        Assert.Equal(s_kept.Concat(s_keptFolders).Append("store-1").Order(StringComparer.Ordinal), Names(signedIn));
        Assert.Equal(s_kept.Concat(s_keptFolders).Order(StringComparer.Ordinal), Names(signedOut));
    }

    // On Windows the held file cannot be deleted; elsewhere it can. The rest goes either way.
    [Fact]
    public void AFileThatCannotBeDeleted_DoesNotStopTheRest()
    {
        string scope = this.Seed("0123456789abcdef");
        using (FileStream held = new(Path.Combine(scope, "workspace.db"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            OldStoreSweep.Run(_folder.Root);

            Assert.Equal(OperatingSystem.IsWindows(), File.Exists(held.Name));
            Assert.False(File.Exists(Path.Combine(scope, "workspace.db-wal")));
            Assert.False(Directory.Exists(Path.Combine(scope, "store-0")));
        }

        OldStoreSweep.Run(_folder.Root);

        Assert.False(File.Exists(Path.Combine(scope, "workspace.db")));
    }

    [Fact]
    public void WithoutAnyAccount_NothingHappens()
    {
        OldStoreSweep.Run(Path.Combine(_folder.Root, "no-such-folder"));

        Assert.False(Directory.Exists(Path.Combine(_folder.Root, "no-such-folder")));
    }

    private static string[] Names(string scope)
        => [.. Directory.GetFileSystemEntries(scope).Select(static p => Path.GetFileName(p)).Order(StringComparer.Ordinal)];

    private string Seed(string scopeKey)
    {
        string scope = Path.Combine(_folder.Root, scopeKey);
        _ = Directory.CreateDirectory(scope);
        foreach (string file in s_old.Concat(s_kept))
        {
            File.WriteAllText(Path.Combine(scope, file), "x");
        }

        foreach (string folder in s_oldFolders.Concat(s_keptFolders))
        {
            _ = Directory.CreateDirectory(Path.Combine(scope, folder));
            File.WriteAllText(Path.Combine(scope, folder, "file"), "x");
        }

        return scope;
    }
}
