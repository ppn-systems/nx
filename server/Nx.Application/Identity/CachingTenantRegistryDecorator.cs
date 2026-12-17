// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Registry;

namespace Nx.Application.Identity;

/// <summary>
/// Caches positive/negative tenant registry assertions per contract TTLs (10 min organization, 5 min account, 60 s negative),
/// never caches <see cref="RegistryErrorCode.Unavailable"/> or <see cref="RegistryErrorCode.RateLimited"/>,
/// coalesces concurrent identical checks, and enforces outage grace windows for existing sessions.
/// </summary>
public sealed class CachingTenantRegistryDecorator : ITenantRegistry
{
    private static readonly TimeSpan s_organizationPositiveTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan s_accountPositiveTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan s_serverStatusPositiveTtl = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_negativeTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan s_saasGraceWindow = TimeSpan.FromHours(24);
    private static readonly TimeSpan s_selfHostGraceWindow = TimeSpan.FromHours(72);

    private readonly ITenantRegistry _inner;
    private readonly TimeProvider _timeProvider;
    private readonly ConcurrentDictionary<string, CacheEntry<RegistryOrganization>> _orgCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CacheEntry<RegistryAccount>> _accountCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CacheEntry<RegistryServerStatus>> _serverCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, LastKnownGood> _lastKnownGoodOrgs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastKnownGoodAccounts = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<RegistryResult<RegistryOrganization>>> _orgInFlight = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<RegistryResult<RegistryAccount>>> _accountInFlight = new(StringComparer.Ordinal);

    /// <summary>Initializes a new <see cref="CachingTenantRegistryDecorator"/>.</summary>
    public CachingTenantRegistryDecorator(ITenantRegistry inner, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public ValueTask<RegistryResult<RegistryOrganization>> CheckOrganizationAsync(RegistryOrganizationQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        string key = BuildOrgCacheKey(query);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (_orgCache.TryGetValue(key, out CacheEntry<RegistryOrganization>? cached) && cached.ExpiresAt > now)
        {
            return ValueTask.FromResult(cached.Result);
        }

        return new ValueTask<RegistryResult<RegistryOrganization>>(this.FetchOrganizationCoalescedAsync(key, query, ct));
    }

    /// <inheritdoc />
    public ValueTask<RegistryResult<RegistryAccount>> CheckAccountAsync(RegistryAccountQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        string key = BuildAccountCacheKey(query);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (_accountCache.TryGetValue(key, out CacheEntry<RegistryAccount>? cached) && cached.ExpiresAt > now)
        {
            return ValueTask.FromResult(cached.Result);
        }

        return new ValueTask<RegistryResult<RegistryAccount>>(this.FetchAccountCoalescedAsync(key, query, ct));
    }

    /// <inheritdoc />
    public ValueTask<RegistryResult<ServerActivation>> ActivateServerAsync(ServerActivationRequest request, CancellationToken ct = default)
        => _inner.ActivateServerAsync(request, ct);

    /// <inheritdoc />
    public ValueTask<RegistryResult<ServerActivation>> RenewActivationAsync(ServerActivationRenewRequest request, CancellationToken ct = default)
        => _inner.RenewActivationAsync(request, ct);

    /// <inheritdoc />
    public async ValueTask<RegistryResult<RegistryServerStatus>> GetServerStatusAsync(string serverId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serverId);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (_serverCache.TryGetValue(serverId, out CacheEntry<RegistryServerStatus>? cached) && cached.ExpiresAt > now)
        {
            return cached.Result;
        }

        RegistryResult<RegistryServerStatus> result = await _inner.GetServerStatusAsync(serverId, ct).ConfigureAwait(false);
        this.TryStoreResult(_serverCache, serverId, result, s_serverStatusPositiveTtl, now);
        return result;
    }

