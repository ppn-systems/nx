// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;

namespace Nx.Infrastructure.Storage;

/// <summary>
/// Writes generated objects without holding any S3 credential: it signs a Host-side ticket, exchanges it at the sidecar's
/// existing <c>/storage/presign</c> endpoint and then calls object storage with the returned presigned URL.
/// Failures return <see langword="false"/> / <see langword="null"/>; response bodies and URLs are never surfaced.
/// An upload link writes a key once, and a job that runs again writes the same key: <see cref="PutAsync"/> first deletes
/// what an earlier attempt may have left there.
/// </summary>
public sealed class SidecarStoredObjectWriter : IStoredObjectWriter, IStorageLinkIssuer
{
    private static readonly TimeSpan s_putTimeout = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_presignTimeout = TimeSpan.FromSeconds(10);

    // Ends before the five seconds of the handler that waits for it, with room for its database work.
    private static readonly TimeSpan s_linkTimeout = TimeSpan.FromSeconds(3);

    private readonly HttpClient _http;
    private readonly Uri _presignEndpoint;
    private readonly IStorageTicketSigner _signer;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="SidecarStoredObjectWriter"/>.</summary>
    public SidecarStoredObjectWriter(HttpClient http, string sidecarInternalUrl, IStorageTicketSigner signer, TimeProvider time)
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
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any transport failure means the object was not stored; details are never surfaced.")]
    public async Task<bool> PutAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        string objectKey,
        string contentType,
        Stream content,
        long length,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentException.ThrowIfNullOrWhiteSpace(objectKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(s_putTimeout);
        try
        {
            await this.DeleteEarlierAttemptAsync(organizationId, objectId, objectKey, timeout.Token).ConfigureAwait(false);
            SidecarInspectorPresignResponse? link = await this.PresignAsync(StoragePresignMethod.Put, organizationId, objectId, objectKey, contentType, length, timeout.Token).ConfigureAwait(false);
            if (link is null)
            {
                return false;
            }

            using StreamContent body = new(content);
            body.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            body.Headers.ContentLength = length;
            using HttpRequestMessage request = new(HttpMethod.Put, new Uri(link.Url, UriKind.Absolute)) { Content = body };
            if (link.Headers is not null)
            {
                foreach ((string name, string value) in link.Headers)
                {
                    _ = request.Headers.TryAddWithoutValidation(name, value);
                }
            }

            using HttpResponseMessage response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return false;
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any transport failure means no URL is available; details are never surfaced.")]
    public async Task<string?> PresignDownloadAsync(
        OrganizationId organizationId,
        StorageObjectId objectId,
        string objectKey,
        string contentType,
        long sizeBytes,
        CancellationToken ct)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(s_presignTimeout);
        try
        {
            SidecarInspectorPresignResponse? link = await this.PresignAsync(StoragePresignMethod.Get, organizationId, objectId, objectKey, contentType, sizeBytes, timeout.Token).ConfigureAwait(false);
            return link?.Url;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <inheritdoc />
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any transport failure means no link is available; details are never surfaced.")]
    public async Task<StorageLink?> IssueAsync(StoragePresignTicket ticket, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        using CancellationTokenSource deadline = new(s_linkTimeout, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            SidecarInspectorPresignResponse? link = await this.RedeemAsync(_signer.Sign(ticket), linked.Token).ConfigureAwait(false);
            return link is null ? null : new StorageLink(link.Url, link.Headers ?? new Dictionary<string, string>(StringComparer.Ordinal));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            return null;
        }
    }

    // Best effort: where the delete does not arrive, the write of an existing key is refused and the job runs again.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Any transport failure leaves the key as it was; the upload then tells.")]
    private async Task DeleteEarlierAttemptAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(s_presignTimeout);
        try
        {
            SidecarInspectorPresignResponse? link = await this.PresignAsync(StoragePresignMethod.Delete, organizationId, objectId, objectKey, "application/octet-stream", 0, timeout.Token).ConfigureAwait(false);
            if (link is not null)
            {
                using HttpRequestMessage request = new(HttpMethod.Delete, new Uri(link.Url, UriKind.Absolute));
                using HttpResponseMessage response = await _http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
        }
    }

    private async Task<SidecarInspectorPresignResponse?> PresignAsync(
        string method,
        OrganizationId organizationId,
        StorageObjectId objectId,
        string objectKey,
        string contentType,
        long sizeBytes,
        CancellationToken ct)
    {
        string ticket = _signer.Sign(new StoragePresignTicket
        {
            Method = method,
            OrganizationId = organizationId,
            ObjectId = objectId,
            ObjectKey = objectKey,
            ContentType = contentType,
            SizeBytes = sizeBytes,
            // A link ends with its ticket, and the export download says it lasts this long.
            ExpiresAtUnixMs = _time.GetUtcNow().Add(StorageDomainPolicy.TicketLifetime).ToUnixTimeMilliseconds(),
        });

        return await this.RedeemAsync(ticket, ct).ConfigureAwait(false);
    }

    private async Task<SidecarInspectorPresignResponse?> RedeemAsync(string ticket, CancellationToken ct)
    {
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
        return string.IsNullOrWhiteSpace(payload?.Url) ? null : payload;
    }
}

/// <summary>Writer registered when the sidecar internal URL is unset: nothing is ever stored and no URL is ever produced.</summary>
public sealed class UnavailableStoredObjectWriter : IStoredObjectWriter
{
    /// <inheritdoc />
    public Task<bool> PutAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, string contentType, Stream content, long length, CancellationToken ct)
        => Task.FromResult(false);

    /// <inheritdoc />
    public Task<string?> PresignDownloadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, string contentType, long sizeBytes, CancellationToken ct)
        => Task.FromResult<string?>(null);
}
