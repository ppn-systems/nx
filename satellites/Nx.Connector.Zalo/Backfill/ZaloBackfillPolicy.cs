// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Backfill;

/// <summary>How a failed history fetch is handled.</summary>
internal enum ZaloBackfillFailure
{
    /// <summary>A transport hiccup: retried once after a short delay.</summary>
    Transient,

    /// <summary>The provider refused or throttled the account: retried with exponential back-off.</summary>
    Blocked,
}

/// <summary>The bounds and pure selection rules of one Zalo history backfill pass.</summary>
internal static class ZaloBackfillPolicy
{
    /// <summary>How far back a pass looks.</summary>
    public static readonly TimeSpan Lookback = TimeSpan.FromHours(72);

    /// <summary>Most history entries one pass hands to the inbound mapper.</summary>
    public const int MaxEventsPerPass = 200;

    /// <summary>A pass waits while more live messages than this are queued.</summary>
    public const int DeepQueueThreshold = 512;

    /// <summary>Delay before the single transient retry and between queue-depth re-checks.</summary>
    public static readonly TimeSpan TransientRetryDelay = TimeSpan.FromSeconds(60);

    /// <summary>First back-off after a block.</summary>
    public static readonly TimeSpan BlockBackoffMin = TimeSpan.FromMinutes(2);

    /// <summary>Longest back-off after repeated blocks.</summary>
    public static readonly TimeSpan BlockBackoffMax = TimeSpan.FromMinutes(30);

    /// <summary>How many times a pass re-checks a deep queue before it is dropped until the next edge.</summary>
    public const int MaxDeferrals = 5;

    /// <summary>Most groups one pass fetches history for.</summary>
    public const int MaxGroupsPerPass = 10;

    /// <summary>Most history entries one group fetch hands to the inbound mapper.</summary>
    public const int MaxEventsPerGroup = 50;

    /// <summary>Most groups a runtime remembers having seen live.</summary>
    public const int MaxTrackedGroups = 64;

    /// <summary>Spacing between two per-group history calls of one pass.</summary>
    public static readonly TimeSpan GroupCallSpacing = TimeSpan.FromSeconds(2);

    /// <summary>Keeps 1-1 entries inside the lookback and newer than the thread watermark; newest 200, ascending.</summary>
    public static IReadOnlyList<ZaloHistoryMessage> Select(
        IReadOnlyList<ZaloHistoryMessage>? history,
        DateTimeOffset now,
        Func<string, long> watermarkMsFor)
    {
        ArgumentNullException.ThrowIfNull(watermarkMsFor);
        if (history is null || history.Count == 0)
        {
            return [];
        }

        long oldestMs = (now - Lookback).ToUnixTimeMilliseconds();
        List<ZaloHistoryMessage> kept = [];
        foreach (ZaloHistoryMessage entry in history)
        {
            if (!entry.IsGroup && entry.Timestamp >= oldestMs && entry.Timestamp > watermarkMsFor(entry.ThreadId))
            {
                kept.Add(entry);
            }
        }

        kept.Sort(static (a, b) =>
        {
            int byTime = a.Timestamp.CompareTo(b.Timestamp);
            return byTime != 0 ? byTime : string.CompareOrdinal(a.MsgId, b.MsgId);
        });

        return kept.Count > MaxEventsPerPass ? kept.GetRange(kept.Count - MaxEventsPerPass, MaxEventsPerPass) : kept;
    }

    /// <summary>Keeps entries of exactly the requested group inside the lookback and newer than its watermark; newest 50, ascending.</summary>
    public static IReadOnlyList<ZaloHistoryMessage> SelectGroup(
        IReadOnlyList<ZaloHistoryMessage>? history,
        string groupId,
        DateTimeOffset now,
        Func<string, long> watermarkMsFor)
    {
        ArgumentNullException.ThrowIfNull(groupId);
        ArgumentNullException.ThrowIfNull(watermarkMsFor);
        if (history is null || history.Count == 0)
        {
            return [];
        }

        long oldestMs = (now - Lookback).ToUnixTimeMilliseconds();
        long watermark = watermarkMsFor(groupId);
        List<ZaloHistoryMessage> kept = [];
        foreach (ZaloHistoryMessage entry in history)
        {
            if (entry.IsGroup
                && string.Equals(entry.ThreadId, groupId, StringComparison.Ordinal)
                && entry.Timestamp >= oldestMs
                && entry.Timestamp > watermark)
            {
                kept.Add(entry);
            }
        }

        kept.Sort(static (a, b) =>
        {
            int byTime = a.Timestamp.CompareTo(b.Timestamp);
            return byTime != 0 ? byTime : string.CompareOrdinal(a.MsgId, b.MsgId);
        });

        return kept.Count > MaxEventsPerGroup ? kept.GetRange(kept.Count - MaxEventsPerGroup, MaxEventsPerGroup) : kept;
    }

    /// <summary>The wait after a blocked fetch: 2, 4, 8, 16, 30, 30 ... minutes.</summary>
    public static TimeSpan NextBlockBackoff(TimeSpan? previous)
    {
        if (previous is null)
        {
            return BlockBackoffMin;
        }

        TimeSpan doubled = previous.Value * 2;
        return doubled > BlockBackoffMax ? BlockBackoffMax : doubled;
    }

    /// <summary>Classifies a fetch failure the coordinator is allowed to catch.</summary>
    public static ZaloBackfillFailure Classify(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        return ex switch
        {
            ZaloApiException => ZaloBackfillFailure.Blocked,
            System.Net.Http.HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests } => ZaloBackfillFailure.Blocked,
            _ => ZaloBackfillFailure.Transient,
        };
    }
}
