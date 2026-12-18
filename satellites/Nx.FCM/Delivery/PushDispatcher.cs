// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

#pragma warning disable CA1873 // Log arguments are cheap locals (type names, ids, fingerprints).

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.FCM.Payload;
using Nx.FCM.Providers;

namespace Nx.FCM.Delivery;

/// <summary>Delivers one claimed <see cref="PushJob"/> to its devices and records the outcome.</summary>
internal sealed class PushDispatcher
{
    private readonly IPushDeliveryStore _store;
    private readonly IReadOnlyDictionary<PushProvider, IPushSender> _senders;
    private readonly SemaphoreSlim _sendGate;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    public PushDispatcher(
        IPushDeliveryStore store,
        IReadOnlyDictionary<PushProvider, IPushSender> senders,
        SemaphoreSlim sendGate,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _store = store;
        _senders = senders;
        _sendGate = sendGate;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task DispatchAsync(PushJob job, CancellationToken ct)
    {
        NotificationOutboxEntry entry = job.Entry;
        OrganizationId org = entry.OrganizationId;

        if (job.Devices.Count == 0)
        {
            await _store.MarkPushJobNoDeviceAsync(org, entry.Id, "no_device", ct).ConfigureAwait(false);
            return;
        }

        List<PushDeviceRecord> targets = [];
        foreach (PushDeviceRecord device in job.Devices)
        {
            if (_senders.ContainsKey(device.Provider))
            {
                targets.Add(device);
            }
        }

        if (targets.Count == 0)
        {
            await _store.MarkPushJobNoDeviceAsync(org, entry.Id, "provider_disabled", ct).ConfigureAwait(false);
            return;
        }

        Task<PushSendResult>[] sends = new Task<PushSendResult>[targets.Count];
        for (int i = 0; i < targets.Count; i++)
        {
            sends[i] = this.SendOneAsync(entry, targets[i], ct);
        }

        PushSendResult[] results = await Task.WhenAll(sends).ConfigureAwait(false);

        bool accepted = false;
        bool retry = false;
        bool rejected = false;
        TimeSpan? retryAfter = null;
        for (int i = 0; i < results.Length; i++)
        {
            PushSendResult result = results[i];
            switch (result.Outcome)
            {
                case PushOutcome.Accepted:
                    accepted = true;
                    await _store.MarkDeviceSuccessAsync(org, targets[i].Id, ct).ConfigureAwait(false);
                    break;
                case PushOutcome.InvalidToken:
                    await _store.InvalidateDeviceAsync(org, targets[i].Id, ct).ConfigureAwait(false);
                    break;
                case PushOutcome.Rejected:
                    rejected = true;
                    break;
                case PushOutcome.Retry:
                    retry = true;
                    if (result.RetryAfter is { } hinted && (retryAfter is null || hinted > retryAfter))
                    {
                        retryAfter = hinted;
                    }

                    break;
                default:
                    break;
            }
        }

        if (accepted)
        {
            await _store.MarkPushJobSentAsync(org, entry.Id, ct).ConfigureAwait(false);
        }
        else if (retry)
        {
            if (PushRetryPolicy.NextDelay(entry.Attempts, retryAfter) is { } delay)
            {
                await _store.RetryPushJobAsync(org, entry.Id, "retry", _timeProvider.GetUtcNow() + delay, ct).ConfigureAwait(false);
            }
            else
            {
                await _store.FailPushJobAsync(org, entry.Id, "retries_exhausted", ct).ConfigureAwait(false);
            }
        }
        else if (rejected)
        {
            await _store.FailPushJobAsync(org, entry.Id, "rejected", ct).ConfigureAwait(false);
        }
        else
        {
            await _store.MarkPushJobNoDeviceAsync(org, entry.Id, "all_tokens_invalid", ct).ConfigureAwait(false);
        }
    }

    private static string Fingerprint(PushDeviceRecord device) => ProviderHttp.Fingerprint(device.Token);

    private async Task<PushSendResult> SendOneAsync(NotificationOutboxEntry entry, PushDeviceRecord device, CancellationToken ct)
    {
        PushMessage message = PushPayloadBuilder.Build(entry, device.Locale);
        await _sendGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            PushSendResult result = await _senders[device.Provider].SendAsync(message, device, ct).ConfigureAwait(false);
            _logger.LogInformation(
                "push job {JobId} provider {Provider} device {DeviceId} token {Fingerprint} -> {Outcome} http {Status} ({Code})",
                entry.Id,
                device.Provider,
                device.Id,
                Fingerprint(device),
                result.Outcome,
                result.StatusCode,
                result.Code);
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException && !ct.IsCancellationRequested)
        {
            // Transient transport failure: never log ex.Message (it may echo request URLs containing tokens).
            _logger.LogWarning(
                "push job {JobId} provider {Provider} device {DeviceId} transport failure {ExceptionType}",
                entry.Id,
                device.Provider,
                device.Id,
                ex.GetType().Name);
            return new PushSendResult(PushOutcome.Retry, 0, "transport_error");
        }
        finally
        {
            _ = _sendGate.Release();
        }
    }
}
