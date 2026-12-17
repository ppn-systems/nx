// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Eyc;

namespace Nx.Application.Identity;

/// <summary>
/// Caches positive/negative EYC assertions per contract TTLs (10 min org, 5 min account, 60 s negative),
/// never caches <see cref="EycErrorCode.Unavailable"/> or <see cref="EycErrorCode.RateLimited"/>,
/// coalesces concurrent identical checks, and enforces outage grace windows for existing sessions.
/// </summary>
public sealed class CachingEycRegistryDecorator : IEycRegistry
{
    private static readonly TimeSpan s_organizationPositiveTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_accountPositiveTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_serverStatusPositiveTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_negativeTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_saasGraceWindow = TimeSpan.FromHours(24);
    private static readonly TimeSpan s_selfHostGraceWindow = TimeSpan.FromHours(72);

    private readonly IEycRegistry _inner;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, CacheEntry<EycOrganization>> _orgCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CacheEntry<EycAccount>> _accountCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CacheEntry<EycServerStatus>> _serverCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LastKnownGood> _lastKnownGoodOrgs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastKnownGoodAccounts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<EycResult<EycOrganization>>> _orgInFlight = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<EycResult<EycAccount>>> _accountInFlight = new(StringComparer.Ordinal);

    /// <summary>Initializes a new <see cref="CachingEycRegistryDecorator"/>.</summary>
    public CachingEycRegistryDecorator(IEycRegistry inner, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public ValueTask<EycResult<EycOrganization>> CheckOrganizationAsync(EycOrganizationQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        string key = BuildOrgCacheKey(query);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (_orgCache.TryGetValue(key, out CacheEntry<EycOrganization>? cached) && cached.ExpiresAt > now)
        {
            return ValueTask.FromResult(cached.Result);
        }

        return new ValueTask<EycResult<EycOrganization>>(this.FetchOrganizationCoalescedAsync(key, query, ct));
    }

    /// <inheritdoc />
    public ValueTask<EycResult<EycAccount>> CheckAccountAsync(EycAccountQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        string key = BuildAccountCacheKey(query);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (_accountCache.TryGetValue(key, out CacheEntry<EycAccount>? cached) && cached.ExpiresAt > now)
        {
            return ValueTask.FromResult(cached.Result);
        }

        return new ValueTask<EycResult<EycAccount>>(this.FetchAccountCoalescedAsync(key, query, ct));
    }

    /// <inheritdoc />
    public ValueTask<EycResult<EycActivation>> ActivateServerAsync(EycActivationRequest request, CancellationToken ct = default)
        => _inner.ActivateServerAsync(request, ct);

    /// <inheritdoc />
    public ValueTask<EycResult<EycActivation>> RenewActivationAsync(EycRenewRequest request, CancellationToken ct = default)
        => _inner.RenewActivationAsync(request, ct);

    /// <inheritdoc />
    public async ValueTask<EycResult<EycServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (_serverCache.TryGetValue(serverId, out CacheEntry<EycServerStatus>? cached) && cached.ExpiresAt > now)
        {
            return cached.Result;
        }

        EycResult<EycServerStatus> result = await _inner.GetServerStatusAsync(serverId, ct).ConfigureAwait(false);
        this.TryStoreResult(_serverCache, serverId, result, s_serverStatusPositiveTtl, now);
        return result;
    }

    /// <summary>
    /// Evaluates an existing device session against EYC, permitting outage grace (<c>24h</c> SaaS, <c>72h</c> SelfHost)
    /// when EYC is transiently unavailable and a prior positive check is within the grace window.
    /// </summary>
    public async Task<EycSessionEvaluation> EvaluateExistingSessionAsync(
        EycOrganizationQuery orgQuery,
        EycAccountQuery accountQuery,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(orgQuery);
        ArgumentNullException.ThrowIfNull(accountQuery);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        EycResult<EycOrganization> orgResult = await this.CheckOrganizationAsync(orgQuery, ct).ConfigureAwait(false);
        if (orgResult.IsSuccess)
        {
            EycOrganization org = orgResult.Value!;
            if (org.Status == EycOrganizationStatus.Suspended)
            {
                return new EycSessionEvaluation(EycSessionVerdict.Suspended, orgResult.Error);
            }

            if (org.Status != EycOrganizationStatus.Registered)
            {
                return new EycSessionEvaluation(EycSessionVerdict.NotRegistered, orgResult.Error);
            }
        }
        else if (IsTransientUnavailable(orgResult.Error))
        {
            if (!this.IsWithinOrganizationGrace(accountQuery.EycOrganizationId, now))
            {
                return new EycSessionEvaluation(EycSessionVerdict.Unavailable, orgResult.Error);
            }

            if (this.IsWithinAccountGrace(BuildAccountCacheKey(accountQuery), orgQuery.EycOrganizationId, now))
            {
                return new EycSessionEvaluation(EycSessionVerdict.AllowedViaGrace, null);
            }

            return new EycSessionEvaluation(EycSessionVerdict.Unavailable, orgResult.Error);
        }
        else
        {
            return new EycSessionEvaluation(MapErrorToVerdict(orgResult.Error), orgResult.Error);
        }

        EycResult<EycAccount> accResult = await this.CheckAccountAsync(accountQuery, ct).ConfigureAwait(false);
        if (accResult.IsSuccess)
        {
            EycAccount acc = accResult.Value!;
            if (acc.Status == EycAccountStatus.Registered)
            {
                return new EycSessionEvaluation(EycSessionVerdict.Allowed, null);
            }

            return acc.Status == EycAccountStatus.Disabled
                ? new EycSessionEvaluation(EycSessionVerdict.Suspended, null)
                : new EycSessionEvaluation(EycSessionVerdict.NotRegistered, null);
        }

        if (IsTransientUnavailable(accResult.Error))
        {
            return this.IsWithinAccountGrace(BuildAccountCacheKey(accountQuery), accountQuery.EycOrganizationId, now)
                ? new EycSessionEvaluation(EycSessionVerdict.AllowedViaGrace, null)
                : new EycSessionEvaluation(EycSessionVerdict.Unavailable, accResult.Error);
        }

        return new EycSessionEvaluation(MapErrorToVerdict(accResult.Error), accResult.Error);
    }

