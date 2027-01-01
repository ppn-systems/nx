// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Configuration;
using Nx.Connector.Messenger.Graph;
using Nx.Connector.Messenger.Internal;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;
using Nx.Satellites.Runtime.Ports;

namespace Nx.Connector.Messenger.Outbound;

/// <summary>
/// Facebook Page adapter of the shared outbound loop: delivers claimed text and attachment jobs through the Graph Send API.
/// The job id is the idempotency key and the ledger's send fence is the guard: an ambiguous outcome (HTTP 5xx, transport
/// fault after the request may have left, deadline) is failed, never retried, because the Send API has no idempotency key.
/// A fault of the name lookup, the connection or the TLS handshake left nothing behind and is retried.
/// </summary>
internal sealed class MessengerMessageSender : IMessageSender
{
    private const int MaxRecipientLength = 64;

    private readonly IOutboundJobStore _jobs;
    private readonly IChannelAccountStore _accounts;
    private readonly IMessengerGraphClient _graph;
    private readonly MessengerConnectorOptions _options;
    private readonly MessengerPageTokenResolver _tokens;
    private readonly OutboundJobLedger _ledger;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly IMediaObjectStore? _media;
    private readonly IMediaBlobStore? _blobs;
    private readonly SemaphoreSlim _mediaGate;

    public MessengerMessageSender(
        IOutboundJobStore jobs,
        IChannelAccountStore accounts,
        IMessengerGraphClient graph,
        MessengerConnectorOptions options,
        MessengerPageTokenResolver tokens,
        OutboundJobLedger ledger,
        TimeProvider time,
        ILogger logger,
        SemaphoreSlim mediaGate,
        IMediaObjectStore? media = null,
        IMediaBlobStore? blobs = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(graph);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(tokens);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(mediaGate);
        _mediaGate = mediaGate;
        _jobs = jobs;
        _accounts = accounts;
        _graph = graph;
        _options = options;
        _tokens = tokens;
        _ledger = ledger;
        _time = time;
        _logger = logger;
        _media = media;
        _blobs = blobs;
    }

    public ChannelKind Kind => ChannelKind.FacebookPage;

