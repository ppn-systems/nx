// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Branding;

namespace Nx.UI.Core.Updates;

/// <summary>No-op <see cref="IAppUpdateService"/> used by showcase, test hosts, and platforms without in-app updates.</summary>
public sealed class NullAppUpdateService : IAppUpdateService
{
    /// <summary>Singleton instance.</summary>
    public static NullAppUpdateService Instance { get; } = new();

    private AppUpdateSnapshot _current = AppUpdateSnapshot.Initial(ClientBrand.BuildVersion);

    private NullAppUpdateService()
    {
    }

    /// <inheritdoc />
    public AppUpdateSnapshot Current => _current;

    /// <inheritdoc />
    public event Action<AppUpdateSnapshot>? SnapshotChanged;

    /// <inheritdoc />
    public Task CheckForUpdatesAsync(bool userInitiated, CancellationToken cancellationToken)
    {
        if (userInitiated)
        {
            _current = new AppUpdateSnapshot(
                AppUpdateStatus.UpToDate,
                _current.CurrentVersion,
                AvailableVersion: null,
                ReleaseNotesUrl: null,
                DownloadProgress: 0d,
                IsMandatory: false,
                CanAutoInstall: false,
                ErrorMessage: null);
            this.SnapshotChanged?.Invoke(_current);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task DownloadUpdateAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task<bool> ApplyUpdateAndRestartAsync(CancellationToken cancellationToken) => Task.FromResult(false);

    /// <inheritdoc />
    public void NotifyProtocolVersionMismatch()
    {
    }
}
