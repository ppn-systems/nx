// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
            [FromServices] IObjectUrlPresigner? presigner,
            TimeProvider timeProvider,
            ILogger<Program> logger) =>
        {
            DateTimeOffset nowUtc = timeProvider.GetUtcNow();
            if (request is null || !signer.TryVerify(request.Ticket, nowUtc, out StoragePresignTicket? ticket) || ticket is null)
            {
                logger.InvalidStorageTicket();
                return Results.Unauthorized();
            }

            if (presigner is not null)
            {
                string presignedUrl = presigner.CreatePresignedUrl(
                    ticket,
                    nowUtc,
                    StorageDomainPolicy.TicketLifetime);

                logger.PresignUrlIssued(ticket.OrganizationId.Value, ticket.ObjectId.Value, ticket.Method);
                return Results.Ok(new PresignResponse(presignedUrl, ticket.Method, ticket.ExpiresAtUnixMs, SignedContentType(ticket)));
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
            return Results.Ok(new PresignResponse(devUrl, ticket.Method, ticket.ExpiresAtUnixMs, SignedContentType(ticket)));
        });
    }

    private static string? SignedContentType(StoragePresignTicket ticket)
        => string.Equals(ticket.Method, StoragePresignMethod.Put, StringComparison.Ordinal) ? ticket.ContentType : null;
}
