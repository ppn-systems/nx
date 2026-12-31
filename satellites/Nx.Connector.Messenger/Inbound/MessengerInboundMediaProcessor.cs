// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Connector.Messenger.Internal;
using Nx.Connector.Messenger.Media;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Messenger.Inbound;

/// <summary>Signals the media pass of an account; never awaits the work.</summary>
internal interface IMessengerMediaSignal
{
    /// <summary>Asks the account's pass to run. Never awaits and never throws.</summary>
    void Signal(OrganizationId organizationId, Guid channelAccountId, CancellationToken shutdown);

    /// <summary>Completes when no pass is running.</summary>
    Task WhenIdleAsync();
}

/// <summary>
/// Re-hosts the attachments of staged Messenger events that carry a source URL and rewrites the payload (object id, no URL)
/// before the Host applies the event. A failure never drops the customer's message: the payload is rewritten
/// without any URL and the Host delivers the placeholder. The Host never fetches provider media.
/// </summary>
internal sealed class MessengerInboundMediaProcessor
{
    public const string MediaNotConfiguredCode = "media_not_configured";
    public const string InvalidPayloadCode = "invalid_payload";
    private const int ClaimBatch = 10;

    private readonly IInboundEventStore _events;
    private readonly IInboundMediaStore _media;
    private readonly IChannelAccountStore _accounts;
    private readonly MediaRehoster? _rehoster;
    private readonly MessengerMediaRetryPolicy _policy;
    private readonly SemaphoreSlim _concurrency;
    private readonly ILogger _logger;

    /// <summary>Initializes the processor; <paramref name="rehoster"/> is <see langword="null"/> when media storage is not configured.</summary>
    public MessengerInboundMediaProcessor(
        IInboundEventStore events,
        IInboundMediaStore media,
        IChannelAccountStore accounts,
        MediaRehoster? rehoster,
        SemaphoreSlim concurrency,
        ILogger logger,
        MessengerMediaRetryPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(concurrency);
        ArgumentNullException.ThrowIfNull(logger);
        _events = events;
        _media = media;
        _accounts = accounts;
        _rehoster = rehoster;
        _concurrency = concurrency;
        _logger = logger;
        _policy = policy ?? MessengerMediaRetryPolicy.Default;
    }

    /// <summary>Processes every claimable awaiting-media event of one account.</summary>
    public async Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        // Disabled accounts are dropped by the Host; the hold expires on its own.
        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null or { State: ChannelAccountState.Disabled })
        {
            return;
        }

        while (true)
        {
            IReadOnlyList<InboundEventRecord> batch = await _media
                .ClaimMediaEventsAsync(organizationId, channelAccountId, ClaimBatch, ct)
                .ConfigureAwait(false);
            if (batch.Count == 0)
            {
                return;
            }

            foreach (InboundEventRecord inbound in batch)
            {
                await this.ProcessEventAsync(organizationId, inbound, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ProcessEventAsync(OrganizationId organizationId, InboundEventRecord inbound, CancellationToken ct)
    {
        InboundEventPayload? payload = TryParse(inbound.PayloadJson);
        if (payload is null || payload.V != InboundEventPayload.CurrentVersion)
        {
            _logger.MediaPayloadInvalid(inbound.Id);
            await _events.DeadLetterInboundEventAsync(organizationId, inbound.Id, InvalidPayloadCode, ct).ConfigureAwait(false);
            return;
        }

        int index = FirstEligible(payload);
        if (index < 0)
        {
            await this.CompleteAsync(organizationId, inbound.Id, Stripped(payload), null, ct).ConfigureAwait(false);
            return;
        }

        InboundEventAttachment source = payload.Attachments![index];
        if (_rehoster is null)
        {
            await this.CompleteAsync(organizationId, inbound.Id, Stripped(payload), MediaNotConfiguredCode, ct).ConfigureAwait(false);
            return;
        }

        _ = MessengerMediaTypes.TryGetFamily(source.Type, out MediaFamily family); // FirstEligible accepted the type.
        MediaRehostRequest request = new(organizationId, source.SourceUrl!, source.Type, family);
        MediaRehostResult result;
        await _concurrency.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            result = await _rehoster.RehostAsync(request, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _concurrency.Release();
        }

        if (result.IsSuccess)
        {
            InboundEventAttachment rehosted = new(source.Type, result.FileName, result.ObjectId, result.ContentType, result.SizeBytes);
            await this.CompleteAsync(organizationId, inbound.Id, Rehosted(payload, index, rehosted), null, ct).ConfigureAwait(false);
            return;
        }

        if (result.IsTransient && !_policy.IsExhausted(inbound.Attempts))
        {
            _ = await _media
                .ReleaseMediaAsync(
                    organizationId,
                    inbound.Id,
                    "media_transient:" + result.Failure,
                    _policy.DelayAfterAttempt(Math.Max(1, inbound.Attempts)),
                    ct)
                .ConfigureAwait(false);
            return;
        }

        // Permanent failure, or a transient one that ran out of attempts: keep the customer's message, drop every URL.
        _logger.MediaDeadLettered(source.Type, result.Failure);
        await this.CompleteAsync(organizationId, inbound.Id, Stripped(payload), "media_dead_letter:" + result.Failure, ct).ConfigureAwait(false);
    }

    private async Task CompleteAsync(OrganizationId organizationId, Guid eventId, InboundEventPayload rewritten, string? errorCode, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(rewritten, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        _ = await _media.CompleteMediaAsync(organizationId, eventId, json, errorCode, ct).ConfigureAwait(false);
    }

    private static InboundEventPayload? TryParse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int FirstEligible(InboundEventPayload payload)
    {
        for (int i = 0; i < (payload.Attachments?.Count ?? 0); i++)
        {
            InboundEventAttachment a = payload.Attachments![i];
            if (!string.IsNullOrEmpty(a.SourceUrl) && MessengerMediaTypes.TryGetFamily(a.Type, out _))
            {
                return i;
            }
        }

        return -1;
    }

    // Every attachment keeps its type only; no URL and no object id survive.
    private static InboundEventPayload Stripped(InboundEventPayload payload)
        => payload with
        {
            Attachments = [.. (payload.Attachments ?? []).Select(static a => new InboundEventAttachment(a.Type))],
        };

    private static InboundEventPayload Rehosted(InboundEventPayload payload, int index, InboundEventAttachment rehosted)
        => payload with
        {
            Attachments = [.. (payload.Attachments ?? []).Select((a, i) => i == index ? rehosted : new InboundEventAttachment(a.Type))],
        };
}

/// <summary>
/// Per-account background pump for the media pass: exactly one pass runs per account and a burst of signals coalesces into at
/// most one follow-up pass. Signals are routing hints only.
/// </summary>
internal sealed class MessengerMediaPump : IMessengerMediaSignal
{
    private readonly AccountPassPump<OrganizationId> _pump;

    public MessengerMediaPump(MessengerInboundMediaProcessor processor, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(logger);
        _pump = new AccountPassPump<OrganizationId>(
            processor.ProcessAccountAsync,
            (accountId, ex) => logger.MediaPassFailed(accountId, ex.GetType().Name));
    }

    /// <inheritdoc />
    public void Signal(OrganizationId organizationId, Guid channelAccountId, CancellationToken shutdown)
        => _pump.Signal(organizationId, channelAccountId, shutdown);

    /// <inheritdoc />
    public Task WhenIdleAsync() => _pump.WhenIdleAsync();
}
