// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.Shell.Platform;

/// <summary>
/// Avalonia <see cref="IStorageProvider"/> implementation of <see cref="IFilePickerService"/>.
/// </summary>
public sealed class DesktopFilePickerService : IFilePickerService
{
    private static readonly FilePickerFileType s_imageFileType = new("Images")
    {
        Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"],
        MimeTypes = ["image/png", "image/jpeg", "image/webp", "image/bmp"],
    };

    private readonly Func<TopLevel?> _topLevelProvider;
    private readonly Action<string>? _onFileRejected;
    private readonly Func<string> _tooLargeMessage;

    /// <summary>Initializes a new <see cref="DesktopFilePickerService"/>.</summary>
    /// <param name="topLevelProvider">Resolves the window that hosts the storage provider.</param>
    /// <param name="onFileRejected">Receives the localized "file too large" message when a pick is rejected before it is read.</param>
    /// <param name="tooLargeMessage">Supplies the localized <c>AttachmentTooLarge</c> text.</param>
    public DesktopFilePickerService(Func<TopLevel?> topLevelProvider, Action<string>? onFileRejected = null, Func<string>? tooLargeMessage = null)
    {
        ArgumentNullException.ThrowIfNull(topLevelProvider);
        _topLevelProvider = topLevelProvider;
        _onFileRejected = onFileRejected;
        _tooLargeMessage = tooLargeMessage ?? (() => string.Empty);
    }

    /// <inheritdoc />
    public async Task<PickedMediaFile?> PickImageAsync(CancellationToken ct = default)
    {
        IReadOnlyList<PickedMediaFile> picked = await this.PickImagesCoreAsync(allowMultiple: false, ct).ConfigureAwait(true);
        return picked.Count > 0 ? picked[0] : null;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PickedMediaFile>> PickImagesAsync(CancellationToken ct = default)
        => this.PickImagesCoreAsync(allowMultiple: true, ct);

    /// <inheritdoc />
    public async Task<PickedMediaFile?> PickAttachmentFileAsync(CancellationToken ct = default)
    {
        IReadOnlyList<PickedMediaFile> picked = await this.PickAttachmentFilesCoreAsync(allowMultiple: false, ct).ConfigureAwait(true);
        return picked.Count > 0 ? picked[0] : null;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesAsync(CancellationToken ct = default)
        => this.PickAttachmentFilesCoreAsync(allowMultiple: true, ct);

    /// <inheritdoc />
    public async Task<PickedMediaFile?> PickFolderAsZipAsync(CancellationToken ct = default)
    {
        TopLevel? topLevel = _topLevelProvider();
        if (topLevel?.StorageProvider is not { } storage || !storage.CanPickFolder)
        {
            return null;
        }

        IReadOnlyList<IStorageFolder> folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
        }).ConfigureAwait(true);

        if (folders.Count == 0)
        {
            return null;
        }

        IStorageFolder rootFolder = folders[0];
        using MemoryStream zipStream = new();
        using (ZipArchive archive = new(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            int fileCount = 0;
            long totalBytes = 0;
            await AddFolderEntriesAsync(rootFolder, string.Empty, archive, () => fileCount, v => fileCount = v, () => totalBytes, v => totalBytes = v, ct)
                .ConfigureAwait(true);
        }

        string safeName = string.IsNullOrWhiteSpace(rootFolder.Name) ? "folder" : rootFolder.Name;
        return new PickedMediaFile
        {
            FileName = safeName + ".zip",
            ContentType = "application/zip",
            Data = zipStream.ToArray(),
        };
    }

    private async Task<IReadOnlyList<PickedMediaFile>> PickImagesCoreAsync(bool allowMultiple, CancellationToken ct)
    {
        TopLevel? topLevel = _topLevelProvider();
        if (topLevel?.StorageProvider is not { } storage)
        {
            return [];
        }

        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = allowMultiple,
            FileTypeFilter = [s_imageFileType],
        }).ConfigureAwait(true);

