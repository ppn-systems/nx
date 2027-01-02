// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Media;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;
using Nx.Satellites.Runtime.Ports;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Zalo.Net.Endpoints;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Proxies;

namespace Nx.Connector.Zalo.Outbound;

/// <summary>
/// Zalo adapter of the shared outbound loop: delivers claimed jobs through Zalo.Net, at most one send per
/// <c>NX_ZALO_SEND_MIN_INTERVAL_MS</c> per account. Jobs only exist because an agent sent a message. Once the send fence
/// is taken the job is at-most-once: the connector calls the library once and runs it again only when Zalo answered with an
/// error code, never on a transport fault, a deadline or an unreadable answer. What happens inside that one call is up to
/// the library: since Zalo.Net 1.1.1 a request other than GET goes to the next host only when no connection was made, so a
/// request that may have reached Zalo is not sent again.
/// </summary>
internal sealed class ZaloMessageSender : IMessageSender
{
    /// <summary>
    /// Default deadline of one provider call. An account sends one job at a time, so this bounds how long a hung call holds
    /// its queue; it is below the 100 s HttpClient default that Zalo.Net keeps, so the hang ends here as an unknown outcome.
    /// It does not stop the library from trying another host: that guarantee is Zalo.Net's own.
    /// </summary>
    internal static readonly TimeSpan DefaultCallTimeout = TimeSpan.FromSeconds(30);

    private readonly IOutboundJobStore _jobs;
    private readonly IReactionJobStore _actions;
    private readonly IChannelMessageStateStore _states;
    private readonly IChannelAccountStore _accounts;
    private readonly IMediaObjectStore _media;
    private readonly IZaloSessionProvider _sessions;
    private readonly IZaloSessionApi _api;
    private readonly OutboundJobLedger _ledger;
    private readonly Action<Guid>? _proxyRefused;
    private readonly TimeProvider _time;
    private readonly TimeSpan _minInterval;
    private readonly TimeSpan _callTimeout;
    private readonly ILogger _logger;
    private readonly IMediaBlobStore? _blobs;
    private readonly long _maxMediaBytes;
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _lastSend = new();

    public ZaloMessageSender(
        IOutboundJobStore jobs,
        IReactionJobStore actions,
        IChannelMessageStateStore states,
        IChannelAccountStore accounts,
        IMediaObjectStore media,
        IZaloSessionProvider sessions,
        IZaloSessionApi api,
        OutboundJobLedger ledger,
        TimeProvider time,
        TimeSpan minInterval,
        ILogger logger,
        IMediaBlobStore? blobs = null,
        long maxMediaBytes = ZaloMediaOptions.DefaultMaxBytes,
        TimeSpan? callTimeout = null,
        Action<Guid>? proxyRefused = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _jobs = jobs;
        _actions = actions;
        _states = states;
        _accounts = accounts;
        _media = media;
        _sessions = sessions;
        _api = api;
        _ledger = ledger;
        _time = time;
        _minInterval = minInterval;
        _logger = logger;
        _blobs = blobs;
        _maxMediaBytes = maxMediaBytes;
        _callTimeout = callTimeout ?? DefaultCallTimeout;
        _proxyRefused = proxyRefused;
    }

    public ChannelKind Kind => ChannelKind.ZaloPersonal;

