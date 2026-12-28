// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Install.Abstractions;

namespace Nx.Install.Infrastructure.Windows;

/// <summary>LSP Null-Object OS integration adapter used in headless tests and non-Windows hosts.</summary>
public sealed class NoOpOsIntegration : IUninstallRegistry, IShortcutManager, IStartupRegistrar
{
    /// <summary>Shared singleton instance.</summary>
    public static readonly NoOpOsIntegration Instance = new();

    private NoOpOsIntegration()
    {
    }

    /// <inheritdoc />
    public bool HasMachineEntry(string brandSlug) => false;

    /// <inheritdoc />
    public bool HasAnyEntry(string brandSlug) => false;

    /// <inheritdoc />
    public void Register(
        string brandSlug,
        string displayName,
        string storageCompany,
        string version,
        string installDir,
        string exePath,
        string installerExePath,
        string? defaultServerHost,
        bool machineScope)
    {
    }

    /// <inheritdoc />
    public void Remove(string brandSlug)
    {
    }

    /// <inheritdoc />
    public void CreateShortcuts(
        string displayName,
        string targetExePath,
        string installDir,
        string? appUserModelId,
        bool createStartMenu,
        bool createDesktop,
        bool allUsers)
    {
    }

    /// <inheritdoc />
    public void RemoveShortcuts(string displayName)
    {
    }

    /// <inheritdoc />
    public void SetEntry(string startupWindowsFile, string targetExePath)
    {
    }

    /// <inheritdoc />
    public void SyncEntryIfPresent(string startupWindowsFile, string targetExePath)
    {
    }

    /// <inheritdoc />
    public void RemoveEntry(string startupWindowsFile)
    {
    }
}
