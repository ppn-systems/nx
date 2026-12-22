// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Nx.Abstractions.Storage;
using Nx.Domain.Storage;
using Nx.Sidecar.Configuration;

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

            string filePath = ResolveDevObjectPath(options.LocalStorageDir, organizationId, objectId);
            string? parentDir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                _ = Directory.CreateDirectory(parentDir);
            }

            using FileStream fs = new(filePath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await httpRequest.Body.CopyToAsync(fs, ct).ConfigureAwait(false);
            await fs.FlushAsync(ct).ConfigureAwait(false);
            return Results.Ok();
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

            return Results.File(filePath, verified.ContentType);
        });
    }

    private static string ResolveDevObjectPath(string rootDir, Guid organizationId, Guid objectId)
    {
        string organizationFolder = Path.Combine(rootDir, organizationId.ToString("N"));
        return Path.Combine(organizationFolder, objectId.ToString("N"));
    }
}
