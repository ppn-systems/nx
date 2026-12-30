// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.UI.Core.Updates;

namespace Nx.Install.Infrastructure.Releases;

/// <summary>GitHub release item returned by the public releases API.</summary>
public sealed class GitHubReleaseItem
{
    /// <summary>Git tag name.</summary>
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = string.Empty;

    /// <summary>Whether the release is a draft.</summary>
    [JsonPropertyName("draft")]
    public bool Draft { get; set; }

    /// <summary>Whether the release is marked as a prerelease.</summary>
    [JsonPropertyName("prerelease")]
    public bool Prerelease { get; set; }

    /// <summary>HTML URL to the release page.</summary>
    [JsonPropertyName("html_url")]
    public string HtmlUrl { get; set; } = string.Empty;

    /// <summary>Uploaded release assets.</summary>
    [JsonPropertyName("assets")]
    public List<GitHubReleaseAsset> Assets { get; set; } = [];
}

/// <summary>Uploaded asset entry inside a <see cref="GitHubReleaseItem"/>.</summary>
public sealed class GitHubReleaseAsset
{
    /// <summary>Asset file name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>Direct HTTPS download URL.</summary>
    [JsonPropertyName("browser_download_url")]
    public string BrowserDownloadUrl { get; set; } = string.Empty;

    /// <summary>File size in bytes.</summary>
    [JsonPropertyName("size")]
    public long Size { get; set; }

    /// <summary>Optional digest string such as <c>sha256:...</c>.</summary>
    [JsonPropertyName("digest")]
    public string? Digest { get; set; }
}

/// <summary>Source-generated JSON context for GitHub Releases API fallback under Native AOT.</summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GitHubReleaseItem[]))]
internal partial class GitHubReleaseJsonContext : JsonSerializerContext
{
}

/// <summary>Fallback <see cref="IReleaseCatalog"/> querying GitHub Releases when no static manifest is present.</summary>
public sealed class GitHubReleasesApiCatalog : IReleaseCatalog
{
    private readonly HttpClient _httpClient;

    /// <summary>Initializes a new <see cref="GitHubReleasesApiCatalog"/>.</summary>
    public GitHubReleasesApiCatalog(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
    }

    /// <summary>Builds the GitHub Releases API URL from a <c>github.com</c> release download base URL.</summary>
    public static bool TryBuildReleasesApiUrl(string? releaseBaseUrl, out string apiUrl)
    {
        apiUrl = string.Empty;
        if (!Uri.TryCreate(releaseBaseUrl, UriKind.Absolute, out Uri? uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return false;
        }

        apiUrl = $"https://api.github.com/repos/{segments[0]}/{segments[1]}/releases?per_page=100";
        return true;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);
        if (!string.IsNullOrWhiteSpace(brand.ReleasePublicKeySpkiBase64)
            || !TryBuildReleasesApiUrl(brand.ReleaseBaseUrl, out string apiUrl))
        {
            return [];
        }

        using HttpRequestMessage request = new(HttpMethod.Get, apiUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Nx-Install", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        HttpResponseMessage answer;
        try
        {
            answer = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("The release list did not answer in time.", ex);
        }

        using HttpResponseMessage response = answer;
        _ = response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseAvailableReleases(
            json,
            brand.AssemblyName,
            ReleaseDecision.EditionArchitecture(RuntimeInformation.ProcessArchitecture, RuntimeInformation.OSArchitecture));
    }

    internal static List<ReleasePackage> ParseAvailableReleases(
        string json,
        string assemblyName,
        Architecture architecture)
    {
        GitHubReleaseItem[] releases = JsonSerializer.Deserialize(json, GitHubReleaseJsonContext.Default.GitHubReleaseItemArray)
            ?? [];

        // The archive of the target win-x64 is <App>-<version>-windows-x64.zip.
        string[] suffixes = [.. ReleaseDecision.WindowsTargets(architecture).Select(static t => $"-windows-{t["win-".Length..]}.zip")];
        List<ReleasePackage> stable = [];
        List<ReleasePackage> prereleases = [];

        foreach (GitHubReleaseItem release in releases)
        {
            if (release.Draft)
            {
                continue;
            }

            GitHubReleaseAsset? asset = suffixes
                .Select(suffix => FindAsset(release.Assets, assemblyName, suffix))
                .FirstOrDefault(static found => found is not null);
            if (asset is null)
            {
                continue;
            }

            string versionText = release.TagName.Trim().TrimStart('v', 'V');
            if (!ReleaseVersion.TryParse(versionText, out _))
            {
                versionText = "0.0.0";
            }

            // Without a digest the download could not be verified, so the release is not offered.
            string sha256 = asset.Digest is { } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
                ? digest["sha256:".Length..].Trim()
                : string.Empty;
            if (!ReleaseManifestVerifier.IsValidSha256Hex(sha256))
            {
                continue;
            }

            ReleasePackage option = new(
                Version: versionText,
                Channel: release.Prerelease ? "prerelease" : "stable",
                IsPrerelease: release.Prerelease,
                ReleaseNotesUrl: ReleaseManifestVerifier.IsHttpsUrl(release.HtmlUrl) ? release.HtmlUrl : string.Empty,
                Artifact: new ReleaseArtifactEntry
                {
                    Url = asset.BrowserDownloadUrl,
                    Sha256 = sha256,
                    SizeBytes = asset.Size,
                    FileName = asset.Name,
                });

            if (release.Prerelease)
            {
                prereleases.Add(option);
            }
            else
            {
                stable.Add(option);
            }
        }

        stable.Sort(ComparePackagesDescending);
        prereleases.Sort(ComparePackagesDescending);

        List<ReleasePackage> ordered = new(stable.Count + prereleases.Count);
        ordered.AddRange(stable);
        ordered.AddRange(prereleases);
        return ordered;
    }

    private static int ComparePackagesDescending(ReleasePackage left, ReleasePackage right)
    {
        bool leftParsed = ReleaseVersion.TryParse(left.Version, out ReleaseVersion leftVersion);
        bool rightParsed = ReleaseVersion.TryParse(right.Version, out ReleaseVersion rightVersion);
        if (leftParsed && rightParsed)
        {
            return rightVersion.CompareTo(leftVersion);
        }

        if (leftParsed != rightParsed)
        {
            return leftParsed ? -1 : 1;
        }

        return StringComparer.OrdinalIgnoreCase.Compare(right.Version, left.Version);
    }

    private static GitHubReleaseAsset? FindAsset(
        List<GitHubReleaseAsset> assets,
        string assemblyName,
        string archSuffix)
    {
        string prefix = assemblyName + "-";
        foreach (GitHubReleaseAsset asset in assets)
        {
            if (asset.Size > 0
                && ReleaseManifestVerifier.IsHttpsUrl(asset.BrowserDownloadUrl)
                && asset.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && asset.Name.EndsWith(archSuffix, StringComparison.OrdinalIgnoreCase))
            {
                return asset;
            }
        }

        return null;
    }
}
