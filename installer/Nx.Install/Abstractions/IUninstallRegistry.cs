// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Install.Abstractions;

/// <summary>The entries of the app in Windows' list of installed apps.</summary>
public interface IUninstallRegistry
{
    /// <summary>The version the machine entry names, else the one of the current user's entry, else <see langword="null"/>.</summary>
    string? GetInstalledVersion(string brandSlug);

    /// <summary>Whether the machine entry exists.</summary>
    bool HasMachineEntry(string brandSlug);

    /// <summary>
    /// Whether the machine entry exists in the other registry view: the 32-bit one for a 64-bit program, the 64-bit
    /// one for a 32-bit program. A 32-bit Windows has one view, so there it is <see cref="HasMachineEntry"/> again.
    /// </summary>
    bool HasOtherViewEntry(string brandSlug);

    /// <summary>Whether the current user has an entry, which only an earlier per-user installation wrote.</summary>
    bool HasUserEntry(string brandSlug);

    /// <summary>Writes the machine entry.</summary>
    void Register(
        string brandSlug,
        string displayName,
        string storageCompany,
        string version,
        string installDir,
        string exePath,
        string installerExePath,
        string? defaultServerHost);

    /// <summary>Removes the machine entry.</summary>
    void RemoveMachineEntry(string brandSlug);

    /// <summary>Removes the current user's entry.</summary>
    void RemoveUserEntry(string brandSlug);

    /// <summary>The setup language the current user keeps, <c>vi</c> or <c>en</c>, else <see langword="null"/>.</summary>
    string? GetSetupLanguage(string brandSlug);

    /// <summary>Keeps the current user's setup language; <see langword="null"/> forgets it.</summary>
    void SetSetupLanguage(string brandSlug, string? language);
}
