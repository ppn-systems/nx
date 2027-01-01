// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;

namespace Nx.Shell.Platform.Files;

/// <summary>Why a picked folder was refused as a whole.</summary>
internal enum FolderRejection
{
    /// <summary>More than <see cref="FilePickerLimits.MaxFolderFiles"/> files.</summary>
    TooManyFiles,

    /// <summary>The content, or the archive, is larger than <see cref="FilePickerLimits.MaxFileBytes"/>.</summary>
    TooLarge,
}

/// <summary>
/// Packs a picked folder into an in-memory <c>.zip</c>. The archive holds every file of the folder or nothing: a folder above a limit is refused.
/// Symbolic links and junctions are not followed, so nothing outside the folder is packed.
/// </summary>
internal sealed class FilePickerFolderArchiver
{
    private readonly ZipArchive _archive;
    private readonly MemoryStream _output;
    private int _files;
    private long _bytes;

    private FilePickerFolderArchiver(ZipArchive archive, MemoryStream output)
    {
        _archive = archive;
        _output = output;
    }

    /// <summary>Returns the archive bytes, or the reason the folder was refused.</summary>
    public static async Task<(byte[]? Data, FolderRejection? Rejection)> PackAsync(IStorageFolder root, CancellationToken ct)
    {
        using MemoryStream output = new();
        using (ZipArchive archive = new(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            FilePickerFolderArchiver archiver = new(archive, output);
            if (await archiver.AddAsync(root, string.Empty, ct).ConfigureAwait(false) is { } rejection)
            {
                return (null, rejection);
            }
        }

        // Entry headers and incompressible content can push the archive past the content size.
        return output.Length > FilePickerLimits.MaxFileBytes ? (null, FolderRejection.TooLarge) : (output.ToArray(), null);
    }

    private static bool IsLink(IStorageItem item)
    {
        // Content without a local path (mobile providers) has no links to resolve.
        if (item.TryGetLocalPath() is not { } path)
        {
            return false;
        }

        FileSystemInfo info = item is IStorageFolder ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget is not null;
    }

    /// <summary>Makes an item name one archive path segment: a separator or a dot segment in a provider's name must not move the entry.</summary>
    private static string ToSegment(string name)
    {
        string segment = name.Replace('/', '_').Replace('\\', '_');
        return segment is "" or "." or ".." ? "_" : segment;
    }

    /// <summary>Returns <paramref name="segment"/>, numbered if its folder already has it (ignoring case, as most extractors do).</summary>
    private static string ToUnique(string segment, HashSet<string> taken)
    {
        string candidate = segment;
        for (int index = 1; !taken.Add(candidate); index++)
        {
            candidate = $"{Path.GetFileNameWithoutExtension(segment)} ({index}){Path.GetExtension(segment)}";
        }

        return candidate;
    }

    private async Task<FolderRejection?> AddAsync(IStorageFolder folder, string prefix, CancellationToken ct)
    {
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
        await foreach (IStorageItem item in folder.GetItemsAsync().WithCancellation(ct).ConfigureAwait(false))
        {
            if (IsLink(item))
            {
                continue;
            }

            string entryPath = prefix + ToUnique(ToSegment(item.Name), taken);
            FolderRejection? rejection = item switch
            {
                IStorageFolder subFolder => await this.AddAsync(subFolder, entryPath + "/", ct).ConfigureAwait(false),
                IStorageFile file => await this.AddFileAsync(file, entryPath, ct).ConfigureAwait(false),
                _ => null,
            };
            if (rejection is not null)
            {
                return rejection;
            }
        }

        return null;
    }

    private async Task<FolderRejection?> AddFileAsync(IStorageFile file, string entryPath, CancellationToken ct)
    {
        if (++_files > FilePickerLimits.MaxFolderFiles)
        {
            return FolderRejection.TooManyFiles;
        }

        Stream source = await file.OpenReadAsync().ConfigureAwait(false);
        await using (source.ConfigureAwait(false))
        {
            Stream target = await _archive.CreateEntry(entryPath, CompressionLevel.Optimal).OpenAsync(ct).ConfigureAwait(false);
            await using (target.ConfigureAwait(false))
            {
                byte[] buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    _bytes += read;
                    if (_bytes > FilePickerLimits.MaxFileBytes || _output.Length > FilePickerLimits.MaxFileBytes)
                    {
                        return FolderRejection.TooLarge;
                    }

                    await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                }
            }
        }

        return null;
    }
}
