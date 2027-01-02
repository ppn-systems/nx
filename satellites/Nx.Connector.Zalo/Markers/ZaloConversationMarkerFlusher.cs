// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Connector.Zalo.Internal;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Runtime;

namespace Nx.Connector.Zalo.Markers;

/// <summary>
/// Flushes pending conversation marker intents (pin, mute, manual unread) of one account to Zalo. State calls are idempotent, so a
/// failed call is retried with bounded attempts and then reverted in Nx; a call never creates a message. Only an active account
/// with a live session is called, calls are spaced, and a throttling signal pauses the account with a growing back-off.
/// </summary>
internal sealed class ZaloConversationMarkerFlusher
{
    private const string ApiError = "api_error";
    private const string Transport = "transport";
    private const string Timeout = "timeout";
    private const string IntentExpired = "intent_expired";
    private const string InvalidIntent = "invalid_intent";
    private const string AccountSuperseded = "account_superseded";

    private static readonly TimeSpan s_notReadyDelay = TimeSpan.FromMinutes(1);

    private readonly IConversationMarkerPushStore _pushes;
    private readonly IChannelAccountStore _accounts;
    private readonly IZaloSessionProvider _sessions;
    private readonly IZaloMarkerApi _api;
    private readonly TimeProvider _time;
    private readonly TimeSpan _callTimeout;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _gates = new();
    private readonly ZaloAccountThrottle _throttle;

    public ZaloConversationMarkerFlusher(
        IConversationMarkerPushStore pushes,
        IChannelAccountStore accounts,
        IZaloSessionProvider sessions,
        IZaloMarkerApi api,
        ZaloAccountThrottle throttle,
        TimeProvider time,
        TimeSpan callTimeout,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(pushes);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(throttle);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _pushes = pushes;
        _accounts = accounts;
        _sessions = sessions;
        _api = api;
        _throttle = throttle;
        _time = time;
        _callTimeout = callTimeout;
        _logger = logger;
    }

    /// <summary>
    /// Claims and flushes the due marker rows of one account: one pass, serialised per account. <paramref name="ct"/> is the
    /// stop signal: a running call may finish and is recorded, no further call starts, and unreached rows are released as due,
    /// unless the account is paused or has no session, whose rows keep their later time.
    /// </summary>
    public async Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _gates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ct.ThrowIfCancellationRequested();

            // Not cancelled by the stop: a claim cut half-way would leave it unknown which rows are now claimed.
            IReadOnlyList<ConversationMarkerPush> claimed = [];
            await StopBoundedWrite.RunAsync(
                async write => claimed = await _pushes
                    .ClaimDueMarkerPushesAsync(organizationId, channelAccountId, ConversationMarkerPolicy.ClaimLimit, write)
                    .ConfigureAwait(false),
                _time,
                ct).ConfigureAwait(false);
            if (claimed.Count == 0)
            {
                return;
            }

            // The rows no call, release or revert has dealt with yet.
            List<ConversationMarkerPush> open = [.. claimed.OrderBy(static r => r.CreatedAt)];
            try
            {
                await this.ProcessClaimedAsync(organizationId, channelAccountId, [.. open], open, ct).ConfigureAwait(false);
            }
            finally
            {
                if (open.Count > 0 && ct.IsCancellationRequested)
                {
                    await StopBoundedWrite.RunAsync(write => this.ReleaseAllAsync(open, this.ReleaseTime(channelAccountId), write), _time, ct).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            _ = gate.Release();
        }
    }

