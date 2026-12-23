// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Media;

/// <summary>
/// Keeps contact avatars re-hosted. On first sight of a contact and then at most every 7 days it reads the provider profile, hashes the
/// avatar URL path and re-downloads only when the hash changed. Work runs on a bounded channel (capacity 64) off the message path.
/// </summary>
internal sealed class ZaloAvatarRefresher
{
    public const int QueueCapacity = 64;

    private static readonly TimeSpan s_recheck = TimeSpan.FromDays(7);
    private static readonly TimeSpan[] s_contactRetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    private readonly IContactAvatarStore _avatars;
    private readonly IZaloSessionApi _api;
    private readonly ZaloMediaRehoster _rehoster;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TimeSpan _callTimeout;
    private readonly ConcurrentDictionary<(Guid ChannelAccountId, string IdentityKey), CheckStamp> _checked = new();
    private readonly Channel<AvatarJob> _queue = Channel.CreateBounded<AvatarJob>(
        new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public ZaloAvatarRefresher(IContactAvatarStore avatars, IZaloSessionApi api, ZaloMediaRehoster rehoster, TimeProvider time, ILogger logger, TimeSpan? callTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(avatars);
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(rehoster);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _avatars = avatars;
        _api = api;
        _rehoster = rehoster;
        _time = time;
        _logger = logger;
        _callTimeout = callTimeout ?? ZaloMessageSender.DefaultCallTimeout;
    }

    /// <summary>Hashes the path of a provider avatar URL (the query carries tokens and changes between requests).</summary>
    public static string HashSource(string avatarUrl)
    {
        ArgumentNullException.ThrowIfNull(avatarUrl);
        string path = Uri.TryCreate(avatarUrl, UriKind.Absolute, out Uri? uri) ? uri.AbsolutePath : avatarUrl;
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
    }

    /// <summary>Queues a check unless the contact was checked within 7 days; never blocks and drops when the queue is full.</summary>
    public bool Enqueue(OrganizationId organizationId, Guid channelAccountId, string providerUserId, ZaloSession session)
    {
        ArgumentException.ThrowIfNullOrEmpty(providerUserId);
        ArgumentNullException.ThrowIfNull(session);
        if (_checked.TryGetValue((channelAccountId, providerUserId), out CheckStamp? last) && _time.GetUtcNow() - last.At < s_recheck)
        {
            return false;
        }

        return _queue.Writer.TryWrite(AvatarJob.ForContact(organizationId, channelAccountId, providerUserId, session));
    }

    /// <summary>
    /// Queues a group picture check from the cached group list (no provider call). Returns <see langword="false"/> for a blank URL, when the
    /// same picture was checked within 7 days, or when the queue is full; a changed URL path bypasses the 7-day gate.
    /// </summary>
    public bool EnqueueGroup(OrganizationId organizationId, Guid channelAccountId, string groupThreadId, string avatarUrl)
    {
        ArgumentException.ThrowIfNullOrEmpty(groupThreadId);
        if (string.IsNullOrWhiteSpace(avatarUrl))
        {
            return false;
        }

        string identityKey = GroupIdentityKey.For(groupThreadId);
        if (_checked.TryGetValue((channelAccountId, identityKey), out CheckStamp? last)
            && _time.GetUtcNow() - last.At < s_recheck
            && string.Equals(last.SourceHash, HashSource(avatarUrl), StringComparison.Ordinal))
        {
            return false;
        }

        // DropWrite reports success for a dropped item, so a full queue is detected up front.
        if (_queue.Reader.Count >= QueueCapacity)
        {
            return false;
        }

        return _queue.Writer.TryWrite(AvatarJob.ForGroup(organizationId, channelAccountId, groupThreadId, avatarUrl));
    }

    /// <summary>Processes queued checks until <paramref name="ct"/> is cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await foreach (AvatarJob job in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                _ = await this.ProcessAsync(job, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }
    }

