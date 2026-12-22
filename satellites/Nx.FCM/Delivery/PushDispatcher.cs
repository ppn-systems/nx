// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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

    /// <summary>Delivers the job; <paramref name="organizationGate"/> bounds the sends of its organization ahead of the global gate.</summary>
    public async Task<PushJobOutcome> DispatchAsync(PushJob job, SemaphoreSlim organizationGate, CancellationToken ct)
    {
        NotificationOutboxEntry entry = job.Entry;

        if (job.Devices.Count == 0)
        {
            return NoDevice(entry.Id, PushDeliveryFailureCodes.NoDevice, []);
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
            return NoDevice(entry.Id, PushDeliveryFailureCodes.ProviderDisabled, []);
        }

        Task<PushSendResult>[] sends = new Task<PushSendResult>[targets.Count];
        for (int i = 0; i < targets.Count; i++)
        {
            sends[i] = this.SendOneAsync(entry, targets[i], organizationGate, ct);
        }

        PushSendResult[] results = await Task.WhenAll(sends).ConfigureAwait(false);

        PushDeviceResult[] mapped = new PushDeviceResult[results.Length];
        List<Guid> invalidated = [];
        for (int i = 0; i < results.Length; i++)
        {
            mapped[i] = new PushDeviceResult(results[i].Outcome, results[i].RetryAfter);
            if (results[i].Outcome == PushDeviceOutcome.InvalidToken)
            {
                invalidated.Add(targets[i].Id);
            }
        }

        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide(mapped, entry.Attempts);
        return new PushJobOutcome
        {
            OutboxId = entry.Id,
            State = verdict.State,
            FailureCode = verdict.FailureCode,
            DueAt = verdict.RetryDelay is { } delay ? _timeProvider.GetUtcNow() + delay : null,
            InvalidatedDeviceIds = invalidated,
        };
    }

    private static PushJobOutcome NoDevice(Guid outboxId, string code, IReadOnlyList<Guid> invalidated)
        => new() { OutboxId = outboxId, State = PushDeliveryState.NoDevice, FailureCode = code, InvalidatedDeviceIds = invalidated };

    private static string Fingerprint(PushDeviceRecord device) => ProviderHttp.Fingerprint(device.Token);

    private async Task<PushSendResult> SendOneAsync(NotificationOutboxEntry entry, PushDeviceRecord device, SemaphoreSlim organizationGate, CancellationToken ct)
    {
        PushMessage message = PushPayloadBuilder.Build(entry, device.Locale);
        await organizationGate.WaitAsync(ct).ConfigureAwait(false);
        bool holdsSendSlot = false;
        try
        {
            await _sendGate.WaitAsync(ct).ConfigureAwait(false);
            holdsSendSlot = true;
            PushSendResult result = await _senders[device.Provider].SendAsync(message, device, ct).ConfigureAwait(false);
            string fingerprint = Fingerprint(device);
            _logger.PushDeliveryAttempted(entry.Id, device.Provider, device.Id, fingerprint, result.Outcome, result.StatusCode, result.Code);
            return result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // HttpClient reports its own timeout as a cancellation while the caller's token is live: retry, never fault.
            _logger.PushTransportFailure(entry.Id, device.Provider, device.Id, "Timeout");
            return new PushSendResult(PushDeviceOutcome.Retry, 0, "timeout");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Transient transport failure: never log ex.Message (it may echo request URLs containing tokens).
            _logger.PushTransportFailure(entry.Id, device.Provider, device.Id, ex.GetType().Name);
            return new PushSendResult(PushDeviceOutcome.Retry, 0, "transport_error");
        }
        finally
        {
            if (holdsSendSlot)
            {
                _ = _sendGate.Release();
            }

            _ = organizationGate.Release();
        }
    }
}
