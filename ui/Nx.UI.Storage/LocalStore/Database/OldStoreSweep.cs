// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.IO;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>
/// Deletes the local data of earlier file formats: the SQLite files <c>workspace.db*</c> and the folders of a smaller
/// number than this app's store. The owner's one exception from "local data is never deleted": nothing of them is read
/// again. <c>db.key</c> and what begins with it is never touched.
/// </summary>
public static class OldStoreSweep
{
    private const string FolderPrefix = "store-";

    /// <summary>Goes through every account folder under <paramref name="scopesDirectory"/>; errors are left for the next start.</summary>
    public static void Run(string scopesDirectory)
    {
        int current = int.Parse(Core.Storage.ClientStoragePaths.StoreFolderName.AsSpan(FolderPrefix.Length), CultureInfo.InvariantCulture);
        foreach (string scope in List(() => Directory.GetDirectories(scopesDirectory)))
        {
            foreach (string path in List(() => Directory.GetFileSystemEntries(scope)))
            {
                if (IsOld(Path.GetFileName(path), current))
                {
                    TryDelete(path);
                }
            }
        }
    }

    // "workspace.db*", "store-<n>" and "store-<n>.<what>" with n below the current number.
    private static bool IsOld(string name, int current)
    {
        if (name.StartsWith("workspace.db", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!name.StartsWith(FolderPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        ReadOnlySpan<char> rest = name.AsSpan(FolderPrefix.Length);
        int dot = rest.IndexOf('.');
        return int.TryParse(dot < 0 ? rest : rest[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            && number < current;
    }

    private static string[] List(Func<string[]> list)
    {
        try
        {
            return list();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
            else
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The next start tries again.
        }
    }
}