    /// <summary>Runs one check now; exposed for tests. Returns the outcome label.</summary>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "An avatar failure must never stop the worker or the message path.")]
    internal async Task<string> ProcessAsync(AvatarJob job, CancellationToken ct)
    {
        string outcome;
        try
        {
            outcome = await this.CheckAsync(job, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // One loop serves every account, so only shutdown may leave it: a database outage, a bad provider answer or an inner timeout
            // fails this check alone. Only the type is logged, because the text can carry a URL or personal data.
            _logger.AvatarStoreFailed(job.ChannelAccountId, ErrorDescription.Of(ex));
            outcome = "failed";
        }

        if (outcome != "retry")
        {
            _checked[(job.ChannelAccountId, job.IdentityKey)] = new CheckStamp(
                _time.GetUtcNow(),
                job.KnownAvatarUrl is { Length: > 0 } known ? HashSource(known) : null);
        }
        else
        {
            this.ScheduleRetry(job);
        }

        _logger.AvatarChecked(job.ChannelAccountId, outcome);
        return outcome;
    }

    private async Task<string> CheckAsync(AvatarJob job, CancellationToken ct)
    {
        ContactAvatarState? state = await _avatars
            .GetContactAvatarStateAsync(job.OrganizationId, job.ChannelAccountId, job.IdentityKey, ct)
            .ConfigureAwait(false);
        if (state is null)
        {
            // The host creates the contact when it processes the inbound event, which can be a moment after the enqueue.
            return job.Attempt < s_contactRetryDelays.Length ? "retry" : "no_contact";
        }

        string? avatarUrl = job.KnownAvatarUrl;
        if (string.IsNullOrWhiteSpace(avatarUrl))
        {
            ZaloUserProfile profile = await ProviderCall.ReadAsync(
                _callTimeout,
                _time,
                call => _api.GetUserProfileAsync(job.Session!, job.IdentityKey, call),
                ct).ConfigureAwait(false);
            avatarUrl = profile.AvatarUrl;
        }

        if (string.IsNullOrWhiteSpace(avatarUrl))
        {
            return "no_avatar";
        }

        string hash = HashSource(avatarUrl);
        if (string.Equals(state.SourceHash, hash, StringComparison.Ordinal))
        {
            return "unchanged";
        }

        MediaRehostResult media = await _rehoster.RehostAvatarAsync(job.OrganizationId, avatarUrl, ct).ConfigureAwait(false);
        if (!media.IsSuccess)
        {
            return "failed";
        }

        return await _avatars
            .SetContactAvatarAsync(job.OrganizationId, state.ContactId, media.ObjectId, hash, ct)
            .ConfigureAwait(false)
            ? "updated"
            : "failed";
    }

    private void ScheduleRetry(AvatarJob job)
    {
        TimeSpan delay = s_contactRetryDelays[job.Attempt];
        AvatarJob next = job with { Attempt = job.Attempt + 1 };
        _ = Task.Run(async () =>
        {
            await Task.Delay(delay, _time).ConfigureAwait(false);
            _ = _queue.Writer.TryWrite(next);
        });
    }

    private sealed record CheckStamp(DateTimeOffset At, string? SourceHash);

    internal sealed record AvatarJob(OrganizationId OrganizationId, Guid ChannelAccountId, string IdentityKey, string? KnownAvatarUrl, ZaloSession? Session, int Attempt)
    {
        public static AvatarJob ForContact(OrganizationId organizationId, Guid channelAccountId, string providerUserId, ZaloSession session)
            => new(organizationId, channelAccountId, providerUserId, null, session, 0);

        public static AvatarJob ForGroup(OrganizationId organizationId, Guid channelAccountId, string groupThreadId, string avatarUrl)
            => new(organizationId, channelAccountId, GroupIdentityKey.For(groupThreadId), avatarUrl, null, 0);
    }
}
