// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.IO.Compression;

namespace Nx.Install.Infrastructure.Storage;

/// <summary>Zip archive extractor enforcing Zip-Slip directory-escape protection.</summary>
internal static class ZipArchiveExtractor
{
    /// <summary>Extracts <paramref name="archivePath"/> into <paramref name="extractDir"/>.</summary>
    internal static void ExtractSafely(string archivePath, string extractDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(archivePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(extractDir);

        _ = Directory.CreateDirectory(extractDir);
        string extractRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(extractDir)) + Path.DirectorySeparatorChar;

        using ZipArchive archive = ZipFile.OpenRead(archivePath);
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string destinationPath = Path.GetFullPath(Path.Combine(extractDir, entry.FullName));
            if (!destinationPath.StartsWith(extractRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Archive entry '{entry.FullName}' escapes target directory.");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                _ = Directory.CreateDirectory(destinationPath);
                continue;
            }

            string? parentDir = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                _ = Directory.CreateDirectory(parentDir);
            }

            entry.ExtractToFile(destinationPath, overwrite: true);
        }
    }
}
