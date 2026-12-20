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
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Messenger.Configuration;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Internal;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Media;

namespace Nx.Connector.Messenger.Outbound;

/// <summary>
/// Delivers claimed outbound text jobs through the Graph Send API, one account at a time. The job id is the
/// idempotency key and <see cref="IOutboundJobStore.MarkOutboundSendStartedAsync"/> is the fence: an ambiguous
/// outcome (HTTP 5xx, transport fault, deadline) is failed, never retried, because the Send API has no idempotency key.
/// </summary>
internal sealed class MessengerOutboundSender
{
    internal const int ClaimLimit = 20;
    internal const int MaxTextLength = ChannelAttachmentCapabilities.MessengerMaxTextChars;
    private const int MaxAttempts = 4;
    private const int MaxRecipientLength = 64;

    private static readonly TimeSpan s_claimLease = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_sendLease = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan[] s_retryDelays = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    private readonly IOutboundJobStore _jobs;
    private readonly IChannelAccountStore _accounts;
    private readonly IMessengerGraphClient _graph;
    private readonly MessengerConnectorOptions _options;
    private readonly MessengerPageTokenResolver _tokens;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly IMediaObjectStore? _media;
    private readonly IMediaBlobStore? _blobs;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _accountGates = new();

    public MessengerOutboundSender(
        IOutboundJobStore jobs,
        IChannelAccountStore accounts,
        IMessengerGraphClient graph,
        MessengerConnectorOptions options,
        TimeProvider time,
        ILogger logger,
        IPageTokenProtector? pageTokens = null,
        IMediaObjectStore? media = null,
        IMediaBlobStore? blobs = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _jobs = jobs;
        _accounts = accounts;
        _graph = graph;
        _options = options;
        _tokens = new MessengerPageTokenResolver(accounts, pageTokens, logger);
        _media = media;
        _blobs = blobs;
        _time = time;
        _logger = logger;
    }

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
                PassState pass = new();
                foreach (OutboundJobRecord job in jobs)
                {
                    await this.DeliverGuardedAsync(organizationId, account, job, pass, ct).ConfigureAwait(false);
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
    /// Fails every pending job of an account that is logged out. Never reads a token and never calls Graph.
    /// Only for accounts in <c>NeedsRelogin</c> or <c>Disabled</c>.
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
            if (jobs.Count == 0)
            {
                return;
            }

            await _jobs
                .FailOutboundJobsAsync(organizationId, [.. jobs.Select(static j => j.Id)], "account_not_active", ct)
                .ConfigureAwait(false);
            _logger.PendingJobsFailed(channelAccountId, jobs.Count);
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
    private async Task DeliverGuardedAsync(OrganizationId organizationId, ChannelAccountRecord? account, OutboundJobRecord job, PassState pass, CancellationToken ct)
    {
        DeliveryProgress progress = new();
        try
        {
            await this.DeliverAsync(organizationId, account, job, pass, progress, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.OutboundJobFaulted(job.Id, ex.GetType().Name);
            try
            {
                // After the Graph call started the outcome is unknown: never retried automatically (at-most-once).
                await this.FailAsync(organizationId, job, "internal_error", !progress.SendStarted, ct).ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                _logger.OutboundFailRecordingFailed(job.Id, failure.GetType().Name);
            }
        }
    }

    // Raised only when this sender's own deadline cancelled the Graph call; shutdown keeps its own path.
    private sealed class GraphCallTimedOutException : Exception
    {
    }

    // The verified file ready to upload: bytes fetched and re-sniffed, name forced to ASCII with the sniffed extension.
    private sealed record PreparedAttachment(byte[] Bytes, string FileName, string ContentType);

    private sealed class DeliveryProgress
    {
        public bool SendStarted { get; set; }
    }

    // Per-batch state: once a token is rejected, the rest of the batch must not call Graph with it.
    private sealed class PassState
    {
        public bool AuthExpired { get; set; }

        public PageTokenLookup? Token { get; set; }
    }

    private async Task DeliverAsync(OrganizationId organizationId, ChannelAccountRecord? account, OutboundJobRecord job, PassState pass, DeliveryProgress progress, CancellationToken ct)
    {
        if (pass.AuthExpired
            || account is not { Kind: ChannelKind.FacebookPage, State: ChannelAccountState.Active }
            || string.IsNullOrEmpty(account.ExternalAccountUid))
        {
            await this.FailAsync(organizationId, job, "account_not_active", false, ct).ConfigureAwait(false);
            return;
        }

        if (job.Kind != OutboundJobKind.Send)
        {
            await this.FailAsync(organizationId, job, "kind_not_supported", false, ct).ConfigureAwait(false);
            return;
        }

        OutboundDispatch? dispatch = await _jobs.GetOutboundDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        string? invalid = Validate(dispatch);
        if (invalid is not null)
        {
            await this.FailAsync(organizationId, job, invalid, false, ct).ConfigureAwait(false);
            return;
        }

        // Everything that can fail on the attachment happens before the token is read and before the send fence.
        OutboundDispatch verified = dispatch!;
        PreparedAttachment? file = null;
        if (SendsAttachment(verified))
        {
            file = await this.PrepareAttachmentAsync(organizationId, job, ct).ConfigureAwait(false);
            if (file is null)
            {
                return;
            }
        }

        string pageId = account.ExternalAccountUid;
        pass.Token ??= await _tokens.ResolveAsync(organizationId, account.Id, ct).ConfigureAwait(false);
        string? token = pass.Token.Value.Token;
        if (token is null)
        {
            await this.FailAsync(organizationId, job, pass.Token.Value.FailureReason ?? "page_token_missing", false, ct).ConfigureAwait(false);
            return;
        }

        if (!await _jobs.MarkOutboundSendStartedAsync(organizationId, job.Id, ct).ConfigureAwait(false))
        {
            _logger.OutboundClaimLost(job.Id);
            return;
        }

        progress.SendStarted = true;
        GraphSendResult result;
        try
        {
            result = await this.CallGraphAsync(pageId, token, verified, file, job.Id, ct).ConfigureAwait(false);
        }
        catch (GraphCallTimedOutException)
        {
            // Our deadline fired while the outer token is live. The request may have reached Meta: unknown outcome, at-most-once.
            _logger.OutboundSendTimedOut(job.Id);
            await this.FailAsync(organizationId, job, "send_outcome_unknown", false, ct).ConfigureAwait(false);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException)
        {
            await this.FailAsync(organizationId, job, "send_outcome_unknown", false, ct).ConfigureAwait(false);
            return;
        }

        if (result.Delivered)
        {
            await _jobs.CompleteOutboundJobAsync(organizationId, job.Id, result.MessageId, string.Empty, ct).ConfigureAwait(false);
            _logger.OutboundFinished(job.Id, "sent");
            return;
        }

        (string reason, GraphOutcome outcome) = MessengerGraphErrorMap.Classify(result.HttpStatus, result.ErrorCode, result.ErrorSubcode);
        await this.FailAsync(organizationId, job, reason, outcome == GraphOutcome.Retry, ct).ConfigureAwait(false);
        if (outcome == GraphOutcome.AuthExpired)
        {
            pass.AuthExpired = true;
            await _accounts.SetChannelAccountStateAsync(organizationId, account.Id, ChannelAccountState.NeedsRelogin, "auth_expired", ct).ConfigureAwait(false);
        }
    }

    // The part decides what one job sends: the file of an attachment part, the text of a text part, and for a whole message
    // whatever it carries. A text part never touches the blob store even though its message holds an attachment.
    private static bool SendsAttachment(OutboundDispatch dispatch)
        => dispatch.Part switch
        {
            OutboundPart.Attachment => true,
            OutboundPart.Text => false,
            OutboundPart.Whole => dispatch.AttachmentObjectId is not null,
            _ => dispatch.AttachmentObjectId is not null,
        };

    private static string? Validate(OutboundDispatch? dispatch)
    {
        if (dispatch is null)
        {
            return "dispatch_not_found";
        }

        // One Send API call carries text or a file, never both: each split part is its own job and its own provider call.
        // A whole message that still holds both is a defensive net; the server splits it before it reaches this sender.
        if (dispatch.Part == OutboundPart.Whole && dispatch.AttachmentObjectId is not null && !string.IsNullOrWhiteSpace(dispatch.Body))
        {
            return "attachment_caption_not_supported";
        }

        if (dispatch.Part == OutboundPart.Attachment && dispatch.AttachmentObjectId is null)
        {
            return "attachment_not_found";
        }

        if (!SendsAttachment(dispatch) && string.IsNullOrWhiteSpace(dispatch.Body))
        {
            return "empty_body";
        }

        if (!SendsAttachment(dispatch) && dispatch.Body.Length > MaxTextLength)
        {
            return "text_too_long";
        }

        string psid = dispatch.ProviderThreadId;
        if (string.IsNullOrEmpty(psid) || psid.Length > MaxRecipientLength)
        {
            return "invalid_recipient";
        }

        foreach (char c in psid)
        {
            if (c is < '0' or > '9')
            {
                return "invalid_recipient";
            }
        }

        return null;
    }

    // Resolves, size-checks, fetches and re-sniffs the file. Returns null after recording a failure; a blob fault is retryable
    // because nothing has been sent yet.
    private async Task<PreparedAttachment?> PrepareAttachmentAsync(OrganizationId organizationId, OutboundJobRecord job, CancellationToken ct)
    {
        if (_media is null)
        {
            await this.FailAsync(organizationId, job, "media_not_configured", false, ct).ConfigureAwait(false);
            return null;
        }

        OutboundAttachment? attachment = await _media.GetOutboundAttachmentAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        if (attachment is null)
        {
            await this.FailAsync(organizationId, job, "attachment_not_found", false, ct).ConfigureAwait(false);
            return null;
        }

        if (_blobs is null)
        {
            await this.FailAsync(organizationId, job, "media_not_configured", false, ct).ConfigureAwait(false);
            return null;
        }

        ChannelAttachmentRule? rule = ChannelAttachmentCapabilities.Find(ChannelKind.FacebookPage, attachment.ContentType);
        if (rule is null)
        {
            await this.FailAsync(organizationId, job, "attachment_kind_not_supported", false, ct).ConfigureAwait(false);
            return null;
        }

        if (attachment.SizeBytes > rule.MaxBytes)
        {
            await this.FailAsync(organizationId, job, "attachment_too_large", false, ct).ConfigureAwait(false);
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = await _blobs.GetAsync(attachment.ObjectKey, rule.MaxBytes, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is MediaStorageException or IOException)
        {
            await this.FailAsync(organizationId, job, "media_unavailable", true, ct).ConfigureAwait(false);
            return null;
        }

        // Never trust the stored or declared type: the fetched bytes must be exactly the declared kind before Graph is called.
        string sniffed = MediaSniffer.SniffContentType(bytes);
        if (!string.Equals(sniffed, rule.ContentType, StringComparison.Ordinal))
        {
            await this.FailAsync(organizationId, job, "attachment_content_mismatch", false, ct).ConfigureAwait(false);
            return null;
        }

        return new PreparedAttachment(bytes, MediaFileName.Forced(attachment.FileName, sniffed, asciiOnly: true), sniffed);
    }

    // Bounds the Graph call only; never handed to a database call. The one call that uploads megabytes gets twice the deadline.
    private async Task<GraphSendResult> CallGraphAsync(string pageId, string token, OutboundDispatch dispatch, PreparedAttachment? file, Guid jobId, CancellationToken ct)
    {
        using CancellationTokenSource deadline = new(file is null ? _options.CallTimeout : _options.CallTimeout * 2, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return file is null
                ? await _graph.SendTextAsync(pageId, token, dispatch.ProviderThreadId, dispatch.Body, jobId, linked.Token).ConfigureAwait(false)
                : await _graph.SendAttachmentAsync(pageId, token, dispatch.ProviderThreadId, file.ContentType.StartsWith("image/", StringComparison.Ordinal), file.Bytes, file.FileName, file.ContentType, jobId, linked.Token).ConfigureAwait(false);
        }
        catch (Exception) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new GraphCallTimedOutException();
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