    public async Task<IMessageSendBatch> BeginBatchAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
        return new Batch(this, organizationId, account);
    }

    private sealed class Batch(ZaloMessageSender owner, OrganizationId organizationId, ChannelAccountRecord? account) : IMessageSendBatch
    {
        public Task DeliverAsync(OutboundJobRecord job, OutboundAttempt attempt, CancellationToken ct)
            => owner.DeliverAsync(organizationId, account, job, attempt, ct);
    }

    private async Task DeliverAsync(OrganizationId organizationId, ChannelAccountRecord? account, OutboundJobRecord job, OutboundAttempt attempt, CancellationToken ct)
    {
        ZaloSession? session = account is { State: ChannelAccountState.Active } ? _sessions.GetSession(job.ChannelAccountId) : null;
        if (session is null)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AccountNotActive, false, ct).ConfigureAwait(false);
            return;
        }

        if (job.Kind != OutboundJobKind.Send)
        {
            await this.DeliverActionAsync(organizationId, job, session, attempt, ct).ConfigureAwait(false);
            return;
        }

        OutboundDispatch? dispatch = await _jobs.GetOutboundDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        if (dispatch is null)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.DispatchNotFound, false, ct).ConfigureAwait(false);
            return;
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(dispatch.Kind, ChannelCapabilitiesTable.For(this.Kind), AgentOutboundAction.Send))
        {
            // The channel cannot address this conversation kind. No Zalo call, no slot wait, not retryable.
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.GroupNotSupported, false, ct).ConfigureAwait(false);
            return;
        }

        // A group is never addressed as a user thread: the type flows from the dispatch kind through the single mapper.
        ZaloThreadType threadType = ZaloThreadTypes.ForKind(dispatch.Kind);

        // The part decides what this job sends: a text part never touches the attachment its message holds, and an attachment
        // part sends the file alone (its text is a separate job). Only a whole message carries a caption in the same call.
        bool sendsAttachment = OutboundDeliveryPolicy.SendsAttachment(dispatch.Part, dispatch.AttachmentObjectId);
        string? caption = dispatch.Part == OutboundPart.Whole && !string.IsNullOrWhiteSpace(dispatch.Body) ? dispatch.Body : null;

        OutboundAttachment? attachment = null;
        if (sendsAttachment)
        {
            attachment = await _media.GetOutboundAttachmentAsync(organizationId, job.Id, ct).ConfigureAwait(false);
            if (attachment is null)
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentNotFound, false, ct).ConfigureAwait(false);
                return;
            }

            // Zalo.Net exposes one media call (it routes by file extension): only images and PDFs are sendable. Video and voice would go
            // out as a generic file with no player, so every other declared kind is refused before any bytes are fetched.
            bool isImage = attachment.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            bool isPdf = string.Equals(attachment.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);
            if (!isImage && !isPdf)
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentKindNotSupported, false, ct).ConfigureAwait(false);
                return;
            }

            if (_blobs is null)
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.MediaNotConfigured, false, ct).ConfigureAwait(false);
                return;
            }

            if (attachment.SizeBytes > (isPdf ? ZaloMediaOptions.OutboundDocumentMaxBytes : _maxMediaBytes))
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentTooLarge, false, ct).ConfigureAwait(false);
                return;
            }

            // Zalo.Net sends a document caption as its own text message first, so a retry after a failed upload would duplicate it; the server splits such a caption into its own text job.
            if (isPdf && caption is not null)
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentCaptionNotSupported, false, ct).ConfigureAwait(false);
                return;
            }
        }

        // Zalo quotes carry text only, so a quoted reply cannot also carry an image.
        QuoteDispatch? quote = null;
        if (dispatch.QuotedMessageId is not null)
        {
            if (attachment is not null)
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.QuoteAttachmentNotSupported, false, ct).ConfigureAwait(false);
                return;
            }

            quote = await _jobs.GetQuoteDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
            if (quote is null)
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.QuoteTargetNotFound, false, ct).ConfigureAwait(false);
                return;
            }
        }

        // Mentions belong to a plain group text only; the read stays outside the provider deadline like the blob read.
        IReadOnlyList<ChannelMention> mentions = attachment is null && quote is null && ConversationOutboundPolicy.IsGroup(dispatch.Kind)
            ? await _jobs.GetOutboundMentionsAsync(organizationId, job.Id, ct).ConfigureAwait(false)
            : [];
        if (!MentionsFitTheBody(mentions, dispatch.Body))
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.MentionSpanInvalid, false, ct).ConfigureAwait(false);
            return;
        }

        // The attachment is read before the send fence: nothing has reached Zalo yet, so a failed read is safe to retry.
        byte[] bytes = [];
        string providerFileName = string.Empty;
        if (attachment is not null)
        {
            bool isPdf = string.Equals(attachment.ContentType, "application/pdf", StringComparison.OrdinalIgnoreCase);
            try
            {
                bytes = await _blobs!.GetAsync(attachment.ObjectKey, isPdf ? ZaloMediaOptions.OutboundDocumentMaxBytes : _maxMediaBytes, ct).ConfigureAwait(false);
            }
            catch (MediaStorageException)
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.TransportError, true, ct).ConfigureAwait(false);
                return;
            }

            // Never trust the stored/declared type: the fetched bytes must match the kind before Zalo is called.
            string sniffed = MediaSniffer.SniffContentType(bytes);
            if (!(isPdf ? sniffed == "application/pdf" : sniffed is "image/jpeg" or "image/png" or "image/gif" or "image/webp"))
            {
                await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentContentMismatch, false, ct).ConfigureAwait(false);
                return;
            }

            providerFileName = ProviderFileName(attachment.FileName, sniffed);
        }

        (bool sent, ZaloSendResult? result) = await this
            .TrySendOnceAsync(
                organizationId,
                job,
                attempt,
                session.Proxy is not null,
                token =>
                {
                    if (quote is not null)
                    {
                        return _api.SendQuoteAsync(session, dispatch.ProviderThreadId, threadType, dispatch.Body, quote, token);
                    }

                    if (attachment is not null)
                    {
                        return _api.SendImageAsync(session, dispatch.ProviderThreadId, threadType, bytes, providerFileName, caption, token);
                    }

                    return mentions.Count > 0
                        ? _api.SendMentionTextAsync(session, dispatch.ProviderThreadId, threadType, dispatch.Body, ZaloMentionMap.From(mentions), token)
                        : _api.SendTextAsync(session, dispatch.ProviderThreadId, threadType, dispatch.Body, token);
                },
                ct)
            .ConfigureAwait(false);
        if (sent)
        {
            await _ledger.CompleteAsync(organizationId, job, result!.MsgId, result.CliMsgId ?? string.Empty, ct).ConfigureAwait(false);
        }
    }

    // 336 already validates spans; this guards a hand-edited row so a bad span never reaches Zalo.
    private static bool MentionsFitTheBody(IReadOnlyList<ChannelMention> mentions, string body)
    {
        foreach (ChannelMention mention in mentions)
        {
            if (mention.Offset < 0 || mention.Length < 2 || (long)mention.Offset + mention.Length > body.Length)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The file name sent to Zalo: the sanitised stem of the stored name plus an extension forced from the sniffed type, because
    /// Zalo.Net chooses photo versus file delivery from the extension alone. The stored name is never logged.
    /// </summary>
    internal static string ProviderFileName(string storedName, string sniffedContentType) => MediaFileName.WithSniffedExtension(storedName, sniffedContentType);

    // React jobs reference the TARGET message; failures never touch the target message's delivery state.
    private async Task DeliverActionAsync(OrganizationId organizationId, OutboundJobRecord job, ZaloSession session, OutboundAttempt attempt, CancellationToken ct)
    {
        ReactionDispatch? action = await _actions.GetReactionDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        if (action is null)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.DispatchNotFound, false, ct).ConfigureAwait(false);
            return;
        }

        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(action.Kind, ChannelCapabilitiesTable.For(this.Kind), AgentOutboundAction.Reaction))
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.GroupNotSupported, false, ct).ConfigureAwait(false);
            return;
        }

        ZaloReactionType? mapped = ZaloReactionMap.TryMap(action.Reaction);
        if (mapped is null)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.ReactionNotSupported, false, ct).ConfigureAwait(false);
            return;
        }

        ZaloThreadType threadType = ZaloThreadTypes.ForKind(action.Kind);
        (bool sent, _) = await this
            .TrySendOnceAsync(organizationId, job, attempt, session.Proxy is not null, token => this.AddReactionAsync(session, action, threadType, mapped.Value, token), ct)
            .ConfigureAwait(false);
        if (!sent)
        {
            return;
        }

        await _ledger.RecordAsync(token => _actions.CompleteReactionJobAsync(organizationId, job.Id, token), ct).ConfigureAwait(false);
        await _ledger.RecordAsync(token => _states.SetReactionAsync(organizationId, action.MessageId, action.Reaction, false, token), ct).ConfigureAwait(false);

        _logger.OutboundFinished(job.Id, "reacted");
    }

    // Paces the account, takes the send fence and makes exactly one provider call. A failure is recorded here and returns
    // Sent = false, so messages and reactions cannot differ in what they retry. The call deadline never covers a database call.
    private async Task<(bool Sent, T? Result)> TrySendOnceAsync<T>(
        OrganizationId organizationId,
        OutboundJobRecord job,
        OutboundAttempt attempt,
        bool proxied,
        Func<CancellationToken, Task<T>> call,
        CancellationToken ct)
    {
        await this.WaitForSlotAsync(job.ChannelAccountId, ct).ConfigureAwait(false);
        if (!await _ledger.TryStartSendAsync(organizationId, attempt, ct).ConfigureAwait(false))
        {
            return (false, default);
        }

        string reason = OutboundFailureCodes.SendOutcomeUnknown;
        bool retryable = false;
        try
        {
            T result = await ProviderCall.RunAsync(_callTimeout, _time, call, ct).ConfigureAwait(false);
            _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
            return (true, result);
        }
        catch (ProviderCallTimedOutException)
        {
            // Our per-call deadline fired before any drain ended.
            OutboundJobLedger.ReportSendTimedOut(_logger, job.Id);
        }
        catch (Exception ex) when (proxied && ZaloProxyUnavailableException.IsTunnelNeverOpened(ex))
        {
            // The proxy gave no way to Zalo: nothing was sent, so the job is safe to retry and the account says why.
            reason = OutboundFailureCodes.TransportError;
            retryable = true;
            _proxyRefused?.Invoke(job.ChannelAccountId);
        }
        catch (ZaloApiException ex)
        {
            // Zalo.Net raises the same type for an HTTP failure or an unreadable answer after the request left (no code, or
            // -1 when the answer has no error_code). Only an error code from Zalo proves that nothing was delivered.
            if (ex.Code is not (null or -1))
            {
                reason = OutboundFailureCodes.ProviderApiError;
                retryable = true;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException)
        {
            // The request may have reached Zalo. A call that never connected is held back too: the sender does not tell them apart.
        }

        _lastSend[job.ChannelAccountId] = _time.GetUtcNow();
        await _ledger.FailAsync(organizationId, job, reason, retryable, ct).ConfigureAwait(false);
        return (false, default);
    }

    // ProviderCall bounds value-returning calls; the reaction call returns nothing, so it reports completion as true.
    private async Task<bool> AddReactionAsync(ZaloSession session, ReactionDispatch action, ZaloThreadType threadType, ZaloReactionType reaction, CancellationToken token)
    {
        await _api.AddReactionAsync(session, action.ProviderThreadId, threadType, action.ProviderMessageId, action.ProviderCliMessageId, reaction, token).ConfigureAwait(false);
        return true;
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
}
