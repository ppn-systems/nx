// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Storage;
using Nx.Domain.Storage;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Internal;
using Nx.Sidecar.Serialization;
using Nx.Sidecar.Storage;

namespace Nx.Sidecar.Endpoints;

/// <summary>
/// Maps the <c>/storage/presign</c> HTTP endpoint that converts signed tickets into S3 or dev-local URLs.
/// </summary>
internal static class PresignEndpoints
{
    public static void MapPresignEndpoints(this WebApplication app)
    {
        _ = app.MapPost("/storage/presign", (
            HttpRequest httpRequest,
            PresignRequest? request,
            IStorageTicketSigner signer,
            SidecarOptions options,
            TimeProvider timeProvider,
            ILogger<Program> logger) =>
        {
            DateTimeOffset nowUtc = timeProvider.GetUtcNow();
            if (request is null || !signer.TryVerify(request.Ticket, nowUtc, out StoragePresignTicket? ticket) || ticket is null)
            {
                logger.InvalidStorageTicket();
                return Results.Unauthorized();
            }

            if (options.HasS3Configured)
            {
                string publicEndpoint = options.S3PublicEndpoint ?? options.S3Endpoint!;
                string presignedUrl = S3SigV4Presigner.CreatePresignedUrl(
                    publicEndpoint,
                    options.S3Bucket!,
                    options.S3Region,
                    options.S3AccessKey!,
                    options.S3SecretKey!,
                    options.S3ForcePathStyle,
                    ticket.Method,
                    ticket.ObjectKey,
                    nowUtc,
                    StorageDomainPolicy.TicketLifetime);

                logger.PresignUrlIssued(ticket.OrganizationId.Value, ticket.ObjectId.Value, ticket.Method);
                return Results.Ok(new PresignResponse(presignedUrl, ticket.Method, ticket.ExpiresAtUnixMs));
            }

            if (!options.IsDevelopment)
            {
                logger.StorageNotConfigured();
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            string encodedTicket = Uri.EscapeDataString(request.Ticket);
            string baseUrl = $"{httpRequest.Scheme}://{httpRequest.Host}";
            string devUrl = $"{baseUrl}/storage/objects/{ticket.OrganizationId.Value:N}/{ticket.ObjectId.Value:N}?ticket={encodedTicket}";
            logger.PresignUrlIssued(ticket.OrganizationId.Value, ticket.ObjectId.Value, ticket.Method);
            return Results.Ok(new PresignResponse(devUrl, ticket.Method, ticket.ExpiresAtUnixMs));
        });
    }
}