    public async Task<IMessageSendBatch> BeginBatchAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
        return new Batch(this, organizationId, account);
    }

    // The verified file ready to upload: bytes fetched and re-sniffed, name forced to ASCII with the sniffed extension.
    private sealed record PreparedAttachment(byte[] Bytes, string FileName, string ContentType);

    // Raised by SocketsHttpHandler before it writes a request. A followed redirect is reported as Unknown by the Graph client.
    private static bool NothingWasSent(HttpRequestError error)
        => error is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError;

    // Per-batch state: once a token is rejected, the rest of the batch must not call Graph with it.
    private sealed class Batch(MessengerMessageSender owner, OrganizationId organizationId, ChannelAccountRecord? first) : IMessageSendBatch
    {
        private ChannelAccountRecord? _account = first;
        private bool _authExpired;
        private PageTokenLookup? _token;

        // A rejected token that the account had already replaced: the account and the token are read again, once.
        private bool _rereadDue;
        private bool _reread;
        private bool _overtaken;

        public Task DeliverAsync(OutboundJobRecord job, OutboundAttempt attempt, CancellationToken ct)
            => this.DeliverCoreAsync(job, attempt, ct);

        private async Task DeliverCoreAsync(OutboundJobRecord job, OutboundAttempt attempt, CancellationToken ct)
        {
            OutboundJobLedger ledger = owner._ledger;
            if (_overtaken)
            {
                // Replaced twice within one batch: nothing was sent, so a later pass tries with what is stored then.
                await ledger.FailAsync(organizationId, job, OutboundFailureCodes.AccountNotActive, true, ct).ConfigureAwait(false);
                return;
            }

            if (_rereadDue)
            {
                _account = await owner._accounts.GetChannelAccountAsync(organizationId, job.ChannelAccountId, ct).ConfigureAwait(false);
                _token = null;
                _rereadDue = false;
            }

            ChannelAccountRecord? account = _account;
            if (_authExpired
                || account is not { Kind: ChannelKind.FacebookPage, State: ChannelAccountState.Active }
                || string.IsNullOrEmpty(account.ExternalAccountUid))
            {
                await ledger.FailAsync(organizationId, job, OutboundFailureCodes.AccountNotActive, false, ct).ConfigureAwait(false);
                return;
            }

            if (job.Kind != OutboundJobKind.Send)
            {
                await ledger.FailAsync(organizationId, job, OutboundFailureCodes.KindNotSupported, false, ct).ConfigureAwait(false);
                return;
            }

            OutboundDispatch? dispatch = await owner._jobs.GetOutboundDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
            string? invalid = Validate(dispatch);
            if (invalid is not null)
            {
                await ledger.FailAsync(organizationId, job, invalid, false, ct).ConfigureAwait(false);
                return;
            }

            OutboundDispatch verified = dispatch!;
            string pageId = account.ExternalAccountUid;
            if (!OutboundDeliveryPolicy.SendsAttachment(verified.Part, verified.AttachmentObjectId))
            {
                await this.SendAsync(account, pageId, job, attempt, verified, null, ct).ConfigureAwait(false);
                return;
            }

            // A file stays in memory from the read until Graph has it, so it takes a turn at the gate the inbound downloads use.
            await owner._mediaGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // Everything that can fail on the attachment happens before the token is read and before the send fence.
                PreparedAttachment? file = await owner.PrepareAttachmentAsync(organizationId, job, ct).ConfigureAwait(false);
                if (file is not null)
                {
                    await this.SendAsync(account, pageId, job, attempt, verified, file, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                _ = owner._mediaGate.Release();
            }
        }

        private async Task SendAsync(
            ChannelAccountRecord account,
            string pageId,
            OutboundJobRecord job,
            OutboundAttempt attempt,
            OutboundDispatch verified,
            PreparedAttachment? file,
            CancellationToken ct)
        {
            OutboundJobLedger ledger = owner._ledger;
            _token ??= await owner._tokens.ResolveAsync(organizationId, account.Id, ct).ConfigureAwait(false);
            string? token = _token.Value.Token;
            if (token is null)
            {
                await ledger.FailAsync(organizationId, job, _token.Value.FailureReason ?? OutboundFailureCodes.PageTokenMissing, false, ct).ConfigureAwait(false);
                return;
            }

            // The quoted message is read before the send fence, like the file. Only a text is ever sent with one.
            string? replyTo = null;
            if (file is null && verified.QuotedMessageId is not null)
            {
                QuoteDispatch? quote = await owner._jobs.GetQuoteDispatchAsync(organizationId, job.Id, ct).ConfigureAwait(false);
                if (quote is null)
                {
                    await ledger.FailAsync(organizationId, job, OutboundFailureCodes.QuoteTargetNotFound, false, ct).ConfigureAwait(false);
                    return;
                }

                replyTo = quote.QuotedProviderMessageId;
            }

            if (!await ledger.TryStartSendAsync(organizationId, attempt, ct).ConfigureAwait(false))
            {
                return;
            }

            GraphSendResult result;
            try
            {
                result = await owner.CallGraphAsync(pageId, token, verified, file, replyTo, job.Id, ct).ConfigureAwait(false);

                // Meta no longer takes the quote (the message is old or gone): the customer still gets the text.
                if (replyTo is not null && !result.Delivered && MessengerGraphErrorMap.MayBeTheQuote(result.HttpStatus, result.ErrorCode, result.ErrorSubcode))
                {
                    result = await owner.CallGraphAsync(pageId, token, verified, file, null, job.Id, ct).ConfigureAwait(false);
                }
            }
            catch (ProviderCallTimedOutException)
            {
                // Our deadline fired before any drain ended. The request may have reached Meta: unknown outcome, at-most-once.
                owner._logger.OutboundSendTimedOut(job.Id);
                await ledger.FailAsync(organizationId, job, OutboundFailureCodes.SendOutcomeUnknown, false, ct).ConfigureAwait(false);
                return;
            }
            catch (HttpRequestException ex) when (NothingWasSent(ex.HttpRequestError))
            {
                await ledger.FailAsync(organizationId, job, OutboundFailureCodes.TransportError, true, ct).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException)
            {
                await ledger.FailAsync(organizationId, job, OutboundFailureCodes.SendOutcomeUnknown, false, ct).ConfigureAwait(false);
                return;
            }

            if (result.Delivered)
            {
                await ledger.CompleteAsync(organizationId, job, result.MessageId, string.Empty, ct).ConfigureAwait(false);
                return;
            }

            (string reason, GraphOutcome outcome) = MessengerGraphErrorMap.Classify(result.HttpStatus, result.ErrorCode, result.ErrorSubcode);
            if (outcome == GraphOutcome.Retry)
            {
                DateTimeOffset? retryAt = result.RegainAccessMinutes > 0 ? owner._time.GetUtcNow().AddMinutes(result.RegainAccessMinutes) : null;
                await ledger.RefuseUntilAsync(organizationId, job, reason, retryAt, ct).ConfigureAwait(false);
                return;
            }

            if (outcome != GraphOutcome.Unknown)
            {
                ledger.EndRefusalStreak(job.ChannelAccountId);
            }

            await ledger.FailAsync(organizationId, job, reason, false, ct).ConfigureAwait(false);
            if (outcome == GraphOutcome.AuthExpired)
            {
                await this.ExpireAsync(account, ct).ConfigureAwait(false);
            }
        }

        // Only the connection that the rejected token belongs to is marked: a reconnect or a disconnect since then stands.
        private async Task ExpireAsync(ChannelAccountRecord rejected, CancellationToken ct)
        {
            bool applied = false;
            await owner._ledger.RecordAsync(
                async write => applied = await owner._accounts
                    .TryExpireChannelAccountAsync(organizationId, rejected.Id, rejected.LastConnectedAt, OutboundFailureCodes.AuthExpired, write)
                    .ConfigureAwait(false),
                ct).ConfigureAwait(false);

            if (applied)
            {
                _authExpired = true;
            }
            else if (_reread)
            {
                _overtaken = true;
            }
            else
            {
                _reread = true;
                _rereadDue = true;
            }
        }
    }

    internal static string? Validate(OutboundDispatch? dispatch)
    {
        if (dispatch is null)
        {
            return OutboundFailureCodes.DispatchNotFound;
        }

        // One Send API call carries text or a file, never both: each split part is its own job and its own provider call.
        // A whole message that still holds both is a defensive net; the server splits it before it reaches this sender.
        if (dispatch.Part == OutboundPart.Whole && dispatch.AttachmentObjectId is not null && !string.IsNullOrWhiteSpace(dispatch.Body))
        {
            return OutboundFailureCodes.AttachmentCaptionNotSupported;
        }

        if (dispatch.Part == OutboundPart.Attachment && dispatch.AttachmentObjectId is null)
        {
            return OutboundFailureCodes.AttachmentNotFound;
        }

        if (!OutboundDeliveryPolicy.SendsAttachment(dispatch.Part, dispatch.AttachmentObjectId) && string.IsNullOrWhiteSpace(dispatch.Body))
        {
            return OutboundFailureCodes.EmptyBody;
        }

        if (!OutboundDeliveryPolicy.SendsAttachment(dispatch.Part, dispatch.AttachmentObjectId) && dispatch.Body.Length > ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).MaxTextChars)
        {
            return OutboundFailureCodes.TextTooLong;
        }

        string psid = dispatch.ProviderThreadId;
        if (string.IsNullOrEmpty(psid) || psid.Length > MaxRecipientLength)
        {
            return OutboundFailureCodes.InvalidRecipient;
        }

        foreach (char c in psid)
        {
            if (c is < '0' or > '9')
            {
                return OutboundFailureCodes.InvalidRecipient;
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
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.MediaNotConfigured, false, ct).ConfigureAwait(false);
            return null;
        }

        OutboundAttachment? attachment = await _media.GetOutboundAttachmentAsync(organizationId, job.Id, ct).ConfigureAwait(false);
        if (attachment is null)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentNotFound, false, ct).ConfigureAwait(false);
            return null;
        }

        if (_blobs is null)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.MediaNotConfigured, false, ct).ConfigureAwait(false);
            return null;
        }

        ChannelAttachmentRule? rule = ChannelCapabilitiesTable.For(this.Kind).FindAttachment(attachment.ContentType);
        if (rule is null)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentKindNotSupported, false, ct).ConfigureAwait(false);
            return null;
        }

        if (attachment.SizeBytes > rule.MaxBytes)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentTooLarge, false, ct).ConfigureAwait(false);
            return null;
        }

        byte[] bytes;
        try
        {
            bytes = await _blobs.GetAsync(attachment.ObjectKey, rule.MaxBytes, ct).ConfigureAwait(false);
        }
        catch (MediaStorageException)
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.MediaUnavailable, true, ct).ConfigureAwait(false);
            return null;
        }

        // Never trust the stored or declared type: the fetched bytes must be exactly the declared kind before Graph is called.
        string sniffed = MediaSniffer.SniffContentType(bytes);
        if (!string.Equals(sniffed, rule.ContentType, StringComparison.Ordinal))
        {
            await _ledger.FailAsync(organizationId, job, OutboundFailureCodes.AttachmentContentMismatch, false, ct).ConfigureAwait(false);
            return null;
        }

        return new PreparedAttachment(bytes, MediaFileName.WithSniffedExtension(attachment.FileName, sniffed, asciiOnly: true), sniffed);
    }

    // Bounds the Graph call only; never handed to a database call. The one call that uploads megabytes gets twice the deadline.
    private Task<GraphSendResult> CallGraphAsync(string pageId, string token, OutboundDispatch dispatch, PreparedAttachment? file, string? replyTo, Guid jobId, CancellationToken ct)
        => ProviderCall.RunAsync(
            file is null ? _options.CallTimeout : _options.CallTimeout * 2,
            _time,
            linked => file is null
                ? replyTo is null
                    ? _graph.SendTextAsync(pageId, token, dispatch.ProviderThreadId, dispatch.Body, jobId, linked)
                    : _graph.SendReplyAsync(pageId, token, dispatch.ProviderThreadId, dispatch.Body, replyTo, jobId, linked)
                : _graph.SendAttachmentAsync(pageId, token, dispatch.ProviderThreadId, file.ContentType.StartsWith("image/", StringComparison.Ordinal), file.Bytes, file.FileName, file.ContentType, jobId, linked),
            ct);
}
