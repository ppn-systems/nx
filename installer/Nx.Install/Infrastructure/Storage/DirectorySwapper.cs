// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Security.Cryptography;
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
    internal static void MoveContents(string source, string target, Action<string>? moving = null)
    {
        _ = Directory.CreateDirectory(target);
        if (!Directory.Exists(source))
        {
            return;
        }

        foreach (string entry in Directory.GetFileSystemEntries(source))
        {
            string destination = Path.Combine(target, Path.GetFileName(entry));
            moving?.Invoke(entry);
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

    /// <summary>Copies every entry of <paramref name="source"/> into <paramref name="target"/>.</summary>
    internal static void CopyContents(string source, string target)
    {
        _ = Directory.CreateDirectory(target);
        if (!Directory.Exists(source))
        {
            return;
        }

        foreach (string folder in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            _ = Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, folder)));
        }

        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string destination = Path.Combine(target, Path.GetRelativePath(source, file));
            IoRetry.Run(() => File.Copy(file, destination, overwrite: true));

            // On the disk before anything relies on it: a power loss must not leave an empty copy that looks whole.
            using FileStream written = new(destination, FileMode.Open, FileAccess.Write);
            written.Flush(flushToDisk: true);
        }
    }

    /// <summary>
    /// Makes <paramref name="target"/> what <paramref name="backup"/> is, copying, so that the backup stays whole
    /// whatever happens. A file that is already right is left alone, even when it is held open; another one steps aside
    /// into <paramref name="aside"/> first, which a running program allows. Returns <see langword="false"/> when any file
    /// of the backup is not back.
    /// </summary>
    internal static bool TryRestore(string backup, string target, string aside)
    {
        // Without a copy there is nothing to make the folder like, and nothing in it may go.
        if (!Directory.Exists(backup))
        {
            return false;
        }

        bool whole = true;
        try
        {
            _ = Directory.CreateDirectory(target);
            _ = Directory.CreateDirectory(aside);
            foreach (string file in Directory.GetFiles(target, "*", SearchOption.AllDirectories))
            {
                if (!File.Exists(Path.Combine(backup, Path.GetRelativePath(target, file))))
                {
                    Delete(file, static _ => { });
                }
            }

            // Deepest first; only the new, emptied ones.
            string[] folders = Directory.GetDirectories(target, "*", SearchOption.AllDirectories);
            Array.Sort(folders, static (left, right) => right.Length.CompareTo(left.Length));
            foreach (string folder in folders)
            {
                if (!Directory.Exists(Path.Combine(backup, Path.GetRelativePath(target, folder)))
                    && Directory.GetFileSystemEntries(folder).Length == 0)
                {
                    Delete(folder, static _ => { });
                }
            }

            foreach (string folder in Directory.GetDirectories(backup, "*", SearchOption.AllDirectories))
            {
                _ = Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(backup, folder)));
            }

            foreach (string file in Directory.GetFiles(backup, "*", SearchOption.AllDirectories))
            {
                whole &= TryPutBack(file, Path.Combine(target, Path.GetRelativePath(backup, file)), aside);
            }

            if (Directory.GetFileSystemEntries(target).Length == 0 && Directory.GetFileSystemEntries(backup).Length == 0)
            {
                Directory.Delete(target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return whole;
    }

    private static bool TryPutBack(string copy, string destination, string aside)
    {
        try
        {
            if (File.Exists(destination))
            {
                if (Same(copy, destination))
                {
                    return true;
                }

                try
                {
                    File.Move(destination, Path.Combine(aside, Guid.NewGuid().ToString("N")));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Overwritten in place instead.
                }
            }

            IoRetry.Run(() => File.Copy(copy, destination, overwrite: true));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Same(string left, string right)
    {
        using FileStream first = File.OpenRead(left);
        using FileStream second = File.OpenRead(right);
        return first.Length == second.Length
            && SHA256.HashData(first).AsSpan().SequenceEqual(SHA256.HashData(second));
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
