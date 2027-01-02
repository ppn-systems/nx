// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Connector.Zalo.Internal;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Nx.Connector.Zalo.Api;
using Nx.Connector.Zalo.Runtime;

namespace Nx.Connector.Zalo.Markers;

/// <summary>
/// Pulls the pin, mute and manual-unread markers of one account from Zalo into Nx: on the first pass after a (re)connect and then
/// every <see cref="ConversationMarkerPolicy.PullInterval"/>. The local states are read first (fixing the database read time), the
/// provider lists after, and a failure of any call applies nothing. A throttling signal pauses the account through the throttle it
/// shares with the push flusher. An empty provider list clears a local marker only after two consecutive fully successful passes
/// read it empty (counted in memory per account and kind; a failed pass, a block or a new session resets the count). No thread id, uid or name is logged.
/// </summary>
internal sealed class ZaloConversationMarkerPuller
{
    private readonly IConversationMarkerPullStore _store;
    private readonly IChannelAccountStore _accounts;
    private readonly IZaloSessionProvider _sessions;
    private readonly IZaloMarkerApi _api;
    private readonly ZaloAccountThrottle _throttle;
    private readonly TimeProvider _time;
    private readonly TimeSpan _callTimeout;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<Guid, PullState> _states = new();

    public ZaloConversationMarkerPuller(
        IConversationMarkerPullStore store,
        IChannelAccountStore accounts,
        IZaloSessionProvider sessions,
        IZaloMarkerApi api,
        ZaloAccountThrottle throttle,
        TimeProvider time,
        TimeSpan callTimeout,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(throttle);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _accounts = accounts;
        _sessions = sessions;
        _api = api;
        _throttle = throttle;
        _time = time;
        _callTimeout = callTimeout;
        _logger = logger;
    }

    /// <summary>Marks the account due for an immediate marker pull on the next pass.</summary>
    public void NotifyExternalSync(Guid channelAccountId)
    {
        if (_states.TryGetValue(channelAccountId, out PullState? state))
        {
            state.NextAt = DateTimeOffset.MinValue;
        }
    }

    /// <summary>Runs one pull pass of an account when it is due, serialised per account.</summary>
    public async Task ProcessAccountAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
    {
        SemaphoreSlim gate = _gates.GetOrAdd(channelAccountId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ChannelAccountRecord? account = await _accounts.GetChannelAccountAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
            if (account is null || account.State != ChannelAccountState.Active)
            {
                return;
            }

            ChannelCapabilities capabilities = ChannelCapabilitiesTable.For(account.Kind);
            if (!capabilities.ThreadMarkers)
            {
                return;
            }

            ZaloSession? session = _sessions.GetSession(channelAccountId);
            if (session is null)
            {
                return;
            }

            PullState state = _states.GetOrAdd(channelAccountId, static _ => new PullState());
            if (!ReferenceEquals(state.LastSession, session))
            {
                state.ResetEmptyReads();
            }

            DateTimeOffset now = _time.GetUtcNow();
            if (ReferenceEquals(state.LastSession, session) && now < state.NextAt)
            {
                return;
            }

            if (_throttle.IsBlocked(channelAccountId, now, out DateTimeOffset blockedUntil))
            {
                state.NextAt = blockedUntil;
                return;
            }

            await this.PullAsync(organizationId, channelAccountId, capabilities, session, state, ct).ConfigureAwait(false);
        }
        finally
        {
            _ = gate.Release();
        }
    }

    private static int NextEmptyReads(int previous, int listCount) => listCount == 0 ? Math.Min(previous + 1, 2) : 0;

    private static ConversationMarkerProviderSnapshot BuildSnapshot(
        IReadOnlyList<string> pinned,
        IReadOnlyList<ZaloMutedConversation> muted,
        IReadOnlyList<ZaloUnreadMark> unread,
        bool pinnedEmptyConfirmed,
        bool mutedEmptyConfirmed,
        bool unreadEmptyConfirmed)
    {
        HashSet<string> pinnedIds = new(pinned, StringComparer.Ordinal);
        Dictionary<string, DateTimeOffset> mutedIds = new(StringComparer.Ordinal);
        foreach (ZaloMutedConversation mute in muted)
        {
            mutedIds[mute.ThreadId] = mute.UntilTimestamp < 0
                ? ConversationMarkerPolicy.MuteForever
                : DateTimeOffset.FromUnixTimeSeconds(mute.UntilTimestamp);
        }

        HashSet<string> unreadIds = new(StringComparer.Ordinal);
        foreach (ZaloUnreadMark mark in unread)
        {
            _ = unreadIds.Add(mark.ThreadId);
        }

        return new ConversationMarkerProviderSnapshot(pinnedIds, mutedIds, unreadIds, pinnedEmptyConfirmed, mutedEmptyConfirmed, unreadEmptyConfirmed);
    }

