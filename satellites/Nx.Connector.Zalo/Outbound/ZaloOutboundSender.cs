// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Outbound;

/// <summary>
/// Delivers claimed outbound text jobs through Zalo.Net, one account at a time, at most one send per
/// <c>NX_ZALO_SEND_MIN_INTERVAL_MS</c> per account. Jobs only exist because an agent sent a message.
/// </summary>
internal sealed class ZaloOutboundSender
{
    private const int ClaimLimit = 20;
    private const int MaxAttempts = 4;

    private static readonly TimeSpan[] s_retryDelays = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private readonly IOmnichannelStore _store;
    private readonly IZaloSessionProvider _sessions;
    private readonly IZaloSessionApi _api;
    private readonly TimeProvider _time;
    private readonly TimeSpan _minInterval;
    private readonly ILogger _logger;
    private readonly IMediaBlobStore? _blobs;
    private readonly long _maxMediaBytes;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _accountGates = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastSend = new();

    public ZaloOutboundSender(
        IOmnichannelStore store,
        IZaloSessionProvider sessions,
        IZaloSessionApi api,
        TimeProvider time,
        TimeSpan minInterval,
        ILogger logger,
        IMediaBlobStore? blobs = null,
        long maxMediaBytes = ZaloMediaOptions.DefaultMaxBytes)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _sessions = sessions;
        _api = api;
        _time = time;
        _minInterval = minInterval;
        _logger = logger;
        _blobs = blobs;
        _maxMediaBytes = maxMediaBytes;
    }

    /// <summary>Claims and delivers due jobs of one account.</summary>
    public async Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _accountGates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            IReadOnlyList<OutboundJobRecord> jobs = await _store
                .ClaimOutboundJobsAsync(organizationId, channelAccountId, ClaimLimit, ct)
                .ConfigureAwait(false);
            if (jobs.Count == 0)
            {
                return;
            }

            ChannelAccountRecord? account = await _store.GetChannelAccountAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
            foreach (OutboundJobRecord job in jobs)
            {
                await this.DeliverAsync(organizationId, account, job, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    /// <summary>
    /// Fails every pending job of an account that is logged out. Never reads a session and never calls Zalo.
    /// Only for accounts in <c>NeedsRelogin</c> or <c>Disabled</c>: another replica may own an active account.
    /// </summary>
    public async Task FailPendingAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _accountGates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            IReadOnlyList<OutboundJobRecord> jobs = await _store
                .ClaimOutboundJobsAsync(organizationId, channelAccountId, ClaimLimit, ct)
                .ConfigureAwait(false);
            foreach (OutboundJobRecord job in jobs)
            {
                await this.FailAsync(organizationId, job, "account_not_active", false, ct).ConfigureAwait(false);
            }

            if (jobs.Count > 0)
            {
                _logger.PendingJobsFailed(channelAccountId, jobs.Count);
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    private async Task DeliverAsync(OrganizationId organizationId, ChannelAccountRecord? account, OutboundJobRecord job, CancellationToken ct)
    {
        ZaloSession? session = account is { State: ChannelAccountState.Active } ? _sessions.GetSession(job.ChannelAccountId) : null;
        if (session is null)
        {
            await this.FailAsync(organizationId, job, "account_not_active", false, ct).ConfigureAwait(false);
            return;
        }

        if (job.Kind != OutboundJobKind.Send)
        {
            await this.DeliverActionAsync(organizationId, job, session, ct).ConfigureAwait(false);
            return;
        }

        OutboundDispatch? dispatch = await _store.GetOutboundDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        if (dispatch is null)
        {
            await this.FailAsync(organizationId, job, "dispatch_not_found", false, ct).ConfigureAwait(false);
            return;
        }

        OutboundAttachment? attachment = null;
        if (dispatch.AttachmentObjectId is not null)
        {
            attachment = await _store.GetOutboundAttachmentAsync(organizationId, job.Id, ct).ConfigureAwait(false);
            if (attachment is null)
            {
                await this.FailAsync(organizationId, job, "attachment_not_found", false, ct).ConfigureAwait(false);
                return;
            }

            // Zalo.Net exposes image sends only; every other kind is refused before any bytes are fetched.
            if (!attachment.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                await this.FailAsync(organizationId, job, "attachment_kind_not_supported", false, ct).ConfigureAwait(false);
                return;
            }

            if (_blobs is null)
            {
                await this.FailAsync(organizationId, job, "media_not_configured", false, ct).ConfigureAwait(false);
                return;
            }

            if (attachment.SizeBytes > _maxMediaBytes)
            {
                await this.FailAsync(organizationId, job, "attachment_too_large", false, ct).ConfigureAwait(false);
                return;
            }
        }

        // Zalo quotes carry text only, so a quoted reply cannot also carry an image.
        QuoteDispatch? quote = null;
        if (dispatch.QuotedMessageId is not null)
        {
            if (attachment is not null)
            {
                await this.FailAsync(organizationId, job, "quote_attachment_not_supported", false, ct).ConfigureAwait(false);
                return;
            }

            quote = await _store.GetQuoteDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
            if (quote is null)
            {
                await this.FailAsync(organizationId, job, "quote_target_not_found", false, ct).ConfigureAwait(false);
                return;
            }
        }

        await this.WaitForSlotAsync(job.ChannelAccountId, ct).ConfigureAwait(false);
        try
        {
            ZaloSendResult result;
            if (quote is not null)
            {
                result = await _api.SendQuoteAsync(session, dispatch.ProviderThreadId, dispatch.Body, quote, ct).ConfigureAwait(false);
            }
            else if (attachment is null)
            {
                result = await _api.SendTextAsync(session, dispatch.ProviderThreadId, dispatch.Body, ct).ConfigureAwait(false);
            }
            else
            {
                byte[] bytes = await _blobs!.GetAsync(attachment.ObjectKey, _maxMediaBytes, ct).ConfigureAwait(false);
                result = await _api
                    .SendImageAsync(
                        session,
                        dispatch.ProviderThreadId,
                        bytes,
                        attachment.FileName,
                        string.IsNullOrWhiteSpace(dispatch.Body) ? null : dispatch.Body,
                        ct)
                    .ConfigureAwait(false);
            }

            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            await _store.CompleteOutboundJobAsync(organizationId, job.Id, result.MsgId, result.CliMsgId ?? string.Empty, ct).ConfigureAwait(false);
            _logger.OutboundFinished(job.Id, "sent");
        }
        catch (ZaloApiException)
        {
            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            await this.FailAsync(organizationId, job, "zalo_api_error", true, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException)
        {
            // Transport failures take the same retry schedule; the job must never stay claimed.
            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            await this.FailAsync(organizationId, job, "transport_error", true, ct).ConfigureAwait(false);
        }
    }

    // Recall and react jobs reference the TARGET message; failures never touch the target message's delivery state.
    private async Task DeliverActionAsync(OrganizationId organizationId, OutboundJobRecord job, ZaloSession session, CancellationToken ct)
    {
        ActionDispatch? action = await _store.GetActionDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        if (action is null)
        {
            await this.FailAsync(organizationId, job, "dispatch_not_found", false, ct).ConfigureAwait(false);
            return;
        }

        ZaloReactionType? mapped = action.Kind == OutboundJobKind.React ? ZaloReactionMap.TryMap(action.Reaction) : null;
        if (action.Kind == OutboundJobKind.React && mapped is null)
        {
            await this.FailAsync(organizationId, job, "reaction_not_supported", false, ct).ConfigureAwait(false);
            return;
        }

        await this.WaitForSlotAsync(job.ChannelAccountId, ct).ConfigureAwait(false);
        try
        {
            if (action.Kind == OutboundJobKind.Recall)
            {
                await _api.UndoMessageAsync(session, action.ProviderThreadId, action.ProviderMessageId, action.ProviderCliMessageId, ct).ConfigureAwait(false);
                _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
                await _store.CompleteActionJobAsync(organizationId, job.Id, ct).ConfigureAwait(false);
                _ = await _store.MarkRecalledAsync(organizationId, action.MessageId, _time.GetUtcNow(), ct).ConfigureAwait(false);
            }
            else
            {
                await _api.AddReactionAsync(session, action.ProviderThreadId, action.ProviderMessageId, action.ProviderCliMessageId, mapped!.Value, ct).ConfigureAwait(false);
                _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
                await _store.CompleteActionJobAsync(organizationId, job.Id, ct).ConfigureAwait(false);
                _ = await _store.SetReactionAsync(organizationId, action.MessageId, action.Reaction, false, ct).ConfigureAwait(false);
            }

            _logger.OutboundFinished(job.Id, action.Kind == OutboundJobKind.Recall ? "recalled" : "reacted");
        }
        catch (ZaloApiException)
        {
            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            await this.FailAsync(organizationId, job, "zalo_api_error", true, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException)
        {
            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            await this.FailAsync(organizationId, job, "transport_error", true, ct).ConfigureAwait(false);
        }
    }

    private async Task WaitForSlotAsync(Guid channelAccountId, CancellationToken ct)
    {
        if (_minInterval <= TimeSpan.Zero || !_lastSend.TryGetValue(channelAccountId, out DateTimeOffset last))
        {
            return;
        }

        TimeSpan wait = last + _minInterval - _time.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, _time, ct).ConfigureAwait(false);
        }
    }

    private async Task FailAsync(OrganizationId organizationId, OutboundJobRecord job, string reason, bool retryable, CancellationToken ct)
    {
        DateTimeOffset? retryAt = null;
        if (retryable && job.Attempts < MaxAttempts)
        {
            retryAt = _time.GetUtcNow() + s_retryDelays[Math.Clamp(job.Attempts - 1, 0, s_retryDelays.Length - 1)];
        }

        await _store.FailOutboundJobAsync(organizationId, job.Id, reason, retryAt, ct).ConfigureAwait(false);
        _logger.OutboundFinished(job.Id, retryAt is null ? "failed:" + reason : "retry:" + reason);
    }
}
