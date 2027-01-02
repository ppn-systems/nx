// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text.Json.Serialization;

namespace Nx.Releases.Branding;

/// <summary>
/// Runtime brand metadata stamped into a Windows executable's <c>NXBRAND</c> Win32 <c>RT_RCDATA</c> resource so one
/// compiled desktop shell can be packaged for any brand without recompiling.
/// </summary>
internal sealed class EmbeddedBrandPayload
{
    public string? Slug { get; set; }

    public string? DisplayName { get; set; }

    public string? WorkspaceTitle { get; set; }

    public string? AssemblyName { get; set; }

    public string? ExecutableFileName { get; set; }

    public string? InstallerExecutableFileName { get; set; }

    public string? ApplicationId { get; set; }

    public string? StorageCompany { get; set; }

    public string? StorageProduct { get; set; }

    public string? StartupWindowsFile { get; set; }

    public string? StartupMacLabel { get; set; }

    public string? StartupLinuxFile { get; set; }

    public string? ThemeColorHex { get; set; }

    public string? TileColorHex { get; set; }

    public string? DefaultServerHost { get; set; }

    public string? DefaultOrganizationSlug { get; set; }

    public string? ReleaseBaseUrl { get; set; }

    public string? ReleasePublicKeySpkiBase64 { get; set; }

    public string? BuildVersion { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(EmbeddedBrandPayload))]
internal sealed partial class EmbeddedBrandJsonContext : JsonSerializerContext
{
}
