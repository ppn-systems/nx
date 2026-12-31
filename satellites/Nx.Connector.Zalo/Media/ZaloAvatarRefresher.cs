// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Nx.Satellites.Runtime;

namespace Nx.Connector.Zalo.Media;

/// <summary>
/// Keeps contact avatars re-hosted. On first sight of a contact and then at most every 7 days it reads the provider profile, hands its
/// name to a contact that has none yet, hashes the avatar URL path and re-downloads only when the hash changed. A failed check may be
/// repeated sooner, when the contact's next message asks for it, if its cause can pass by itself. Work runs off the message path, one lane
/// of bounded length (64) per account, so that the pacing of one account's profile calls holds up no other.
/// </summary>
internal sealed class ZaloAvatarRefresher
{
    public const int QueueCapacity = 64;

    private const string FailedStorage = "failed (storage)";
    private const string FailedProvider = "failed (provider)";
    private const string FailedDownload = "failed (download)";

    private static readonly TimeSpan s_recheck = TimeSpan.FromDays(7);
    // Unofficial interface, account-ban risk (D16): profile calls of one account are spaced, and stop for a while when the provider
    // keeps refusing them.
    private static readonly TimeSpan s_profileCallGap = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan s_providerPause = TimeSpan.FromMinutes(30);
    private const int ProviderFailuresBeforePause = 3;

