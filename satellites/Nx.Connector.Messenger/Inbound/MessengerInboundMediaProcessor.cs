// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Internal;
using Nx.Connector.Messenger.Media;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;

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
/// Re-hosts the attachments of staged Messenger events (payload version 1 with a provider URL) and rewrites the payload to version 2
/// (object id, no URL) before the Host applies the event. A failure never drops the customer's message: the payload is rewritten
/// without any URL and the Host delivers the placeholder. The Host never fetches provider media.
/// </summary>
internal sealed class MessengerInboundMediaProcessor
{
    public const string MediaNotConfiguredCode = "media_not_configured";
    public const string InvalidPayloadCode = "invalid_payload";
    private const int ClaimBatch = 10;

    private readonly IInboundEventStore _events;
    private readonly IMessengerMediaEventStore _media;
    private readonly IChannelAccountStore _accounts;
    private readonly MessengerMediaRehoster? _rehoster;
    private readonly MessengerMediaRetryPolicy _policy;
    private readonly SemaphoreSlim _concurrency;
    private readonly ILogger _logger;

    /// <summary>Initializes the processor; <paramref name="rehoster"/> is <see langword="null"/> when media storage is not configured.</summary>
    public MessengerInboundMediaProcessor(
        IInboundEventStore events,
        IMessengerMediaEventStore media,
        IChannelAccountStore accounts,
        MessengerMediaRehoster? rehoster,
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
                .ClaimMessengerMediaEventsAsync(organizationId, channelAccountId, ClaimBatch, ct)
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
        MessengerInboundPayload? payload = TryParse(inbound.PayloadJson);
        if (payload is null || payload.V != MessengerInboundPayload.Version1)
        {
            await _events.DeadLetterInboundEventAsync(organizationId, inbound.Id, InvalidPayloadCode, ct).ConfigureAwait(false);
            return;
        }

        int index = FirstEligible(payload);
        if (index < 0)
        {
            await this.CompleteAsync(organizationId, inbound.Id, Stripped(payload), null, ct).ConfigureAwait(false);
            return;
        }

        MessengerInboundAttachment source = payload.Attachments[index];
        if (_rehoster is null)
        {
            await this.CompleteAsync(organizationId, inbound.Id, Stripped(payload), MediaNotConfiguredCode, ct).ConfigureAwait(false);
            return;
        }

        MessengerRehostResult result;
        await _concurrency.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            result = await _rehoster.RehostAsync(organizationId, source.Type, source.Url ?? string.Empty, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = _concurrency.Release();
        }

        if (result.Attachment is { } rehosted)
        {
            await this.CompleteAsync(organizationId, inbound.Id, Rehosted(payload, index, rehosted), null, ct).ConfigureAwait(false);
            return;
        }

        if (result.IsTransient && !_policy.IsExhausted(inbound.Attempts))
        {
            _ = await _media
                .ReleaseMessengerMediaAsync(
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

    private async Task CompleteAsync(OrganizationId organizationId, Guid eventId, MessengerInboundPayload rewritten, string? errorCode, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(rewritten, OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);
        _ = await _media.CompleteMessengerMediaAsync(organizationId, eventId, json, errorCode, ct).ConfigureAwait(false);
    }

    private static MessengerInboundPayload? TryParse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int FirstEligible(MessengerInboundPayload payload)
    {
        for (int i = 0; i < payload.Attachments.Count; i++)
        {
            MessengerInboundAttachment a = payload.Attachments[i];
            if (!string.IsNullOrEmpty(a.Url) && MessengerMediaRehoster.IsDownloadableType(a.Type))
            {
                return i;
            }
        }

        return -1;
    }

    // Every attachment keeps its type only; no URL and no object id survive.
    private static MessengerInboundPayload Stripped(MessengerInboundPayload payload)
        => payload with
        {
            V = MessengerInboundPayload.Version2,
            Attachments = [.. payload.Attachments.Select(static a => new MessengerInboundAttachment(a.Type, null))],
        };

    private static MessengerInboundPayload Rehosted(MessengerInboundPayload payload, int index, MessengerInboundAttachment rehosted)
        => payload with
        {
            V = MessengerInboundPayload.Version2,
            Attachments = [.. payload.Attachments.Select((a, i) => i == index ? rehosted : new MessengerInboundAttachment(a.Type, null))],
        };
}

/// <summary>
/// Tracked per-account background pump for the media pass: exactly one pass runs per account and a burst of signals coalesces into at
/// most one follow-up pass. Signals are routing hints only.
/// </summary>
internal sealed class MessengerMediaDispatcher : IMessengerMediaSignal
{
    private readonly MessengerInboundMediaProcessor _processor;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, Pump> _pumps = new();

    public MessengerMediaDispatcher(MessengerInboundMediaProcessor processor, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(logger);
        _processor = processor;
        _logger = logger;
    }

    /// <inheritdoc />
    public void Signal(OrganizationId organizationId, Guid channelAccountId, CancellationToken shutdown)
    {
        while (true)
        {
            Pump pump = _pumps.GetOrAdd(channelAccountId, static (_, organization) => new Pump(organization), organizationId);
            lock (pump.Gate)
            {
                if (pump.Retired)
                {
                    continue;
                }

                pump.Dirty = true;
                if (pump.Running)
                {
                    return;
                }

                pump.Running = true;
                pump.Task = Task.Run(() => this.PumpAsync(channelAccountId, pump, shutdown), CancellationToken.None);
                return;
            }
        }
    }

    /// <inheritdoc />
    public async Task WhenIdleAsync()
    {
        while (true)
        {
            Task[] running = [.. _pumps.Values.Select(static p => p.Task).Where(static t => t is not null)!];
            if (running.Length == 0)
            {
                return;
            }

            await Task.WhenAll(running).ConfigureAwait(false);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: a failing pass must not stop later signals or go unobserved.")]
    private async Task PumpAsync(Guid channelAccountId, Pump pump, CancellationToken shutdown)
    {
        while (true)
        {
            lock (pump.Gate)
            {
                if (!pump.Dirty || shutdown.IsCancellationRequested)
                {
                    pump.Running = false;
                    pump.Retired = true;
                    _ = _pumps.TryRemove(new KeyValuePair<Guid, Pump>(channelAccountId, pump));
                    return;
                }

                pump.Dirty = false;
            }

            try
            {
                await _processor.ProcessAccountAsync(pump.OrganizationId, channelAccountId, shutdown).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
            {
                // Shutdown: claimed events are reclaimed after their lease.
            }
            catch (Exception ex)
            {
                _logger.MediaPassFailed(channelAccountId, ex.GetType().Name);
            }
        }
    }

    private sealed class Pump
    {
        public Pump(OrganizationId organizationId) => this.OrganizationId = organizationId;

        public OrganizationId OrganizationId { get; }

        public object Gate { get; } = new();

        public bool Dirty { get; set; }

        public bool Running { get; set; }

        public bool Retired { get; set; }

        public Task? Task { get; set; }
    }
}
