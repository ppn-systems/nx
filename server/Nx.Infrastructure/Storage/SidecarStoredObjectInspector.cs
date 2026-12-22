// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Infrastructure.Storage;

/// <summary>
/// Probes and deletes stored objects without holding any S3 credential: it signs a Host-only <c>HEAD</c> or <c>DELETE</c>
/// ticket, exchanges it at the sidecar's existing <c>/storage/presign</c> endpoint and then calls object storage with
/// the returned presigned URL. Every failure maps to <see cref="StoredObjectProbeStatus.Unavailable"/> or <see langword="false"/>.
/// </summary>
public sealed class SidecarStoredObjectInspector : IStoredObjectInspector
{
    private static readonly TimeSpan s_callTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_ticketLifetime = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http;
    private readonly Uri _presignEndpoint;
    private readonly IStorageTicketSigner _signer;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="SidecarStoredObjectInspector"/>.</summary>
    public SidecarStoredObjectInspector(HttpClient http, string sidecarInternalUrl, IStorageTicketSigner signer, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrWhiteSpace(sidecarInternalUrl);
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(time);

        _http = http;
        _presignEndpoint = new Uri(sidecarInternalUrl.TrimEnd('/') + "/storage/presign", UriKind.Absolute);
        _signer = signer;
        _time = time;
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any transport failure means the object state is unknown.")]
    public async Task<StoredObjectProbe> HeadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
    {
        StoredObjectProbe unavailable = new(StoredObjectProbeStatus.Unavailable, 0, string.Empty);
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(s_callTimeout);
        try
        {
            string? url = await this.PresignAsync(StoragePresignMethod.Head, organizationId, objectId, objectKey, timeout.Token).ConfigureAwait(false);
            if (url is null)
            {
                return unavailable;
            }

            using HttpRequestMessage request = new(HttpMethod.Head, new Uri(url, UriKind.Absolute));
            using HttpResponseMessage response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new StoredObjectProbe(StoredObjectProbeStatus.Missing, 0, string.Empty);
            }

            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is not { } length)
            {
                return unavailable;
            }

            string contentType = response.Content.Headers.ContentType?.ToString() ?? string.Empty;
            return new StoredObjectProbe(StoredObjectProbeStatus.Found, length, contentType);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return unavailable;
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any transport failure means the object state is unknown.")]
    public async Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(s_callTimeout);
        try
        {
            string? url = await this.PresignAsync(StoragePresignMethod.Delete, organizationId, objectId, objectKey, timeout.Token).ConfigureAwait(false);
            if (url is null)
            {
                return false;
            }

            using HttpRequestMessage request = new(HttpMethod.Delete, new Uri(url, UriKind.Absolute));
            using HttpResponseMessage response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return false;
        }
    }

    private async Task<string?> PresignAsync(
        string method,
        OrganizationId organizationId,
        StorageObjectId objectId,
        string objectKey,
        CancellationToken ct)
    {
        string ticket = _signer.Sign(new StoragePresignTicket
        {
            Method = method,
            OrganizationId = organizationId,
            ObjectId = objectId,
            ObjectKey = objectKey,
            ContentType = "application/octet-stream",
            SizeBytes = 0,
            ExpiresAtUnixMs = _time.GetUtcNow().Add(s_ticketLifetime).ToUnixTimeMilliseconds(),
        });

        using HttpResponseMessage response = await _http.PostAsJsonAsync(
            _presignEndpoint,
            new SidecarInspectorPresignRequest(ticket),
            SidecarInspectorJsonContext.Default.SidecarInspectorPresignRequest,
            ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        SidecarInspectorPresignResponse? payload = await response.Content
            .ReadFromJsonAsync(SidecarInspectorJsonContext.Default.SidecarInspectorPresignResponse, ct)
            .ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(payload?.Url) ? null : payload.Url;
    }
}