    // After a failure that can pass by itself: how long until the next check may run, by the number of such failures in a row.
    private static readonly TimeSpan[] s_failureDelays = [TimeSpan.FromMinutes(10), TimeSpan.FromHours(1), TimeSpan.FromHours(6), TimeSpan.FromHours(24)];
    // The profile of a person who is not a friend may be refused: it is read a few more times, then left.
    private static readonly TimeSpan[] s_strangerRetryDelays = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(15), TimeSpan.FromHours(2)];
    private static readonly TimeSpan[] s_contactRetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    private readonly IContactAvatarStore _avatars;
    private readonly IZaloSessionApi _api;
    private readonly ZaloMediaRehoster _rehoster;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly TimeSpan _callTimeout;
    private readonly ConcurrentDictionary<(Guid ChannelAccountId, string IdentityKey), CheckStamp> _checked = new();
    private readonly ConcurrentDictionary<Guid, ProfileCalls> _profileCalls = new();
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

    /// <summary>Queues a check unless the contact's last one is too recent; never blocks and drops when the queue is full.</summary>
    /// <remarks>
    /// <paramref name="stranger"/> marks the person of a friend request: a refused profile read is tried again on a bounded
    /// schedule and does not count towards the account's pause.
    /// </remarks>
    public bool Enqueue(OrganizationId organizationId, Guid channelAccountId, string providerUserId, ZaloSession session, bool stranger = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(providerUserId);
        ArgumentNullException.ThrowIfNull(session);
        if (!this.IsDue((channelAccountId, providerUserId), sourceHash: null))
        {
            return false;
        }

        return _queue.Writer.TryWrite(AvatarJob.ForContact(organizationId, channelAccountId, providerUserId, session) with { Stranger = stranger });
    }

    /// <summary>
    /// Queues a group picture check from the cached group list (no provider call). Returns <see langword="false"/> for a blank URL, when the
    /// same picture was checked too recently, or when the queue is full; a changed URL path bypasses the wait.
    /// </summary>
    public bool EnqueueGroup(OrganizationId organizationId, Guid channelAccountId, string groupThreadId, string avatarUrl)
    {
        ArgumentException.ThrowIfNullOrEmpty(groupThreadId);
        if (string.IsNullOrWhiteSpace(avatarUrl))
        {
            return false;
        }

        string identityKey = GroupIdentityKey.For(groupThreadId);
        if (!this.IsDue((channelAccountId, identityKey), HashSource(avatarUrl)))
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
        Dictionary<Guid, Channel<AvatarJob>> lanes = [];
        List<Task> workers = [];
        try
        {
            await foreach (AvatarJob job in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (!lanes.TryGetValue(job.ChannelAccountId, out Channel<AvatarJob>? lane))
                {
                    lane = Channel.CreateBounded<AvatarJob>(
                        new BoundedChannelOptions(QueueCapacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
                    lanes.Add(job.ChannelAccountId, lane);
                    workers.Add(this.RunLaneAsync(lane.Reader, ct));
                }

                _ = lane.Writer.TryWrite(job);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown requested.
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
    }

    private async Task RunLaneAsync(ChannelReader<AvatarJob> jobs, CancellationToken ct)
    {
        try
        {
            await foreach (AvatarJob job in jobs.ReadAllAsync(ct).ConfigureAwait(false))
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
        (Guid, string) key = (job.ChannelAccountId, job.IdentityKey);
        string? knownHash = job.KnownAvatarUrl is { Length: > 0 } known ? HashSource(known) : null;

        // Several messages can queue the same contact before its first check ran; only one of them reaches the provider.
        if (!this.IsDue(key, knownHash))
        {
            return "skipped";
        }

        // Dropped without a stamp: the contact's next message asks again.
        if (job.KnownAvatarUrl is null && this.IsPaused(job.ChannelAccountId))
        {
            return "paused";
        }

        string outcome;
        try
        {
            outcome = await this.CheckAsync(job, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // One loop serves every account, so only shutdown may leave it: a database outage or an inner timeout fails this check
            // alone. Only the type is logged, because the text can carry a URL or personal data.
            _logger.AvatarStoreFailed(job.ChannelAccountId, ErrorDescription.Of(ex));
            outcome = FailedStorage;
        }

        if (outcome == "retry_profile")
        {
            // No stamp: the next try, or the person's first message, asks again.
            this.ScheduleProfileRetry(job);
        }
        else if (outcome != "retry")
        {
            // A refused host, size or type would be refused again, so it waits as long as a success.
            int failures = outcome is not (FailedProvider or FailedDownload or FailedStorage) ? 0
                : _checked.TryGetValue(key, out CheckStamp? last) ? last.Failures + 1
                : 1;
            _checked[key] = new CheckStamp(_time.GetUtcNow(), knownHash, failures);
        }
        else
        {
            this.ScheduleRetry(job);
        }

        _logger.AvatarChecked(job.ChannelAccountId, outcome);
        return outcome;
    }

    private bool IsDue((Guid ChannelAccountId, string IdentityKey) key, string? sourceHash)
    {
        if (!_checked.TryGetValue(key, out CheckStamp? last))
        {
            return true;
        }

        // A group's picture that changed since the last check is due at once.
        if (sourceHash is not null && !string.Equals(last.SourceHash, sourceHash, StringComparison.Ordinal))
        {
            return true;
        }

        TimeSpan wait = last.Failures == 0 ? s_recheck : s_failureDelays[Math.Min(last.Failures, s_failureDelays.Length) - 1];
        return _time.GetUtcNow() - last.At >= wait;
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
            ZaloUserProfile? profile = await this.ReadProfileAsync(job, ct).ConfigureAwait(false);
            if (profile is null)
            {
                return job.Stranger && job.ProfileAttempt < s_strangerRetryDelays.Length ? "retry_profile" : FailedProvider;
            }

            await this.WriteNameAsync(job, state.ContactId, profile.DisplayName, ct).ConfigureAwait(false);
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
            return FailureOutcome(media);
        }

        return await _avatars
            .SetContactAvatarAsync(job.OrganizationId, state.ContactId, media.ObjectId, hash, ct)
            .ConfigureAwait(false)
            ? "updated"
            : FailedStorage;
    }

    // Waits out the gap to the account's last profile call; null when the provider refused or failed this one.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the provider throws fails this check alone.")]
    private async Task<ZaloUserProfile?> ReadProfileAsync(AvatarJob job, CancellationToken ct)
    {
        ProfileCalls calls = _profileCalls.GetOrAdd(job.ChannelAccountId, static _ => new ProfileCalls());
        TimeSpan wait = calls.NextAt - _time.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            await Task.Delay(wait, _time, ct).ConfigureAwait(false);
        }

        try
        {
            ZaloUserProfile profile = await ProviderCall.ReadAsync(
                _callTimeout,
                _time,
                call => _api.GetUserProfileAsync(job.Session!, job.IdentityKey, call),
                ct).ConfigureAwait(false);
            calls.Failures = 0;
            return profile;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.AvatarStoreFailed(job.ChannelAccountId, ErrorDescription.Of(ex));
            if (!job.Stranger && ++calls.Failures >= ProviderFailuresBeforePause)
            {
                calls.Failures = 0;
                calls.PausedUntil = _time.GetUtcNow() + s_providerPause;
            }

            return null;
        }
        finally
        {
            calls.NextAt = _time.GetUtcNow() + s_profileCallGap;
        }
    }

    private bool IsPaused(Guid channelAccountId)
        => _profileCalls.TryGetValue(channelAccountId, out ProfileCalls? calls) && _time.GetUtcNow() < calls.PausedUntil;

    // The store replaces only a name that is still the thread id, or empty. A failed write leaves the picture to be fetched.
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "A name that cannot be written must not stop the picture.")]
    private async Task WriteNameAsync(AvatarJob job, Guid contactId, string? displayName, CancellationToken ct)
    {
        // PostgreSQL text takes no NUL character.
        string name = (displayName ?? string.Empty).Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        if (name.Length == 0)
        {
            return;
        }

        try
        {
            _ = await _avatars.SetContactProfileNameAsync(job.OrganizationId, contactId, name, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _logger.AvatarStoreFailed(job.ChannelAccountId, ErrorDescription.Of(ex));
        }
    }

    // A closed set of causes: never a URL, a name or a provider id.
    private static string FailureOutcome(MediaRehostResult media)
        => media.IsStorageFailure
            ? FailedStorage
            : media.Failure switch
            {
                MediaDownloadFailure.InvalidUrl or MediaDownloadFailure.SchemeNotAllowed
                    or MediaDownloadFailure.HostNotAllowed or MediaDownloadFailure.PrivateAddress => "failed (host refused)",
                MediaDownloadFailure.TooLarge => "failed (too large)",
                MediaDownloadFailure.TypeMismatch => "failed (type refused)",
                MediaDownloadFailure.None or MediaDownloadFailure.HttpStatus or MediaDownloadFailure.TooManyRedirects
                    or MediaDownloadFailure.Timeout or MediaDownloadFailure.Transport or MediaDownloadFailure.EmptyBody => FailedDownload,
                _ => FailedDownload,
            };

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

    private void ScheduleProfileRetry(AvatarJob job)
    {
        TimeSpan delay = s_strangerRetryDelays[job.ProfileAttempt];
        AvatarJob next = job with { ProfileAttempt = job.ProfileAttempt + 1 };
        _ = Task.Run(async () =>
        {
            await Task.Delay(delay, _time).ConfigureAwait(false);
            _ = _queue.Writer.TryWrite(next);
        });
    }

    // Written only by the lane of its account.
    private sealed class ProfileCalls
    {
        public DateTimeOffset NextAt { get; set; }

        public DateTimeOffset PausedUntil { get; set; }

        public int Failures { get; set; }
    }

    private sealed record CheckStamp(DateTimeOffset At, string? SourceHash, int Failures);

    internal sealed record AvatarJob(OrganizationId OrganizationId, Guid ChannelAccountId, string IdentityKey, string? KnownAvatarUrl, ZaloSession? Session, int Attempt)
    {
        /// <summary>Whether the job is for the person of a friend request.</summary>
        public bool Stranger { get; init; }

        /// <summary>How often the refused profile of such a person was read again.</summary>
        public int ProfileAttempt { get; init; }

        public static AvatarJob ForContact(OrganizationId organizationId, Guid channelAccountId, string providerUserId, ZaloSession session)
            => new(organizationId, channelAccountId, providerUserId, null, session, 0);

        public static AvatarJob ForGroup(OrganizationId organizationId, Guid channelAccountId, string groupThreadId, string avatarUrl)
            => new(organizationId, channelAccountId, GroupIdentityKey.For(groupThreadId), avatarUrl, null, 0);
    }
}
