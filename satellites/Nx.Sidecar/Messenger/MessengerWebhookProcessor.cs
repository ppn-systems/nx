// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Omnichannel;
using Nx.Infrastructure.Persistence;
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

/// <summary>Outcome of the lazy privileged-database-role check.</summary>
internal enum MessengerRoleCheck
{
    /// <summary>The runtime role is acceptable; staging may proceed.</summary>
    Allowed,

    /// <summary>The role bypasses row-level security outside development; the webhook stays off (503) permanently.</summary>
    Privileged,

    /// <summary>The database could not be reached; retry on the next request.</summary>
    Unavailable,
}

/// <summary>Seam the webhook endpoint uses to learn whether the database role may be used for staging.</summary>
internal interface IMessengerRoleGate
{
    Task<MessengerRoleCheck> CheckAsync(CancellationToken ct);
}

/// <summary>
/// Inspects the runtime database role lazily on the first signed request: success is cached forever, concurrent callers
/// share one in-flight inspection, and a failure is not cached so the next request retries. Nothing here runs at startup,
/// so a database outage can never crash the Sidecar or permanently disable the webhook.
/// </summary>
internal sealed class MessengerRoleGate : IMessengerRoleGate
{
    private readonly Func<CancellationToken, Task<PostgresRuntimeRoleGuard.RuntimeRoleStatus>> _inspect;
    private readonly bool _isDevelopment;
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private Task<MessengerRoleCheck>? _pending;

    public MessengerRoleGate(
        Func<CancellationToken, Task<PostgresRuntimeRoleGuard.RuntimeRoleStatus>> inspect,
        bool isDevelopment,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(inspect);
        ArgumentNullException.ThrowIfNull(logger);
        _inspect = inspect;
        _isDevelopment = isDevelopment;
        _logger = logger;
    }

    public Task<MessengerRoleCheck> CheckAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            // Task.Run guarantees the failure reset below cannot run before this assignment completes.
            return _pending ??= Task.Run(this.RunAsync, CancellationToken.None);
        }
    }

    private async Task<MessengerRoleCheck> RunAsync()
    {
        try
        {
            // The shared inspection is deliberately not tied to one caller's cancellation token.
            PostgresRuntimeRoleGuard.RuntimeRoleStatus status = await _inspect(CancellationToken.None).ConfigureAwait(false);
            if (status.IsPrivileged && !_isDevelopment)
            {
                _logger.MessengerWebhookDisabled("privileged_database_role");
                return MessengerRoleCheck.Privileged;
            }

            return MessengerRoleCheck.Allowed;
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException or InvalidOperationException or IOException or SocketException)
        {
            lock (_gate)
            {
                _pending = null;
            }

            return MessengerRoleCheck.Unavailable;
        }
    }
}

/// <summary>
/// Turns a signature-verified Messenger webhook body into normalized <c>omni_inbound_event</c> rows, one per attachment of a
/// message (one row for a message without any). The first row is keyed by <c>mid</c> and carries the text and the quote;
/// each further row is keyed by <c>mid</c>, <see cref="DerivedIdSeparator"/> and the 1-based position Meta sent the
/// attachment at, so a redelivery derives the same keys. A derived id is not a Messenger message id and must never be sent
/// to the Graph API.
/// </summary>
internal sealed class MessengerWebhookProcessor : IMessengerWebhookProcessor
{
    /// <summary>
    /// Most events one message creates. Each event is its own transaction and its own inbox message, so this bounds what one
    /// webhook item can make Nx write and notify; it is meant to sit above the number of photos a person sends at once.
    /// </summary>
    internal const int MaxEventsPerMessage = 30;

    // The app id of Meta's own Page inbox (Business Suite included). Meta publishes both: the first in the message_echoes
    // reference, the second in the changelog of 14 September 2021 and on the Handover Protocol pages.
    private const long PageInboxAppId = 26390203743090;
    private const long PageInboxHandoverAppId = 263902037430900;

