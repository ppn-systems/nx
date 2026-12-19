// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Opens a downloaded video attachment in the operating system's default player. The plaintext copy lives in a temporary
/// folder that is swept on app start and on sign-out; it is the only plaintext media this service ever leaves on disk.
/// </summary>
public interface IVideoPlaybackService
{
    /// <summary>
    /// Writes <paramref name="bytes"/> to a temporary file named after <paramref name="fileName"/> and launches it in the OS
    /// default player. Returns <see langword="false"/> when the platform cannot open files, so the caller can fall back to Save.
    /// </summary>
    Task<bool> OpenAsync(Guid objectId, string fileName, byte[] bytes, CancellationToken ct = default);

    /// <summary>Deletes every temporary plaintext copy created by <see cref="OpenAsync"/>; never touches any other local data.</summary>
    void SweepTemporaryCopies();
}
