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

namespace Nx.Connector.Messenger.Outbound;

/// <summary>
/// Delivers claimed outbound text jobs through the Graph Send API, one account at a time. The job id is the
/// idempotency key and <see cref="IOutboundJobStore.MarkOutboundSendStartedAsync"/> is the fence: an ambiguous
/// outcome (HTTP 5xx, transport fault, deadline) is failed, never retried, because the Send API has no idempotency key.
/// </summary>
internal sealed class MessengerOutboundSender
{
    internal const int ClaimLimit = 20;
    internal const int MaxTextLength = 2000;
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
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _accountGates = new();

    public MessengerOutboundSender(
        IOutboundJobStore jobs,
        IChannelAccountStore accounts,
        IMessengerGraphClient graph,
        MessengerConnectorOptions options,
        TimeProvider time,
        ILogger logger,
        IPageTokenProtector? pageTokens = null)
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
        _tokens = new MessengerPageTokenResolver(accounts, options, pageTokens, logger);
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

        string pageId = account.ExternalAccountUid;
        pass.Token ??= await _tokens.ResolveAsync(organizationId, account.Id, pageId, ct).ConfigureAwait(false);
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
            result = await this.CallGraphAsync(pageId, token, dispatch!, job.Id, ct).ConfigureAwait(false);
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

    private static string? Validate(OutboundDispatch? dispatch)
    {
        if (dispatch is null)
        {
            return "dispatch_not_found";
        }

        if (dispatch.AttachmentObjectId is not null)
        {
            return "attachment_not_supported";
        }

        if (string.IsNullOrWhiteSpace(dispatch.Body))
        {
            return "empty_body";
        }

        if (dispatch.Body.Length > MaxTextLength)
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

    // Bounds the Graph call only; never handed to a database call.
    private async Task<GraphSendResult> CallGraphAsync(string pageId, string token, OutboundDispatch dispatch, Guid jobId, CancellationToken ct)
    {
        using CancellationTokenSource deadline = new(_options.CallTimeout, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await _graph.SendTextAsync(pageId, token, dispatch.ProviderThreadId, dispatch.Body, jobId, linked.Token).ConfigureAwait(false);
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
