// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Text.RegularExpressions;
using Nx.Releases.Branding;

namespace Nx.UI.Core.Storage;

/// <summary>
/// Centralized client local application data directories and well-known file paths.
/// </summary>
public static partial class ClientStoragePaths
{
    /// <summary>Root per-user local application data directory (<c>%LocalAppData%/&lt;Company&gt;/&lt;Product&gt;</c>).</summary>
    public static string AppDataRootDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        ClientBrand.StorageCompany,
        ClientBrand.StorageProduct);

    /// <summary>Path to persisted user preferences JSON.</summary>
    public static string PreferencesFilePath => Path.Combine(AppDataRootDirectory, "preferences.json");

    /// <summary>Path to persisted TOFU pinned server keys JSON.</summary>
    public static string KnownHostsFilePath => Path.Combine(AppDataRootDirectory, "known_hosts.json");

    /// <summary>Path to the protected session token vault (<c>sessions.bin</c>); holds tokens and the device id, never a password.</summary>
    public static string SessionVaultFilePath => Path.Combine(AppDataRootDirectory, "sessions.bin");

    /// <summary>Directory storing captured screenshot previews.</summary>
    public static string CapturesDirectory => Path.Combine(AppDataRootDirectory, "captures");

    /// <summary>Directory storing downloaded media previews.</summary>
    public static string MediaDirectory => Path.Combine(AppDataRootDirectory, "media");

    /// <summary>Directory holding one sub-directory per account scope (<see cref="SignIn.ServerScopeKey"/>).</summary>
    public static string ScopesDirectory => Path.Combine(AppDataRootDirectory, "scopes");

    /// <summary>
    /// The folder of the local store in an account's folder. The number is the file format: a later version that cannot
    /// read it takes the next number.
    /// </summary>
    public const string StoreFolderName = "store-1";

    /// <summary>Gets the folder of an account (<c>scopes/&lt;scopeKey&gt;</c>).</summary>
    /// <param name="scopeKey">A 16-character lowercase hex scope key.</param>
    /// <exception cref="ArgumentException">Thrown when the key is not 16 lowercase hex characters (blocks path traversal).</exception>
    public static string GetScopeDirectory(string scopeKey)
    {
        if (scopeKey is null || !ScopeKeyPattern().IsMatch(scopeKey))
        {
            throw new ArgumentException("Scope key must be 16 lowercase hex characters.", nameof(scopeKey));
        }

        return Path.Combine(ScopesDirectory, scopeKey);
    }

    /// <summary>Gets the folder of the local store of an account (<c>scopes/&lt;scopeKey&gt;/store-1</c>).</summary>
    /// <param name="scopeKey">A 16-character lowercase hex scope key.</param>
    /// <exception cref="ArgumentException">Thrown when the key is not 16 lowercase hex characters (blocks path traversal).</exception>
    public static string GetStoreDirectory(string scopeKey) => Path.Combine(GetScopeDirectory(scopeKey), StoreFolderName);

    /// <summary>
    /// Gets the path to the per-scope privacy notice acknowledgement record (<c>scopes/&lt;scopeKey&gt;/privacy_ack.json</c>).
    /// </summary>
    /// <param name="scopeKey">A 16-character lowercase hex scope key.</param>
    /// <exception cref="ArgumentException">Thrown when the key is not 16 lowercase hex characters (blocks path traversal).</exception>
    public static string GetPrivacyAckPath(string scopeKey)
    {
        if (scopeKey is null || !ScopeKeyPattern().IsMatch(scopeKey))
        {
            throw new ArgumentException("Scope key must be 16 lowercase hex characters.", nameof(scopeKey));
        }

        return Path.Combine(ScopesDirectory, scopeKey, "privacy_ack.json");
    }

    /// <summary>Returns whether <paramref name="scopeKey"/> is a valid scope key (16 lowercase hex characters).</summary>
    public static bool IsValidScopeKey(string? scopeKey) => scopeKey is not null && ScopeKeyPattern().IsMatch(scopeKey);

    /// <summary>Name of the per-scope folder that holds plaintext temporary video copies.</summary>
    public const string VideoOpenFolderName = "video-open";

    [GeneratedRegex("^[0-9a-f]{16}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ScopeKeyPattern();
}
