// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Logging;
using Nx.Sidecar.Configuration;
using Nx.Sidecar.Internal;
using Nx.Sidecar.Messenger;

namespace Nx.Sidecar.Endpoints;

/// <summary>
/// Maps the Meta Messenger webhook at <c>/webhooks/facebook</c>: the <c>GET</c> subscription handshake and the signed
/// <c>POST</c> receiver. Order is fixed: size cap, signature over the raw bytes, JSON parse, database.
/// </summary>
internal static class MessengerWebhookEndpoints
{
    /// <summary>Largest accepted POST body (1 MiB).</summary>
    internal const int MessengerMaxBodyBytes = 1_048_576;

    public static void MapMessengerWebhookEndpoints(this WebApplication app)
    {
        _ = app.MapGet("/webhooks/facebook", static (HttpRequest request, SidecarOptions options) =>
        {
            string? mode = request.Query["hub.mode"];
            string? token = request.Query["hub.verify_token"];
            string? challenge = request.Query["hub.challenge"];
            if (string.Equals(mode, "subscribe", StringComparison.Ordinal)
                && !string.IsNullOrEmpty(challenge)
                && MessengerSignatureVerifier.IsValidVerifyToken(token, options.FacebookVerifyToken ?? string.Empty))
            {
                return Results.Text(challenge, "text/plain");
            }

            return Results.StatusCode(StatusCodes.Status403Forbidden);
        });

        _ = app.MapPost("/webhooks/facebook", HandlePostAsync);
    }

    private static async Task<IResult> HandlePostAsync(
        HttpContext context,
        SidecarOptions options,
        IMessengerWebhookProcessor processor,
        IMessengerRoleGate roleGate,
        ILogger<Program> logger)
    {
        HttpRequest request = context.Request;
        CancellationToken ct = context.RequestAborted;

        if (request.ContentLength is long declared && declared > MessengerMaxBodyBytes)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        IHttpMaxRequestBodySizeFeature? sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false })
        {
            sizeFeature.MaxRequestBodySize = MessengerMaxBodyBytes;
        }

        MessengerWebhookBody? lease;
        try
        {
            lease = await MessengerWebhookBodyReader.ReadAsync(request.Body, request.ContentLength, MessengerMaxBodyBytes, ct).ConfigureAwait(false);
        }
        catch (BadHttpRequestException)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        if (lease is null)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        using (lease)
        {
            string? signature = request.Headers["X-Hub-Signature-256"];
            if (!MessengerSignatureVerifier.IsValidSignature(
                    lease.Memory.Span,
                    signature,
                    options.FacebookAppSecret ?? string.Empty,
                    options.FacebookAppSecretPrevious))
            {
                logger.MessengerWebhookSignatureRejected();
                return Results.Unauthorized();
            }

            // Role check runs only after the signature, lazily and cached, never at startup.
            MessengerRoleCheck role = await roleGate.CheckAsync(ct).ConfigureAwait(false);
            if (role != MessengerRoleCheck.Allowed)
            {
                if (role == MessengerRoleCheck.Unavailable)
                {
                    logger.MessengerWebhookStagingFailed("role_check_unavailable");
                }

                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }

            try
            {
                MessengerWebhookResult result = await processor.ProcessAsync(lease.Memory, ct).ConfigureAwait(false);
                if (result.Ignored)
                {
                    logger.MessengerWebhookIgnored();
                }
                else
                {
                    logger.MessengerWebhookProcessed(result.Staged, result.Duplicate, result.Skipped, result.UnknownPage);
                }

                return Results.Ok();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.MessengerWebhookStagingFailed(ex.GetType().Name);
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
        }
    }
}