    private async Task<EycResult<EycOrganization>> FetchOrganizationCoalescedAsync(
        string key,
        EycOrganizationQuery query,
        CancellationToken ct)
    {
        Task<EycResult<EycOrganization>> task = _orgInFlight.GetOrAdd(
            key,
            _ => this.ExecuteOrganizationCheckAsync(key, query, ct));

        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            _ = _orgInFlight.TryRemove(key, out _);
        }
    }

    private async Task<EycResult<EycOrganization>> ExecuteOrganizationCheckAsync(
        string key,
        EycOrganizationQuery query,
        CancellationToken ct)
    {
        EycResult<EycOrganization> result = await _inner.CheckOrganizationAsync(query, ct).ConfigureAwait(false);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (result.IsSuccess && result.Value!.Status == EycOrganizationStatus.Registered)
        {
            _lastKnownGoodOrgs[result.Value.EycOrganizationId] = new LastKnownGood(now, result.Value.Mode);
        }

        this.TryStoreResult(_orgCache, key, result, s_organizationPositiveTtl, now);
        return result;
    }

    private async Task<EycResult<EycAccount>> FetchAccountCoalescedAsync(
        string key,
        EycAccountQuery query,
        CancellationToken ct)
    {
        Task<EycResult<EycAccount>> task = _accountInFlight.GetOrAdd(
            key,
            _ => this.ExecuteAccountCheckAsync(key, query, ct));

        try
        {
            return await task.ConfigureAwait(false);
        }
        finally
        {
            _ = _accountInFlight.TryRemove(key, out _);
        }
    }

    private async Task<EycResult<EycAccount>> ExecuteAccountCheckAsync(
        string key,
        EycAccountQuery query,
        CancellationToken ct)
    {
        EycResult<EycAccount> result = await _inner.CheckAccountAsync(query, ct).ConfigureAwait(false);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (result.IsSuccess && result.Value!.Status == EycAccountStatus.Registered)
        {
            _lastKnownGoodAccounts[key] = now;
        }

        this.TryStoreResult(_accountCache, key, result, s_accountPositiveTtl, now);
        return result;
    }

    private void TryStoreResult<T>(
        ConcurrentDictionary<string, CacheEntry<T>> cache,
        string key,
        EycResult<T> result,
        TimeSpan positiveTtl,
        DateTimeOffset now)
    {
        if (result.IsSuccess)
        {
            cache[key] = new CacheEntry<T>(result, now + positiveTtl);
            return;
        }

        if (IsTransientUnavailable(result.Error))
        {
            return;
        }

        cache[key] = new CacheEntry<T>(result, now + s_negativeTtl);
    }

    private bool IsWithinOrganizationGrace(string eycOrganizationId, DateTimeOffset now)
    {
        if (!_lastKnownGoodOrgs.TryGetValue(eycOrganizationId, out LastKnownGood? lkg))
        {
            return false;
        }

        TimeSpan grace = lkg.Mode == EycDeploymentMode.SelfHost ? s_selfHostGraceWindow : s_saasGraceWindow;
        return (now - lkg.CheckedAt) <= grace;
    }

    private bool IsWithinAccountGrace(string accountKey, string? eycOrganizationId, DateTimeOffset now)
    {
        if (!_lastKnownGoodAccounts.TryGetValue(accountKey, out DateTimeOffset checkedAt))
        {
            return false;
        }

        EycDeploymentMode mode = !string.IsNullOrEmpty(eycOrganizationId)
            && _lastKnownGoodOrgs.TryGetValue(eycOrganizationId, out LastKnownGood? orgLkg)
            ? orgLkg.Mode
            : EycDeploymentMode.Saas;

        TimeSpan grace = mode == EycDeploymentMode.SelfHost ? s_selfHostGraceWindow : s_saasGraceWindow;
        return (now - checkedAt) <= grace;
    }

    private static bool IsTransientUnavailable(EycError? error)
        => error is { Code: EycErrorCode.Unavailable or EycErrorCode.RateLimited };

    private static EycSessionVerdict MapErrorToVerdict(EycError? error)
        => error?.Code switch
        {
            EycErrorCode.Suspended => EycSessionVerdict.Suspended,
            EycErrorCode.NotRegistered => EycSessionVerdict.NotRegistered,
            EycErrorCode.Expired => EycSessionVerdict.Expired,
            EycErrorCode.InvalidRequest or EycErrorCode.Unauthorized or EycErrorCode.RateLimited or EycErrorCode.Unavailable or null => EycSessionVerdict.Unavailable,
            _ => EycSessionVerdict.Unavailable,
        };

    private static string BuildOrgCacheKey(EycOrganizationQuery query)
        => string.Concat(query.ServerId, "|", query.EycOrganizationId ?? string.Empty);

    private static string BuildAccountCacheKey(EycAccountQuery query)
        => string.Concat(query.EycOrganizationId, "|", query.Provider, "|", query.IssuerKey, "|", query.Subject);

    private sealed record CacheEntry<T>(EycResult<T> Result, DateTimeOffset ExpiresAt);

    private sealed record LastKnownGood(DateTimeOffset CheckedAt, EycDeploymentMode Mode);
}
