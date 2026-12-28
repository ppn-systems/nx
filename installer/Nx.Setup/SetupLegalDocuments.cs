// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text;

namespace Nx.Setup;

/// <summary>Loads embedded bilingual Terms of Use &amp; Personal Data Privacy Policy documents and substitutes brand metadata.</summary>
internal static class SetupLegalDocuments
{
    private const string VietnameseResourceName = "Nx.Setup.Legal.terms-and-privacy.vi.txt";
    private const string EnglishResourceName = "Nx.Setup.Legal.terms-and-privacy.en.txt";
    private const string LicenseContactEmail = "ppn.system@gmail.com";

    private static readonly Lazy<string> s_vietnameseTemplate = new(static () => LoadEmbeddedTemplate(VietnameseResourceName));
    private static readonly Lazy<string> s_englishTemplate = new(static () => LoadEmbeddedTemplate(EnglishResourceName));

    /// <summary>Formats the storage company identifier into a human-readable publisher name.</summary>
    internal static string FormatPublisherName(string companyName)
    {
        if (string.IsNullOrWhiteSpace(companyName) || string.Equals(companyName.Trim(), "PPNSystems", StringComparison.OrdinalIgnoreCase))
        {
            return "PPN Systems";
        }

        return companyName.Trim();
    }

    /// <summary>Renders the localized Terms of Use &amp; Personal Data Privacy Policy with brand-specific paths and CRLF line breaks.</summary>
    internal static string GetTermsAndPrivacyDocument(
        string displayName,
        string companyName,
        SetupLanguage language,
        string? storageProduct = null)
    {
        string effectiveDisplayName = string.IsNullOrWhiteSpace(displayName) ? "Nx" : displayName.Trim();
        string effectiveStorageCompany = string.IsNullOrWhiteSpace(companyName) ? "PPNSystems" : companyName.Trim();
        string publisherName = FormatPublisherName(effectiveStorageCompany);
        string effectiveProduct = string.IsNullOrWhiteSpace(storageProduct) ? effectiveDisplayName : storageProduct.Trim();

        string installBinPath = $@"%LocalAppData%\Programs\{effectiveDisplayName}";
        string machineInstallBinPath = $@"%ProgramFiles%\{effectiveDisplayName}";
        string localDataPath = $@"%LocalAppData%\{effectiveStorageCompany}\{effectiveProduct}";

        string template = language == SetupLanguage.Vietnamese
            ? s_vietnameseTemplate.Value
            : s_englishTemplate.Value;

        string rendered = template
            .Replace("{{PRODUCT_NAME}}", effectiveDisplayName, StringComparison.Ordinal)
            .Replace("{{PUBLISHER_NAME}}", publisherName, StringComparison.Ordinal)
            .Replace("{{INSTALL_BIN_PATH}}", installBinPath, StringComparison.Ordinal)
            .Replace("{{MACHINE_INSTALL_BIN_PATH}}", machineInstallBinPath, StringComparison.Ordinal)
            .Replace("{{LOCAL_DATA_PATH}}", localDataPath, StringComparison.Ordinal)
            .Replace("{{LICENSE_CONTACT_EMAIL}}", LicenseContactEmail, StringComparison.Ordinal);

        return rendered
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    private static string LoadEmbeddedTemplate(string resourceName)
    {
        using Stream stream = typeof(SetupLegalDocuments).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded legal document resource '{resourceName}'.");

        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
