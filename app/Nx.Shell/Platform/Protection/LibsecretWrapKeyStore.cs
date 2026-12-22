// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Nx.Shell.Platform.Protection.Abstractions;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// The wrap key as one Secret Service item (schema <c>com.ppnsystems.nx.SecretWrap</c>, attribute <c>purpose=wrap-key</c>) holding the base64 text of
/// the 32-byte key. An error from the service is transient and never read as "absent". The item is never deleted by this code.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class LibsecretWrapKeyStore : IWrapKeyStore
{
    private const string Purpose = "wrap-key";
    private const int KeyLength = 32;
    private static readonly Lock s_create = new();

    /// <inheritdoc />
    public bool TryGetKey(out byte[]? key)
    {
        key = null;
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException();
        }

        byte[]? text;
        bool failed;
        try
        {
            text = LibsecretNative.Lookup(Purpose, out failed);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new SecretStoreUnavailableException("libsecret could not be loaded.", ex);
        }

        if (failed)
        {
            throw new SecretStoreUnavailableException("The Secret Service lookup failed.");
        }

        if (text is null)
        {
            return false;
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
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException();
        }

        lock (s_create)
        {
            // Cross-process: the Secret Service replaces an item with equal attributes, so create-if-absent runs under an OS file lock.
            string lockPath = Path.Combine(Path.GetDirectoryName(ClientStoragePaths.SessionVaultFilePath) ?? ".", "secret-wrap.create.lock");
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

                if (!LibsecretNative.Store(Purpose, "Nx secret wrap key", text))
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

    private static int Base64Length => (KeyLength + 2) / 3 * 4;
}
