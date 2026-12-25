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

            // The link ends no later than the ticket. A link cannot end sooner than in a second, so a ticket with less
            // left counts as expired.
            TimeSpan lifetime = StorageDomainPolicy.LinkLifetime(ticket.ExpiresAtUnixMs, nowUtc);
            if (lifetime < TimeSpan.FromSeconds(1))
            {
                logger.InvalidStorageTicket();
                return Results.Unauthorized();
            }

            if (presigner is not null)
            {
                string presignedUrl = presigner.CreatePresignedUrl(
                    ticket,
                    nowUtc,
                    lifetime);

                logger.PresignUrlIssued(ticket.OrganizationId.Value, ticket.ObjectId.Value, ticket.Method);
                return Results.Ok(Response(presignedUrl, ticket));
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
            return Results.Ok(Response(devUrl, ticket));
        });
    }

    // An upload also tells the client what to send with its PUT.
    private static PresignResponse Response(string url, StoragePresignTicket ticket)
    {
        bool upload = string.Equals(ticket.Method, StoragePresignMethod.Put, StringComparison.Ordinal);
        return new PresignResponse(
            url,
            ticket.Method,
            ticket.ExpiresAtUnixMs,
            upload ? ticket.ContentType : null,
            upload ? UploadPrecondition.Headers() : null);
    }
}
