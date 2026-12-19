// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Media;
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
    internal const int ClaimLimit = 20;
    private const int MaxAttempts = 4;

    /// <summary>Default deadline of one provider call; below Zalo.Net's 100 s HttpClient default so its host failover cannot re-send.</summary>
    internal static readonly TimeSpan DefaultCallTimeout = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan s_claimLease = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_sendLease = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan[] s_retryDelays = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private readonly IOutboundJobStore _jobs;
    private readonly IMessageActionStore _actions;
    private readonly IMessageStateStore _states;
    private readonly IChannelAccountStore _accounts;
    private readonly IMediaObjectStore _media;
    private readonly IZaloSessionProvider _sessions;
    private readonly IZaloSessionApi _api;
    private readonly TimeProvider _time;
    private readonly TimeSpan _minInterval;
    private readonly TimeSpan _callTimeout;
    private readonly ILogger _logger;
    private readonly IMediaBlobStore? _blobs;
    private readonly long _maxMediaBytes;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _accountGates = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastSend = new();

    public ZaloOutboundSender(
        IOutboundJobStore jobs,
        IMessageActionStore actions,
        IMessageStateStore states,
        IChannelAccountStore accounts,
        IMediaObjectStore media,
        IZaloSessionProvider sessions,
        IZaloSessionApi api,
        TimeProvider time,
        TimeSpan minInterval,
        ILogger logger,
        IMediaBlobStore? blobs = null,
        long maxMediaBytes = ZaloMediaOptions.DefaultMaxBytes,
        TimeSpan? callTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _jobs = jobs;
        _actions = actions;
        _states = states;
        _accounts = accounts;
        _media = media;
        _sessions = sessions;
        _api = api;
        _time = time;
        _minInterval = minInterval;
        _logger = logger;
        _blobs = blobs;
        _maxMediaBytes = maxMediaBytes;
        _callTimeout = callTimeout ?? DefaultCallTimeout;
    }

    /// <summary>The claim lease after which never-started jobs of a still-held batch would be requeued.</summary>
    internal static TimeSpan ClaimLease => s_claimLease;

    /// <summary>Claims and delivers due jobs of one account.</summary>
    public async Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _accountGates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            OutboundReclaimResult reclaimed = await _jobs
                .ReclaimStaleOutboundJobsAsync(organizationId, channelAccountId, s_claimLease, s_sendLease, MaxAttempts, ct)
                .ConfigureAwait(false);
            if (reclaimed.Requeued > 0 || reclaimed.Failed > 0)
            {
                _logger.OutboundJobsReclaimed(channelAccountId, reclaimed.Requeued, reclaimed.Failed);
            }

            IReadOnlyList<OutboundJobRecord> jobs = await _jobs
                .ClaimOutboundJobsAsync(organizationId, channelAccountId, ClaimLimit, ct)
                .ConfigureAwait(false);
            if (jobs.Count == 0)
            {
                return;
            }

            List<OutboundJobRecord> unfinished = [.. jobs];
            try
            {
                ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
                foreach (OutboundJobRecord job in jobs)
                {
                    await this.DeliverGuardedAsync(organizationId, account, job, ct).ConfigureAwait(false);
                    _ = unfinished.Remove(job);
                }
            }
            finally
            {
                if (unfinished.Count > 0)
                {
                    await this.ReleaseUnfinishedAsync(organizationId, channelAccountId, unfinished).ConfigureAwait(false);
                }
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
            IReadOnlyList<OutboundJobRecord> jobs = await _jobs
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

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Fault barrier: the release must never mask the original outcome.")]
    private async Task ReleaseUnfinishedAsync(OrganizationId organizationId, Guid channelAccountId, List<OutboundJobRecord> unfinished)
    {
        try
        {
            Guid[] ids = [.. unfinished.Select(static j => j.Id)];
            await _jobs.ReleaseUnstartedOutboundJobsAsync(organizationId, ids, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.OutboundReleaseFailed(channelAccountId, ex.GetType().Name);
        }
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Per-job fault barrier: one faulting job must not strand the rest of the batch.")]
    private async Task DeliverGuardedAsync(OrganizationId organizationId, ChannelAccountRecord? account, OutboundJobRecord job, CancellationToken ct)
    {
        DeliveryProgress progress = new();
        try
        {
            await this.DeliverAsync(organizationId, account, job, progress, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.OutboundJobFaulted(job.Id, ex.GetType().Name);
            try
            {
                // After the provider call started the outcome is unknown: never retried automatically (at-most-once).
                await this.FailAsync(organizationId, job, "internal_error", !progress.SendStarted, ct).ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                _logger.OutboundFailRecordingFailed(job.Id, failure.GetType().Name);
            }
        }
    }

    // Raised only when this sender's own deadline cancelled the provider call; HttpClient's own timeout keeps its old path.
    private sealed class ProviderCallTimedOutException : Exception
    {
    }

    private sealed class DeliveryProgress
    {
        public bool SendStarted { get; set; }
    }

    private async Task<bool> TryStartSendAsync(OrganizationId organizationId, OutboundJobRecord job, DeliveryProgress progress, CancellationToken ct)
    {
        bool owned = await _jobs.MarkOutboundSendStartedAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        if (!owned)
        {
            _logger.OutboundClaimLost(job.Id);
            return false;
        }

        progress.SendStarted = true;
        return true;
    }

    private async Task DeliverAsync(OrganizationId organizationId, ChannelAccountRecord? account, OutboundJobRecord job, DeliveryProgress progress, CancellationToken ct)
    {
        ZaloSession? session = account is { State: ChannelAccountState.Active } ? _sessions.GetSession(job.ChannelAccountId) : null;
        if (session is null)
        {
            await this.FailAsync(organizationId, job, "account_not_active", false, ct).ConfigureAwait(false);
            return;
        }

        if (job.Kind != OutboundJobKind.Send)
        {
            await this.DeliverActionAsync(organizationId, job, session, progress, ct).ConfigureAwait(false);
            return;
        }

        OutboundDispatch? dispatch = await _jobs.GetOutboundDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        if (dispatch is null)
        {
            await this.FailAsync(organizationId, job, "dispatch_not_found", false, ct).ConfigureAwait(false);
            return;
        }

        OutboundAttachment? attachment = null;
        if (dispatch.AttachmentObjectId is not null)
        {
            attachment = await _media.GetOutboundAttachmentAsync(organizationId, job.Id, ct).ConfigureAwait(false);
            if (attachment is null)
            {
                await this.FailAsync(organizationId, job, "attachment_not_found", false, ct).ConfigureAwait(false);
                return;
            }

            // Zalo.Net exposes one media call (it routes by file extension): only images and PDFs are sendable. Video and voice would go
            // out as a generic file with no player, so every other declared kind is refused before any bytes are fetched.
            bool isImage = attachment.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            bool isPdf = string.Equals(attachment.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);
            if (!isImage && !isPdf)
            {
                await this.FailAsync(organizationId, job, "attachment_kind_not_supported", false, ct).ConfigureAwait(false);
                return;
            }

            if (_blobs is null)
            {
                await this.FailAsync(organizationId, job, "media_not_configured", false, ct).ConfigureAwait(false);
                return;
            }

            if (attachment.SizeBytes > (isPdf ? ZaloMediaOptions.OutboundDocumentMaxBytes : _maxMediaBytes))
            {
                await this.FailAsync(organizationId, job, "attachment_too_large", false, ct).ConfigureAwait(false);
                return;
            }

            // Zalo.Net sends a document caption as its own text message first, so a retry after a failed upload would duplicate it.
            if (isPdf && !string.IsNullOrWhiteSpace(dispatch.Body))
            {
                await this.FailAsync(organizationId, job, "attachment_caption_not_supported", false, ct).ConfigureAwait(false);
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

            quote = await _jobs.GetQuoteDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
            if (quote is null)
            {
                await this.FailAsync(organizationId, job, "quote_target_not_found", false, ct).ConfigureAwait(false);
                return;
            }
        }

        await this.WaitForSlotAsync(job.ChannelAccountId, ct).ConfigureAwait(false);
        if (!await this.TryStartSendAsync(organizationId, job, progress, ct).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            ZaloSendResult result;
            if (quote is not null)
            {
                result = await this.CallProviderAsync(token => _api.SendQuoteAsync(session, dispatch.ProviderThreadId, dispatch.Body, quote, token), ct).ConfigureAwait(false);
            }
            else if (attachment is null)
            {
                result = await this.CallProviderAsync(token => _api.SendTextAsync(session, dispatch.ProviderThreadId, dispatch.Body, token), ct).ConfigureAwait(false);
            }
            else
            {
                bool isPdf = string.Equals(attachment.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);
                byte[] bytes = await _blobs!.GetAsync(attachment.ObjectKey, isPdf ? ZaloMediaOptions.OutboundDocumentMaxBytes : _maxMediaBytes, ct).ConfigureAwait(false);

                // Never trust the stored/declared type: the fetched bytes must match the kind before Zalo is called.
                string sniffed = MediaSniffer.SniffContentType(bytes);
                if (!(isPdf ? sniffed == "application/pdf" : sniffed is "image/jpeg" or "image/png" or "image/gif" or "image/webp"))
                {
                    await this.FailAsync(organizationId, job, "attachment_content_mismatch", false, ct).ConfigureAwait(false);
                    return;
                }

                string providerFileName = ProviderFileName(attachment.FileName, sniffed);
                result = await this
                    .CallProviderAsync(
                        token => _api.SendImageAsync(
                            session,
                            dispatch.ProviderThreadId,
                            bytes,
                            providerFileName,
                            string.IsNullOrWhiteSpace(dispatch.Body) ? null : dispatch.Body,
                            token),
                        ct)
                    .ConfigureAwait(false);
            }

            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            await _jobs.CompleteOutboundJobAsync(organizationId, job.Id, result.MsgId, result.CliMsgId ?? string.Empty, ct).ConfigureAwait(false);
            _logger.OutboundFinished(job.Id, "sent");
        }
        catch (ProviderCallTimedOutException)
        {
            // Our per-call deadline fired while the outer token is live (never shutdown).
            // The request may have reached Zalo: the outcome is unknown and the job is never retried (at-most-once).
            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            _logger.OutboundSendTimedOut(job.Id);
            await this.FailAsync(organizationId, job, "send_outcome_unknown", false, ct).ConfigureAwait(false);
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

    /// <summary>
    /// The file name sent to Zalo: the sanitised stem of the stored name plus an extension forced from the sniffed type, because
    /// Zalo.Net chooses photo versus file delivery from the extension alone. The stored name is never logged.
    /// </summary>
    internal static string ProviderFileName(string storedName, string sniffedContentType)
    {
        // Both separators are stripped on every OS so a Windows-style path cannot leak into the stem.
        string name = (storedName ?? string.Empty).Replace('\\', '/');
        string stem = Path.GetFileNameWithoutExtension(Path.GetFileName(name));
        if (stem.Length == 0)
        {
            stem = "file";
        }
        else if (stem.Length > 100)
        {
            stem = stem[..100];
        }

        string extension = sniffedContentType switch
        {
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            "application/pdf" => ".pdf",
            _ => string.Empty,
        };
        return stem + extension;
    }

    // Recall and react jobs reference the TARGET message; failures never touch the target message's delivery state.
    private async Task DeliverActionAsync(OrganizationId organizationId, OutboundJobRecord job, ZaloSession session, DeliveryProgress progress, CancellationToken ct)
    {
        ActionDispatch? action = await _actions.GetActionDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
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
        if (!await this.TryStartSendAsync(organizationId, job, progress, ct).ConfigureAwait(false))
        {
            return;
        }

        try
        {
            if (action.Kind == OutboundJobKind.Recall)
            {
                await this.CallProviderAsync(token => _api.UndoMessageAsync(session, action.ProviderThreadId, action.ProviderMessageId, action.ProviderCliMessageId, token), ct).ConfigureAwait(false);
                _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
                await _actions.CompleteActionJobAsync(organizationId, job.Id, ct).ConfigureAwait(false);
                _ = await _states.MarkRecalledAsync(organizationId, action.MessageId, _time.GetUtcNow(), ct).ConfigureAwait(false);
            }
            else
            {
                await this.CallProviderAsync(token => _api.AddReactionAsync(session, action.ProviderThreadId, action.ProviderMessageId, action.ProviderCliMessageId, mapped!.Value, token), ct).ConfigureAwait(false);
                _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
                await _actions.CompleteActionJobAsync(organizationId, job.Id, ct).ConfigureAwait(false);
                _ = await _states.SetReactionAsync(organizationId, action.MessageId, action.Reaction, false, ct).ConfigureAwait(false);
            }

            _logger.OutboundFinished(job.Id, action.Kind == OutboundJobKind.Recall ? "recalled" : "reacted");
        }
        catch (ProviderCallTimedOutException)
        {
            // Our per-call deadline fired while the outer token is live (never shutdown).
            // The request may have reached Zalo: the outcome is unknown and the job is never retried (at-most-once).
            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            _logger.OutboundSendTimedOut(job.Id);
            await this.FailAsync(organizationId, job, "send_outcome_unknown", false, ct).ConfigureAwait(false);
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

    // Bounds one provider call only: created after any blob read and never handed to a database call.
    private async Task<T> CallProviderAsync<T>(Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        using CancellationTokenSource deadline = new(_callTimeout, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await call(linked.Token).ConfigureAwait(false);
        }
        catch (Exception) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new ProviderCallTimedOutException();
        }
    }

    private async Task CallProviderAsync(Func<CancellationToken, Task> call, CancellationToken ct)
    {
        using CancellationTokenSource deadline = new(_callTimeout, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            await call(linked.Token).ConfigureAwait(false);
        }
        catch (Exception) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new ProviderCallTimedOutException();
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

        await _jobs.FailOutboundJobAsync(organizationId, job.Id, reason, retryAt, ct).ConfigureAwait(false);
        _logger.OutboundFinished(job.Id, retryAt is null ? "failed:" + reason : "retry:" + reason);
    }
}
