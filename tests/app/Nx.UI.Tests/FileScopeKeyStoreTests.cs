// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading.Tasks;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests;

public sealed class FileScopeKeyStoreTests : IDisposable
{
    private const string ScopeKey = "0123456789abcdef";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-keystore-" + Guid.NewGuid().ToString("N"));

    private string KeyFile => Path.Combine(this._root, ScopeKey, "db.key");

    public void Dispose()
    {
        if (Directory.Exists(this._root))
        {
            Directory.Delete(this._root, recursive: true);
        }
    }

    [Fact]
    public async Task Characterize_FirstCallCreates32ByteKey_SecondCallReturnsSame()
    {
        byte[] first = await new FileScopeKeyStore(this._root).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);
        byte[] second = await new FileScopeKeyStore(this._root).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Assert.Equal(32, first.Length);
        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Characterize_AbsentFile_IsCreatedAtScopeKeyDbKeyPath()
    {
        Assert.False(File.Exists(this.KeyFile));

        _ = await new FileScopeKeyStore(this._root).GetOrCreateDatabaseKeyAsync(ScopeKey).ConfigureAwait(true);

        Assert.True(File.Exists(this.KeyFile));
    }
}
