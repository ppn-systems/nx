// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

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
    private readonly ConcurrentDictionary<(Guid ChannelAccountId, string ThreadId), DateTimeOffset> _checked = new();
    private readonly Channel<AvatarJob> _queue = Channel.CreateBounded<AvatarJob>(
        new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    public ZaloAvatarRefresher(IContactAvatarStore avatars, IZaloSessionApi api, ZaloMediaRehoster rehoster, TimeProvider time, ILogger logger)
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
        if (_checked.TryGetValue((channelAccountId, providerUserId), out DateTimeOffset last) && _time.GetUtcNow() - last < s_recheck)
        {
            return false;
        }

        return _queue.Writer.TryWrite(new AvatarJob(organizationId, channelAccountId, providerUserId, session, 0));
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
        catch (Exception ex) when (ex is ZaloApiException or System.IO.IOException or System.Net.Http.HttpRequestException or TimeoutException)
        {
            outcome = "failed";
        }
        catch (DbException ex)
        {
            // A database outage (for example a restart) must not fault the worker; the next sighting retries.
            _logger.AvatarStoreFailed(job.ChannelAccountId, ex.GetType().Name);
            outcome = "failed";
        }

        if (outcome != "retry")
        {
            _checked[(job.ChannelAccountId, job.ProviderUserId)] = _time.GetUtcNow();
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
            .GetContactAvatarStateAsync(job.OrganizationId, job.ChannelAccountId, job.ProviderUserId, ct)
            .ConfigureAwait(false);
        if (state is null)
        {
            // The host creates the contact when it processes the inbound event, which can be a moment after the enqueue.
            return job.Attempt < s_contactRetryDelays.Length ? "retry" : "no_contact";
        }

        ZaloUserProfile profile = await _api.GetUserProfileAsync(job.Session, job.ProviderUserId, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(profile.AvatarUrl))
        {
            return "no_avatar";
        }

        string hash = HashSource(profile.AvatarUrl);
        if (string.Equals(state.SourceHash, hash, StringComparison.Ordinal))
        {
            return "unchanged";
        }

        RehostedMedia? media = await _rehoster.RehostAvatarAsync(job.OrganizationId, profile.AvatarUrl, ct).ConfigureAwait(false);
        if (media is null)
        {
            return "failed";
        }

        return await _avatars
            .SetContactAvatarAsync(job.OrganizationId, state.ContactId, media.ObjectId.Value, hash, ct)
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

    internal sealed record AvatarJob(OrganizationId OrganizationId, Guid ChannelAccountId, string ProviderUserId, ZaloSession Session, int Attempt);
}
