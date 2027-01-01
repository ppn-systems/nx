// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;

namespace Nx.Shell.Platform.Files.Abstractions;

/// <summary>What a phone head does with a received file that only its operating system can do.</summary>
public interface IPhoneFileHandoff
{
    /// <summary>
    /// The one folder that holds the plain copies made for other apps, one sub-folder per account. It is inside the app's
    /// cache, so it is never part of a device or cloud backup.
    /// </summary>
    string CopiesDirectory { get; }

    /// <summary>Shows the copy at <paramref name="copyPath"/> in another app; false when no app can show it.</summary>
    Task<bool> OpenAsync(string copyPath, CancellationToken ct);

    /// <summary>
    /// Saves <paramref name="data"/> where the member finds it as a download. False when the system has no such place for
    /// an app without storage permission, so the save dialog is to be used. Throws when the file could not be written whole.
    /// </summary>
    Task<bool> TrySaveToDownloadsAsync(string fileName, byte[] data, CancellationToken ct);
}
