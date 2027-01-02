// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Releases.Branding;

/// <summary>
/// Whitelabel brand metadata for the native and desktop client. On Windows, values stamped into the executable's
/// <c>NXBRAND</c> Win32 resource override the compile-time defaults so one compiled desktop shell serves every brand.
/// </summary>
public static class ClientBrand
{
    private static readonly EmbeddedBrandPayload? s_embedded = EmbeddedBrandResources.LoadPayload();

    /// <summary>Normalized brand slug (for example <c>nx</c> or <c>sto</c>).</summary>
    public static string Slug => s_embedded?.Slug ?? ClientBrandValues.Slug;

    /// <summary>Whether the default Nx brand is active.</summary>
    public static bool IsDefault => string.Equals(Slug, "nx", StringComparison.Ordinal);

    /// <summary>Display name used for the window title, tray tooltip, notifications, and localized product references.</summary>
    public static string DisplayName => s_embedded?.DisplayName ?? ClientBrandValues.DisplayName;

    /// <summary>Title shown beside the brand mark on the choose-server screen.</summary>
    public static string WorkspaceTitle => s_embedded?.WorkspaceTitle ?? ClientBrandValues.WorkspaceTitle;

    /// <summary>Base assembly name without extension (for example <c>Nx</c> or <c>STO</c>).</summary>
    public static string AssemblyName => s_embedded?.AssemblyName ?? ClientBrandValues.AssemblyName;

    /// <summary>Desktop executable filename (for example <c>Nx.exe</c> or <c>STO.exe</c>).</summary>
    public static string ExecutableFileName => s_embedded?.ExecutableFileName ?? ClientBrandValues.ExecutableFileName;

    /// <summary>Windows installer executable filename (for example <c>Nx-Install.exe</c> or <c>STO-Install.exe</c>).</summary>
    public static string InstallerExecutableFileName => s_embedded?.InstallerExecutableFileName ?? ClientBrandValues.InstallerExecutableFileName;

    /// <summary>Mobile application identifier (<c>com.ppnsys.nx</c> for default Nx).</summary>
    public static string ApplicationId => s_embedded?.ApplicationId ?? ClientBrandValues.ApplicationId;

    /// <summary>Company folder name under local application data.</summary>
    public static string StorageCompany => s_embedded?.StorageCompany ?? ClientBrandValues.StorageCompany;

    /// <summary>Product folder name under local application data.</summary>
    public static string StorageProduct => s_embedded?.StorageProduct ?? ClientBrandValues.StorageProduct;

    /// <summary>Windows Startup folder batch filename.</summary>
    public static string StartupWindowsFile => s_embedded?.StartupWindowsFile ?? ClientBrandValues.StartupWindowsFile;

    /// <summary>macOS LaunchAgents plist label (without <c>.plist</c>).</summary>
    public static string StartupMacLabel => s_embedded?.StartupMacLabel ?? ClientBrandValues.StartupMacLabel;

    /// <summary>Linux XDG autostart <c>.desktop</c> filename.</summary>
    public static string StartupLinuxFile => s_embedded?.StartupLinuxFile ?? ClientBrandValues.StartupLinuxFile;

    /// <summary>Primary brand theme color hex.</summary>
    public static string ThemeColorHex => s_embedded?.ThemeColorHex ?? ClientBrandValues.ThemeColorHex;

    /// <summary>Hex tile background behind the logo mark.</summary>
    public static string TileColorHex => s_embedded?.TileColorHex ?? ClientBrandValues.TileColorHex;

    /// <summary>Optional prefilled server host for whitelabel builds.</summary>
    public static string DefaultServerHost => s_embedded?.DefaultServerHost ?? ClientBrandValues.DefaultServerHost;

    /// <summary>Optional prefilled organization slug for whitelabel builds.</summary>
    public static string DefaultOrganizationSlug => s_embedded?.DefaultOrganizationSlug ?? ClientBrandValues.DefaultOrganizationSlug;

    /// <summary>Base HTTPS URL for the brand's stable release channel manifest and assets.</summary>
    public static string ReleaseBaseUrl => s_embedded?.ReleaseBaseUrl ?? ClientBrandValues.ReleaseBaseUrl;

    /// <summary>Optional base64-encoded SubjectPublicKeyInfo ECDSA P-256 public key for manifest verification.</summary>
    public static string ReleasePublicKeySpkiBase64 => s_embedded?.ReleasePublicKeySpkiBase64 ?? ClientBrandValues.ReleasePublicKeySpkiBase64;

    /// <summary>Semantic version string for the packaged client.</summary>
    public static string BuildVersion => s_embedded?.BuildVersion ?? ClientBrandValues.BuildVersion;

    /// <summary>
    /// Reads the brand's <c>.ico</c> bytes from the running Windows executable's <c>NXLOGO_ICO</c> resource, or
    /// <see langword="null"/> when no runtime logo is embedded.
    /// </summary>
    public static byte[]? ReadEmbeddedLogoIco()
        => EmbeddedBrandResources.ReadResource(EmbeddedBrandResources.LogoIcoResourceName);

    /// <summary>
    /// Reads the brand's <c>.png</c> bytes from the running Windows executable's <c>NXLOGO_PNG</c> resource, or
    /// <see langword="null"/> when no runtime logo is embedded.
    /// </summary>
    public static byte[]? ReadEmbeddedLogoPng()
        => EmbeddedBrandResources.ReadResource(EmbeddedBrandResources.LogoPngResourceName);
}
