// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;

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

/// <summary>Moves and removes the folders of an installation.</summary>
internal static class DirectorySwapper
{
    /// <summary>
    /// Moves every entry of <paramref name="source"/> into <paramref name="target"/>, both on one volume. Files move one by
    /// one where they are, so that a running program moves too.
    /// </summary>
    internal static void MoveContents(string source, string target)
    {
        _ = Directory.CreateDirectory(target);
        if (!Directory.Exists(source))
        {
            return;
        }

        foreach (string entry in Directory.GetFileSystemEntries(source))
        {
            string destination = Path.Combine(target, Path.GetFileName(entry));
            IoRetry.Run(() =>
            {
                if (Directory.Exists(entry))
                {
                    Directory.Move(entry, destination);
                }
                else
                {
                    File.Move(entry, destination, overwrite: true);
                }
            });
        }
    }

    /// <summary>Deletes a file or a folder; what is still in use is handed to <paramref name="deleteOnReboot"/>.</summary>
    internal static void Delete(string path, Action<string> deleteOnReboot)
    {
        try
        {
            IoRetry.Run(() =>
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, recursive: true);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DeleteEntryByEntry(path, deleteOnReboot);
        }
    }

    /// <summary>
    /// Deletes what can be deleted under a folder that would not go whole. A junction or a symbolic link is never
    /// entered: this runs elevated in folders the user can write, and what a link points to is not the installation's.
    /// </summary>
    internal static void DeleteEntryByEntry(string path, Action<string> deleteOnReboot)
    {
        DirectoryInfo folder = new(path);
        if (folder.Exists && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            foreach (string entry in Directory.GetFileSystemEntries(path))
            {
                Delete(entry, deleteOnReboot);
            }
        }

        deleteOnReboot(path);
    }
}
