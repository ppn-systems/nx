// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Localization;
using Nx.Web.Services;
using Xunit;

namespace Nx.Web.Tests.Guards;

public sealed class PortalBrandTests
{
    [Fact]
    public void PortalBrand_DefaultLeavesStringsAndLogoUnchanged()
    {
        PortalBrand brand = new();

        Assert.True(brand.IsDefault);
        Assert.Equal("img/logo.png", brand.LogoPath);
        Assert.Equal("Quản trị Nx", brand.ApplyTo("App_Title", "Quản trị Nx", isEnglish: false));
        Assert.Equal("Logo của tổ chức được đổi trong ứng dụng Nx, ở phần Cài đặt.", brand.ApplyTo("Settings_Logo_InApp", "Logo của tổ chức được đổi trong ứng dụng Nx, ở phần Cài đặt.", isEnglish: false));
    }

    [Fact]
    public void PortalBrand_StoReplacesTitleAndStandaloneNx()
    {
        PortalBrand brand = new();
        brand.ApplyResolved(
            domain: "sto.asia",
            name: "STO",
            adminTitleVi: "Quản trị STO",
            adminTitleEn: "STO Admin",
            logoPath: "brands/sto.asia/logo.png",
            defaultServerHost: "api.sto.asia",
            defaultOrganizationSlug: string.Empty);

        Assert.False(brand.IsDefault);
        Assert.Equal("brands/sto.asia/logo.png", brand.LogoPath);
        Assert.Equal("api.sto.asia", brand.DefaultServerHost);
        Assert.Equal("Quản trị STO", brand.ApplyTo("App_Title", "Quản trị Nx", isEnglish: false));
        Assert.Equal("STO Admin", brand.ApplyTo("App_Title", "Nx Admin", isEnglish: true));
        Assert.Equal(
            "Logo của tổ chức được đổi trong ứng dụng STO, ở phần Cài đặt.",
            brand.ApplyTo("Settings_Logo_InApp", "Logo của tổ chức được đổi trong ứng dụng Nx, ở phần Cài đặt.", isEnglish: false));
        Assert.Equal("Nxx", brand.ApplyTo("Other", "Nxx", isEnglish: false));
    }

    [Fact]
    public void BrandedStringLocalizer_TransformsLookedUpStringsAndPreservesNotFound()
    {
        PortalBrand brand = new();
        brand.ApplyResolved(
            domain: "sto.asia",
            name: "STO",
            adminTitleVi: "Quản trị STO",
            adminTitleEn: "STO Admin",
            logoPath: "brands/sto.asia/logo.png",
            defaultServerHost: "api.sto.asia",
            defaultOrganizationSlug: string.Empty);

        BrandedStringLocalizer localizer = new(new StubLocalizer(), brand);
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi-VN");
            Assert.Equal("Quản trị STO", localizer["App_Title"].Value);
            Assert.Equal("Tên dùng trong STO.", localizer["Channels_Fb_Name_Help"].Value);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("STO Admin", localizer["App_Title"].Value);
            Assert.True(localizer["Missing_Key"].ResourceNotFound);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void BrandJs_ResolvesExactAndSubdomainHosts_AndInjectsManifestDynamically()
    {
        string js = PortalAssets.ReadWwwroot("js/brand.js");

        Assert.Contains("resolveDomain", js, StringComparison.Ordinal);
        Assert.Contains("host.indexOf('.')", js, StringComparison.Ordinal);
        Assert.Contains("document.createElement('link')", js, StringComparison.Ordinal);
        Assert.Contains("manifest.webmanifest", js, StringComparison.Ordinal);
        Assert.Contains("is-branded", js, StringComparison.Ordinal);
        Assert.Contains("--brand-tile", js, StringComparison.Ordinal);
    }

    private sealed class StubLocalizer : IStringLocalizer
    {
        private static readonly Dictionary<string, string> s_values = new(StringComparer.Ordinal)
        {
            ["App_Title"] = "Quản trị Nx",
            ["Channels_Fb_Name_Help"] = "Tên dùng trong Nx.",
        };

        public LocalizedString this[string name]
            => s_values.TryGetValue(name, out string? value)
                ? new LocalizedString(name, value, resourceNotFound: false)
                : new LocalizedString(name, name, resourceNotFound: true);

        public LocalizedString this[string name, params object[] arguments]
            => new(name, string.Format(System.Globalization.CultureInfo.CurrentCulture, this[name].Value, arguments), this[name].ResourceNotFound);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures)
        {
            foreach (KeyValuePair<string, string> pair in s_values)
            {
                yield return new LocalizedString(pair.Key, pair.Value, resourceNotFound: false);
            }
        }
    }
}
