// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Domain.Chat;
using Nx.Domain.Push;
using Nx.FCM.Internal;
using Nx.FCM.Payload;
using Nx.FCM.Providers;

namespace Nx.FCM.Delivery;

/// <summary>Delivers one claimed <see cref="PushJob"/> to its devices and returns the outcome; persistence is the caller's job.</summary>
internal sealed class PushDispatcher
{
    private readonly IReadOnlyDictionary<PushProvider, IPushSender> _senders;
    private readonly SemaphoreSlim _sendGate;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;

    public PushDispatcher(
        IReadOnlyDictionary<PushProvider, IPushSender> senders,
        SemaphoreSlim sendGate,
        TimeProvider timeProvider,
        ILogger logger)
    {
        _senders = senders;
        _sendGate = sendGate;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<PushJobOutcome> DispatchAsync(PushJob job, CancellationToken ct)
    {
        NotificationOutboxEntry entry = job.Entry;

        if (job.Devices.Count == 0)
        {
            return NoDevice(entry.Id, "no_device", []);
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
            return NoDevice(entry.Id, "provider_disabled", []);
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
        List<Guid> invalidated = [];
        for (int i = 0; i < results.Length; i++)
        {
            PushSendResult result = results[i];
            switch (result.Outcome)
            {
                case PushOutcome.Accepted:
                    accepted = true;
                    break;
                case PushOutcome.InvalidToken:
                    invalidated.Add(targets[i].Id);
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
            return new PushJobOutcome { OutboxId = entry.Id, State = PushDeliveryState.Sent, FailureCode = string.Empty, InvalidatedDeviceIds = invalidated };
        }

        if (retry)
        {
            return PushRetryPolicy.NextDelay(entry.Attempts, retryAfter) is { } delay
                ? new PushJobOutcome
                {
                    OutboxId = entry.Id,
                    State = PushDeliveryState.Pending,
                    FailureCode = "retry",
                    DueAt = _timeProvider.GetUtcNow() + delay,
                    InvalidatedDeviceIds = invalidated,
                }
                : Failed(entry.Id, "retries_exhausted", invalidated);
        }

        return rejected
            ? Failed(entry.Id, "rejected", invalidated)
            : NoDevice(entry.Id, "all_tokens_invalid", invalidated);
    }

    private static PushJobOutcome NoDevice(Guid outboxId, string code, IReadOnlyList<Guid> invalidated)
        => new() { OutboxId = outboxId, State = PushDeliveryState.NoDevice, FailureCode = code, InvalidatedDeviceIds = invalidated };

    private static PushJobOutcome Failed(Guid outboxId, string code, IReadOnlyList<Guid> invalidated)
        => new() { OutboxId = outboxId, State = PushDeliveryState.Failed, FailureCode = code, InvalidatedDeviceIds = invalidated };

    private static string Fingerprint(PushDeviceRecord device) => ProviderHttp.Fingerprint(device.Token);

    private async Task<PushSendResult> SendOneAsync(NotificationOutboxEntry entry, PushDeviceRecord device, CancellationToken ct)
    {
        PushMessage message = PushPayloadBuilder.Build(entry, device.Locale);
        await _sendGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            PushSendResult result = await _senders[device.Provider].SendAsync(message, device, ct).ConfigureAwait(false);
            string fingerprint = Fingerprint(device);
            _logger.PushDeliveryAttempted(entry.Id, device.Provider, device.Id, fingerprint, result.Outcome, result.StatusCode, result.Code);
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // HttpClient reports its own timeout as a cancellation while the caller's token is live: retry, never fault.
            _logger.PushTransportFailure(entry.Id, device.Provider, device.Id, "Timeout");
            return new PushSendResult(PushOutcome.Retry, 0, "timeout");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Transient transport failure: never log ex.Message (it may echo request URLs containing tokens).
            _logger.PushTransportFailure(entry.Id, device.Provider, device.Id, ex.GetType().Name);
            return new PushSendResult(PushOutcome.Retry, 0, "transport_error");
        }
        finally
        {
            _ = _sendGate.Release();
        }
    }
}