    /// <summary>
    /// Evaluates an existing device session against the tenant registry, permitting outage grace (<c>24h</c> SaaS, <c>72h</c> SelfHost)
    /// when the registry is transiently unavailable and a prior positive check is within the grace window.
    /// </summary>
    public async Task<RegistrySessionEvaluation> EvaluateExistingSessionAsync(
        RegistryOrganizationQuery orgQuery,
        RegistryAccountQuery accountQuery,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(orgQuery);
        ArgumentNullException.ThrowIfNull(accountQuery);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        RegistryResult<RegistryOrganization> orgResult = await this.CheckOrganizationAsync(orgQuery, ct).ConfigureAwait(false);
        if (orgResult.IsSuccess)
        {
            RegistryOrganization org = orgResult.Value!;
            if (org.Status == RegistryOrganizationStatus.Suspended)
            {
                return new RegistrySessionEvaluation(RegistrySessionVerdict.Suspended, orgResult.Error);
            }

            if (org.Status != RegistryOrganizationStatus.Registered)
            {
                return new RegistrySessionEvaluation(RegistrySessionVerdict.NotRegistered, orgResult.Error);
            }
        }
        else if (IsTransientUnavailable(orgResult.Error))
        {
            if (!this.IsWithinOrganizationGrace(accountQuery.RegistryOrganizationId, now))
            {
                return new RegistrySessionEvaluation(RegistrySessionVerdict.Unavailable, orgResult.Error);
            }

            if (this.IsWithinAccountGrace(BuildAccountCacheKey(accountQuery), orgQuery.RegistryOrganizationId, now))
            {
                return new RegistrySessionEvaluation(RegistrySessionVerdict.AllowedViaGrace, null);
            }

            return new RegistrySessionEvaluation(RegistrySessionVerdict.Unavailable, orgResult.Error);
        }
        else
        {
            return new RegistrySessionEvaluation(MapErrorToVerdict(orgResult.Error), orgResult.Error);
        }

        RegistryResult<RegistryAccount> accResult = await this.CheckAccountAsync(accountQuery, ct).ConfigureAwait(false);
        if (accResult.IsSuccess)
        {
            RegistryAccount acc = accResult.Value!;
            if (acc.Status == RegistryAccountStatus.Registered)
            {
                return new RegistrySessionEvaluation(RegistrySessionVerdict.Allowed, null);
            }

            return acc.Status == RegistryAccountStatus.Disabled
                ? new RegistrySessionEvaluation(RegistrySessionVerdict.Suspended, null)
                : new RegistrySessionEvaluation(RegistrySessionVerdict.NotRegistered, null);
        }

        if (IsTransientUnavailable(accResult.Error))
        {
            return this.IsWithinAccountGrace(BuildAccountCacheKey(accountQuery), accountQuery.RegistryOrganizationId, now)
                ? new RegistrySessionEvaluation(RegistrySessionVerdict.AllowedViaGrace, null)
                : new RegistrySessionEvaluation(RegistrySessionVerdict.Unavailable, accResult.Error);
        }

        return new RegistrySessionEvaluation(MapErrorToVerdict(accResult.Error), accResult.Error);
    }

