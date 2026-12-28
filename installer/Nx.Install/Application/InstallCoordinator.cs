// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Domain;

namespace Nx.Install.Application;

/// <summary>Application coordinator dispatching CLI commands to their single-responsibility use cases.</summary>
public sealed class InstallCoordinator
{
    private readonly InstallFromChannelUseCase _installUseCase;
    private readonly ApplyStagedUpdateUseCase _updateUseCase;
    private readonly UninstallUseCase _uninstallUseCase;

    /// <summary>Initializes a new <see cref="InstallCoordinator"/>.</summary>
    public InstallCoordinator(
        InstallFromChannelUseCase installUseCase,
        ApplyStagedUpdateUseCase updateUseCase,
        UninstallUseCase uninstallUseCase)
    {
        ArgumentNullException.ThrowIfNull(installUseCase);
        ArgumentNullException.ThrowIfNull(updateUseCase);
        ArgumentNullException.ThrowIfNull(uninstallUseCase);

        _installUseCase = installUseCase;
        _updateUseCase = updateUseCase;
        _uninstallUseCase = uninstallUseCase;
    }

    /// <summary>Executes the requested <see cref="InstallCommand"/> for <paramref name="brand"/>.</summary>
    public async Task ExecuteAsync(
        BrandInstallProfile brand,
        InstallCommand command,
        IProgress<InstallProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentNullException.ThrowIfNull(command);

        switch (command.Operation)
        {
            case InstallOperation.Install:
                _ = await _installUseCase.ExecuteAsync(brand, command, progress, cancellationToken).ConfigureAwait(false);
                break;

            case InstallOperation.ApplyStaged:
                await _updateUseCase.ExecuteAsync(brand, command, progress, cancellationToken).ConfigureAwait(false);
                break;

            case InstallOperation.Uninstall:
                await _uninstallUseCase.ExecuteAsync(brand, command, progress, cancellationToken).ConfigureAwait(false);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(command));
        }
    }
}
