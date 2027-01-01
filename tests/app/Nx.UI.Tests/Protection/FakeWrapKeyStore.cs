// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Security.Cryptography;
using Nx.Shell.Platform.Protection.Abstractions.Abstractions;
using Nx.Socket.Sessions.Protection;

namespace Nx.UI.Tests.Protection;

/// <summary>In-memory <see cref="IWrapKeyStore"/> that counts creations and can simulate an unreachable store.</summary>
internal sealed class FakeWrapKeyStore : IWrapKeyStore
{
    private byte[]? _key;

    /// <summary>Gets or sets a value indicating whether every call throws <see cref="SecretStoreUnavailableException"/>.</summary>
    public bool Unavailable { get; set; }

    /// <summary>Gets or sets a value indicating whether the store answers reads but cannot make a key.</summary>
    public bool CannotCreate { get; set; }

    /// <summary>Gets how many keys were created.</summary>
    public int CreateCount { get; private set; }

    /// <summary>Gets a value indicating whether a key is held.</summary>
    public bool HasKey => _key is not null;

    /// <summary>Loses the key, as a store does that was reset.</summary>
    public void Forget() => _key = null;

    /// <summary>Holds <paramref name="key"/> as if it had been created earlier.</summary>
    /// <param name="key">The 32-byte key.</param>
    public void Seed(byte[] key) => _key = (byte[])key.Clone();

    /// <inheritdoc />
    public bool TryGetKey(out byte[]? key)
    {
        if (this.Unavailable)
        {
            throw new SecretStoreUnavailableException("fake store unavailable");
        }

        key = _key is null ? null : (byte[])_key.Clone();
        return _key is not null;
    }

    /// <inheritdoc />
    public byte[] CreateKey()
    {
        if (this.Unavailable || this.CannotCreate)
        {
            throw new SecretStoreUnavailableException("fake store unavailable");
        }

        this.CreateCount++;
        _key = RandomNumberGenerator.GetBytes(32);
        return (byte[])_key.Clone();
    }
}
