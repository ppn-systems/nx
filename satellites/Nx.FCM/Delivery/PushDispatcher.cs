// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Chat.Messages;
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

    /// <summary>
    /// Delivers the job; <paramref name="organizationGate"/> bounds the sends of its organization ahead of the global gate.
    /// <paramref name="stop"/> starts no further send; <paramref name="ct"/> (the job deadline and the end of the drain) cancels
    /// the running ones. After a stop the outcome is built from what is known: see the remarks in the body.
    /// </summary>
    public async Task<PushJobOutcome> DispatchAsync(PushJob job, SemaphoreSlim organizationGate, CancellationToken stop, CancellationToken ct)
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

        // Stop or deadline: what a send that has not started waits under.
        using CancellationTokenSource waiting = CancellationTokenSource.CreateLinkedTokenSource(stop, ct);
        Task<PushSendResult?>[] sends = new Task<PushSendResult?>[targets.Count];
        for (int i = 0; i < targets.Count; i++)
        {
            sends[i] = this.SendOneAsync(entry, targets[i], organizationGate, stop, waiting.Token, ct);
        }

        Task all = Task.WhenAll(sends);
        await all.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

        List<PushDeviceResult> mapped = new(sends.Length);
        List<Guid> invalidated = [];
        bool notStarted = false;
        for (int i = 0; i < sends.Length; i++)
        {
            // A send cut off by the deadline or the drain has no result; a send that never started has a null one.
            if (!sends[i].IsCompletedSuccessfully)
            {
                continue;
            }

            if (await sends[i].ConfigureAwait(false) is not { } result)
            {
                notStarted = true;
                continue;
            }

            mapped.Add(new PushDeviceResult(result.Outcome, result.RetryAfter));
            if (result.Outcome == PushDeviceOutcome.InvalidToken)
            {
                invalidated.Add(targets[i].Id);
            }
        }

        // Without a stop a cancelled send fails the job as a whole, as does any other fault. After a stop, an accepted device
        // settles the job; otherwise a cut send leaves it unknown, and a job with only unsent devices left goes back to pending.
        bool accepted = mapped.Exists(static r => r.Outcome == PushDeviceOutcome.Accepted);
        if (!all.IsCompletedSuccessfully && !(stop.IsCancellationRequested && accepted))
        {
            await all.ConfigureAwait(false);
        }

        if (notStarted && !accepted)
        {
            // Due now, unless a device answered Retry: then the policy's delay holds, so a throttling provider is not called at once.
            TimeSpan backoff = PushDeliveryPolicy.Decide(CollectionsMarshal.AsSpan(mapped), entry.Attempts).RetryDelay ?? TimeSpan.Zero;
            return new PushJobOutcome
            {
                OutboxId = entry.Id,
                State = PushDeliveryState.Pending,
                FailureCode = PushDeliveryFailureCodes.Retry,
                DueAt = _timeProvider.GetUtcNow() + backoff,
                InvalidatedDeviceIds = invalidated,
            };
        }

        PushDeliveryVerdict verdict = PushDeliveryPolicy.Decide(CollectionsMarshal.AsSpan(mapped), entry.Attempts);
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

    // Null: the stop came before the send started.
    private async Task<PushSendResult?> SendOneAsync(NotificationOutboxEntry entry, PushDeviceRecord device, SemaphoreSlim organizationGate, CancellationToken stop, CancellationToken waiting, CancellationToken ct)
    {
        PushMessage message = PushPayloadBuilder.Build(entry, device.Locale);
        bool holdsOrganizationSlot = false;
        bool holdsSendSlot = false;
        try
        {
            try
            {
                await organizationGate.WaitAsync(waiting).ConfigureAwait(false);
                holdsOrganizationSlot = true;
                await _sendGate.WaitAsync(waiting).ConfigureAwait(false);
                holdsSendSlot = true;
                waiting.ThrowIfCancellationRequested();
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // Also when the drain has ended meanwhile: a send that never started stays known as unsent.
                return null;
            }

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

            if (holdsOrganizationSlot)
            {
                _ = organizationGate.Release();
            }
        }
    }
}
