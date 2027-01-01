// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Nx.Shell.Platform.Protection.Abstractions.Abstractions;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// The wrap key as one Secret Service item (schema <c>com.ppnsystems.nx.SecretWrap</c>, attribute <c>purpose=wrap-key</c>) holding the base64 text of
/// the 32-byte key. An error from the service is transient and never read as "absent": a lookup that returns nothing also does so when the member
/// closes the unlock prompt, so only a search that unlocks nothing and finds nothing means that there is no key. The item is never deleted by
/// this code.
/// </summary>
internal sealed class LibsecretWrapKeyStore : IWrapKeyStore
{
    private const string Purpose = "wrap-key";
    private const int KeyLength = 32;
    private static readonly Lock s_create = new();

    private readonly Func<(byte[]? Text, bool Failed)> _lookup;
    private readonly Func<SecretItemSearch> _search;
    private readonly Func<byte[], bool> _store;
    private readonly string? _lockPath;

    /// <summary>Initializes a new <see cref="LibsecretWrapKeyStore"/> over libsecret.</summary>
    [SupportedOSPlatform("linux")]
    public LibsecretWrapKeyStore()
        : this(NativeLookup, NativeSearch, NativeStore, lockPath: null)
    {
    }

    /// <summary>Test seam: the calls of the Secret Service and the lock file.</summary>
    internal LibsecretWrapKeyStore(Func<(byte[]? Text, bool Failed)> lookup, Func<SecretItemSearch> search, Func<byte[], bool> store, string? lockPath)
    {
        _lookup = lookup;
        _search = search;
        _store = store;
        _lockPath = lockPath;
    }

    /// <inheritdoc />
    public bool TryGetKey(out byte[]? key)
    {
        key = null;
        (byte[]? text, bool failed) = Loaded(_lookup);
        if (failed)
        {
            throw new SecretStoreUnavailableException("The Secret Service lookup failed.");
        }

        if (text is null)
        {
            return Loaded(_search) == SecretItemSearch.Nothing
                ? false
                : throw new SecretStoreUnavailableException("The Secret Service did not give out its wrap key; it may be locked.");
        }

        byte[] decoded = new byte[KeyLength];
        try
        {
            if (!Convert.TryFromBase64String(Encoding.UTF8.GetString(text), decoded, out int written) || written != KeyLength)
            {
                throw new CryptographicException("The Secret Service wrap key is malformed.");
            }

            key = decoded;
            return true;
        }
        catch
        {
            CryptographicOperations.ZeroMemory(decoded);
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(text);
        }
    }

    /// <inheritdoc />
    public byte[] CreateKey()
    {
        lock (s_create)
        {
            // Cross-process: the Secret Service replaces an item with equal attributes, so create-if-absent runs under an OS file lock.
            string lockPath = _lockPath
                ?? Path.Combine(Path.GetDirectoryName(ClientStoragePaths.SessionVaultFilePath) ?? ".", "secret-wrap.create.lock");
            _ = Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(lockPath))!);
            using FileStream creationLock = FileWrapKeyStore.AcquireLock(lockPath);
            if (this.TryGetKey(out byte[]? existing) && existing is not null)
            {
                return existing;
            }

            byte[] fresh = RandomNumberGenerator.GetBytes(KeyLength);
            byte[] text = new byte[Base64Length];
            try
            {
                char[] chars = new char[Base64Length];
                try
                {
                    _ = Convert.TryToBase64Chars(fresh, chars, out int count);
                    _ = Encoding.UTF8.GetBytes(chars.AsSpan(0, count), text);
                }
                finally
                {
                    Array.Clear(chars);
                }

                // The lookup and search above came right before this: a store replaces an item with equal attributes.
                if (!Loaded(() => _store(text)))
                {
                    throw new SecretStoreUnavailableException("The Secret Service store failed.");
                }

                // Read back and adopt whatever the store now holds, so a peer that bypassed the lock can never leave two different keys in use.
                if (this.TryGetKey(out byte[]? stored) && stored is not null)
                {
                    CryptographicOperations.ZeroMemory(fresh);
                    return stored;
                }

                return fresh;
            }
            catch
            {
                CryptographicOperations.ZeroMemory(fresh);
                throw;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(text);
            }
        }
    }

    private static T Loaded<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new SecretStoreUnavailableException("libsecret could not be loaded.", ex);
        }
    }

    [SupportedOSPlatform("linux")]
    private static (byte[]? Text, bool Failed) NativeLookup()
    {
        byte[]? text = LibsecretNative.Lookup(Purpose, out bool failed);
        return (text, failed);
    }

    [SupportedOSPlatform("linux")]
    private static SecretItemSearch NativeSearch() => LibsecretNative.Search(Purpose);

    [SupportedOSPlatform("linux")]
    private static bool NativeStore(byte[] text) => LibsecretNative.Store(Purpose, ClientBrand.DisplayName + " secret wrap key", text);

    private static int Base64Length => (KeyLength + 2) / 3 * 4;
}
