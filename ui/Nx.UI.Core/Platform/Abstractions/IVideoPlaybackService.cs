// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Platform.Abstractions;

/// <summary>
/// Opens a downloaded video attachment in the operating system's default player; on a phone it shows every kind of received
/// file in another app. The plaintext copy lives in a temporary folder of one account scope that is swept on app start and
/// when that scope signs out; it is the only plaintext attachment this service ever leaves on disk.
/// </summary>
public interface IVideoPlaybackService
{
    /// <summary>
    /// Writes <paramref name="bytes"/> to a temporary file named after <paramref name="fileName"/> and launches it in the OS
    /// default app. Returns <see langword="false"/> when the platform cannot open files, so the caller can fall back to Save.
    /// </summary>
    Task<bool> OpenAsync(Guid objectId, string fileName, byte[] bytes, CancellationToken ct = default);

    /// <summary>Deletes every temporary plaintext copy this scope created through <see cref="OpenAsync"/>; never touches any other local data or any other scope.</summary>
    void SweepTemporaryCopies();
}

/// <summary>Creates one <see cref="IVideoPlaybackService"/> per account scope and sweeps every scope's temporary copies.</summary>
public interface IVideoPlaybackFactory
{
    /// <summary>Gets the playback service that keeps its temporary copies under the given scope's own storage folder.</summary>
    IVideoPlaybackService ForScope(string scopeKey);

    /// <summary>Deletes the temporary video copies of every scope; run once at app start.</summary>
    void SweepAllScopes();
}
