// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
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

                List<InboundEventAttachment> attachments = [];
                foreach (MessengerWebhookAttachment attachment in message.Attachments ?? [])
                {
                    if (!string.IsNullOrEmpty(attachment.Payload?.Url))
                    {
                        attachments.Add(new InboundEventAttachment(attachment.Type ?? string.Empty, SourceUrl: attachment.Payload.Url));
                    }
                }

                string placeholder = attachments switch
                {
                    [] => "[message]",
                    [{ Type.Length: 0 }, ..] => "[attachment]",
                    _ => string.Concat("[", attachments[0].Type, "]"),
                };
                InboundEventPayload payload = new(
                    InboundEventPayload.CurrentVersion,
                    psid,
                    message.Mid,
                    QuotedMessageId: message.ReplyTo?.Mid ?? string.Empty,
                    TimestampMs: item.Timestamp,
                    Text: message.Text,
                    Placeholder: placeholder,
                    Attachments: attachments);
                string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);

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

        if (unknownPage > 0)
        {
            _logger.MessengerWebhookUnknownPage(unknownPage);
        }

        return new MessengerWebhookResult(staged, duplicate, skipped, unknownPage, false);
    }
}
