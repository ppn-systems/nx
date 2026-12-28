// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.RegularExpressions;

namespace Nx.Web.Services;

/// <summary>
/// Runtime host-resolved brand metadata for the multi-domain admin portal (populated from <c>wwwroot/js/brand.js</c>).
/// </summary>
internal sealed partial class PortalBrand
{
    public string Domain { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public string AdminTitleVi { get; private set; } = string.Empty;

    public string AdminTitleEn { get; private set; } = string.Empty;

    public string LogoPath { get; private set; } = "img/logo.png";

    public string DefaultServerHost { get; private set; } = string.Empty;

    public string DefaultOrganizationSlug { get; private set; } = string.Empty;

    public bool IsDefault => this.Domain.Length == 0 || this.Name.Length == 0;

    public void ApplyResolved(
        string? domain,
        string? name,
        string? adminTitleVi,
        string? adminTitleEn,
        string? logoPath,
        string? defaultServerHost,
        string? defaultOrganizationSlug)
    {
        this.Domain = domain?.Trim() ?? string.Empty;
        this.Name = name?.Trim() ?? string.Empty;
        this.AdminTitleVi = adminTitleVi?.Trim() ?? string.Empty;
        this.AdminTitleEn = adminTitleEn?.Trim() ?? string.Empty;
        this.LogoPath = string.IsNullOrWhiteSpace(logoPath) ? "img/logo.png" : logoPath.Trim();
        this.DefaultServerHost = defaultServerHost?.Trim() ?? string.Empty;
        this.DefaultOrganizationSlug = defaultOrganizationSlug?.Trim() ?? string.Empty;
    }

    public string ApplyTo(string key, string value, bool isEnglish)
    {
        if (this.IsDefault)
        {
            return value;
        }

        if (string.Equals(key, "App_Title", StringComparison.Ordinal))
        {
            string title = isEnglish ? this.AdminTitleEn : this.AdminTitleVi;
            return title.Length > 0 ? title : this.Name;
        }

        return StandaloneNxPattern().Replace(value, this.Name);
    }

    [GeneratedRegex(@"\bNx\b", RegexOptions.CultureInvariant)]
    private static partial Regex StandaloneNxPattern();
}
