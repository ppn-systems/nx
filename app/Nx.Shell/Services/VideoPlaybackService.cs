// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Nx.UI.Core.Abstractions;

namespace Nx.Shell.Services;

/// <summary>
/// Opens a downloaded video in the OS default player through Avalonia's launcher. The plaintext copy is written to
/// <c>&lt;root&gt;/video-open/&lt;guid&gt;/&lt;file name&gt;</c> and the whole <c>video-open</c> folder is swept on app start and
/// on sign-out. No other local data (cache, SQLite store, keys) is ever touched by this service.
/// </summary>
internal sealed class VideoPlaybackService : IVideoPlaybackService
{
    private const string FolderName = "video-open";

    private readonly string _openRoot;
    private readonly Func<string, CancellationToken, Task<bool>> _launch;

    /// <summary>Creates the service over an injected temp root and launcher (a fake in tests).</summary>
    public VideoPlaybackService(string rootDirectory, Func<string, CancellationToken, Task<bool>> launch)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        ArgumentNullException.ThrowIfNull(launch);
        _openRoot = Path.Combine(rootDirectory, FolderName);
        _launch = launch;
    }

    /// <summary>Creates the service for the desktop shell: system temp folder and the top level's <c>Launcher</c>.</summary>
    public static VideoPlaybackService CreateForShell(Func<TopLevel?> topLevelProvider)
    {
        ArgumentNullException.ThrowIfNull(topLevelProvider);
        return new VideoPlaybackService(
            Path.Combine(Path.GetTempPath(), "nx-chat"),
            async (path, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                TopLevel? topLevel = topLevelProvider();
                if (topLevel is null)
                {
                    return false;
                }

                IStorageFile? file = await topLevel.StorageProvider.TryGetFileFromPathAsync(new Uri(path)).ConfigureAwait(true);
                return file is not null && await topLevel.Launcher.LaunchFileAsync(file).ConfigureAwait(true);
            });
    }

    /// <summary>Gets the folder that holds the temporary plaintext copies.</summary>
    public string OpenRoot => _openRoot;

    /// <inheritdoc />
    public async Task<bool> OpenAsync(Guid objectId, string fileName, byte[] bytes, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        _ = objectId;

        string directory = Path.Combine(_openRoot, Guid.CreateVersion7().ToString("N"));
        string path = Path.Combine(directory, SanitizeFileName(fileName));
        _ = Directory.CreateDirectory(directory);
        await File.WriteAllBytesAsync(path, bytes, ct).ConfigureAwait(false);

        bool launched;
        try
        {
            launched = await _launch(path, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            launched = false;
        }

        if (!launched)
        {
            // Nothing opened it, so nothing will ever need the copy: remove it right away.
            TryDelete(directory);
        }

        return launched;
    }

    /// <inheritdoc />
    public void SweepTemporaryCopies() => TryDelete(_openRoot);

    /// <summary>Keeps only the last path segment and replaces characters that are invalid in file names.</summary>
    internal static string SanitizeFileName(string? fileName)
    {
        string name = (fileName ?? string.Empty).Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        foreach (char invalid in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(invalid, '_');
        }

        name = name.Trim().TrimEnd('.');
        return name.Length == 0 || name is "." or ".." ? "video" : name;
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A player may still hold the file open; the next sweep removes it.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above: best effort only.
        }
    }
}
