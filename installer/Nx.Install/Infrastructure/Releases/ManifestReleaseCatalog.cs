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
        (ReleaseChannelManifest? manifest, string? error) = await ReleaseManifestClient
            .FetchVerifiedManifestAsync(
                _httpClient,
                brand.ReleaseBaseUrl,
                brand.Slug,
                brand.ReleasePublicKeySpkiBase64,
                cancellationToken)
            .ConfigureAwait(false);
        if (manifest is null)
        {
            throw new InvalidOperationException(error);
        }

        ReleaseArtifactEntry? artifact = ReleaseDecision.SelectWindowsArtifact(
            manifest,
            ReleaseDecision.EditionArchitecture(RuntimeInformation.ProcessArchitecture, RuntimeInformation.OSArchitecture),
            installer: false);
        if (artifact is null)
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