    private async Task PullAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ChannelCapabilities capabilities,
        ZaloSession session,
        PullState state,
        CancellationToken ct)
    {
        // Every attempt (failed or not) counts for this session object, so a failure is retried on the back-off, not on every signal.
        state.LastSession = session;
        try
        {
            // The local read comes first: its database time is the ReadAt that guards the later write.
            ConversationMarkerLocalSnapshot local = await _store.ReadMarkerStatesAsync(organizationId, channelAccountId, ct).ConfigureAwait(false);
            IReadOnlyList<string> pinned = await this.CallAsync(t => _api.GetPinnedAsync(session, t), ct).ConfigureAwait(false);
            await Task.Delay(ConversationMarkerPolicy.CallSpacing, _time, ct).ConfigureAwait(false);
            IReadOnlyList<ZaloMutedConversation> muted = await this.CallAsync(t => _api.GetMutedAsync(session, t), ct).ConfigureAwait(false);
            await Task.Delay(ConversationMarkerPolicy.CallSpacing, _time, ct).ConfigureAwait(false);
            IReadOnlyList<ZaloUnreadMark> unread = await this.CallAsync(t => _api.GetUnreadMarksAsync(session, t), ct).ConfigureAwait(false);

            _throttle.Clear(channelAccountId);
            DateTimeOffset now = _time.GetUtcNow();
            int nextPinned = NextEmptyReads(state.EmptyPinnedReads, pinned.Count);
            int nextMuted = NextEmptyReads(state.EmptyMutedReads, muted.Count);
            int nextUnread = NextEmptyReads(state.EmptyUnreadReads, unread.Count);
            ConversationMarkerProviderSnapshot snapshot = BuildSnapshot(pinned, muted, unread, nextPinned >= 2, nextMuted >= 2, nextUnread >= 2);
            IReadOnlyList<ConversationMarkerPulledChange> changes = ConversationMarkerReconciler.Plan(local, snapshot, capabilities, now);
            int changed = 0;
            if (changes.Count > 0)
            {
                changed = await _store.ApplyPulledMarkersAsync(organizationId, channelAccountId, changes, local.ReadAt, ct).ConfigureAwait(false);
            }

            state.EmptyPinnedReads = nextPinned;
            state.EmptyMutedReads = nextMuted;
            state.EmptyUnreadReads = nextUnread;
            state.Failures = 0;
            state.NextAt = now + ConversationMarkerPolicy.PullInterval;
            _logger.MarkerPulled(channelAccountId, changed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // Fault barrier of the pass: nothing was applied; the account is retried later, and a failed pass never counts toward a confirmation.
            state.EmptyPinnedReads = 0;
            state.EmptyMutedReads = 0;
            state.EmptyUnreadReads = 0;
            DateTimeOffset now = _time.GetUtcNow();
            if (ZaloAccountThrottle.LooksLikeBlock(ex))
            {
                TimeSpan backoff = _throttle.RegisterBlock(channelAccountId, now);
                state.NextAt = now + backoff;
                _logger.MarkerBlocked(channelAccountId, (int)backoff.TotalSeconds);
                return;
            }

            state.Failures++;
            state.NextAt = now + ConversationMarkerPolicy.RetryDelay(state.Failures);
            _logger.MarkerPullFailed(channelAccountId, ex.GetType().Name);
        }
    }

    // A read has nothing to record: a stop ends it at once.
    private Task<T> CallAsync<T>(Func<CancellationToken, Task<T>> call, CancellationToken ct)
        => ProviderCall.ReadAsync(_callTimeout, _time, call, ct);

    private sealed class PullState
    {
        public ZaloSession? LastSession { get; set; }

        public DateTimeOffset NextAt { get; set; }

        public int Failures { get; set; }

        public int EmptyPinnedReads { get; set; }

        public int EmptyMutedReads { get; set; }

        public int EmptyUnreadReads { get; set; }

        public void ResetEmptyReads()
        {
            this.EmptyPinnedReads = 0;
            this.EmptyMutedReads = 0;
            this.EmptyUnreadReads = 0;
        }
    }
}
