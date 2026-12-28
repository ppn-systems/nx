// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;
using Nx.UI.Core.Updates;

namespace Nx.Install.Infrastructure.Releases;

/// <summary>Primary <see cref="IReleaseCatalog"/> backed by the brand's signed static <c>-latest.json</c> manifest.</summary>
public sealed class ManifestReleaseCatalog : IReleaseCatalog
{
    private readonly HttpClient _httpClient;

    /// <summary>Initializes a new <see cref="ManifestReleaseCatalog"/>.</summary>
    public ManifestReleaseCatalog(HttpClient httpClient)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        _httpClient = httpClient;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);
        string manifestUrl = $"{brand.ReleaseBaseUrl.TrimEnd('/')}/{brand.Slug}-latest.json";
        string manifestJson = await _httpClient.GetStringAsync(manifestUrl, cancellationToken).ConfigureAwait(false);

        if (!ReleaseManifestVerifier.TryDeserializeAndVerify(
                manifestJson,
                brand.Slug,
                brand.ReleasePublicKeySpkiBase64,
                out ReleaseChannelManifest? manifest,
                out string? error)
            || manifest is null)
        {
            throw new InvalidOperationException(error ?? "Release manifest verification failed.");
        }

        string targetKey = RuntimeInformation.OSArchitecture == Architecture.Arm64 && manifest.Artifacts.ContainsKey("win-arm64")
            ? "win-arm64"
            : "win-x64";

        if (!manifest.Artifacts.TryGetValue(targetKey, out ReleaseArtifactEntry? artifact))
        {
            return [];
        }

        return
        [
            new ReleasePackage(
                manifest.Version,
                manifest.Channel,
                IsPrerelease: false,
                manifest.ReleaseNotesUrl,
                artifact),
        ];
    }
}