    private async Task ProcessClaimedAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        List<ConversationMarkerPush> rows,
        List<ConversationMarkerPush> open,
        CancellationToken ct)
    {
        ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
        if (account is null || account.State == ChannelAccountState.Disabled)
        {
            foreach (ConversationMarkerPush row in rows)
            {
                await this.RevertAsync(row, AccountSuperseded, ct).ConfigureAwait(false);
            }

            return;
        }

        rows = await this.DropSupersededAsync(account, rows, ct).ConfigureAwait(false);
        if (rows.Count == 0)
        {
            return;
        }

        DateTimeOffset now = _time.GetUtcNow();
        ZaloSession? session = account.State == ChannelAccountState.Active ? _sessions.GetSession(channelAccountId) : null;
        if (session is null)
        {
            await this.PostponeAsync(rows, open, now + s_notReadyDelay, ct).ConfigureAwait(false);
            return;
        }

        if (_throttle.IsBlocked(channelAccountId, now, out DateTimeOffset blockedUntil))
        {
            await this.PostponeAsync(rows, open, blockedUntil, ct).ConfigureAwait(false);
            return;
        }

        await this.FlushAsync(account, session, rows, open, ct).ConfigureAwait(false);
    }

    // The later time is the back-off: the stop neither cuts this release nor lets the rows be released again as due.
    private Task PostponeAsync(List<ConversationMarkerPush> rows, List<ConversationMarkerPush> open, DateTimeOffset nextAttemptAt, CancellationToken stop)
    {
        open.Clear();
        return StopBoundedWrite.RunAsync(write => this.ReleaseAllAsync(rows, nextAttemptAt, write), _time, stop);
    }

    // When the stop arrived before the pass got to decide: a paused or sessionless account is still not due.
    private DateTimeOffset ReleaseTime(Guid channelAccountId)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (_throttle.IsBlocked(channelAccountId, now, out DateTimeOffset blockedUntil))
        {
            return blockedUntil;
        }

        return _sessions.GetSession(channelAccountId) is null ? now + s_notReadyDelay : now;
    }

    private static string ClassifyFailure(Exception exception) => exception switch
    {
        ZaloApiException => ApiError,
        TimeoutException => Timeout,
        HttpRequestException or IOException => Transport,
        _ => ApiError,
    };

    private static bool IsConsistent(ConversationMarkerPush row)
        => Enum.IsDefined(row.Kind) && (row.Kind != ConversationMarkerKind.Mute || !row.DesiredEnabled || row.DesiredUntil is not null);

    private async Task<List<ConversationMarkerPush>> DropSupersededAsync(ChannelAccountRecord account, List<ConversationMarkerPush> rows, CancellationToken ct)
    {
        List<ConversationMarkerPush> kept = new(rows.Count);
        foreach (ConversationMarkerPush row in rows)
        {
            // A different (or unknown) uid means the account was re-linked since the intent was recorded.
            if (string.Equals(account.ExternalAccountUid, row.OwnerProviderUid, StringComparison.Ordinal))
            {
                kept.Add(row);
            }
            else
            {
                await this.RevertAsync(row, AccountSuperseded, ct).ConfigureAwait(false);
            }
        }

        return kept;
    }

    private async Task FlushAsync(
        ChannelAccountRecord account,
        ZaloSession session,
        List<ConversationMarkerPush> rows,
        List<ConversationMarkerPush> open,
        CancellationToken ct)
    {
        ChannelCapabilities capabilities = ChannelCapabilitiesTable.For(account.Kind);
        bool first = true;
        for (int i = 0; i < rows.Count; i++)
        {
            ConversationMarkerPush row = rows[i];
            DateTimeOffset now = _time.GetUtcNow();
            if (ConversationMarkerPolicy.IsExpired(row.CreatedAt, now))
            {
                await this.RevertAsync(row, IntentExpired, ct).ConfigureAwait(false);
                _ = open.Remove(row);
                continue;
            }

            if (!IsConsistent(row))
            {
                await this.RevertAsync(row, InvalidIntent, ct).ConfigureAwait(false);
                _ = open.Remove(row);
                continue;
            }

            if (!ConversationMarkerPolicy.AcceptsConversation(row.ConversationKind, capabilities))
            {
                await this.RevertAsync(row, ConversationMarkerPolicy.RejectionCode(row.ConversationKind), ct).ConfigureAwait(false);
                _ = open.Remove(row);
                continue;
            }

            ZaloThreadType threadType = ZaloThreadTypes.ForKind(row.ConversationKind);
            if (!first)
            {
                await Task.Delay(ConversationMarkerPolicy.CallSpacing, _time, ct).ConfigureAwait(false);
            }

            first = false;
            Exception? failure = await this.CallAsync(session, row, threadType, () => _ = open.Remove(row), ct).ConfigureAwait(false);
            if (failure is null)
            {
                await StopBoundedWrite.RunAsync(
                    write => _pushes.CompleteMarkerPushAsync(row.OrganizationId, row.ConversationId, row.Kind, row.IntentVersion, write),
                    _time,
                    ct).ConfigureAwait(false);
                _throttle.Clear(row.ChannelAccountId);
                _logger.MarkerFlushed(row.ConversationId, row.Kind);
                continue;
            }

            if (ZaloAccountThrottle.LooksLikeBlock(failure))
            {
                await StopBoundedWrite.RunAsync(write => this.PauseAsync(row.ChannelAccountId, rows.GetRange(i, rows.Count - i), write), _time, ct).ConfigureAwait(false);
                open.Clear();
                return;
            }

            await StopBoundedWrite.RunAsync(write => this.FailOrRevertAsync(row, ClassifyFailure(failure), write), _time, ct).ConfigureAwait(false);
        }
    }

    // Returns the provider failure instead of throwing it. A call the drain cut off propagates and leaves the row claimed.
    // calling runs just before the call leaves; after a stop it never runs.
    private async Task<Exception?> CallAsync(ZaloSession session, ConversationMarkerPush row, ZaloThreadType threadType, Action calling, CancellationToken ct)
    {
        try
        {
            _ = await ProviderCall.RunAsync(
                _callTimeout,
                _time,
                async call =>
                {
                    calling();
                    await this.SendAsync(session, row, threadType, call).ConfigureAwait(false);
                    return true;
                },
                ct).ConfigureAwait(false);
            return null;
        }
        catch (ProviderCallTimedOutException)
        {
            return new TimeoutException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Per-row fault barrier: any other provider failure is a bounded, retried failure, never a poison row.
            return ex;
        }
    }

    private async Task SendAsync(ZaloSession session, ConversationMarkerPush row, ZaloThreadType threadType, CancellationToken ct)
    {
        switch (row.Kind)
        {
            case ConversationMarkerKind.Pin:
                await _api.SetPinnedAsync(session, row.ProviderThreadId, threadType, row.DesiredEnabled, ct).ConfigureAwait(false);
                break;
            case ConversationMarkerKind.Mute:
                long seconds = row.DesiredEnabled && row.DesiredUntil is DateTimeOffset until
                    ? ConversationMarkerPolicy.MuteSeconds(until, _time.GetUtcNow())
                    : -1;
                await _api.SetMutedAsync(session, row.ProviderThreadId, threadType, row.DesiredEnabled, seconds, ct).ConfigureAwait(false);
                break;
            case ConversationMarkerKind.ManualUnread:
            default:
                await _api.SetUnreadMarkAsync(session, row.ProviderThreadId, threadType, row.DesiredEnabled, ct).ConfigureAwait(false);
                break;
        }
    }

    private async Task FailOrRevertAsync(ConversationMarkerPush row, string errorCode, CancellationToken ct)
    {
        int attempts = row.Attempts + 1;
        DateTimeOffset? next = ConversationMarkerPolicy.NextAttemptAt(_time.GetUtcNow(), attempts);
        if (next is not DateTimeOffset nextAttemptAt)
        {
            await this.RevertAsync(row, errorCode, ct).ConfigureAwait(false);
            return;
        }

        await _pushes.FailMarkerPushAsync(row.OrganizationId, row.ConversationId, row.Kind, row.IntentVersion, errorCode, nextAttemptAt, ct).ConfigureAwait(false);
        _logger.MarkerFailed(row.ConversationId, row.Kind, attempts, errorCode);
    }

    private async Task PauseAsync(Guid channelAccountId, List<ConversationMarkerPush> unsent, CancellationToken ct)
    {
        DateTimeOffset now = _time.GetUtcNow();
        TimeSpan backoff = _throttle.RegisterBlock(channelAccountId, now);
        await this.ReleaseAllAsync(unsent, now + backoff, ct).ConfigureAwait(false);
        _logger.MarkerBlocked(channelAccountId, (int)backoff.TotalSeconds);
    }

    private async Task ReleaseAllAsync(List<ConversationMarkerPush> rows, DateTimeOffset nextAttemptAt, CancellationToken ct)
    {
        foreach (ConversationMarkerPush row in rows)
        {
            await _pushes.ReleaseMarkerPushAsync(row.OrganizationId, row.ConversationId, row.Kind, row.IntentVersion, nextAttemptAt, ct).ConfigureAwait(false);
        }
    }

    private async Task RevertAsync(ConversationMarkerPush row, string errorCode, CancellationToken ct)
    {
        await _pushes.RevertMarkerPushAsync(row.OrganizationId, row.ConversationId, row.Kind, row.IntentVersion, errorCode, ct).ConfigureAwait(false);
        _logger.MarkerReverted(row.ConversationId, row.Kind, errorCode);
    }
}