    /// <summary>Joins a <c>mid</c> and a position; the space keeps a derived id apart from every <c>mid</c>, which is one token.</summary>
    private const string DerivedIdSeparator = " #";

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
    /// Stages every customer message of <paramref name="verifiedBody"/>, and every echo of a reply written in the Page inbox
    /// (as a message the account sent, in the recipient's thread); every other echo is skipped. Staging is one transaction per event (the store's
    /// contract), not one per request: every insert is <c>ON CONFLICT DO NOTHING</c> on the event key, so a mid-batch database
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
        int overLimit = 0;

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
                continue;
            }

            foreach (MessengerWebhookEvent item in items)
            {
                MessengerWebhookMessage? message = item.Message;
                bool isEcho = message is { IsEcho: true };
                string? psid = isEcho ? item.Recipient?.Id : item.Sender?.Id;
                if (message is null || (isEcho && !IsFromPageInbox(message.AppId)) || string.IsNullOrEmpty(message.Mid) || string.IsNullOrEmpty(psid))
                {
                    skipped++;
                    continue;
                }

                List<(int Position, InboundEventAttachment Value)> attachments = [];
                int position = 0;
                foreach (MessengerWebhookAttachment attachment in message.Attachments ?? [])
                {
                    position++;
                    if (!string.IsNullOrEmpty(attachment.Payload?.Url))
                    {
                        attachments.Add((position, new InboundEventAttachment(attachment.Type ?? string.Empty, SourceUrl: attachment.Payload.Url)));
                    }
                }

                overLimit += Math.Max(0, attachments.Count - MaxEventsPerMessage);

                // Inserted in Meta's order: the claims return rows by time of receipt, so one connector process hands them to the
                // inbox in this order. A retried event arrives after the ones behind it.
                for (int i = 0; i < Math.Clamp(attachments.Count, 1, MaxEventsPerMessage); i++)
                {
                    string messageId = i == 0
                        ? message.Mid
                        : string.Concat(message.Mid, DerivedIdSeparator, attachments[i].Position.ToString(CultureInfo.InvariantCulture));
                    List<InboundEventAttachment> own = attachments.Count == 0 ? [] : [attachments[i].Value];
                    string placeholder = own.Count == 0 ? MessagePlaceholders.Unsupported : PlaceholderFor(own[0].Type);
                    InboundEventPayload payload = new(
                        InboundEventPayload.CurrentVersion,
                        psid,
                        messageId,
                        QuotedMessageId: i == 0 ? message.ReplyTo?.Mid ?? string.Empty : string.Empty,
                        TimestampMs: item.Timestamp,
                        IsSelf: isEcho,
                        Text: i == 0 ? message.Text : null,
                        Placeholder: placeholder,
                        Attachments: own);
                    string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);

                    bool inserted = await _store.TryEnqueueInboundEventAsync(
                        account.Value.OrganizationId,
                        account.Value.ChannelAccountId,
                        messageId,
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
        }

        if (unknownPage > 0)
        {
            _logger.MessengerWebhookUnknownPage(unknownPage);
        }

        if (overLimit > 0)
        {
            _logger.MessengerWebhookAttachmentsOverLimit(overLimit);
        }

        return new MessengerWebhookResult(staged, duplicate, skipped, unknownPage, false);
    }

    // What is missing when the attachment cannot be fetched; Meta's own type never goes further, and one added later is unsupported.
    private static string PlaceholderFor(string type) => type switch
    {
        "image" => MessagePlaceholders.Picture,
        "video" => MessagePlaceholders.Video,
        "audio" => MessagePlaceholders.Voice,
        "file" => MessagePlaceholders.File,
        "sticker" => MessagePlaceholders.Sticker,
        "fallback" => MessagePlaceholders.Link,
        _ => MessagePlaceholders.Unsupported,
    };

    // Meta's reference shows app_id as a number in its examples and types it as a string, so a number and a string of digits are
    // both accepted. It is read as a raw element: any other type or text skips its item instead of making the body unreadable.
    private static bool IsFromPageInbox(JsonElement appId)
    {
        long value = 0;
        bool read = appId.ValueKind == JsonValueKind.Number
            ? appId.TryGetInt64(out value)
            : appId.ValueKind == JsonValueKind.String && long.TryParse(appId.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value);
        return read && value is PageInboxAppId or PageInboxHandoverAppId;
    }
}
