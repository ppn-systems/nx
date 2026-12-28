// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.Install.Abstractions;
using Nx.Install.Domain;

namespace Nx.Install.Infrastructure.Releases;

/// <summary>Composite <see cref="IReleaseCatalog"/> querying primary manifest first and falling back to GitHub Releases.</summary>
public sealed class FallbackReleaseCatalog : IReleaseCatalog
{
    private readonly IReleaseCatalog _primary;
    private readonly IReleaseCatalog _fallback;

    /// <summary>Initializes a new <see cref="FallbackReleaseCatalog"/>.</summary>
    public FallbackReleaseCatalog(IReleaseCatalog primary, IReleaseCatalog fallback)
    {
        ArgumentNullException.ThrowIfNull(primary);
        ArgumentNullException.ThrowIfNull(fallback);

        _primary = primary;
        _fallback = fallback;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReleasePackage>> ListAvailableAsync(BrandInstallProfile brand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(brand);

        List<ReleasePackage> results = [];
        HashSet<string> seenVersions = new(StringComparer.OrdinalIgnoreCase);

        try
        {
            IReadOnlyList<ReleasePackage> primaryPackages = await _primary
                .ListAvailableAsync(brand, cancellationToken)
                .ConfigureAwait(false);
            foreach (ReleasePackage package in primaryPackages)
            {
                if (seenVersions.Add(package.Version))
                {
                    results.Add(package);
                }
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            if (!string.IsNullOrWhiteSpace(brand.ReleasePublicKeySpkiBase64)
                || !GitHubReleasesApiCatalog.TryBuildReleasesApiUrl(brand.ReleaseBaseUrl, out _))
            {
                throw;
            }
        }

        if (string.IsNullOrWhiteSpace(brand.ReleasePublicKeySpkiBase64)
            && GitHubReleasesApiCatalog.TryBuildReleasesApiUrl(brand.ReleaseBaseUrl, out _))
        {
            try
            {
                IReadOnlyList<ReleasePackage> fallbackPackages = await _fallback
                    .ListAvailableAsync(brand, cancellationToken)
                    .ConfigureAwait(false);
                foreach (ReleasePackage package in fallbackPackages)
                {
                    if (seenVersions.Add(package.Version))
                    {
                        results.Add(package);
                    }
                }
            }
            catch (HttpRequestException) when (results.Count > 0)
            {
            }
        }

        if (results.Count == 0)
        {
            throw new BrandPackageNotFoundException($"No Windows release archive found for brand '{brand.Slug}'.");
        }

        return results;
    }
}
