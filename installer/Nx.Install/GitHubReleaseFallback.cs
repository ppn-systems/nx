// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Updates;

namespace Nx.Install;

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

/// <summary>Resolves installable Windows packages from GitHub Releases.</summary>
internal static class GitHubReleaseFallback
{
    internal static bool TryBuildReleasesApiUrl(string? releaseBaseUrl, out string apiUrl)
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

        apiUrl = $"https://api.github.com/repos/{segments[0]}/{segments[1]}/releases?per_page=15";
        return true;
    }

    internal static async Task<IReadOnlyList<AvailableReleaseOption>> FetchAvailableReleaseOptionsAsync(
        HttpClient httpClient,
        string releaseBaseUrl,
        string assemblyName,
        Architecture architecture,
        CancellationToken cancellationToken)
    {
        if (!TryBuildReleasesApiUrl(releaseBaseUrl, out string apiUrl))
        {
            return [];
        }

        using HttpRequestMessage request = new(HttpMethod.Get, apiUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Nx-Install", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        _ = response.EnsureSuccessStatusCode();
        string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseAvailableReleaseOptions(json, assemblyName, architecture);
    }

    internal static List<AvailableReleaseOption> ParseAvailableReleaseOptions(
        string json,
        string assemblyName,
        Architecture architecture)
    {
        GitHubReleaseItem[] releases = JsonSerializer.Deserialize(json, GitHubReleaseJsonContext.Default.GitHubReleaseItemArray)
            ?? [];

        string primarySuffix = architecture == Architecture.Arm64 ? "-windows-arm64.zip" : "-windows-x64.zip";
        List<AvailableReleaseOption> stable = [];
        List<AvailableReleaseOption> prereleases = [];

        foreach (GitHubReleaseItem release in releases)
        {
            if (release.Draft
                || string.Equals(release.TagName, "channel-stable", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            GitHubReleaseAsset? asset = FindAsset(release.Assets, assemblyName, primarySuffix);
            if (asset is null && architecture == Architecture.Arm64)
            {
                asset = FindAsset(release.Assets, assemblyName, "-windows-x64.zip");
            }

            if (asset is null)
            {
                continue;
            }

            string versionText = release.TagName.Trim().TrimStart('v', 'V');
            if (!ReleaseVersion.TryParse(versionText, out _))
            {
                versionText = "0.0.0";
            }

            string sha256 = string.Empty;
            if (!string.IsNullOrWhiteSpace(asset.Digest)
                && asset.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                string candidate = asset.Digest["sha256:".Length..].Trim();
                if (ReleaseManifestVerifier.IsValidSha256Hex(candidate))
                {
                    sha256 = candidate;
                }
            }

            AvailableReleaseOption option = new(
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

        List<AvailableReleaseOption> ordered = new(stable.Count + prereleases.Count);
        ordered.AddRange(stable);
        ordered.AddRange(prereleases);
        return ordered;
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
