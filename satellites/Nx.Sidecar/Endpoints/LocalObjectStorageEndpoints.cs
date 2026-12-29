// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Nx.Abstractions.Storage;
using Nx.Domain.Storage;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Storage;

namespace Nx.Sidecar.Endpoints;

/// <summary>
/// Maps development-only local filesystem object upload and download endpoints.
/// </summary>
internal static class LocalObjectStorageEndpoints
{
    public static void MapLocalObjectStorageEndpoints(this WebApplication app)
    {
        _ = app.MapPut("/storage/objects/{organizationId:guid}/{objectId:guid}", async (
            Guid organizationId,
            Guid objectId,
            string? ticket,
            HttpRequest httpRequest,
            IStorageTicketSigner signer,
            SidecarOptions options,
            TimeProvider timeProvider,
            CancellationToken ct) =>
        {
            if (!signer.TryVerify(ticket, timeProvider.GetUtcNow(), out StoragePresignTicket? verified)
                || verified is null
                || !string.Equals(verified.Method, StoragePresignMethod.Put, StringComparison.Ordinal)
                || verified.OrganizationId.Value != organizationId
                || verified.ObjectId.Value != objectId)
            {
                return Results.Unauthorized();
            }

            // The same answers as an object store gives to an upload link: 403 without the signed condition, 412 for a
            // key that exists.
            if (!string.Equals(httpRequest.Headers[UploadPrecondition.Header], UploadPrecondition.Value, StringComparison.Ordinal))
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }

            string filePath = ResolveDevObjectPath(options.LocalStorageDir, organizationId, objectId);
            bool stored = await TryWriteOnceAsync(filePath, httpRequest.Body, ct).ConfigureAwait(false);
            return stored ? Results.Ok() : Results.StatusCode(StatusCodes.Status412PreconditionFailed);
        });

        _ = app.MapGet("/storage/objects/{organizationId:guid}/{objectId:guid}", (
            Guid organizationId,
            Guid objectId,
            string? ticket,
            IStorageTicketSigner signer,
            SidecarOptions options,
            TimeProvider timeProvider) =>
        {
            if (!signer.TryVerify(ticket, timeProvider.GetUtcNow(), out StoragePresignTicket? verified)
                || verified is null
                || !string.Equals(verified.Method, StoragePresignMethod.Get, StringComparison.Ordinal)
                || verified.OrganizationId.Value != organizationId
                || verified.ObjectId.Value != objectId)
            {
                return Results.Unauthorized();
            }

            string filePath = ResolveDevObjectPath(options.LocalStorageDir, organizationId, objectId);
            if (!File.Exists(filePath))
            {
                return Results.NotFound();
            }

            return Results.File(filePath, verified.ContentType, DownloadFileName.For(verified));
        });
    }

    // A body that breaks off leaves nothing under the key, and of two uploads at the same moment one wins.
    private static async Task<bool> TryWriteOnceAsync(string filePath, Stream body, CancellationToken ct)
    {
        string? parentDir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(parentDir))
        {
            _ = Directory.CreateDirectory(parentDir);
        }

        string partPath = $"{filePath}.{Guid.NewGuid():N}.part";
        try
        {
            FileStream part = new(partPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await using (part.ConfigureAwait(false))
            {
                await body.CopyToAsync(part, ct).ConfigureAwait(false);
            }

            try
            {
                File.Move(partPath, filePath, overwrite: false);
                return true;
            }
            catch (IOException) when (File.Exists(filePath))
            {
                return false;
            }
        }
        finally
        {
            File.Delete(partPath);
        }
    }

    private static string ResolveDevObjectPath(string rootDir, Guid organizationId, Guid objectId)
    {
        string organizationFolder = Path.Combine(rootDir, organizationId.ToString("N"));
        return Path.Combine(organizationFolder, objectId.ToString("N"));
    }
}
