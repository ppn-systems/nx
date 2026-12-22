// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Runs one on-demand "load older" command of a Zalo group: at most one provider call, never retried, 50 entries at most, newest first.
/// The result and every log line carry ids, codes and counts only; message text, names and provider thread ids are never copied out.
/// </summary>
internal sealed class ZaloHistoryCommandHandler
{
    /// <summary>Most entries one command reads and ingests.</summary>
    internal const int MaxEntries = 50;

    /// <summary>Minimum spacing of history calls per account.</summary>
    internal static readonly TimeSpan MinCallSpacing = TimeSpan.FromSeconds(10);

    private const int MaxAccountEntries = 1_000;

    private readonly IConnectorCommandStore _commands;
    private readonly ZaloCommandResultWriter _results;
    private readonly IZaloSessionApi _api;
    private readonly IZaloSessionProvider? _sessions;
    private readonly ZaloInboundMapper _inbound;
    private readonly ZaloMarkerAccountThrottle _throttle;
    private readonly bool _enabled;
    private readonly TimeSpan _callTimeout;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, AccountCalls> _accounts = new();

    public ZaloHistoryCommandHandler(
        IConnectorCommandStore commands,
        IZaloSessionApi api,
        IZaloSessionProvider? sessions,
        ZaloInboundMapper inbound,
        ZaloMarkerAccountThrottle throttle,
        bool enabled,
        TimeSpan callTimeout,
        TimeProvider time,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(inbound);
        ArgumentNullException.ThrowIfNull(throttle);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _commands = commands;
        _results = new ZaloCommandResultWriter(commands, logger);
        _api = api;
        _sessions = sessions;
        _inbound = inbound;
        _throttle = throttle;
        _enabled = enabled;
        _callTimeout = callTimeout;
        _time = time;
        _logger = logger;
    }

