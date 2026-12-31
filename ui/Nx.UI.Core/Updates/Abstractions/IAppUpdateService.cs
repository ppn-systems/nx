// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Updates;

namespace Nx.UI.Core.Abstractions;

/// <summary>Platform update coordinator exposed to shell and settings view models.</summary>
public interface IAppUpdateService
{
    /// <summary>Most recent update state snapshot.</summary>
    AppUpdateSnapshot Current { get; }

    /// <summary>Raised whenever <see cref="Current"/> transitions.</summary>
    event Action<AppUpdateSnapshot>? SnapshotChanged;

    /// <summary>Checks the brand's release channel manifest for a newer version.</summary>
    Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken);

    /// <summary>Downloads and verifies the available update package, or opens the verified download page on mobile.</summary>
    Task DownloadUpdateAsync(CancellationToken cancellationToken);

    /// <summary>Launches the staged installer to swap the application and restart it.</summary>
    Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken);

    /// <summary>Marks any available update as urgent when the server rejects the client wire protocol version.</summary>
    void NotifyProtocolVersionMismatch();
}
