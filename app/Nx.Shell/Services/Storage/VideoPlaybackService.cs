// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Nx.Shell.Platform.Files;
using Nx.Shell.Platform.Files.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Storage;

namespace Nx.Shell.Services.Storage;

/// <summary>
/// Opens a downloaded video in the OS default player through Avalonia's launcher. The plaintext copy is written to
/// <c>scopes/&lt;scopeKey&gt;/video-open/&lt;guid&gt;/&lt;file name&gt;</c> under the client storage folder (owner-only: <c>0700</c> folders and
/// <c>0600</c> files on Unix). A scope's folder is swept when that scope signs out; every scope's folder is swept on app start.
/// No other local data (cache, SQLite store, keys) is ever touched by this service.
/// On a phone the same service makes the copy of every file shown in another app, under the head's own copies folder
/// (<see cref="IPhoneFileHandoff.CopiesDirectory"/>) with the same layout.
/// </summary>
internal sealed class VideoPlaybackService : IVideoPlaybackFactory
{
    private const UnixFileMode OwnerOnlyFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private readonly string _scopesDirectory;
    private readonly Func<string, CancellationToken, Task<bool>> _launch;
    private readonly bool _endsAtSweep;
    private readonly ConcurrentDictionary<string, int> _sweeps = new(StringComparer.Ordinal);

    /// <summary>Called once a copy is on disk and before it is shown; a test signs the account out here.</summary>
    internal Action? CopyWritten { get; set; }

    /// <summary>Creates the factory over an injected scopes folder and launcher (a fake in tests).</summary>
    /// <param name="scopesDirectory">The folder that holds one sub-folder per scope.</param>
    /// <param name="launch">Shows a copy in another app and tells whether one did.</param>
    /// <param name="endsAtSweep">True to make a service stop writing once its scope was swept: a download still running at sign-out leaves no copy.</param>
    public VideoPlaybackService(string scopesDirectory, Func<string, CancellationToken, Task<bool>> launch, bool endsAtSweep = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scopesDirectory);
        ArgumentNullException.ThrowIfNull(launch);
        _scopesDirectory = scopesDirectory;
        _launch = launch;
        _endsAtSweep = endsAtSweep;
    }

    /// <summary>
    /// Creates the factory of a phone over the head's copies folder. A package or an executable is never handed over, also
    /// when it came as a video.
    /// </summary>
    public static VideoPlaybackService CreateForPhone(IPhoneFileHandoff handoff)
    {
        ArgumentNullException.ThrowIfNull(handoff);
        return new VideoPlaybackService(
            handoff.CopiesDirectory,
            (path, ct) => PhoneFilePickerService.IsNeverOpened(path) ? Task.FromResult(false) : handoff.OpenAsync(path, ct),
            endsAtSweep: true);
    }

    /// <summary>Creates the factory for the shell: the client storage scopes folder and the top level's <c>Launcher</c>.</summary>
    public static VideoPlaybackService CreateForShell(Func<TopLevel?> topLevelProvider)
    {
        ArgumentNullException.ThrowIfNull(topLevelProvider);
        return new VideoPlaybackService(
            ClientStoragePaths.ScopesDirectory,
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

    /// <summary>Gets the folder that holds the plaintext temporary copies of one scope.</summary>
    public string OpenRootFor(string scopeKey)
    {
        if (!ClientStoragePaths.IsValidScopeKey(scopeKey))
        {
            throw new ArgumentException("Scope key must be 16 lowercase hex characters.", nameof(scopeKey));
        }

        return Path.Combine(_scopesDirectory, scopeKey, ClientStoragePaths.VideoOpenFolderName);
    }

    /// <inheritdoc />
    public IVideoPlaybackService ForScope(string scopeKey)
    {
        string openRoot = this.OpenRootFor(scopeKey);
        int sweeps = _sweeps.GetValueOrDefault(scopeKey);
        return new ScopeVideoPlayback(
            openRoot,
            _launch,
            written: () => this.CopyWritten?.Invoke(),
            isOver: () => _endsAtSweep && _sweeps.GetValueOrDefault(scopeKey) != sweeps,
            swept: () => _sweeps.AddOrUpdate(scopeKey, 1, static (_, count) => count + 1));
    }

    /// <inheritdoc />
    public void SweepAllScopes()
    {
        try
        {
            if (!Directory.Exists(_scopesDirectory))
            {
                return;
            }

            foreach (string scope in Directory.EnumerateDirectories(_scopesDirectory))
            {
                TryDelete(Path.Combine(scope, ClientStoragePaths.VideoOpenFolderName));
            }
        }
        catch (IOException)
        {
            // Best effort: the next start sweeps again.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }
    }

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

    private static void CreateOwnerOnlyDirectory(string path)
    {
        _ = Directory.CreateDirectory(path);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(path, OwnerOnlyFolder);
        }
    }

    private sealed class ScopeVideoPlayback : IVideoPlaybackService
    {
        private readonly string _openRoot;
        private readonly Func<string, CancellationToken, Task<bool>> _launch;

        private readonly Func<bool> _isOver;
        private readonly Action _swept;
        private readonly Action _written;

        public ScopeVideoPlayback(string openRoot, Func<string, CancellationToken, Task<bool>> launch, Action written, Func<bool> isOver, Action swept)
        {
            _openRoot = openRoot;
            _launch = launch;
            _written = written;
            _isOver = isOver;
            _swept = swept;
        }

        public async Task<bool> OpenAsync(Guid objectId, string fileName, byte[] bytes, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            _ = objectId;

            // The account signed out while the file was on its way: nothing is written, and there is nothing to tell.
            if (_isOver())
            {
                return true;
            }

            string directory = Path.Combine(_openRoot, Guid.CreateVersion7().ToString("N"));
            string path = Path.Combine(directory, SanitizeFileName(fileName));
            CreateOwnerOnlyDirectory(_openRoot);
            CreateOwnerOnlyDirectory(directory);

            FileStreamOptions options = new() { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            FileStream stream = new(path, options);
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
            }

            _written();
            if (_isOver())
            {
                TryDelete(directory);
                return true;
            }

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

        public void SweepTemporaryCopies()
        {
            _swept();
            TryDelete(_openRoot);
        }
    }
}
