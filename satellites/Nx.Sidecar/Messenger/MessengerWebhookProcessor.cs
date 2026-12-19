// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Omnichannel;
using Nx.Sidecar.Internal;
using Nx.Sidecar.Serialization;

namespace Nx.Sidecar.Messenger;

/// <summary>Outcome counts of one processed webhook body; counts only, never content.</summary>
internal readonly record struct MessengerWebhookResult(int Staged, int Duplicate, int Skipped, int UnknownPage, bool Ignored);

/// <summary>Seam the webhook endpoint calls after the signature check; replaced by a recording fake in endpoint tests.</summary>
internal interface IMessengerWebhookProcessor
{
    Task<MessengerWebhookResult> ProcessAsync(ReadOnlyMemory<byte> verifiedBody, CancellationToken ct);
}

/// <summary>
/// Turns a signature-verified Messenger webhook body into normalized <c>omni_inbound_event</c> rows keyed by <c>mid</c>.
/// </summary>
internal sealed class MessengerWebhookProcessor : IMessengerWebhookProcessor
{
    private readonly IExternalChannelAccountResolver _resolver;
    private readonly IInboundEventStore _store;
    private readonly ILogger _logger;

    public MessengerWebhookProcessor(IExternalChannelAccountResolver resolver, IInboundEventStore store, ILogger<MessengerWebhookProcessor> logger)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);
        _resolver = resolver;
        _store = store;
        _logger = logger;
    }

    /// <summary>
    /// Stages every customer message of <paramref name="verifiedBody"/>. Staging is one transaction per event (the store's
    /// contract), not one per request: every insert is <c>ON CONFLICT DO NOTHING</c> on <c>mid</c>, so a mid-batch database
    /// failure propagates (the endpoint answers 503) and Meta's retry safely re-sends the whole batch.
    /// </summary>
    public async Task<MessengerWebhookResult> ProcessAsync(ReadOnlyMemory<byte> verifiedBody, CancellationToken ct)
    {
        MessengerWebhookEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize(verifiedBody.Span, SidecarJsonContext.Default.MessengerWebhookEnvelope);
        }
        catch (JsonException)
        {
            return new MessengerWebhookResult(0, 0, 0, 0, true);
        }

        if (envelope is null || !string.Equals(envelope.Object, "page", StringComparison.Ordinal))
        {
            return new MessengerWebhookResult(0, 0, 0, 0, true);
        }

        int staged = 0;
        int duplicate = 0;
        int skipped = 0;
        int unknownPage = 0;

        foreach (MessengerWebhookEntry entry in envelope.Entry ?? [])
        {
            List<MessengerWebhookEvent> items = entry.Messaging ?? [];
            if (string.IsNullOrEmpty(entry.Id))
            {
                skipped += items.Count;
                continue;
            }

            (OrganizationId OrganizationId, Guid ChannelAccountId)? account =
                await _resolver.FindAsync(ChannelKind.FacebookPage, entry.Id, ct).ConfigureAwait(false);
            if (account is null)
            {
                unknownPage += items.Count;
                _logger.MessengerWebhookUnknownPage(entry.Id);
                continue;
            }

            foreach (MessengerWebhookEvent item in items)
            {
                MessengerWebhookMessage? message = item.Message;
                string? psid = item.Sender?.Id;
                if (message is null || message.IsEcho || string.IsNullOrEmpty(message.Mid) || string.IsNullOrEmpty(psid))
                {
                    skipped++;
                    continue;
                }

                List<MessengerInboundAttachment> attachments = [];
                foreach (MessengerWebhookAttachment attachment in message.Attachments ?? [])
                {
                    if (!string.IsNullOrEmpty(attachment.Payload?.Url))
                    {
                        attachments.Add(new MessengerInboundAttachment(attachment.Type ?? string.Empty, attachment.Payload.Url));
                    }
                }

                MessengerInboundPayload payload = new(
                    MessengerInboundPayload.Version1,
                    entry.Id,
                    psid,
                    message.Mid,
                    item.Timestamp,
                    MessengerInboundPayload.KindMessage,
                    message.Text,
                    attachments,
                    message.ReplyTo?.Mid ?? string.Empty);
                string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);

                bool inserted = await _store.TryEnqueueInboundEventAsync(
                    account.Value.OrganizationId,
                    account.Value.ChannelAccountId,
                    message.Mid,
                    json,
                    ct).ConfigureAwait(false);
                if (inserted)
                {
                    staged++;
                }
                else
                {
                    duplicate++;
                }
            }
        }

        return new MessengerWebhookResult(staged, duplicate, skipped, unknownPage, false);
    }
}
