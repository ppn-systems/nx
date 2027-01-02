// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Releases.Branding;

/// <summary>Compile-time whitelabel brand metadata for the native and desktop client.</summary>
public static class ClientBrand
{
    /// <summary>Normalized brand slug (for example <c>nx</c> or <c>sto-phuong-dong</c>).</summary>
    public static string Slug => ClientBrandValues.Slug;

    /// <summary>Whether the default Nx brand is active.</summary>
    public static bool IsDefault => string.Equals(Slug, "nx", StringComparison.Ordinal);

    /// <summary>Display name used for the window title, tray tooltip, notifications, and localized product references.</summary>
    public static string DisplayName => ClientBrandValues.DisplayName;

    /// <summary>Title shown beside the brand mark on the choose-server screen.</summary>
    public static string WorkspaceTitle => ClientBrandValues.WorkspaceTitle;

    /// <summary>Base assembly name without extension (for example <c>Nx</c> or <c>STO</c>).</summary>
    public static string AssemblyName => ClientBrandValues.AssemblyName;

    /// <summary>Desktop executable filename (for example <c>Nx.exe</c> or <c>STO.exe</c>).</summary>
    public static string ExecutableFileName => ClientBrandValues.ExecutableFileName;

    /// <summary>Windows installer executable filename (for example <c>Nx-Install.exe</c> or <c>STO-Install.exe</c>).</summary>
    public static string InstallerExecutableFileName => ClientBrandValues.InstallerExecutableFileName;

    /// <summary>Mobile application identifier (<c>com.ppnsys.nx</c> for default Nx).</summary>
    public static string ApplicationId => ClientBrandValues.ApplicationId;

    /// <summary>Company folder name under local application data.</summary>
    public static string StorageCompany => ClientBrandValues.StorageCompany;

    /// <summary>Product folder name under local application data.</summary>
    public static string StorageProduct => ClientBrandValues.StorageProduct;

    /// <summary>Windows Startup folder batch filename.</summary>
    public static string StartupWindowsFile => ClientBrandValues.StartupWindowsFile;

    /// <summary>macOS LaunchAgents plist label (without <c>.plist</c>).</summary>
    public static string StartupMacLabel => ClientBrandValues.StartupMacLabel;

    /// <summary>Linux XDG autostart <c>.desktop</c> filename.</summary>
    public static string StartupLinuxFile => ClientBrandValues.StartupLinuxFile;

    /// <summary>Primary brand theme color hex.</summary>
    public static string ThemeColorHex => ClientBrandValues.ThemeColorHex;

    /// <summary>Hex tile background behind the logo mark.</summary>
    public static string TileColorHex => ClientBrandValues.TileColorHex;

    /// <summary>Optional prefilled server host for whitelabel builds.</summary>
    public static string DefaultServerHost => ClientBrandValues.DefaultServerHost;

    /// <summary>Optional prefilled organization slug for whitelabel builds.</summary>
    public static string DefaultOrganizationSlug => ClientBrandValues.DefaultOrganizationSlug;

    /// <summary>Base HTTPS URL for the brand's stable release channel manifest and assets.</summary>
    public static string ReleaseBaseUrl => ClientBrandValues.ReleaseBaseUrl;

    /// <summary>Optional base64-encoded SubjectPublicKeyInfo ECDSA P-256 public key for manifest verification.</summary>
    public static string ReleasePublicKeySpkiBase64 => ClientBrandValues.ReleasePublicKeySpkiBase64;

    /// <summary>Compile-time semantic version string for the packaged client.</summary>
    public static string BuildVersion => ClientBrandValues.BuildVersion;
}
