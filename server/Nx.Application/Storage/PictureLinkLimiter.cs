// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Nx.Domain.Identifiers;

namespace Nx.Application.Storage;

/// <summary>What the limiter allows of one batch.</summary>
/// <param name="Allowed">Messages whose links may be given.</param>
/// <param name="NewlyCounted">The part of them that was not counted before, to give back when nothing is given.</param>
/// <param name="ReportLimit">The batch was refused something and the hour has no audit row of that yet.</param>
internal sealed record PictureGrant(IReadOnlySet<Guid> Allowed, IReadOnlyList<Guid> NewlyCounted, bool ReportLimit);

/// <summary>
/// The most different pictures one member is given links to in any hour, over all their connections. Held in memory: an
/// organization lives on one node, and a restart starts the hour again.
/// </summary>
internal sealed class PictureLinkLimiter
{
    /// <summary>Different pictures in <see cref="s_window"/>.</summary>
    public const int Limit = 1500;

    private static readonly TimeSpan s_window = TimeSpan.FromHours(1);

    private readonly ConcurrentDictionary<(OrganizationId Organization, MemberId Member), Window> _windows = new();
    private readonly TimeProvider _time;

    public PictureLinkLimiter(TimeProvider time) => _time = time;

    /// <summary>Counts the pictures of <paramref name="messageIds"/> that still fit. One already counted costs nothing.</summary>
    public PictureGrant Take(OrganizationId organizationId, MemberId memberId, IReadOnlyList<Guid> messageIds)
    {
        Window window = _windows.GetOrAdd((organizationId, memberId), static _ => new Window());
        DateTimeOffset now = _time.GetUtcNow();
        lock (window.Sync)
        {
            window.Forget(now - s_window);
            HashSet<Guid> allowed = [];
            List<Guid> counted = [];
            bool refused = false;
            for (int i = 0; i < messageIds.Count; i++)
            {
                Guid id = messageIds[i];
                if (window.Given.ContainsKey(id))
                {
                    _ = allowed.Add(id);
                }
                else if (window.Given.Count < Limit && window.Given.TryAdd(id, now))
                {
                    counted.Add(id);
                    _ = allowed.Add(id);
                }
                else
                {
                    refused = true;
                }
            }

            bool report = refused && (window.ReportedAt is not { } reported || now - reported >= s_window);
            if (report)
            {
                window.ReportedAt = now;
            }

            return new PictureGrant(allowed, counted, report);
        }
    }

    /// <summary>Takes back a grant that ended with nothing given, its audit row of the limit included.</summary>
    public void GiveBack(OrganizationId organizationId, MemberId memberId, PictureGrant grant)
    {
        if (!_windows.TryGetValue((organizationId, memberId), out Window? window))
        {
            return;
        }

        lock (window.Sync)
        {
            for (int i = 0; i < grant.NewlyCounted.Count; i++)
            {
                _ = window.Given.Remove(grant.NewlyCounted[i]);
            }

            if (grant.ReportLimit)
            {
                window.ReportedAt = null;
            }
        }
    }

    private sealed class Window
    {
        public System.Threading.Lock Sync { get; } = new();

        public Dictionary<Guid, DateTimeOffset> Given { get; } = [];

        public DateTimeOffset? ReportedAt { get; set; }

        public void Forget(DateTimeOffset before)
        {
            List<Guid>? old = null;
            foreach ((Guid id, DateTimeOffset at) in this.Given)
            {
                if (at <= before)
                {
                    (old ??= []).Add(id);
                }
            }

            for (int i = 0; i < old?.Count; i++)
            {
                _ = this.Given.Remove(old[i]);
            }
        }
    }
}
