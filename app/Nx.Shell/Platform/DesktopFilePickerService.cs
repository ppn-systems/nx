// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using SkiaSharp;

namespace Nx.Shell.Platform;

/// <summary>Platform families the file-manager and default-app launches are built for.</summary>
internal enum FileManagerPlatform
{
    /// <summary>Windows (Explorer).</summary>
    Windows,

    /// <summary>macOS (Finder).</summary>
    MacOS,

    /// <summary>Linux (xdg-open).</summary>
    Linux,
}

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
    private readonly Func<FolderRejection, string> _folderRejectedMessage;
    private readonly Func<ProcessStartInfo, bool> _startProcess;
    private int _revealInFlight;

    /// <summary>Initializes a new <see cref="DesktopFilePickerService"/>.</summary>
    /// <param name="topLevelProvider">Resolves the window that hosts the storage provider.</param>
    /// <param name="onFileRejected">Receives the localized reason when a picked file or folder is rejected.</param>
    /// <param name="tooLargeMessage">Supplies the localized <c>AttachmentTooLarge</c> text.</param>
    /// <param name="startProcess">Launches a process and returns whether it started; <see langword="null"/> starts a real OS process.</param>
    /// <param name="folderRejectedMessage">Supplies the localized text for a refused folder.</param>
    internal DesktopFilePickerService(
        Func<TopLevel?> topLevelProvider,
        Action<string>? onFileRejected = null,
        Func<string>? tooLargeMessage = null,
        Func<ProcessStartInfo, bool>? startProcess = null,
        Func<FolderRejection, string>? folderRejectedMessage = null)
    {
        ArgumentNullException.ThrowIfNull(topLevelProvider);
        _topLevelProvider = topLevelProvider;
        _onFileRejected = onFileRejected;
        _tooLargeMessage = tooLargeMessage ?? (() => string.Empty);
        _folderRejectedMessage = folderRejectedMessage ?? (_ => string.Empty);
        _startProcess = startProcess ?? StartProcessDefault;
    }

    /// <inheritdoc />
    public bool IsHandheld => false;

    /// <inheritdoc />
    public bool MayOpen(string fileName) => true;

    /// <inheritdoc />
    public async Task<PickedMediaFile?> PickImageAsync(CancellationToken ct = default)
    {
        IReadOnlyList<PickedMediaFile> picked = await this.PickImagesCoreAsync(allowMultiple: false, ct).ConfigureAwait(true);
        return FirstReadableImage(picked);
    }

    /// <summary>
    /// The single picked image (avatar, cover), or <see langword="null"/> when its header cannot be read: it would replace a working picture with one nobody can show.
    /// </summary>
    internal static PickedMediaFile? FirstReadableImage(IReadOnlyList<PickedMediaFile> picked)
        => picked is [{ } first, ..] && !(first.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) && first.ImageWidth == 0)
            ? first
            : null;

    /// <inheritdoc />
    public Task<IReadOnlyList<PickedMediaFile>> PickImagesAsync(CancellationToken ct = default)
        => this.PickImagesCoreAsync(allowMultiple: true, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<PickedMediaFile>> PickAttachmentFilesAsync(CancellationToken ct = default)
    {
        TopLevel? topLevel = _topLevelProvider();
        if (topLevel?.StorageProvider is not { } storage)
        {
            return [];
        }

        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
        }).ConfigureAwait(true);

        return await ReadMultipleStorageFilesAsync(files, isImage: false, _onFileRejected, _tooLargeMessage(), ct).ConfigureAwait(true);
    }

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

        return await this.PackFolderAsync(folders[0], ct).ConfigureAwait(true);
    }

    /// <summary>Packs <paramref name="rootFolder"/>; a folder above a limit is reported and yields <see langword="null"/>.</summary>
    internal async Task<PickedMediaFile?> PackFolderAsync(IStorageFolder rootFolder, CancellationToken ct)
    {
        (byte[]? data, FolderRejection? rejection) = await FilePickerFolderArchiver.PackAsync(rootFolder, ct).ConfigureAwait(true);
        if (data is null)
        {
            if (rejection is { } reason)
            {
                _onFileRejected?.Invoke(_folderRejectedMessage(reason));
            }

            return null;
        }

        string safeName = string.IsNullOrWhiteSpace(rootFolder.Name) ? "folder" : rootFolder.Name;
        return new PickedMediaFile
        {
            FileName = safeName + ".zip",
            ContentType = "application/zip",
            Data = data,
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

    /// <summary>
    /// Reads the picked files, skipping (and reporting through <paramref name="onRejected"/>) any file above
    /// <see cref="FilePickerLimits.MaxFileBytes"/>: before it is opened when the platform reports its size, otherwise while it is read.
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
            ulong? size = properties?.Size;
            if (size > FilePickerLimits.MaxFileBytes)
            {
                onRejected?.Invoke(tooLargeMessage);
                continue;
            }

            byte[]? bytes;
            Stream stream = await files[i].OpenReadAsync().ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                bytes = await FilePickerReader.ReadAsync(stream, size, FilePickerLimits.MaxFileBytes, ct).ConfigureAwait(false);
            }

            if (bytes is null)
            {
                onRejected?.Invoke(tooLargeMessage);
                continue;
            }

            result.Add(ToPickedFile(files[i].Name, bytes, isImage));
        }

        return result;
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
            throw new InvalidOperationException("No window can show the save dialog.");
        }

        IStorageFile? target = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedFileName,
        }).ConfigureAwait(true);

        if (target is null)
        {
            return null;
        }

        await WriteWholeFileAsync(target.OpenWriteAsync, target.DeleteAsync, data, ct).ConfigureAwait(true);
        return target.TryGetLocalPath() ?? string.Empty;
    }

    /// <summary>Writes <paramref name="data"/>; a file that was not written whole is removed, so none looks complete.</summary>
    internal static async Task WriteWholeFileAsync(Func<Task<Stream>> open, Func<Task> remove, byte[] data, CancellationToken ct)
    {
        Stream stream = await open().ConfigureAwait(true);
        bool written = false;
        try
        {
            await using (stream.ConfigureAwait(true))
            {
                await stream.WriteAsync(data, ct).ConfigureAwait(true);
                await stream.FlushAsync(ct).ConfigureAwait(true);
            }

            written = true;
        }
        finally
        {
            if (!written)
            {
                try
                {
                    await remove().ConfigureAwait(true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    // The write failure is what the member is told; it must not be replaced by this one.
                }
            }
        }
    }

    /// <inheritdoc />
    public async Task<string?> SaveToDownloadsAsync(string suggestedFileName, byte[] data, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(suggestedFileName);
        ArgumentNullException.ThrowIfNull(data);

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

        string targetPath = BuildUniqueFilePath(downloadsDir, safeFileName);
        await WriteWholeFileAsync(
            () => Task.FromResult<Stream>(new FileStream(targetPath, FileMode.CreateNew, FileAccess.Write)),
            () =>
            {
                File.Delete(targetPath);
                return Task.CompletedTask;
            },
            data,
            ct).ConfigureAwait(true);
        return targetPath;
    }

    /// <inheritdoc />
    public Task<bool> RevealInFileManagerAsync(string localPath, CancellationToken ct = default)
    {
        _ = ct;
        return Task.FromResult(!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath) && this.ShowInFileManager(localPath));
    }

    /// <inheritdoc />
    public Task<bool> OpenInDefaultAppAsync(string localPath, CancellationToken ct = default)
    {
        _ = ct;
        if (string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath))
        {
            return Task.FromResult(false);
        }

        if (IsExecutableExtension(localPath))
        {
            // Never launch an executable or script received from chat: reveal it instead (one file-manager window).
            return Task.FromResult(this.ShowInFileManager(localPath));
        }

        ProcessStartInfo? info = BuildOpenStartInfo(localPath, CurrentPlatform());
        return Task.FromResult(info is not null && this.TryStart(info));
    }

    private static readonly HashSet<string> s_executableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".bat", ".cmd", ".com", ".scr", ".ps1", ".psm1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh",
        ".hta", ".lnk", ".url", ".reg", ".jar", ".app", ".pkg", ".dmg", ".sh", ".command", ".appref-ms", ".cpl", ".msc",
        ".pif", ".apk",
    };

    /// <summary>True when <paramref name="path"/> has an executable or scriptable extension that must never be launched directly (case-insensitive); trailing dots and spaces, which Windows strips, are ignored.</summary>
    internal static bool IsExecutableExtension(string path)
        => s_executableExtensions.Contains(Path.GetExtension(path.AsSpan().TrimEnd(". ")).ToString());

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

    /// <summary>Builds the "show this file in the file manager" launch; Windows uses CreateProcess (never ShellExecute) so Explorer opens one window.</summary>
    internal static ProcessStartInfo? BuildRevealStartInfo(string filePath, FileManagerPlatform platform)
    {
        string? folder = Path.GetDirectoryName(filePath);
        return platform switch
        {
            FileManagerPlatform.Windows => new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{filePath}\"",
                UseShellExecute = false,
            },
            FileManagerPlatform.MacOS => new ProcessStartInfo
            {
                FileName = "open",
                Arguments = $"-R \"{filePath}\"",
                UseShellExecute = false,
            },
            FileManagerPlatform.Linux when !string.IsNullOrWhiteSpace(folder) => new ProcessStartInfo
            {
                FileName = "xdg-open",
                Arguments = $"\"{folder}\"",
                UseShellExecute = false,
            },
            _ => null,
        };
    }

    /// <summary>Builds the "open with the default application" launch.</summary>
    internal static ProcessStartInfo? BuildOpenStartInfo(string filePath, FileManagerPlatform platform)
        => platform switch
        {
            FileManagerPlatform.Windows => new ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true,
            },
            FileManagerPlatform.MacOS => new ProcessStartInfo
            {
                FileName = "open",
                Arguments = $"\"{filePath}\"",
                UseShellExecute = false,
            },
            FileManagerPlatform.Linux => new ProcessStartInfo
            {
                FileName = "xdg-open",
                Arguments = $"\"{filePath}\"",
                UseShellExecute = false,
            },
            _ => null,
        };

    private static FileManagerPlatform CurrentPlatform()
        => OperatingSystem.IsWindows()
            ? FileManagerPlatform.Windows
            : OperatingSystem.IsMacOS() ? FileManagerPlatform.MacOS : FileManagerPlatform.Linux;

    private static bool StartProcessDefault(ProcessStartInfo info)
    {
        using Process? process = Process.Start(info);
        return process is not null;
    }

    private bool TryStart(ProcessStartInfo info)
    {
        try
        {
            return _startProcess(info);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or Win32Exception or PlatformNotSupportedException)
        {
            // Ignore OS launch failures on headless or restricted environments.
            return false;
        }
    }

    private bool ShowInFileManager(string filePath)
    {
        // A reveal requested while another is still launching is dropped, never queued.
        if (Interlocked.CompareExchange(ref _revealInFlight, 1, 0) != 0)
        {
            return true;
        }

        try
        {
            ProcessStartInfo? info = BuildRevealStartInfo(filePath, CurrentPlatform());
            return info is not null && this.TryStart(info);
        }
        finally
        {
            _ = Interlocked.Exchange(ref _revealInFlight, 0);
        }
    }

    private static PickedMediaFile ToPickedFile(string fileName, byte[] bytes, bool isImage)
    {
        string contentType = InferMimeType(fileName, isImage);
        (int width, int height) = contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ? ReadImageSize(bytes) : (0, 0);

        return new PickedMediaFile
        {
            FileName = fileName,
            ContentType = contentType,
            Data = bytes,
            ImageWidth = width,
            ImageHeight = height,
        };
    }

    /// <summary>The pixel size from the image header, without decoding the picture; (0, 0) when the header cannot be read.</summary>
    private static (int Width, int Height) ReadImageSize(byte[] bytes)
    {
        using MemoryStream stream = new(bytes, writable: false);
        using SKCodec? codec = SKCodec.Create(stream);
        return codec is null ? (0, 0) : (codec.Info.Width, codec.Info.Height);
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
