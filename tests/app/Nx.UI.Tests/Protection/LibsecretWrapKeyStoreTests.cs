// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text;
using Nx.Shell.Platform.Protection;
using Nx.Socket.Sessions.Protection;
using Xunit;

namespace Nx.UI.Tests.Protection;

/// <summary>
/// When the Secret Service holds no wrap key, decided without a keyring. A lookup returns nothing without an error also when the member closes the
/// unlock prompt, so it never decides alone.
/// </summary>
public sealed class LibsecretWrapKeyStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nx-libsecret-" + Guid.NewGuid().ToString("N"));
    private byte[]? _item;
    private int _stores;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void AnItemThatIsThereButNotGivenOut_IsUnavailable_AndNeverReplaced()
    {
        LibsecretWrapKeyStore store = this.Store(failed: false, SecretItemSearch.Found);

        _ = Assert.Throws<SecretStoreUnavailableException>(() => store.TryGetKey(out _));
        _ = Assert.Throws<SecretStoreUnavailableException>(store.CreateKey);
        Assert.Equal(0, _stores);
    }

    [Theory]
    [InlineData(false, (int)SecretItemSearch.Failed)]
    [InlineData(true, (int)SecretItemSearch.Nothing)]
    public void AnError_IsUnavailable(bool lookupFailed, int search)
    {
        LibsecretWrapKeyStore store = this.Store(lookupFailed, (SecretItemSearch)search);

        _ = Assert.Throws<SecretStoreUnavailableException>(() => store.TryGetKey(out _));
        _ = Assert.Throws<SecretStoreUnavailableException>(store.CreateKey);
        Assert.Equal(0, _stores);
    }

    [Fact]
    public void ASearchThatCannotRun_IsUnavailable()
    {
        LibsecretWrapKeyStore store = new(
            static () => (null, false),
            static () => throw new EntryPointNotFoundException(),
            static _ => true,
            Path.Combine(_root, "create.lock"));

        _ = Assert.Throws<SecretStoreUnavailableException>(() => store.TryGetKey(out _));
    }

    [Fact]
    public void OnlyASearchThatFindsNothing_MeansNoKey_SoOneIsMade()
    {
        LibsecretWrapKeyStore store = this.Store(failed: false, SecretItemSearch.Nothing);
        Assert.False(store.TryGetKey(out _));

        byte[] made = store.CreateKey();

        Assert.Equal(1, _stores);
        Assert.True(store.TryGetKey(out byte[]? held));
        Assert.Equal(made, held);
    }

    private LibsecretWrapKeyStore Store(bool failed, SecretItemSearch search)
        => new(
            () => (_item is null ? null : Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(_item)), failed),
            () => search,
            text =>
            {
                _stores++;
                _item = (byte[])text.Clone();
                return true;
            },
            Path.Combine(_root, "create.lock"));
}
