// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Nx.Connector.Zalo.Api;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>The cached title and member count of one group the connected account belongs to.</summary>
/// <param name="Name">Group title.</param>
/// <param name="MemberCount">Member count.</param>
/// <param name="AvatarUrl">Provider group picture URL from the cached list, or <see langword="null"/>; never put on the wire.</param>
internal sealed record ZaloGroupMeta(string Name, int MemberCount, string? AvatarUrl);

/// <summary>
/// Serves group titles and member counts from one cached <see cref="ZaloGroupInfo"/> list per channel account. There is never a
/// per-message API call: the list is refreshed at most once per <see cref="RefreshInterval"/>, a failed refresh keeps the stale
/// list and is not retried before <see cref="FailureBackoff"/>, an unknown id is a cached negative, and refreshes of one account
/// are single-flight. Disposing releases the gates. Logs carry only the account id, a count and an exception type name.
/// </summary>
internal sealed class ZaloGroupDirectory : IDisposable
{
    /// <summary>Longest time a fetched list is served before the next refresh.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(30);

    /// <summary>Time a failed refresh waits before the next attempt.</summary>
    public static readonly TimeSpan FailureBackoff = TimeSpan.FromMinutes(5);

    private readonly IZaloSessionApi _api;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TimeSpan _callTimeout;
    private readonly ConcurrentDictionary<Guid, AccountEntry> _accounts = new();

    /// <summary>Initializes the directory.</summary>
    /// <param name="api">The Zalo API seam.</param>
    /// <param name="time">The clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="callTimeout">Limit of one list call.</param>
    public ZaloGroupDirectory(IZaloSessionApi api, TimeProvider time, ILogger logger, TimeSpan? callTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _api = api;
        _time = time;
        _logger = logger;
        _callTimeout = callTimeout ?? ZaloMessageSender.DefaultCallTimeout;
    }

    /// <summary>Releases the per-account refresh gates.</summary>
    public void Dispose()
    {
        foreach (AccountEntry entry in _accounts.Values)
        {
            entry.Dispose();
        }
    }

    /// <summary>Applies a realtime <see cref="ZaloGroupEvent"/> to the cached group metadata.</summary>
    public void ApplyRealtimeEvent(Guid channelAccountId, ZaloGroupEvent groupEvent)
    {
        ArgumentNullException.ThrowIfNull(groupEvent);
        if (string.IsNullOrEmpty(groupEvent.GroupId) || !_accounts.TryGetValue(channelAccountId, out AccountEntry? entry))
        {
            return;
        }

        ListState? current = Volatile.Read(ref entry.State);
        if (current is null)
        {
            return;
        }

        Dictionary<string, ZaloGroupMeta> updated = new(current.Groups, StringComparer.Ordinal);
        if (groupEvent.IsDisbanded || groupEvent.Kind == ZaloGroupEventKind.Disband)
        {
            _ = updated.Remove(groupEvent.GroupId);
            Volatile.Write(ref entry.State, current with { Groups = updated });
            return;
        }

        if (updated.TryGetValue(groupEvent.GroupId, out ZaloGroupMeta? existing))
        {
            string name = string.IsNullOrWhiteSpace(groupEvent.GroupName) ? existing.Name : groupEvent.GroupName;
            string? avatar = string.IsNullOrWhiteSpace(groupEvent.GroupAvatarUrl) ? existing.AvatarUrl : groupEvent.GroupAvatarUrl;
            updated[groupEvent.GroupId] = new ZaloGroupMeta(name, existing.MemberCount, avatar);
            DateTimeOffset fetchedAt = groupEvent.Kind is ZaloGroupEventKind.Join or ZaloGroupEventKind.Leave or ZaloGroupEventKind.RemoveMember
                ? DateTimeOffset.MinValue
                : current.FetchedAt;
            Volatile.Write(ref entry.State, current with { Groups = updated, FetchedAt = fetchedAt });
        }
        else if (groupEvent.Kind == ZaloGroupEventKind.Join)
        {
            Volatile.Write(ref entry.State, current with { FetchedAt = DateTimeOffset.MinValue });
        }
    }

    /// <summary>Looks up a group of the account; <see langword="null"/> when it is not in the (cached) list.</summary>
    /// <param name="channelAccountId">The channel account.</param>
    /// <param name="groupId">The provider group id.</param>
    /// <param name="session">The account's session, used only when the list must be refreshed.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The group meta, or <see langword="null"/>.</returns>
    public async Task<ZaloGroupMeta?> GetAsync(Guid channelAccountId, string groupId, ZaloSession session, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(groupId);
        ArgumentNullException.ThrowIfNull(session);
        AccountEntry entry = _accounts.GetOrAdd(channelAccountId, static _ => new AccountEntry());

        ListState? state = Volatile.Read(ref entry.State);
        if (!this.NeedsRefresh(state))
        {
            return Lookup(state, groupId);
        }

        await entry.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            ListState? current = Volatile.Read(ref entry.State);
            if (this.NeedsRefresh(current))
            {
                await this.RefreshAsync(channelAccountId, entry, current, session, ct).ConfigureAwait(false);
            }

            return Lookup(Volatile.Read(ref entry.State), groupId);
        }
        finally
        {
            _ = entry.Gate.Release();
        }
    }

    private static ZaloGroupMeta? Lookup(ListState? state, string groupId)
        => state is not null && state.Groups.TryGetValue(groupId, out ZaloGroupMeta? meta) ? meta : null;

    private bool NeedsRefresh(ListState? state)
    {
        if (state is null)
        {
            return true;
        }

        DateTimeOffset now = _time.GetUtcNow();
        return now >= state.RetryAfter && now - state.FetchedAt >= RefreshInterval;
    }

    private async Task RefreshAsync(Guid channelAccountId, AccountEntry entry, ListState? previous, ZaloSession session, CancellationToken ct)
    {
        try
        {
            IReadOnlyList<ZaloGroupInfo> groups = await ProviderCall.ReadAsync(_callTimeout, _time, call => _api.GetAllGroupsAsync(session, call), ct).ConfigureAwait(false);
            Dictionary<string, ZaloGroupMeta> map = new(groups.Count, StringComparer.Ordinal);
            foreach (ZaloGroupInfo group in groups)
            {
                map[group.GroupId] = new ZaloGroupMeta(group.Name ?? string.Empty, group.MemberCount, group.AvatarUrl);
            }

            Volatile.Write(ref entry.State, new ListState(map, _time.GetUtcNow(), DateTimeOffset.MinValue));
            _logger.GroupDirectoryRefreshed(channelAccountId, map.Count);
        }
        catch (Exception ex) when (ex is ZaloApiException or HttpRequestException or TimeoutException or ProviderCallTimedOutException)
        {
            // Keep the stale list (or an empty one) and do not retry before the backoff.
            DateTimeOffset retryAfter = _time.GetUtcNow() + FailureBackoff;
            Volatile.Write(
                ref entry.State,
                previous is null
                    ? new ListState(new Dictionary<string, ZaloGroupMeta>(StringComparer.Ordinal), DateTimeOffset.MinValue, retryAfter)
                    : previous with { RetryAfter = retryAfter });
            _logger.GroupDirectoryRefreshFailed(channelAccountId, ex.GetType().Name);
        }
    }

    private sealed record ListState(Dictionary<string, ZaloGroupMeta> Groups, DateTimeOffset FetchedAt, DateTimeOffset RetryAfter);

    private sealed class AccountEntry : IDisposable
    {
        public readonly SemaphoreSlim Gate = new(1, 1);

        public ListState? State;

        public void Dispose() => this.Gate.Dispose();
    }
}