        return await ReadMultipleStorageFilesAsync(files, isImage: true, _onFileRejected, _tooLargeMessage(), ct).ConfigureAwait(true);
    }

    private async Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesCoreAsync(bool allowMultiple, CancellationToken ct)
    {
        TopLevel? topLevel = _topLevelProvider();
        if (topLevel?.StorageProvider is not { } storage)
        {
            return [];
        }

        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = allowMultiple,
        }).ConfigureAwait(true);

        return await ReadMultipleStorageFilesAsync(files, isImage: false, _onFileRejected, _tooLargeMessage(), ct).ConfigureAwait(true);
    }

    /// <summary>
    /// Reads the picked files, skipping (and reporting through <paramref name="onRejected"/>) any file whose size property exceeds
    /// <see cref="ChatAttachmentPreview.MaxChatAttachmentBytes"/> BEFORE the file is opened or read into memory. The server stays the authority on the cap.
    /// </summary>
    internal static async Task<IReadOnlyList<PickedMediaFile>> ReadMultipleStorageFilesAsync(
        IReadOnlyList<IStorageFile> files,
        bool isImage,
        Action<string>? onRejected,
        string tooLargeMessage,
        CancellationToken ct)
    {
        if (files.Count == 0)
        {
            return [];
        }

        List<PickedMediaFile> result = new(files.Count);
        for (int i = 0; i < files.Count; i++)
        {
            StorageItemProperties? properties = await files[i].GetBasicPropertiesAsync().ConfigureAwait(false);
            if (properties?.Size is { } size && size > ChatAttachmentPreview.MaxChatAttachmentBytes)
            {
                onRejected?.Invoke(tooLargeMessage);
                continue;
            }

            PickedMediaFile? read = await ReadStorageFileAsync(files[i], isImage, ct).ConfigureAwait(false);
            if (read is not null)
            {
                result.Add(read);
            }
        }

        return result;
    }

    private static async Task AddFolderEntriesAsync(
        IStorageFolder folder,
        string prefix,
        ZipArchive archive,
        Func<int> getCount,
        Action<int> setCount,
        Func<long> getBytes,
        Action<long> setBytes,
        CancellationToken ct)
    {
        const int maxFiles = 200;
        const long maxTotalBytes = 50L * 1024L * 1024L;

        await foreach (IStorageItem item in folder.GetItemsAsync().WithCancellation(ct).ConfigureAwait(false))
        {
            if (getCount() >= maxFiles || getBytes() >= maxTotalBytes)
            {
                break;
            }

            string entryPath = string.IsNullOrEmpty(prefix) ? item.Name : prefix + "/" + item.Name;
            if (item is IStorageFolder subFolder)
            {
                await AddFolderEntriesAsync(subFolder, entryPath, archive, getCount, setCount, getBytes, setBytes, ct)
                    .ConfigureAwait(false);
            }
            else if (item is IStorageFile subFile)
            {
                Stream source = await subFile.OpenReadAsync().ConfigureAwait(false);
                await using (source.ConfigureAwait(false))
                {
                    if (source.CanSeek && getBytes() + source.Length > maxTotalBytes)
                    {
                        continue;
                    }

                    ZipArchiveEntry entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
                    Stream entryStream = await entry.OpenAsync(ct).ConfigureAwait(false);
                    await using (entryStream.ConfigureAwait(false))
                    {
                        await source.CopyToAsync(entryStream, ct).ConfigureAwait(false);
                    }

                    setCount(getCount() + 1);
                    if (source.CanSeek)
                    {
                        setBytes(getBytes() + source.Length);
                    }
                }
            }
        }
    }

    /// <inheritdoc />
    public async Task<bool> SaveFileAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
        => await this.SaveFileWithPathAsync(suggestedFileName, data, ct).ConfigureAwait(true) is not null;

    /// <inheritdoc />
    public async Task<string?> SaveFileWithPathAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(data);

        TopLevel? topLevel = _topLevelProvider();
        if (topLevel?.StorageProvider is not { } storage)
        {
            return null;
        }

        IStorageFile? target = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedFileName,
        }).ConfigureAwait(true);

        if (target is null)
        {
            return null;
        }

        Stream stream = await target.OpenWriteAsync().ConfigureAwait(true);
        await using (stream.ConfigureAwait(true))
        {
            await stream.WriteAsync(data, ct).ConfigureAwait(true);
            await stream.FlushAsync(ct).ConfigureAwait(true);
        }

        return target.TryGetLocalPath() ?? suggestedFileName;
    }

    /// <inheritdoc />
    public async Task<string?> SaveToDownloadsAndRevealAsync(
        string suggestedFileName,
        byte[] data,
        string? existingLocalPath = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(data);

        string targetPath;
        if (!string.IsNullOrWhiteSpace(existingLocalPath) && File.Exists(existingLocalPath))
        {
            targetPath = existingLocalPath;
        }
        else
        {
            string safeFileName = Path.GetFileName(suggestedFileName);
            if (string.IsNullOrWhiteSpace(safeFileName))
            {
                safeFileName = "attachment";
            }

            string downloadsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Downloads");
            if (string.IsNullOrWhiteSpace(downloadsDir) || !Directory.Exists(downloadsDir))
            {
                downloadsDir = Path.GetTempPath();
            }

            targetPath = BuildUniqueFilePath(downloadsDir, safeFileName);
            await File.WriteAllBytesAsync(targetPath, data, ct).ConfigureAwait(true);
        }

        RevealInFileManager(targetPath);
        return targetPath;
    }

    private static string BuildUniqueFilePath(string directory, string fileName)
    {
        string candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
        {
            return candidate;
        }

        string stem = Path.GetFileNameWithoutExtension(fileName);
        string ext = Path.GetExtension(fileName);
        for (int index = 1; index < 1000; index++)
        {
            string numbered = Path.Combine(directory, $"{stem} ({index}){ext}");
            if (!File.Exists(numbered))
            {
                return numbered;
            }
        }

        return Path.Combine(directory, $"{stem}-{Guid.NewGuid():N}{ext}");
    }

    private static void RevealInFileManager(string filePath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using Process? process = Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{filePath}\"",
                    UseShellExecute = true,
                });
            }
            else if (OperatingSystem.IsMacOS())
            {
                using Process? process = Process.Start(new ProcessStartInfo
                {
                    FileName = "open",
                    Arguments = $"-R \"{filePath}\"",
                    UseShellExecute = false,
                });
            }
            else if (OperatingSystem.IsLinux())
            {
                string? folder = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    using Process? process = Process.Start(new ProcessStartInfo
                    {
                        FileName = "xdg-open",
                        Arguments = $"\"{folder}\"",
                        UseShellExecute = false,
                    });
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            // Ignore OS file manager launch failures on headless or restricted environments.
        }
    }

    private static async Task<PickedMediaFile?> ReadStorageFileAsync(
        IStorageFile file,
        bool isImage,
        CancellationToken ct)
    {
        Stream stream = await file.OpenReadAsync().ConfigureAwait(false);
        byte[] bytes;
        await using (stream.ConfigureAwait(false))
        {
            using MemoryStream ms = new();
            await stream.CopyToAsync(ms, ct).ConfigureAwait(false);
            bytes = ms.ToArray();
        }

        string fileName = file.Name;
        string contentType = InferMimeType(fileName, isImage);
        int width = 0;
        int height = 0;

        if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using MemoryStream imgStream = new(bytes, writable: false);
                using Bitmap bmp = new(imgStream);
                width = bmp.PixelSize.Width;
                height = bmp.PixelSize.Height;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        return new PickedMediaFile
        {
            FileName = fileName,
            ContentType = contentType,
            Data = bytes,
            ImageWidth = width,
            ImageHeight = height,
        };
    }

    private static string InferMimeType(string fileName, bool preferImage)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            ".gif" => "image/gif",
            ".pdf" => "application/pdf",
            ".txt" => "text/plain",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".zip" => "application/zip",
            ".mp4" => "video/mp4",
            ".webm" => "video/webm",
            ".mov" => "video/quicktime",
            ".mkv" => "video/x-matroska",
            _ => preferImage ? "image/png" : "application/octet-stream",
        };
    }
}
