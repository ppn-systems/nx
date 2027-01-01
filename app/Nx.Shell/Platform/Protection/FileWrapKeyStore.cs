// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using Nx.Shell.Platform.Protection.Abstractions.Abstractions;
using Nx.Socket.Sessions.Protection;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Platform.Protection;

/// <summary>
/// Documented fallback: the wrap key in an owner-only file (<c>secret-wrap.key</c> next to the vault), created exclusively under an
/// OS file lock. This is today's protection level, not an OS secure store; it exists so a headless Linux box without a Secret Service works.
/// The file is never deleted by this code.
/// </summary>
internal sealed class FileWrapKeyStore : IWrapKeyStore
{
    private const int KeyLength = 32;
    private const int LockAttempts = 200;
    private readonly string _path;

    /// <summary>Initializes a new <see cref="FileWrapKeyStore"/>.</summary>
    /// <param name="path">Key file path; defaults to <c>secret-wrap.key</c> beside the session vault.</param>
    public FileWrapKeyStore(string? path = null)
        => _path = path ?? Path.Combine(Path.GetDirectoryName(ClientStoragePaths.SessionVaultFilePath) ?? ".", "secret-wrap.key");

    /// <inheritdoc />
    public bool TryGetKey(out byte[]? key)
    {
        key = null;
        try
        {
            byte[] bytes = File.ReadAllBytes(_path);
            if (bytes.Length != KeyLength)
            {
                CryptographicOperations.ZeroMemory(bytes);
                throw new CryptographicException("The wrap key file has an unexpected length.");
            }

            key = bytes;
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SecretStoreUnavailableException("The wrap key file could not be read (" + ex.GetType().Name + ").", ex);
        }
    }

    /// <inheritdoc />
    public byte[] CreateKey()
    {
        string? directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(directory))
        {
            _ = Directory.CreateDirectory(directory);
        }

        string temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using FileStream creationLock = AcquireLock(_path + ".lock");
            if (this.TryGetKey(out byte[]? existing) && existing is not null)
            {
                return existing;
            }

            byte[] fresh = RandomNumberGenerator.GetBytes(KeyLength);
            FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (FileStream stream = new(temp, options))
            {
                stream.Write(fresh);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temp, _path, overwrite: false);
            return fresh;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new SecretStoreUnavailableException("The wrap key file could not be created (" + ex.GetType().Name + ").", ex);
        }
        finally
        {
            try
            {
                File.Delete(temp);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort; the temp name is unique and never reused.
            }
        }
    }

    /// <summary>Opens <paramref name="lockPath"/> exclusively (never deleted, released by the OS on process death), waiting while another process holds it.</summary>
    /// <param name="lockPath">The lock file path.</param>
    /// <returns>The held lock stream.</returns>
    internal static FileStream AcquireLock(string lockPath)
    {
        FileStreamOptions options = new() { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(lockPath, options);
            }
            catch (IOException) when (attempt < LockAttempts)
            {
                Thread.Sleep(25);
            }
        }
    }
}
