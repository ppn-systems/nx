// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Core.Updates;

/// <summary>Fetches and cryptographically verifies a brand's static release channel manifest.</summary>
public static class ReleaseManifestClient
{
    /// <summary>Downloads <c>&lt;slug&gt;-latest.json</c> from an HTTPS release channel and verifies it.</summary>
    public static async Task<(ReleaseChannelManifest? Manifest, string? Error)> FetchVerifiedManifestAsync(
        HttpClient httpClient,
        string releaseBaseUrl,
        string brandSlug,
        string publicKeySpkiBase64,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(releaseBaseUrl);
        string baseUrl = releaseBaseUrl.TrimEnd('/');
        if (!ReleaseManifestVerifier.IsHttpsUrl(baseUrl))
        {
            return (null, "Invalid release channel URL.");
        }

        string json;
        try
        {
            json = await httpClient.GetStringAsync($"{baseUrl}/{brandSlug}-latest.json", cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The client's own timeout, not the caller giving up.
            throw new HttpRequestException("The release channel did not answer in time.", ex);
        }

        return ReleaseManifestVerifier.TryDeserializeAndVerify(
            json,
            brandSlug,
            publicKeySpkiBase64,
            out ReleaseChannelManifest? manifest,
            out string? error)
            ? (manifest, null)
            : (null, error ?? "Manifest verification failed.");
    }
}
