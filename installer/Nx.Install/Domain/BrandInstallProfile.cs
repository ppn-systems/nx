// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.


using Nx.Releases.Branding;

namespace Nx.Install.Domain;

/// <summary>Immutable brand configuration value object decoupling installer use cases from static brand globals.</summary>
public sealed record BrandInstallProfile(
    string Slug,
    string DisplayName,
    string AssemblyName,
    string ExecutableFileName,
    string InstallerExecutableFileName,
    string ApplicationId,
    string StorageCompany,
    string StorageProduct,
    string StartupWindowsFile,
    string ThemeColorHex,
    string DefaultServerHost,
    string ReleaseBaseUrl,
    string ReleasePublicKeySpkiBase64,
    string BuildVersion)
{
    /// <summary>Creates a <see cref="BrandInstallProfile"/> from compile-time whitelabel brand metadata.</summary>
    public static BrandInstallProfile FromCurrentBrand() => new(
        ClientBrand.Slug,
        ClientBrand.DisplayName,
        ClientBrand.AssemblyName,
        ClientBrand.ExecutableFileName,
        ClientBrand.InstallerExecutableFileName,
        ClientBrand.ApplicationId,
        ClientBrand.StorageCompany,
        ClientBrand.StorageProduct,
        ClientBrand.StartupWindowsFile,
        ClientBrand.ThemeColorHex,
        ClientBrand.DefaultServerHost,
        ClientBrand.ReleaseBaseUrl,
        ClientBrand.ReleasePublicKeySpkiBase64,
        ClientBrand.BuildVersion);
}
