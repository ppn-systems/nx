// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Branding;
using Nx.UI.Core.Updates;

namespace Nx.Shell.Updates;

/// <summary>Fetches and cryptographically verifies the brand's static release channel manifest.</summary>
public sealed class ReleaseManifestClient
{
    private readonly HttpClient _httpClient;

    /// <summary>Creates the client.</summary>
    /// <param name="httpClient">The client to use; a new one with a limit of 20 seconds when null.</param>
    public ReleaseManifestClient(HttpClient? httpClient = null) =>
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Reads the manifest of this brand and checks it.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The manifest, or the reason it was refused.</returns>
    public async Task<(ReleaseChannelManifest? Manifest, string? Error)> FetchVerifiedManifestAsync(CancellationToken cancellationToken)
    {
        string baseUrl = ClientBrand.ReleaseBaseUrl.TrimEnd('/');
        if (!ReleaseManifestVerifier.IsHttpsUrl(baseUrl))
        {
            return (null, "Invalid release channel URL.");
        }

        string manifestUrl = $"{baseUrl}/{ClientBrand.Slug}-latest.json";
        string json = await _httpClient.GetStringAsync(manifestUrl, cancellationToken).ConfigureAwait(false);
        if (!ReleaseManifestVerifier.TryDeserializeAndVerify(
                json,
                ClientBrand.Slug,
                ClientBrand.ReleasePublicKeySpkiBase64,
                out ReleaseChannelManifest? manifest,
                out string? error))
        {
            return (null, error ?? "Manifest verification failed.");
        }

        return (manifest, null);
    }

    internal HttpClient HttpClient => _httpClient;
}
