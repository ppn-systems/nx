// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.Install.Infrastructure.Storage;

namespace Nx.Install.Application;

/// <summary>What belongs to the signed-in user, done by the process that runs as that user.</summary>
public sealed class UserCleanup
{
    private readonly BrandInstallProfile _brand;
    private readonly InstallLocations _locations;
    private readonly IUninstallRegistry _registry;
    private readonly IShortcutManager _shortcuts;
    private readonly IProcessController _processes;
    private readonly IStartupRegistrar _startup;
    private readonly string? _selfPath;

    /// <summary>Initializes a new <see cref="UserCleanup"/>.</summary>
    public UserCleanup(
        BrandInstallProfile brand,
        InstallLocations locations,
        IUninstallRegistry registry,
        IShortcutManager shortcuts,
        IProcessController processes,
        IStartupRegistrar startup,
        string? selfPath)
    {
        ArgumentNullException.ThrowIfNull(brand);
        ArgumentNullException.ThrowIfNull(locations);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(shortcuts);
        ArgumentNullException.ThrowIfNull(processes);
        ArgumentNullException.ThrowIfNull(startup);

        _brand = brand;
        _locations = locations;
        _registry = registry;
        _shortcuts = shortcuts;
        _processes = processes;
        _startup = startup;
        _selfPath = selfPath;
    }

    /// <summary>Removes an earlier per-user installation and points the start-with-Windows entry to the new place.</summary>
    public void AfterInstall(InstallCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!File.Exists(_locations.ApplicationPath))
        {
            return;
        }

        this.RemoveEarlierInstall();
        _startup.SyncEntryIfPresent(_brand.StartupWindowsFile, _locations.ApplicationPath);
        if (command.Operation == InstallOperation.ApplyStaged && command.StagedZipPath is { } staged)
        {
            DirectorySwapper.Delete(staged, static _ => { });
        }
    }

    /// <summary>Removes the user's entries, and the user's data only when <paramref name="deleteData"/> was asked for.</summary>
    public void AfterUninstall(bool deleteData)
    {
        _startup.RemoveEntry(_brand.StartupWindowsFile);
        this.RemoveEarlierInstall();
        _registry.SetSetupLanguage(_brand.Slug, language: null);
        if (deleteData)
        {
            DirectorySwapper.Delete(_locations.UserDataDirectory, static _ => { });
        }
    }

    // Only what an earlier per-user installation left: its folder, its entry and the user's own shortcuts.
    private void RemoveEarlierInstall()
    {
        if (!Directory.Exists(_locations.EarlierUserDirectory) && !_registry.HasUserEntry(_brand.Slug))
        {
            return;
        }

        _processes.StopProcessesInDirectory(_locations.EarlierUserDirectory, _brand.InstallerExecutableFileName);
        _shortcuts.RemoveShortcuts(_brand.DisplayName, allUsers: false);
        _registry.RemoveUserEntry(_brand.Slug);

        // An update started from that folder runs from it; a running program moves but is not deleted.
        if (_selfPath is not null && InstallLocations.IsInside(_selfPath, _locations.EarlierUserDirectory))
        {
            try
            {
                File.Move(_selfPath, Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-{Path.GetFileName(_selfPath)}"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The folder then keeps the installer until the next installation.
            }
        }

        DirectorySwapper.Delete(_locations.EarlierUserDirectory, static _ => { });
    }
}
