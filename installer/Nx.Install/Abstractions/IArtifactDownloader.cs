// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Domain;
using Nx.UI.Core.Updates;

namespace Nx.Install.Abstractions;

/// <summary>Downloads and cryptographically verifies release artifacts.</summary>
public interface IArtifactDownloader
{
    /// <summary>Downloads <paramref name="artifact"/> to <paramref name="destinationPath"/> and verifies size and SHA-256 digest.</summary>
    Task DownloadAndVerifyAsync(
        BrandInstallProfile brand,
        ReleaseArtifactEntry artifact,
        string destinationPath,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken);
}