    public async Task RunAsync(ConnectorCommandRecord command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        DateTimeOffset now = _time.GetUtcNow();
        if (command.ExpiresAt <= now)
        {
            await this.FinishAsync(command, ConnectorCommandState.Expired, "expired", null).ConfigureAwait(false);
            return;
        }

        HistoryFetchRequest? request = ParseRequest(command.ResultJson);
        if (request is null
            || command.ChannelAccountId is not { } accountId
            || string.IsNullOrEmpty(request.ThreadId)
            || string.IsNullOrEmpty(request.BeforeMsgId)
            || request.BeforeTsMs <= 0)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, "failed", "invalid_request").ConfigureAwait(false);
            return;
        }

        if (!_enabled)
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, "disabled", null).ConfigureAwait(false);
            return;
        }

        if (!ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).AcceptsHistoryPaging(request.Kind))
        {
            await this.FinishAsync(command, ConnectorCommandState.Failed, "failed", "not_supported").ConfigureAwait(false);
            return;
        }

        if (_throttle.IsBlocked(accountId, now, out _))
        {
            await this.FinishAsync(command, ConnectorCommandState.Succeeded, "throttled", "account_paused").ConfigureAwait(false);
            return;
        }

        AccountCalls calls = this.AccountOf(accountId);
        if (!calls.TryEnter(now))
        {
            await this.FinishAsync(command, ConnectorCommandState.Succeeded, "throttled", "account_spacing").ConfigureAwait(false);
            return;
        }

        try
        {
            ZaloSession? session = _sessions?.GetSession(accountId);
            if (session is null)
            {
                await this.FinishAsync(command, ConnectorCommandState.Failed, "failed", "account_not_active").ConfigureAwait(false);
                return;
            }

            // Nothing was asked of Zalo yet: after a stop the command goes back to pending.
            ct.ThrowIfCancellationRequested();
            await this.LoadAsync(command, accountId, session, request, ct).ConfigureAwait(false);
        }
        finally
        {
            calls.Leave();
        }
    }

    // The one provider call and the ingest of its entries. A history load may take minutes, so the stop ends it as failed.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever a cancelled call raised, the stop ended the load.")]
    private async Task LoadAsync(
        ConnectorCommandRecord command,
        Guid accountId,
        ZaloSession session,
        HistoryFetchRequest request,
        CancellationToken ct)
    {
        try
        {
            IReadOnlyList<ZaloHistoryMessage> entries;
            try
            {
                entries = await this.CallAsync(session, request, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is ZaloApiException or System.Net.Http.HttpRequestException or TimeoutException or System.IO.IOException)
            {
                if (ZaloMarkerAccountThrottle.LooksLikeBlock(ex))
                {
                    _ = _throttle.RegisterBlock(accountId, _time.GetUtcNow());
                    await this.FinishAsync(command, ConnectorCommandState.Succeeded, "throttled", "provider_throttled").ConfigureAwait(false);
                    return;
                }

                _logger.CommandProviderFailed(ErrorDescription.Of(ex), command.Id);
                await this.FinishAsync(command, ConnectorCommandState.Failed, "failed", "provider_error").ConfigureAwait(false);
                return;
            }

            _throttle.Clear(accountId);
            await this.IngestAsync(command, accountId, session, request, entries, ct).ConfigureAwait(false);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            await _results.TryFinishStoppedAsync(command, ConnectorCommandState.Failed, new ConnectorCommandResultPayload("failed", null, 0, null, null, "stopped"), _time, ct)
                .ConfigureAwait(false);
        }
    }

    private static HistoryFetchRequest? ParseRequest(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.HistoryFetchRequest);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<IReadOnlyList<ZaloHistoryMessage>> CallAsync(ZaloSession session, HistoryFetchRequest request, CancellationToken ct)
    {
        using CancellationTokenSource deadline = new(_callTimeout, _time);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            return await _api.GetOlderGroupMessagesAsync(session, request.ThreadId, request.BeforeMsgId, MaxEntries, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException();
        }
    }

    // A provider that ignores the pivot can only yield "exhausted": entries not strictly older than the stored anchor are dropped.
    private async Task IngestAsync(
        ConnectorCommandRecord command,
        Guid accountId,
        ZaloSession session,
        HistoryFetchRequest request,
        IReadOnlyList<ZaloHistoryMessage> entries,
        CancellationToken ct)
    {
        List<ZaloHistoryMessage> kept = [];
        foreach (ZaloHistoryMessage entry in entries)
        {
            if (entry.IsGroup
                && string.Equals(entry.ThreadId, request.ThreadId, StringComparison.Ordinal)
                && entry.Timestamp < request.BeforeTsMs)
            {
                kept.Add(entry);
            }
        }

        kept.Sort(static (a, b) =>
        {
            int byTime = b.Timestamp.CompareTo(a.Timestamp);
            return byTime != 0 ? byTime : string.CompareOrdinal(b.MsgId, a.MsgId);
        });
        if (kept.Count > MaxEntries)
        {
            kept.RemoveRange(MaxEntries, kept.Count - MaxEntries);
        }

        int enqueued = 0;
        int duplicates = 0;
        int skipped = 0;
        foreach (ZaloHistoryMessage entry in kept)
        {
            InboundOutcome outcome = await _inbound
                .HandleAsync(command.OrganizationId, accountId, ZaloInboundMapper.FromHistory(entry), ct, session)
                .ConfigureAwait(false);
            switch (outcome)
            {
                case InboundOutcome.Enqueued:
                    enqueued++;
                    break;
                case InboundOutcome.Duplicate:
                    duplicates++;
                    break;
                case InboundOutcome.SkippedHistory:
                default:
                    skipped++;
                    break;
            }
        }

        string status = enqueued > 0 ? "loaded" : "exhausted";
        _logger.HistoryLoadCompleted(accountId, status, enqueued, duplicates, skipped);
        await this.FinishAsync(command, ConnectorCommandState.Succeeded, status, null).ConfigureAwait(false);
    }

    private AccountCalls AccountOf(Guid accountId)
    {
        if (_accounts.Count > MaxAccountEntries)
        {
            foreach (KeyValuePair<Guid, AccountCalls> pair in _accounts)
            {
                if (!pair.Value.InFlight)
                {
                    _ = _accounts.TryRemove(pair.Key, out _);
                }
            }
        }

        return _accounts.GetOrAdd(accountId, static _ => new AccountCalls());
    }

    private Task FinishAsync(ConnectorCommandRecord command, ConnectorCommandState state, string status, string? reason)
        => _commands.UpdateConnectorCommandAsync(
            command.OrganizationId,
            command.Id,
            state,
            JsonSerializer.Serialize(
                new ConnectorCommandResultPayload(status, null, 0, null, null, reason),
                OmnichannelPayloadJsonContext.Default.ConnectorCommandResultPayload),
            CancellationToken.None);

    private sealed class AccountCalls
    {
        private readonly Lock _gate = new();
        private bool _inFlight;
        private DateTimeOffset _lastCall;
        private bool _called;

        public bool InFlight
        {
            get
            {
                lock (_gate)
                {
                    return _inFlight;
                }
            }
        }

        // One history call in flight per account and at least MinCallSpacing since the previous one started.
        public bool TryEnter(DateTimeOffset now)
        {
            lock (_gate)
            {
                if (_inFlight || (_called && now - _lastCall < MinCallSpacing))
                {
                    return false;
                }

                _inFlight = true;
                _called = true;
                _lastCall = now;
                return true;
            }
        }

        public void Leave()
        {
            lock (_gate)
            {
                _inFlight = false;
            }
        }
    }
}
