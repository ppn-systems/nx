// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Nx.UI.Core.Messages;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.LocalStore.Files;

/// <summary>
/// <c>store-1.zip</c> was written by the package version that first made <c>store-1</c>, with an invented key and invented
/// rows. A later package that cannot read today's files fails here: the folder number must then change.
/// </summary>
public sealed class StoreFixtureTests : IDisposable
{
    private readonly StoreFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task AStoreWrittenByTheFirstVersionOfThisFormat_OpensAndReads()
    {
        _ = Directory.CreateDirectory(_folder.Path_);
        using (Stream zip = typeof(StoreFixtureTests).Assembly.GetManifestResourceStream("store-1.zip")!)
        {
            await ZipFile.ExtractToDirectoryAsync(zip, _folder.Path_).ConfigureAwait(true);
        }

        DiskLocalWorkspaceStore store = await _folder.OpenAsync(StoreFolder.Key).ConfigureAwait(true);
        await using (store.ConfigureAwait(true))
        {
            Assert.Equal("Invented room", Assert.Single(await store.LoadRoomsAsync().ConfigureAwait(true)).Title);
            IReadOnlyList<ChatMessageItem> messages = await store.LoadMessagesAsync(StoreFolder.Room, 2000).ConfigureAwait(true);
            Assert.Equal(1101, messages.Count);
            Assert.Equal("m1", messages[0].Body);
            Assert.Equal("after the image", messages[^1].Body);
            await StoreFolder.AssertDraftAndUnsentAsync(store).ConfigureAwait(true);
        }

        Assert.Equal(["store-1"], _folder.Entries());
    }
}
