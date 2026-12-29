// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text;

namespace Nx.Install.Domain;

/// <summary>The English terms, embedded in the installer so that opening it without the MSI does not skip them.</summary>
public static class LegalTerms
{
    /// <summary>The terms of <paramref name="brand"/> as plain text, one line a paragraph.</summary>
    public static string Render(BrandInstallProfile brand)
    {
        ArgumentNullException.ThrowIfNull(brand);
        using Stream stream = typeof(LegalTerms).Assembly.GetManifestResourceStream("terms.en.txt")
            ?? throw new InvalidOperationException("The terms are not embedded.");
        using StreamReader reader = new(stream, Encoding.UTF8);
        StringBuilder text = new(reader.ReadToEnd());
        _ = text
            .Replace("{{PRODUCT_NAME}}", brand.DisplayName)
            .Replace("{{PUBLISHER_NAME}}", brand.StorageCompany == "PPNSystems" ? "PPN Systems" : brand.StorageCompany)
            .Replace("{{INSTALL_BIN_PATH}}", $@"%ProgramFiles%\{brand.AssemblyName}")
            .Replace("{{LOCAL_DATA_PATH}}", $@"%LocalAppData%\{brand.StorageCompany}\{brand.StorageProduct}")
            .Replace("{{LICENSE_CONTACT_EMAIL}}", "ppn.system@gmail.com")
            .Replace("### ", string.Empty)
            .Replace("## ", string.Empty)
            .Replace("# ", string.Empty)
            .Replace("\r\n", "\n")
            .Replace("\n", "\r\n");
        return text.ToString();
    }
}
