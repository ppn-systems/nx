// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Runtime;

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

    private static readonly string s_throttleText = "HTTP " + ((int)System.Net.HttpStatusCode.TooManyRequests).ToString(CultureInfo.InvariantCulture);
    private static readonly TimeSpan s_notReadyDelay = TimeSpan.FromMinutes(1);

    private readonly IConversationMarkerPushStore _pushes;
    private readonly IChannelAccountStore _accounts;
    private readonly IZaloSessionProvider _sessions;
    private readonly IZaloMarkerApi _api;
    private readonly TimeProvider _time;
    private readonly TimeSpan _callTimeout;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<Guid, BlockState> _blocks = new();

    public ZaloConversationMarkerFlusher(
        IConversationMarkerPushStore pushes,
        IChannelAccountStore accounts,
        IZaloSessionProvider sessions,
        IZaloMarkerApi api,
        TimeProvider time,
        TimeSpan callTimeout,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(pushes);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _pushes = pushes;
        _accounts = accounts;
        _sessions = sessions;
        _api = api;
        _time = time;
        _callTimeout = callTimeout;
        _logger = logger;
    }

    /// <summary>Claims and flushes the due marker rows of one account: one pass, serialised per account.</summary>
    public async Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _gates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            IReadOnlyList<ConversationMarkerPush> claimed = await _pushes
                .ClaimDueMarkerPushesAsync(organizationId, channelAccountId, ConversationMarkerPolicy.ClaimLimit, ct)
                .ConfigureAwait(false);
            if (claimed.Count == 0)
            {
                return;
            }

            List<ConversationMarkerPush> rows = [.. claimed.OrderBy(static r => r.CreatedAt)];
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
                await this.ReleaseAllAsync(rows, now + s_notReadyDelay, ct).ConfigureAwait(false);
                return;
            }

            if (_blocks.TryGetValue(channelAccountId, out BlockState? block) && block.Until > now)
            {
                await this.ReleaseAllAsync(rows, block.Until, ct).ConfigureAwait(false);
                return;
            }

            await this.FlushAsync(account, session, rows, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    // A provider message that signals throttling; Zalo.Net has no typed signal, so the code, the status and the text are all checked.
    private static bool LooksLikeBlock(Exception exception)
    {
        if (exception is ZaloApiException { Code: 429 })
        {
            return true;
        }

        if (exception is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests })
        {
            return true;
        }

        // Zalo.Net reports a throttled call as "HTTP <status> ..." text; anchoring on "HTTP " keeps an unrelated number from
        // being read as a throttle (which would release the row without consuming an attempt). The status comes from the framework enum.
        string message = exception.Message;
        return message.Contains(s_throttleText, StringComparison.Ordinal)
            || message.Contains("too many requests", StringComparison.OrdinalIgnoreCase);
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

    private async Task FlushAsync(ChannelAccountRecord account, ZaloSession session, List<ConversationMarkerPush> rows, CancellationToken ct)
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
                continue;
            }

            if (!IsConsistent(row))
            {
                await this.RevertAsync(row, InvalidIntent, ct).ConfigureAwait(false);
                continue;
            }

            if (!ConversationMarkerPolicy.AcceptsConversation(row.ConversationKind, capabilities))
            {
                await this.RevertAsync(row, ConversationMarkerPolicy.RejectionCode(row.ConversationKind), ct).ConfigureAwait(false);
                continue;
            }

            ZaloThreadType threadType = ZaloThreadTypes.ForKind(row.ConversationKind);
            if (!first)
            {
                await Task.Delay(ConversationMarkerPolicy.CallSpacing, _time, ct).ConfigureAwait(false);
            }

            first = false;
            Exception? failure = await this.CallAsync(session, row, threadType, ct).ConfigureAwait(false);
            if (failure is null)
            {
                await _pushes.CompleteMarkerPushAsync(row.OrganizationId, row.ConversationId, row.Kind, row.IntentVersion, ct).ConfigureAwait(false);
                _ = _blocks.TryRemove(row.ChannelAccountId, out _);
                _logger.MarkerFlushed(row.ConversationId, row.Kind);
                continue;
            }

            if (LooksLikeBlock(failure))
            {
                await this.PauseAsync(row.ChannelAccountId, rows.GetRange(i, rows.Count - i), ct).ConfigureAwait(false);
                return;
            }

            await this.FailOrRevertAsync(row, ClassifyFailure(failure), ct).ConfigureAwait(false);
        }
    }

    // Returns the provider failure instead of throwing it; caller cancellation propagates untouched and leaves the row claimed.
    private async Task<Exception?> CallAsync(ZaloSession session, ConversationMarkerPush row, ZaloThreadType threadType, CancellationToken ct)
    {
        using CancellationTokenSource deadline = new(_callTimeout, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            switch (row.Kind)
            {
                case ConversationMarkerKind.Pin:
                    await _api.SetPinnedAsync(session, row.ProviderThreadId, threadType, row.DesiredEnabled, linked.Token).ConfigureAwait(false);
                    break;
                case ConversationMarkerKind.Mute:
                    long seconds = row.DesiredEnabled && row.DesiredUntil is DateTimeOffset until
                        ? ConversationMarkerPolicy.MuteSeconds(until, _time.GetUtcNow())
                        : -1;
                    await _api.SetMutedAsync(session, row.ProviderThreadId, threadType, row.DesiredEnabled, seconds, linked.Token).ConfigureAwait(false);
                    break;
                case ConversationMarkerKind.ManualUnread:
                default:
                    await _api.SetUnreadMarkAsync(session, row.ProviderThreadId, threadType, row.DesiredEnabled, linked.Token).ConfigureAwait(false);
                    break;
            }

            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            return new TimeoutException();
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Per-row fault barrier: any other provider failure is a bounded, retried failure, never a poison row.
            return ex;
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
        BlockState state = _blocks.GetOrAdd(channelAccountId, static _ => new BlockState());
        state.Consecutive++;
        TimeSpan backoff = ConversationMarkerPolicy.BlockBackoff(state.Consecutive);
        state.Until = _time.GetUtcNow() + backoff;
        await this.ReleaseAllAsync(unsent, state.Until, ct).ConfigureAwait(false);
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

    private sealed class BlockState
    {
        public int Consecutive { get; set; }

        public DateTimeOffset Until { get; set; }
    }
}
