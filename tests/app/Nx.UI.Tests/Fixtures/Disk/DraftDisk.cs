// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;

namespace Nx.UI.Tests.Fixtures.Disk;

/// <summary>The local database of one account in a directory of its own, behind the drafts of a substituted session.</summary>
internal sealed class DraftDisk : IDisposable
{
    private readonly DirectoryInfo _directory;

    private DraftDisk(DirectoryInfo directory, DiskLocalWorkspaceStore store)
    {
        _directory = directory;
        this.Store = store;
    }

    public DiskLocalWorkspaceStore Store { get; }

    public static async Task<DraftDisk> OpenAsync()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("nx-drafts-");
        DiskLocalWorkspaceStore store = await DiskLocalWorkspaceStore
            .OpenAsync("0123456789abcdef", Path.Combine(directory.FullName, "store-1")).ConfigureAwait(true);
        return new DraftDisk(directory, store);
    }

    public void Back(IWorkspaceSession session)
    {
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.Store.LoadDraftsAsync());
        _ = session.SaveDraftAsync(Arg.Any<Guid>(), Arg.Any<RoomDraftState?>(), Arg.Any<CancellationToken>())
            .Returns(call => this.Store.SaveDraftAsync(call.ArgAt<Guid>(0), call.ArgAt<RoomDraftState?>(1)));
    }

    // The store is disposed by the caller, before this.
    public void Dispose() => _directory.Delete(true);
}