    private async Task<RegistryResult<RegistryOrganization>> FetchOrganizationCoalescedAsync(
        string key,
        RegistryOrganizationQuery query,
        CancellationToken ct)
    {
        Task<RegistryResult<RegistryOrganization>> task = _orgInFlight.GetOrAdd(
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

    private async Task<RegistryResult<RegistryOrganization>> ExecuteOrganizationCheckAsync(
        string key,
        RegistryOrganizationQuery query,
        CancellationToken ct)
    {
        RegistryResult<RegistryOrganization> result = await _inner.CheckOrganizationAsync(query, ct).ConfigureAwait(false);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (result.IsSuccess && result.Value!.Status == RegistryOrganizationStatus.Registered)
        {
            _lastKnownGoodOrgs[result.Value.RegistryOrganizationId] = new LastKnownGood(now, result.Value.Mode);
        }

        this.TryStoreResult(_orgCache, key, result, s_organizationPositiveTtl, now);
        return result;
    }

    private async Task<RegistryResult<RegistryAccount>> FetchAccountCoalescedAsync(
        string key,
        RegistryAccountQuery query,
        CancellationToken ct)
    {
        Task<RegistryResult<RegistryAccount>> task = _accountInFlight.GetOrAdd(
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

    private async Task<RegistryResult<RegistryAccount>> ExecuteAccountCheckAsync(
        string key,
        RegistryAccountQuery query,
        CancellationToken ct)
    {
        RegistryResult<RegistryAccount> result = await _inner.CheckAccountAsync(query, ct).ConfigureAwait(false);
        DateTimeOffset now = _timeProvider.GetUtcNow();

        if (result.IsSuccess && result.Value!.Status == RegistryAccountStatus.Registered)
        {
            _lastKnownGoodAccounts[key] = now;
        }

        this.TryStoreResult(_accountCache, key, result, s_accountPositiveTtl, now);
        return result;
    }

    private void TryStoreResult<T>(
        ConcurrentDictionary<string, CacheEntry<T>> cache,
        string key,
        RegistryResult<T> result,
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

    private bool IsWithinOrganizationGrace(string registryOrganizationId, DateTimeOffset now)
    {
        if (!_lastKnownGoodOrgs.TryGetValue(registryOrganizationId, out LastKnownGood? lkg))
        {
            return false;
        }

        TimeSpan grace = lkg.Mode == RegistryDeploymentMode.SelfHost ? s_selfHostGraceWindow : s_saasGraceWindow;
        return (now - lkg.CheckedAt) <= grace;
    }

    private bool IsWithinAccountGrace(string accountKey, string? registryOrganizationId, DateTimeOffset now)
    {
        if (!_lastKnownGoodAccounts.TryGetValue(accountKey, out DateTimeOffset checkedAt))
        {
            return false;
        }

        RegistryDeploymentMode mode = !string.IsNullOrEmpty(registryOrganizationId)
            && _lastKnownGoodOrgs.TryGetValue(registryOrganizationId, out LastKnownGood? orgLkg)
            ? orgLkg.Mode
            : RegistryDeploymentMode.Saas;

        TimeSpan grace = mode == RegistryDeploymentMode.SelfHost ? s_selfHostGraceWindow : s_saasGraceWindow;
        return (now - checkedAt) <= grace;
    }

    private static bool IsTransientUnavailable(RegistryError? error)
        => error is { Code: RegistryErrorCode.Unavailable or RegistryErrorCode.RateLimited };

    private static RegistrySessionVerdict MapErrorToVerdict(RegistryError? error)
        => error?.Code switch
        {
            RegistryErrorCode.Suspended => RegistrySessionVerdict.Suspended,
            RegistryErrorCode.NotRegistered => RegistrySessionVerdict.NotRegistered,
            RegistryErrorCode.Expired => RegistrySessionVerdict.Expired,
            RegistryErrorCode.InvalidRequest or RegistryErrorCode.Unauthorized or RegistryErrorCode.RateLimited or RegistryErrorCode.Unavailable or null => RegistrySessionVerdict.Unavailable,
            _ => RegistrySessionVerdict.Unavailable,
        };

    private static string BuildOrgCacheKey(RegistryOrganizationQuery query)
        => string.Concat(query.ServerId, "|", query.RegistryOrganizationId ?? string.Empty);

    private static string BuildAccountCacheKey(RegistryAccountQuery query)
        => string.Concat(query.RegistryOrganizationId, "|", query.Provider, "|", query.IssuerKey, "|", query.Subject);

    private sealed record CacheEntry<T>(RegistryResult<T> Result, DateTimeOffset ExpiresAt);

    private sealed record LastKnownGood(DateTimeOffset CheckedAt, RegistryDeploymentMode Mode);
}
