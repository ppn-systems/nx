// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using Nx.Install.Abstractions;
using Nx.Install.Domain;

namespace Nx.Install.Infrastructure.Storage;

/// <summary>Retries transient filesystem lock errors with exponential backoff.</summary>
internal static class IoRetry
{
    internal static void Run(Action action, int maxAttempts = 5)
    {
        int delayMs = 80;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts && (ex is IOException or UnauthorizedAccessException))
            {
                Thread.Sleep(delayMs);
                delayMs *= 2;
            }
        }
    }
}

/// <summary>Filesystem implementation of <see cref="IAtomicDirectorySwapper"/>.</summary>
public sealed class FileSystemDirectorySwapper : IAtomicDirectorySwapper
{
    /// <inheritdoc />
    public void MoveCurrentFilesToBackup(string installDir, string backupDir)
    {
        IoRetry.Run(() =>
        {
            string stagingDir = Path.GetFullPath(InstallLayoutPolicy.GetStagingDirectory(installDir));
            string extractDir = Path.GetFullPath(InstallLayoutPolicy.GetExtractDirectory(installDir));
            string fullBackupDir = Path.GetFullPath(backupDir);
            string? currentProcessPath = Environment.ProcessPath is { Length: > 0 } p ? Path.GetFullPath(p) : null;

            foreach (string entry in Directory.GetFileSystemEntries(installDir))
            {
                string fullEntry = Path.GetFullPath(entry);
                if (string.Equals(fullEntry, stagingDir, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fullEntry, extractDir, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fullEntry, fullBackupDir, StringComparison.OrdinalIgnoreCase)
                    || (currentProcessPath is not null && string.Equals(fullEntry, currentProcessPath, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                string name = Path.GetFileName(entry);
                string dest = Path.Combine(backupDir, name);
                if (Directory.Exists(entry))
                {
                    Directory.Move(entry, dest);
                }
                else
                {
                    File.Move(entry, dest, overwrite: true);
                }
            }
        });
    }

    /// <inheritdoc />
    public void CommitExtractedFiles(string extractDir, string installDir)
    {
        IoRetry.Run(() =>
        {
            foreach (string entry in Directory.GetFileSystemEntries(extractDir))
            {
                string name = Path.GetFileName(entry);
                string dest = Path.Combine(installDir, name);
                if (Directory.Exists(entry))
                {
                    if (Directory.Exists(dest))
                    {
                        Directory.Delete(dest, recursive: true);
                    }

                    Directory.Move(entry, dest);
                }
                else
                {
                    File.Move(entry, dest, overwrite: true);
                }
            }
        });
    }

    /// <inheritdoc />
    public void RollbackFromBackup(string installDir, string backupDir)
    {
        IoRetry.Run(() =>
        {
            if (!Directory.Exists(backupDir))
            {
                return;
            }

            string stagingDir = Path.GetFullPath(InstallLayoutPolicy.GetStagingDirectory(installDir));
            string extractDir = Path.GetFullPath(InstallLayoutPolicy.GetExtractDirectory(installDir));
            string fullBackupDir = Path.GetFullPath(backupDir);
            string? currentProcessPath = Environment.ProcessPath is { Length: > 0 } p ? Path.GetFullPath(p) : null;

            foreach (string entry in Directory.GetFileSystemEntries(installDir))
            {
                string fullEntry = Path.GetFullPath(entry);
                if (string.Equals(fullEntry, stagingDir, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fullEntry, extractDir, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fullEntry, fullBackupDir, StringComparison.OrdinalIgnoreCase)
                    || (currentProcessPath is not null && string.Equals(fullEntry, currentProcessPath, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (Directory.Exists(entry))
                {
                    this.TryDeleteDirectory(entry);
                }
                else
                {
                    this.TryDeleteFile(entry);
                }
            }

            foreach (string entry in Directory.GetFileSystemEntries(backupDir))
            {
                string name = Path.GetFileName(entry);
                string dest = Path.Combine(installDir, name);
                if (Directory.Exists(entry))
                {
                    Directory.Move(entry, dest);
                }
                else
                {
                    File.Move(entry, dest, overwrite: true);
                }
            }

            this.TryDeleteDirectory(backupDir);
        });
    }

    /// <inheritdoc />
    public string CopySelfInstaller(string installDir, string installerFileName)
    {
        string targetPath = Path.Combine(installDir, installerFileName);
        string? currentPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(currentPath)
            && File.Exists(currentPath)
            && !string.Equals(Path.GetFullPath(currentPath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(currentPath, targetPath, overwrite: true);
        }

        return targetPath;
    }

    /// <inheritdoc />
    public void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <inheritdoc />
    public void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
